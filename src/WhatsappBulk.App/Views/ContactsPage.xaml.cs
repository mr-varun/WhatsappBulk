using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WhatsappBulk.Core;

namespace WhatsappBulk.App.Views;

/// <summary>One entry in the left list: a built-in view (All, Opted out…) or a contact group.</summary>
public sealed class ContactListItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public long Count { get; init; }
    public string CountText => Count.ToString("N0");
    public required string Glyph { get; init; }
    public Brush Brush { get; init; } = new SolidColorBrush(Colors.Gray);
    public Windows.UI.Text.FontWeight Weight { get; init; } = FontWeights.Normal;
    public ContactView View { get; init; }
    public long GroupId { get; init; }
    public string Color { get; init; } = "";
    public override string ToString() => Label;
}

public sealed partial class ContactsPage : Page
{
    private readonly App _app = App.Instance!;
    private readonly ObservableCollection<ContactListItem> _views = [];
    private readonly ObservableCollection<Contact> _contacts = [];
    private readonly DispatcherQueueTimer _searchTimer;
    private bool _loadingViews;
    private bool _busy;

    public ContactsPage()
    {
        InitializeComponent();
        ViewList.ItemsSource = _views;
        ContactList.ItemsSource = _contacts;
        _searchTimer = DispatcherQueue.CreateTimer();
        _searchTimer.Interval = TimeSpan.FromMilliseconds(250);
        _searchTimer.IsRepeating = false;
        _searchTimer.Tick += (_, _) => LoadContacts();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => Reload();

    // ── Loading ──────────────────────────────────────────────────
    private ContactListItem? CurrentView => ViewList.SelectedItem as ContactListItem;
    private ContactFilter CurrentFilter => new(CurrentView?.View ?? ContactView.All, CurrentView?.GroupId ?? 0, SearchBox.Text);

    private void Reload(string? selectKey = null)
    {
        selectKey ??= CurrentView?.Key ?? "all";
        _loadingViews = true;
        _views.Clear();
        var c = _app.Contacts;
        Brush Theme(string key) => (Brush)Application.Current.Resources[key];
        _views.Add(new() { Key = "all", Label = "All contacts", Glyph = "", Count = c.Count(new()), View = ContactView.All, Brush = Theme("WbDarkGreenBrush"), Weight = FontWeights.SemiBold });
        _views.Add(new() { Key = "nogroup", Label = "Not in a group", Glyph = "", Count = c.Count(new(ContactView.NoGroup)), View = ContactView.NoGroup });
        _views.Add(new() { Key = "unchecked", Label = "Number not checked", Glyph = "", Count = c.Count(new(ContactView.Unchecked)), View = ContactView.Unchecked });
        _views.Add(new() { Key = "notwa", Label = "Not on WhatsApp", Glyph = "", Count = c.Count(new(ContactView.NotOnWhatsApp)), View = ContactView.NotOnWhatsApp, Brush = new SolidColorBrush(Colors.DarkOrange) });
        _views.Add(new() { Key = "optout", Label = "Opted out", Glyph = "", Count = c.Count(new(ContactView.OptedOut)), View = ContactView.OptedOut, Brush = new SolidColorBrush(Colors.IndianRed) });
        foreach (var g in c.Groups())
            _views.Add(new() { Key = "g" + g.Id, Label = g.Name, Glyph = "", Count = g.Count, View = ContactView.Group, GroupId = g.Id, Color = g.Color, Brush = new SolidColorBrush(ParseColor(g.Color)) });
        ViewList.SelectedItem = _views.FirstOrDefault(v => v.Key == selectKey) ?? _views[0];
        _loadingViews = false;
        BuildGroupMenu();
        LoadContacts();
    }

    private void LoadContacts()
    {
        var view = CurrentView;
        var list = _app.Contacts.List(CurrentFilter);
        _contacts.Clear();
        foreach (var x in list) _contacts.Add(x);

        var total = _views.Count > 0 ? _views[0].Count : 0;
        Summary.Text = total == 0 ? "No contacts yet" : $"{total:N0} contacts · {Math.Max(0, _views.Count - 5):N0} group" + (_views.Count - 5 == 1 ? "" : "s");
        GroupTools.Visibility = view?.View == ContactView.Group ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = _contacts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = SearchBox.Text.Trim().Length > 0 ? "No contact matches your search."
            : total == 0 ? "Add contacts one by one, import an Excel / CSV file, paste a list of numbers, or bring in the members of a WhatsApp group."
            : view?.View == ContactView.Group ? "This group is empty. Select contacts in “All contacts” and use “Add to group”."
            : "Nothing here.";
        UpdateButtons();
    }

    private List<Contact> Selected => ContactList.SelectedItems.OfType<Contact>().ToList();

    private void UpdateButtons()
    {
        var n = ContactList.SelectedItems.Count;
        EditButton.IsEnabled = n == 1;
        GroupButton.IsEnabled = n > 0;
        DeleteButton.IsEnabled = n > 0;
        OptOutButton.IsEnabled = OptInButton.IsEnabled = n > 0;
        UngroupButton.Visibility = CurrentView?.View == ContactView.Group ? Visibility.Visible : Visibility.Collapsed;
        UngroupButton.IsEnabled = n > 0;
        CheckButton.Label = n > 0 ? $"Check {n:N0} on WhatsApp" : "Check numbers on WhatsApp";
        DeleteButton.Label = n > 1 ? $"Delete {n:N0}" : "Delete";
    }

    private void BuildGroupMenu()
    {
        GroupMenu.Items.Clear();
        foreach (var g in _views.Where(v => v.View == ContactView.Group))
        {
            var item = new MenuFlyoutItem { Text = g.Label, Tag = g.GroupId, Icon = new FontIcon { Glyph = "", Foreground = g.Brush } };
            item.Click += AddToGroup_Click;
            GroupMenu.Items.Add(item);
        }
        var make = new MenuFlyoutItem { Text = "New group…", Icon = new FontIcon { Glyph = "" } };
        make.Click += AddToNewGroup_Click;
        GroupMenu.Items.Add(make);
    }

    private static Windows.UI.Color ParseColor(string hex)
    {
        try
        {
            hex = hex.TrimStart('#');
            return ColorHelper.FromArgb(255, Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
        }
        catch { return Colors.Gray; }
    }

    private void ShowNotice(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Success, bool progress = false)
    {
        Notice.Title = title;
        Notice.Message = message;
        Notice.Severity = severity;
        Notice.IsClosable = !progress;
        NoticeProgress.Visibility = progress ? Visibility.Visible : Visibility.Collapsed;
        Notice.IsOpen = true;
    }

    // ── Events: list ─────────────────────────────────────────────
    private void ViewList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loadingViews && CurrentView != null) LoadContacts(); }
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { _searchTimer.Stop(); _searchTimer.Start(); }
    private void ContactList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();
    private void SelectAll_Click(object sender, RoutedEventArgs e) => ContactList.SelectAll();

    private async void ContactList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is Contact c) await EditContact(c);
    }

    // ── Add / edit / delete ──────────────────────────────────────
    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var pre = CurrentView?.View == ContactView.Group ? CurrentView.GroupId : (long?)null;
        var d = new ContactDialog(null, pre) { XamlRoot = XamlRoot };
        if (await d.ShowAsync() == ContentDialogResult.Primary) { Reload(); ShowNotice("Saved", $"{d.Saved?.DisplayName} added."); }
    }

    private async void Edit_Click(object sender, RoutedEventArgs e) { if (Selected.FirstOrDefault() is { } c) await EditContact(c); }

    private async Task EditContact(Contact c)
    {
        var d = new ContactDialog(_app.Contacts.Get(c.Id), null) { XamlRoot = XamlRoot };
        if (await d.ShowAsync() == ContentDialogResult.Primary) Reload();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = Selected;
        if (sel.Count == 0) return;
        var what = sel.Count == 1 ? sel[0].DisplayName : $"{sel.Count:N0} contacts";
        if (!await Ui.Confirm(XamlRoot, $"Delete {what}?", "They are removed from all groups. Messages already sent stay in History.", "Delete", danger: true)) return;
        _app.Contacts.Delete(sel.Select(c => c.Id));
        Reload();
        ShowNotice("Deleted", $"{what} deleted.");
    }

    private void OptOut_Click(object sender, RoutedEventArgs e)
    {
        var n = _app.Contacts.SetOptedOut(Selected.Select(c => c.Id), true);
        Reload();
        ShowNotice("Opted out", $"{n:N0} contact(s) will not get campaign messages.");
    }

    private void OptIn_Click(object sender, RoutedEventArgs e)
    {
        var n = _app.Contacts.SetOptedOut(Selected.Select(c => c.Id), false);
        Reload();
        ShowNotice("Allowed again", $"{n:N0} contact(s) can get messages again.");
    }

    // ── Groups ───────────────────────────────────────────────────
    private void AddToGroup_Click(object sender, RoutedEventArgs e)
    {
        var gid = (long)((MenuFlyoutItem)sender).Tag;
        var n = Selected.Count;
        _app.Contacts.AddToGroup(Selected.Select(c => c.Id), gid);
        Reload();
        ShowNotice("Added to group", $"{n:N0} contact(s) added to {((MenuFlyoutItem)sender).Text}.");
    }

    private async void AddToNewGroup_Click(object sender, RoutedEventArgs e)
    {
        var sel = Selected;
        var name = await Ui.Ask(XamlRoot, "New group", "Group name", ok: "Create");
        if (name == null) return;
        var gid = _app.Contacts.CreateGroup(name);
        _app.Contacts.AddToGroup(sel.Select(c => c.Id), gid);
        Reload();
        ShowNotice("Group created", $"{sel.Count:N0} contact(s) added to {name}.");
    }

    private void Ungroup_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { View: ContactView.Group } g) return;
        var n = _app.Contacts.RemoveFromGroup(Selected.Select(c => c.Id), g.GroupId);
        Reload();
        ShowNotice("Removed from group", $"{n:N0} contact(s) removed from {g.Label}. They are still in your contacts.");
    }

    private async void NewGroup_Click(object sender, RoutedEventArgs e)
    {
        var name = await Ui.Ask(XamlRoot, "New group", "Group name (e.g. DCA batch March, Customers, Relatives)", ok: "Create");
        if (name == null) return;
        var id = _app.Contacts.CreateGroup(name);
        Reload("g" + id);
    }

    private async void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { View: ContactView.Group } g) return;
        var name = await Ui.Ask(XamlRoot, "Rename group", "Group name", g.Label);
        if (name == null) return;
        try { _app.Contacts.RenameGroup(g.GroupId, name); Reload(g.Key); }
        catch (ArgumentException ex) { await Ui.Alert(XamlRoot, "Can't rename", ex.Message); }
    }

    private async void GroupColor_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { View: ContactView.Group } g) return;
        var grid = new GridView { SelectionMode = ListViewSelectionMode.Single };
        foreach (var hex in ContactStore.GroupColors)
            grid.Items.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(ParseColor(hex)), Tag = hex });
        grid.SelectedIndex = Array.IndexOf(ContactStore.GroupColors, g.Color);
        var d = new ContentDialog { XamlRoot = XamlRoot, Title = $"Colour for {g.Label}", Content = grid, PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
        if (await d.ShowAsync() == ContentDialogResult.Primary && grid.SelectedItem is Border b) { _app.Contacts.SetGroupColor(g.GroupId, (string)b.Tag); Reload(g.Key); }
    }

    private async void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not { View: ContactView.Group } g) return;
        var keep = new RadioButton { Content = "Delete only the group — keep its contacts", IsChecked = true, GroupName = "delgroup" };
        var also = new RadioButton { Content = "Also delete its contacts (those not in another group)", GroupName = "delgroup" };
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = $"Delete the group {g.Label}?", Content = new StackPanel { Spacing = 8, Children = { keep, also } },
            PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
        };
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        _app.Contacts.DeleteGroup(g.GroupId, also.IsChecked == true);
        Reload("all");
        ShowNotice("Group deleted", also.IsChecked == true ? $"{g.Label} and its contacts were deleted." : $"{g.Label} was deleted. Its contacts are kept.");
    }

    // ── Import / export ──────────────────────────────────────────
    private async void ImportFile_Click(object sender, RoutedEventArgs e)
    {
        var file = await Ui.PickFile(TableFile.Extensions);
        if (file == null) return;
        List<string[]> table;
        try { table = TableFile.Read(file); }
        catch (Exception ex) { await Ui.Alert(XamlRoot, "Can't read that file", ex is IOException ? "The file is open in another program (Excel?). Close it and try again." : "It doesn't look like a CSV or Excel (.xlsx) file. In Excel use File → Save As → Excel Workbook or CSV."); return; }
        if (table.Count == 0) { await Ui.Alert(XamlRoot, "The file is empty", "There are no rows in it."); return; }
        await RunImport(new ImportDialog(ImportDialog.Mode.File, Path.GetFileName(file), table, CurrentGroupId));
    }

    private async void ImportPaste_Click(object sender, RoutedEventArgs e) => await RunImport(new ImportDialog(ImportDialog.Mode.Paste, null, null, CurrentGroupId));

    private async void ImportWaGroup_Click(object sender, RoutedEventArgs e)
    {
        if (!_app.Engine.State.IsConnected) { await Ui.Alert(XamlRoot, "Link WhatsApp first", "Open Home and link this PC to WhatsApp, then try again."); return; }
        await RunImport(new ImportDialog(ImportDialog.Mode.WhatsAppGroup, null, null, null));
    }

    private long? CurrentGroupId => CurrentView?.View == ContactView.Group ? CurrentView.GroupId : null;

    private async Task RunImport(ImportDialog d)
    {
        d.XamlRoot = XamlRoot;
        if (await d.ShowAsync() != ContentDialogResult.Primary || d.Result is not { } r) return;
        Reload(d.TargetGroupId is { } g ? "g" + g : null);
        ShowNotice("Import finished", r.ToString() + ".", r.Added + r.Updated > 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async void ExportXlsx_Click(object sender, RoutedEventArgs e) => await Export(".xlsx");
    private async void ExportCsv_Click(object sender, RoutedEventArgs e) => await Export(".csv");

    private async Task Export(string ext)
    {
        var rows = Selected.Count > 0 ? Selected : _contacts.ToList();
        if (rows.Count == 0) { await Ui.Alert(XamlRoot, "Nothing to export", "This list has no contacts."); return; }
        var name = (CurrentView?.View == ContactView.Group ? CurrentView.Label : "Contacts") + $" {DateTime.Now:yyyy-MM-dd}";
        var file = await Ui.PickSaveFile(name, ext == ".xlsx" ? ("Excel workbook", ".xlsx") : ("CSV (comma separated)", ".csv"));
        if (file == null) return;
        try
        {
            TableFile.Write(file,
                ["Name", "Phone", "Email", Ui.FieldLabel(1), Ui.FieldLabel(2), Ui.FieldLabel(3), "Notes", "Groups", "Status", "Added"],
                rows.Select(c => (IReadOnlyList<string?>)new string?[] { c.Name, c.Phone, c.Email, c.Custom1, c.Custom2, c.Custom3, c.Notes, c.GroupNames, c.StatusText, c.CreatedAt }));
            ShowNotice("Exported", $"{rows.Count:N0} contacts saved to {Path.GetFileName(file)}.");
        }
        catch (IOException) { await Ui.Alert(XamlRoot, "Can't save", "That file is open in another program (Excel?). Close it, or choose another name."); }
    }

    // ── WhatsApp number check ────────────────────────────────────
    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!_app.Engine.State.IsConnected) { await Ui.Alert(XamlRoot, "Link WhatsApp first", "Open Home and link this PC to WhatsApp — the check asks WhatsApp which numbers have an account."); return; }
        var targets = Selected.Count > 0 ? Selected : _contacts.Where(c => c.CheckedAt == null).ToList();
        if (targets.Count == 0) targets = _contacts.ToList();
        if (targets.Count == 0) return;
        _busy = true;
        CheckButton.IsEnabled = false;
        int on = 0, off = 0, done = 0;
        try
        {
            ShowNotice("Checking numbers…", $"0 of {targets.Count:N0}", InfoBarSeverity.Informational, progress: true);
            NoticeProgress.IsIndeterminate = false;
            NoticeProgress.Maximum = targets.Count;
            foreach (var part in targets.Select(c => c.Phone).Distinct().Chunk(100))
            {
                var r = await _app.Engine.CallAsync("check", new { phones = part }, TimeSpan.FromMinutes(3));
                var results = r?["results"]?.AsArray().Select(x => (x!["phone"]!.GetValue<string>(), x!["exists"]!.GetValue<bool>())).ToList() ?? [];
                _app.Contacts.MarkChecked(results);
                on += results.Count(x => x.Item2); off += results.Count(x => !x.Item2);
                done += part.Length;
                NoticeProgress.Value = done;
                Notice.Message = $"{done:N0} of {targets.Count:N0}";
            }
            Reload();
            ShowNotice("Check finished", $"{on:N0} on WhatsApp, {off:N0} not on WhatsApp." + (off > 0 ? " Numbers not on WhatsApp are skipped when sending." : ""));
        }
        catch (Exception ex)
        {
            Reload();
            ShowNotice("Check stopped", $"{done:N0} of {targets.Count:N0} checked. {ex.Message}", InfoBarSeverity.Error);
        }
        finally { _busy = false; CheckButton.IsEnabled = true; }
    }
}
