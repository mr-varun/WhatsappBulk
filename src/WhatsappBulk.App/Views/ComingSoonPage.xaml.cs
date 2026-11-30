using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace WhatsappBulk.App.Views;

/// <summary>Placeholder for sections that arrive in later milestones.</summary>
public sealed partial class ComingSoonPage : Page
{
    private static readonly Dictionary<string, (string Title, string Text)> Info = new()
    {
        ["inbox"] = ("Inbox", "A WhatsApp-style chat screen: read and reply to customers, send photos and files. Incoming messages are already being saved."),
        ["campaigns"] = ("Send / Campaigns", "Send to a group or list with personalised text, a photo or PDF, a schedule, random gaps and a daily limit — with live progress, pause, resume and retry."),
        ["contacts"] = ("Contacts", "Contacts in groups with custom fields, CSV and Excel import / export, number check and importing members of a WhatsApp group."),
        ["templates"] = ("Templates", "Ready messages with {name} and other fields, a live preview and an attached photo or PDF."),
        ["autoreplies"] = ("Auto-replies", "Answer messages that contain chosen words automatically (exact / contains / starts with), with a cool-down."),
        ["media"] = ("Media library", "Photos, PDFs and other files you send often."),
        ["history"] = ("History & reports", "Every message with its status, CSV export, and delivered / read rates per campaign."),
        ["settings"] = ("Settings", "Sending limits and gaps, STOP words, password lock, backup / restore and importing your old WhatsappBulk data."),
    };

    public ComingSoonPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var (title, text) = Info.TryGetValue(e.Parameter as string ?? "", out var v) ? v : ("WhatsappBulk", "");
        PageTitle.Text = title;
        PageText.Text = text;
    }
}
