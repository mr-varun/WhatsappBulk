using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using QRCoder;
using Windows.Storage.Streams;
using WhatsappBulk.Core;

namespace WhatsappBulk.App.Views;

public sealed partial class HomePage : Page
{
    private readonly App _app = App.Instance!;
    private string? _shownQr;

    public HomePage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _app.Engine.StateChanged += OnState;
        Show(_app.Engine.State);
        RefreshCounts();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _app.Engine.StateChanged -= OnState;

    private void OnState(EngineState s) => DispatcherQueue.TryEnqueue(() => { Show(s); RefreshCounts(); });

    private void RefreshCounts()
    {
        var db = _app.Db;
        ContactsCount.Text = db.Long("SELECT COUNT(*) FROM contacts").ToString("N0");
        TemplatesCount.Text = db.Long("SELECT COUNT(*) FROM templates").ToString("N0");
        CampaignsCount.Text = db.Long("SELECT COUNT(*) FROM campaigns").ToString("N0");
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        TodayCount.Text = $"{db.Long("SELECT COUNT(*) FROM messages WHERE direction = 'out' AND status IN ('sent','delivered','read') AND sent_at >= $1", today):N0} / " +
                          $"{db.Long("SELECT COUNT(*) FROM messages WHERE direction = 'in' AND sent_at >= $1", today):N0}";
    }

    private void Show(EngineState s)
    {
        ConnectingPanel.Visibility = Visibility.Collapsed;
        LinkPanel.Visibility = Visibility.Collapsed;
        ConnectedPanel.Visibility = Visibility.Collapsed;
        StatusError.Visibility = Visibility.Collapsed;
        switch (s.Status)
        {
            case "connected":
                StatusDot.Fill = new SolidColorBrush(ColorHelper.FromArgb(255, 37, 211, 102));
                StatusTitle.Text = "WhatsApp is connected";
                ConnectedPanel.Visibility = Visibility.Visible;
                ConnectedPhone.Text = Phones.Pretty(s.Phone);
                ConnectedName.Text = string.IsNullOrEmpty(s.Name) ? "" : s.Name;
                PairCodePanel.Visibility = Visibility.Collapsed;
                break;
            case "qr":
                StatusDot.Fill = new SolidColorBrush(Colors.Orange);
                StatusTitle.Text = "Not linked yet";
                LinkPanel.Visibility = Visibility.Visible;
                if (s.Qr != _shownQr) { _shownQr = s.Qr; _ = DrawQr(s.Qr!); }
                break;
            case "logged_out":
                StatusDot.Fill = new SolidColorBrush(Colors.Red);
                StatusTitle.Text = "Logged out — getting a new QR code…";
                ConnectingPanel.Visibility = Visibility.Visible;
                break;
            default:
                StatusDot.Fill = new SolidColorBrush(Colors.DodgerBlue);
                StatusTitle.Text = s.Status == "starting" ? "Starting the WhatsApp engine…" : "Connecting to WhatsApp…";
                ConnectingPanel.Visibility = Visibility.Visible;
                ConnectingText.Text = s.Error ?? "Please wait…";
                break;
        }
    }

    private async Task DrawQr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.L);
        var png = new PngByteQRCode(data).GetGraphic(10);
        using var ms = new InMemoryRandomAccessStream();
        using (var w = new DataWriter(ms.GetOutputStreamAt(0))) { w.WriteBytes(png); await w.StoreAsync(); await w.FlushAsync(); w.DetachStream(); }
        ms.Seek(0);
        var img = new BitmapImage();
        await img.SetSourceAsync(ms);
        QrImage.Source = img;
    }

    private async void PairButton_Click(object sender, RoutedEventArgs e)
    {
        PairError.Visibility = Visibility.Collapsed;
        var phone = Phones.Normalize(PairPhone.Text);
        if (phone == "") { ShowPairError("Type the WhatsApp number (10 digits, or with country code)."); return; }
        PairButton.IsEnabled = false;
        try
        {
            var r = await _app.Engine.CallAsync("pairPhone", new { phone }, TimeSpan.FromSeconds(30));
            PairCode.Text = r?["code"]?.GetValue<string>() ?? "";
            PairCodePanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ShowPairError(ex.Message); }
        finally { PairButton.IsEnabled = true; }
    }

    private void ShowPairError(string msg) { PairError.Text = msg; PairError.Visibility = Visibility.Visible; }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Log out of WhatsApp?",
            Content = "This PC is unlinked from WhatsApp. Your contacts, templates and history stay here. You can link again any time.",
            PrimaryButtonText = "Log out", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try { await _app.Engine.CallAsync("logout", timeout: TimeSpan.FromSeconds(20)); }
        catch (Exception ex) { StatusError.Text = ex.Message; StatusError.Visibility = Visibility.Visible; }
    }
}
