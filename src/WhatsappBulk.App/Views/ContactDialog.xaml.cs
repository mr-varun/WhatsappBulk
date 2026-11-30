using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WhatsappBulk.Core;

namespace WhatsappBulk.App.Views;

/// <summary>Add or edit one contact.</summary>
public sealed partial class ContactDialog : ContentDialog
{
    private readonly App _app = App.Instance!;
    private readonly Contact _contact;
    private readonly List<ContactGroup> _groups;
    public Contact? Saved { get; private set; }

    public ContactDialog(Contact? existing, long? preselectGroup)
    {
        InitializeComponent();
        _contact = existing ?? new Contact();
        Title = existing == null ? "Add contact" : "Edit contact";
        Custom1Box.Header = Ui.FieldLabel(1);
        Custom2Box.Header = Ui.FieldLabel(2);
        Custom3Box.Header = Ui.FieldLabel(3);

        NameBox.Text = _contact.Name;
        PhoneBox.Text = _contact.Phone.Length > 0 ? Phones.Pretty(_contact.Phone) : "";
        EmailBox.Text = _contact.Email;
        Custom1Box.Text = _contact.Custom1;
        Custom2Box.Text = _contact.Custom2;
        Custom3Box.Text = _contact.Custom3;
        NotesBox.Text = _contact.Notes;
        OptOutSwitch.IsOn = _contact.OptedOut;

        _groups = _app.Contacts.Groups();
        List<long> mine = existing != null ? _app.Contacts.GroupIdsOf(existing.Id) : preselectGroup is { } p ? [p] : [];
        foreach (var g in _groups) GroupsList.Items.Add(g.Name);
        NoGroups.Visibility = _groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GroupsList.Visibility = _groups.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) =>
        {
            for (var i = 0; i < _groups.Count; i++) if (mine.Contains(_groups[i].Id)) GroupsList.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(i, 1));
            NameBox.Focus(FocusState.Programmatic);
        };

        if (existing != null)
        {
            var bits = new List<string> { $"Added {existing.CreatedAt}" + (existing.Source != "manual" ? $" ({SourceText(existing.Source)})" : "") };
            if (existing.CheckedAt != null) bits.Add((existing.NotOnWhatsApp ? "Not on WhatsApp" : "On WhatsApp") + $" (checked {existing.CheckedAt})");
            Info.Text = string.Join(" · ", bits);
        }
    }

    private static string SourceText(string s) => s switch { "csv" or "excel" or "file" => "imported from a file", "paste" => "pasted list", "wagroup" => "from a WhatsApp group", "stop" => "replied STOP", "v2" => "old WhatsappBulk", "chat" => "from a chat", _ => s };

    private void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        _contact.Name = NameBox.Text;
        _contact.Phone = PhoneBox.Text;
        _contact.Email = EmailBox.Text;
        _contact.Custom1 = Custom1Box.Text;
        _contact.Custom2 = Custom2Box.Text;
        _contact.Custom3 = Custom3Box.Text;
        _contact.Notes = NotesBox.Text;
        _contact.OptedOut = OptOutSwitch.IsOn;
        var groupIds = GroupsList.SelectedRanges.SelectMany(r => Enumerable.Range(r.FirstIndex, (int)r.Length)).Select(i => _groups[i].Id).ToList();
        try
        {
            _app.Contacts.Save(_contact, groupIds);
            Saved = _contact;
        }
        catch (ArgumentException ex)
        {
            Error.Message = ex.Message;
            Error.IsOpen = true;
            args.Cancel = true;
        }
    }
}
