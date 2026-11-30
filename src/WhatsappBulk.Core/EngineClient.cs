using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WhatsappBulk.Core;

public sealed record EngineState(string Status, string? Qr = null, string? Phone = null, string? Name = null, string? Error = null)
{
    public bool IsConnected => Status == "connected";
}

public sealed record IncomingMessage(string Jid, string WaId, bool FromMe, string Name, string? Sender, long Ts, string Type, string Text,
    string? MediaPath, string? Mime, string? FileName);

/// <summary>
/// Runs the hidden WhatsApp engine (node + Baileys) and talks to it with JSON lines over stdin / stdout.
/// Restarts it if it stops. Events arrive on a background thread — marshal to the UI yourself.
/// </summary>
public sealed class EngineClient : IAsyncDisposable
{
    private readonly AppPaths _paths;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private Process? _proc;
    private long _nextId;
    private bool _disposed;
    private int _restarts;

    public EngineState State { get; private set; } = new("starting");
    public string? EngineVersion { get; private set; }
    public event Action<EngineState>? StateChanged;
    public event Action<IncomingMessage>? MessageReceived;
    public event Action<string, string>? AckReceived;           // waId, delivered|read|played
    public event Action<string>? Log;

    public EngineClient(AppPaths paths) => _paths = paths;

    /// <summary>Engine folder: bundled "engine" next to the app, else the repo's engine folder (development).</summary>
    public static (string Node, string Script)? Locate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var script = Path.Combine(dir.FullName, "engine", "src", "engine.js");
            if (!File.Exists(script)) continue;
            var bundledNode = Path.Combine(dir.FullName, "engine", "node.exe");
            return (File.Exists(bundledNode) ? bundledNode : "node", script);
        }
        return null;
    }

    public async Task StartAsync()
    {
        var loc = Locate() ?? throw new InvalidOperationException("The WhatsApp engine is missing — reinstall WhatsappBulk.");
        var psi = new ProcessStartInfo(loc.Node, $"\"{loc.Script}\"")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(loc.Script))!,
        };
        _proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the WhatsApp engine.");
        _proc.EnableRaisingEvents = true;
        _proc.Exited += (_, _) => OnExited();
        _ = Task.Run(() => ReadOut(_proc));
        _ = Task.Run(() => ReadErr(_proc));
        var r = await CallAsync("start", new { authDir = _paths.Auth, mediaDir = Path.Combine(_paths.Media, "received") }, TimeSpan.FromSeconds(20));
        EngineVersion = r?["version"]?.GetValue<string>();
        Log?.Invoke($"engine {EngineVersion} started");
    }

    private async Task ReadOut(Process p)
    {
        while (await p.StandardOutput.ReadLineAsync() is { } line)
        {
            JsonNode? j;
            try { j = JsonNode.Parse(line); } catch { Log?.Invoke("engine: " + line); continue; }
            if (j is null) continue;
            if (j["id"] is { } idNode)
            {
                if (_pending.TryRemove(idNode.GetValue<long>(), out var tcs))
                {
                    if (j["ok"]?.GetValue<bool>() == true) tcs.TrySetResult(j["result"]);
                    else tcs.TrySetException(new EngineException(j["error"]?.GetValue<string>() ?? "Engine error"));
                }
                continue;
            }
            try { Dispatch(j); } catch (Exception e) { Log?.Invoke("event handler failed: " + e.Message); }
        }
    }

    private void Dispatch(JsonNode j)
    {
        string? S(string k) => j[k]?.GetValue<string>();
        switch (S("event"))
        {
            case "state":
                State = new EngineState(S("status") ?? "connecting", S("qr"), S("phone"), S("name"), S("error"));
                StateChanged?.Invoke(State);
                break;
            case "message":
                MessageReceived?.Invoke(new IncomingMessage(S("jid")!, S("waId")!, j["fromMe"]?.GetValue<bool>() ?? false, S("name") ?? "", S("sender"),
                    j["ts"]?.GetValue<long>() ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(), S("mtype") ?? "text", S("text") ?? "", S("mediaPath"), S("mime"), S("filename")));
                break;
            case "ack":
                AckReceived?.Invoke(S("waId")!, S("status")!);
                break;
        }
    }

    private async Task ReadErr(Process p)
    {
        var file = Path.Combine(_paths.Logs, "engine.log");
        while (await p.StandardError.ReadLineAsync() is { } line)
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Move(file, file + ".old", true);
                await File.AppendAllTextAsync(file, DateTime.Now.ToString("yyyy-MM-dd ") + line + Environment.NewLine);
            }
            catch { /* logging must never stop the engine */ }
            Log?.Invoke(line);
        }
    }

    private void OnExited()
    {
        foreach (var kv in _pending) kv.Value.TrySetException(new EngineException("The WhatsApp engine stopped."));
        _pending.Clear();
        if (_disposed) return;
        State = new EngineState("connecting", Error: "Restarting the WhatsApp engine…");
        StateChanged?.Invoke(State);
        var wait = TimeSpan.FromSeconds(Math.Min(30, 2 + 3 * _restarts++));
        _ = Task.Delay(wait).ContinueWith(async _ => { if (!_disposed) { try { await StartAsync(); } catch (Exception e) { Log?.Invoke("restart failed: " + e.Message); OnExited(); } } });
    }

    /// <summary>Call an engine command; args are merged into the command object.</summary>
    public async Task<JsonNode?> CallAsync(string cmd, object? args = null, TimeSpan? timeout = null)
    {
        var p = _proc ?? throw new EngineException("The WhatsApp engine is not running.");
        var id = Interlocked.Increment(ref _nextId);
        var obj = args is null ? new JsonObject() : JsonSerializer.SerializeToNode(args)!.AsObject();
        obj["id"] = id; obj["cmd"] = cmd;
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        await _write.WaitAsync();
        try { await p.StandardInput.WriteLineAsync(obj.ToJsonString()); await p.StandardInput.FlushAsync(); }
        finally { _write.Release(); }
        var t = timeout ?? TimeSpan.FromSeconds(60);
        if (await Task.WhenAny(tcs.Task, Task.Delay(t)) != tcs.Task) { _pending.TryRemove(id, out _); throw new EngineException($"WhatsApp did not answer in time ({cmd})."); }
        return await tcs.Task;
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        try { if (_proc is { HasExited: false }) { await CallAsync("stop", timeout: TimeSpan.FromSeconds(3)); } } catch { /* ignore */ }
        try { if (_proc is { HasExited: false }) _proc.Kill(true); } catch { /* ignore */ }
        _proc?.Dispose();
    }
}

public sealed class EngineException(string message) : Exception(message);
