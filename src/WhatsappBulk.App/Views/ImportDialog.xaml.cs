using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WhatsappBulk.Core;

namespace WhatsappBulk.App.Views;

/// <summary>Brings many contacts in at once: from a CSV / Excel file, a pasted list, or a WhatsApp group.</summary>
public sealed partial class ImportDialog : ContentDialog
{
    public enum Mode { File, Paste, WhatsAppGroup }

    private const string NoGroup = "(no group)";
    private readonly App _app = App.Instance!;
    private readonly Mode _mode;
    private readonly ImportPlan? _plan;
    private readonly Dictionary<ComboBox, ImportField> _maps = [];
    private List<ImportRow> _waRows = [];
    private bool _filling;

    public ImportResult? Result { get; private set; }
    public long? TargetGroupId { get; private set; }

    public ImportDialog(Mode mode, string? fileName, List<string[]>? table, long? preselectGroup)
    {
        InitializeComponent();
        _mode = mode;
        TargetGroup.Items.Add(NoGroup);
        var groups = _app.Contacts.Groups();
        foreach (var g in groups) TargetGroup.Items.Add(g.Name);
        var pre = groups.FirstOrDefault(g => g.Id == preselectGroup);
        TargetGroup.SelectedItem = pre?.Name ?? NoGroup;

        switch (mode)
        {
            case Mode.File:
                Title = "Import contacts from a file";
                FilePanel.Visibility = Visibility.Visible;
                FileName.Text = fileName ?? "";
                _plan = new ImportPlan(table ?? []);
                Custom1Col.Header = Ui.FieldLabel(1);
                Custom2Col.Header = Ui.FieldLabel(2);
                Custom3Col.Header = Ui.FieldLabel(3);
                _maps[PhoneCol] = ImportField.Phone; _maps[NameCol] = ImportField.Name; _maps[EmailCol] = ImportField.Email; _maps[NotesCol] = ImportField.Notes;
                _maps[Custom1Col] = ImportField.Custom1; _maps[Custom2Col] = ImportField.Custom2; _maps[Custom3Col] = ImportField.Custom3;
                HeaderCheck.IsChecked = _plan.HasHeader;
                FillColumnPickers();
                break;
            case Mode.Paste:
                Title = "Paste a list of numbers";
                PastePanel.Visibility = Visibility.Visible;
                Loaded += (_, _) => PasteBox.Focus(FocusState.Programmatic);
                break;
            case Mode.WhatsAppGroup:
                Title = "Import members of a WhatsApp group";
                WaPanel.Visibility = Visibility.Visible;
                UpdateExisting.Visibility = Visibility.Collapsed;
                IsPrimaryButtonEnabled = false;
                Loaded += async (_, _) => await LoadWaGroups();
                break;
        }
        UpdatePreview();
    }

    // ── File: column pickers ─────────────────────────────────────
    private void FillColumnPickers()
    {
        _filling = true;
        var names = _plan!.ColumnNames();
        foreach (var (box, field) in _maps)
        {
            box.Items.Clear();
            box.Items.Add("(not used)");
            foreach (var n in names) box.Items.Add(n);
            box.SelectedIndex = _plan.Columns[field] + 1;
        }
        // "First name" + "Last name" columns: show the first name column as Name (both are used).
        if (_plan.Columns[ImportField.Name] < 0 && _plan.Columns[ImportField.FirstName] >= 0) NameCol.SelectedIndex = _plan.Columns[ImportField.FirstName] + 1;
        _filling = false;
    }

    private void HeaderCheck_Click(object sender, RoutedEventArgs e)
    {
        _plan!.HasHeader = HeaderCheck.IsChecked == true;
        FillColumnPickers();
        UpdatePreview();
    }

    private void Map_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _plan == null) return;
        var box = (ComboBox)sender;
        var field = _maps[box];
        _plan.Columns[field] = box.SelectedIndex - 1;
        if (field == ImportField.Name) { _plan.Columns[ImportField.FirstName] = -1; _plan.Columns[ImportField.LastName] = -1; }
        UpdatePreview();
    }

    private void PasteBox_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    // ── WhatsApp group ───────────────────────────────────────────
    private sealed record WaGroup(string Jid, string Subject, int Size) { public override string ToString() => $"{Subject}  ({Size} members)"; }

    private async Task LoadWaGroups()
    {
        try
        {
            var r = await _app.Engine.CallAsync("groups", timeout: TimeSpan.FromSeconds(60));
            var list = r?["groups"]?.AsArray().Select(g => new WaGroup(g!["jid"]!.GetValue<string>(), g["subject"]?.GetValue<string>() ?? "(no name)", g["size"]?.GetValue<int>() ?? 0)).ToList() ?? [];
            foreach (var g in list) WaGroups.Items.Add(g);
            WaGroups.PlaceholderText = list.Count == 0 ? "You are not in any WhatsApp group" : "Choose a group";
        }
        catch (Exception ex) { ShowError("Couldn't load your groups: " + ex.Message); WaGroups.PlaceholderText = "—"; }
        finally { WaBusy.IsActive = false; WaBusy.Visibility = Visibility.Collapsed; }
    }

    private async void WaGroups_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WaGroups.SelectedItem is not WaGroup g) return;
        IsPrimaryButtonEnabled = false;
        WaBusy.Visibility = Visibility.Visible; WaBusy.IsActive = true;
        WaInfo.Text = "Getting the members…";
        Error.IsOpen = false;
        try
        {
            var r = await _app.Engine.CallAsync("groupMembers", new { jid = g.Jid }, TimeSpan.FromSeconds(60));
            if (!ReferenceEquals(WaGroups.SelectedItem, g)) return;   // changed meanwhile
            var me = Phones.Normalize(_app.Engine.State.Phone ?? "");
            _waRows = r?["members"]?.AsArray().Select(m => m!["phone"]!.GetValue<string>()).Where(p => Phones.Normalize(p) != me).Select(p => new ImportRow("", p)).ToList() ?? [];
            var hidden = r?["hidden"]?.GetValue<int>() ?? 0;
            WaInfo.Text = $"{_waRows.Count:N0} members with a visible number (you are left out)." +
                          (hidden > 0 ? $" {hidden:N0} members hide their number (WhatsApp privacy) and can't be imported." : "") +
                          " WhatsApp doesn't share names, so the contacts are saved with the number only — add names later or import a file over them.";
            if (TargetGroup.Text is "" or NoGroup) TargetGroup.Text = g.Subject;
            IsPrimaryButtonEnabled = _waRows.Count > 0;
        }
        catch (Exception ex) { ShowError("Couldn't get the members: " + ex.Message); WaInfo.Text = ""; }
        finally { WaBusy.IsActive = false; WaBusy.Visibility = Visibility.Collapsed; UpdatePreview(); }
    }

    // ── Preview + import ─────────────────────────────────────────
    private List<ImportRow> Rows() => _mode switch
    {
        Mode.File => _plan!.Rows(),
        Mode.Paste => ImportPlan.ParsePasted(PasteBox.Text),
        _ => _waRows,
    };

    private void UpdatePreview()
    {
        var rows = Rows();
        var valid = rows.Where(r => Phones.Normalize(r.Phone) != "").ToList();
        var unique = valid.Select(r => Phones.Normalize(r.Phone)).Distinct().Count();
        var bad = rows.Count - valid.Count;
        Counts.Text = rows.Count == 0 ? (_mode == Mode.Paste ? "Nothing pasted yet" : "") :
            $"{unique:N0} contact{(unique == 1 ? "" : "s")} to import" + (valid.Count > unique ? $" · {valid.Count - unique:N0} repeated" : "") + (bad > 0 ? $" · {bad:N0} row{(bad == 1 ? "" : "s")} without a valid number" : "");
        PreviewList.Items.Clear();
        foreach (var r in valid.Take(5))
            PreviewList.Items.Add(new TextBlock
            {
                Text = $"{(r.Name.Length > 0 ? r.Name : "(no name)")}  ·  {Phones.Pretty(Phones.Normalize(r.Phone))}" + (r.Custom1.Length > 0 ? $"  ·  {r.Custom1}" : ""),
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
        if (valid.Count > 5) PreviewList.Items.Add(new TextBlock { Text = $"… and {valid.Count - 5:N0} more", Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorTertiaryBrush"] });
        if (_mode != Mode.WhatsAppGroup) IsPrimaryButtonEnabled = valid.Count > 0;
    }

    private void ShowError(string msg) { Error.Message = msg; Error.IsOpen = true; }

    private void Import_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            var rows = Rows();
            if (_mode == Mode.File && _plan!.Columns[ImportField.Phone] < 0) { ShowError("Choose the column that has the WhatsApp number."); args.Cancel = true; return; }
            if (!rows.Any(r => Phones.Normalize(r.Phone) != "")) { ShowError("There is no valid mobile number to import."); args.Cancel = true; return; }
            var groupName = (TargetGroup.Text ?? "").Trim();
            TargetGroupId = groupName.Length == 0 || groupName == NoGroup ? null : _app.Contacts.CreateGroup(groupName);
            var source = _mode switch { Mode.File => "file", Mode.Paste => "paste", _ => "wagroup" };
            Result = _app.Contacts.Import(rows, TargetGroupId, UpdateExisting.IsChecked == true, source);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            args.Cancel = true;
        }
    }
}
