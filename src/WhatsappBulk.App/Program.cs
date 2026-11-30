using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Velopack;

namespace WhatsappBulk.App;

/// <summary>
/// Entry point. Velopack runs first (install / update / uninstall hooks), then a single-instance check:
/// only one WhatsappBulk may hold the WhatsApp login, so a second start just brings the first window forward.
/// </summary>
public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        VelopackApp.Build().Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var key = AppInstance.FindOrRegisterForKey("WhatsappBulk-main");
        if (!key.IsCurrent)
        {
            key.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs()).AsTask().Wait();
            return 0;
        }
        key.Activated += (_, _) => App.Instance?.BringToFront();

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
