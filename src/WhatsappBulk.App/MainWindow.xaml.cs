using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WhatsappBulk.App.Views;
using WhatsappBulk.Core;

namespace WhatsappBulk.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 840));
        AppWindow.Title = "WhatsappBulk";
        NavView.SelectedItem = HomeItem;
        var engine = App.Instance!.Engine;
        engine.StateChanged += s => DispatcherQueue.TryEnqueue(() => ShowState(s));
        ShowState(engine.State);
    }

    private void ShowState(EngineState s)
    {
        (TitleDot.Fill, TitleStatusText.Text) = s.Status switch
        {
            "connected" => (new SolidColorBrush(ColorHelper.FromArgb(255, 37, 211, 102)), "Connected " + Phones.Pretty(s.Phone)),
            "qr" => (new SolidColorBrush(Colors.Orange), "Not linked — scan the QR code"),
            "logged_out" => (new SolidColorBrush(Colors.Red), "Logged out"),
            "starting" => (new SolidColorBrush(Colors.Gray), "Starting…"),
            _ => (new SolidColorBrush(Colors.DodgerBlue), "Connecting…"),
        };
        if (s.Status is "connected" or "qr") EngineProblem.IsOpen = false;
    }

    public void ShowEngineProblem(string message)
    {
        EngineProblem.Message = message;
        EngineProblem.IsOpen = true;
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "home";
        var page = tag switch { "home" => typeof(HomePage), "contacts" => typeof(ContactsPage), "templates" => typeof(TemplatesPage), _ => typeof(ComingSoonPage) };
        ContentFrame.Navigate(page, tag);
    }

    public void Navigate(string tag)
    {
        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
            if ((string?)item.Tag == tag) { NavView.SelectedItem = item; return; }
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
