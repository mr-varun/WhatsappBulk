using Microsoft.UI.Xaml;
using WhatsappBulk.Core;

namespace WhatsappBulk.App;

/// <summary>App start: data folder, database, then the hidden WhatsApp engine.</summary>
public partial class App : Application
{
    public static App? Instance { get; private set; }

    public AppPaths Paths { get; }
    public Database Db { get; }
    public MessageStore Store { get; }
    public ContactStore Contacts { get; }
    public TemplateStore Templates { get; }
    public MediaStore Media { get; }
    public EngineClient Engine { get; }
    public MainWindow? Window { get; private set; }

    public App()
    {
        Instance = this;
        InitializeComponent();
        Paths = new AppPaths();
        Db = new Database(Paths.Database);
        Store = new MessageStore(Db);
        Contacts = new ContactStore(Db);
        Templates = new TemplateStore(Db);
        Media = new MediaStore(Db, Paths);
        Engine = new EngineClient(Paths);
        Engine.MessageReceived += m => { try { Store.RecordIncoming(m); } catch (Exception e) { LogError("save message", e); } };
        Engine.AckReceived += (id, st) => { try { Store.RecordAck(id, st); } catch (Exception e) { LogError("save tick", e); } };
        UnhandledException += (_, e) => { LogError("unhandled", e.Exception); e.Handled = true; };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Window = new MainWindow();
        Window.Activate();
        Window.Closed += async (_, _) => { try { await Engine.DisposeAsync(); } catch { } };
        try { await Engine.StartAsync(); }
        catch (Exception e) { LogError("engine start", e); Window.ShowEngineProblem(e.Message); }
    }

    public void BringToFront() => Window?.DispatcherQueue.TryEnqueue(() => Window.BringToFront());

    public void LogError(string where, Exception e)
    {
        try { File.AppendAllText(Path.Combine(Paths.Logs, "app.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {where}: {e}{Environment.NewLine}"); } catch { }
    }
}
