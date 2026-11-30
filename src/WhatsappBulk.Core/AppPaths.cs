namespace WhatsappBulk.Core;

/// <summary>
/// Where WhatsappBulk keeps its data. Normally %LocalAppData%\WhatsappBulk; a file named
/// <c>portable.txt</c> next to the app makes it keep everything in a <c>data</c> folder beside the app.
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Database => Path.Combine(Root, "whatsappbulk.db");
    public string Auth => Path.Combine(Root, "whatsapp-login");      // WhatsApp login (keep private)
    public string Media => Path.Combine(Root, "media");              // received + library files
    public string Logs => Path.Combine(Root, "logs");
    public string Backups => Path.Combine(Root, "backups");

    public AppPaths(string? root = null)
    {
        if (root is null)
        {
            var exeDir = AppContext.BaseDirectory;
            root = File.Exists(Path.Combine(exeDir, "portable.txt"))
                ? Path.Combine(exeDir, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WhatsappBulk");
        }
        Root = root;
        foreach (var d in new[] { Root, Media, Logs, Backups }) Directory.CreateDirectory(d);
    }
}
