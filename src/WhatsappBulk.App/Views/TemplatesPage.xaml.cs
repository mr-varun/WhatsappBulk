using System.Collections.ObjectModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using WhatsappBulk.Core;

namespace WhatsappBulk.App.Views;

public sealed partial class TemplatesPage : Page
{
    private const string AllCategories = "All";
    private static readonly Contact Sample = new() { Name = "Ravi Kumar", Phone = "919845012345", Email = "ravi@example.com", Custom1 = "DCA", Custom2 = "Morning batch", Custom3 = "₹1,500" };

    /// <summary>Unsaved editor text survives switching pages (nothing is saved without the Save button).</summary>
    private static Template? _draft;

    private readonly App _app = App.Instance!;
    private readonly ObservableCollection<Template> _templates = [];
    private Template _current = new();
    private bool _dirty, _loading;
    private int _seed = 1;

    public TemplatesPage()
    {
        InitializeComponent();
        TemplateList.ItemsSource = _templates;
        foreach (var (token, label) in MessageText.Fields)
        {
            var text = token switch { "{custom1}" => Ui.FieldLabel(1), "{custom2}" => Ui.FieldLabel(2), "{custom3}" => Ui.FieldLabel(3), _ => label };
            var item = new MenuFlyoutItem { Text = $"{text}   {token}", Tag = token };
            item.Click += (_, _) => Insert(token);
            FieldsMenu.Items.Add(item);
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        LoadPreviewContacts();
        LoadCategories();
        LoadList();
        if (_draft != null) { Edit(_draft); _dirty = true; ShowDirty(); _draft = null; }
        else if (_templates.Count > 0) TemplateList.SelectedIndex = 0;
        else Edit(new Template());
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (_dirty) _draft = ReadEditor();
    }

    // ── Lists ────────────────────────────────────────────────────
    private void LoadCategories()
    {
        _loading = true;
        var keep = CategoryFilter.SelectedItem as string ?? AllCategories;
        var cats = _app.Templates.Categories();
        CategoryFilter.Items.Clear();
        CategoryFilter.Items.Add(AllCategories);
        foreach (var c in cats) CategoryFilter.Items.Add(c);
        CategoryFilter.SelectedItem = cats.Contains(keep) ? keep : AllCategories;

        var text = CategoryBox.Text;
        CategoryBox.Items.Clear();
        foreach (var c in cats.Union(["General", "Offers", "Reminders", "Greetings", "Courses"]).Distinct(StringComparer.OrdinalIgnoreCase).Order()) CategoryBox.Items.Add(c);
        SetCategory(text ?? "");
        _loading = false;
    }

    private void LoadList(long? select = null)
    {
        _loading = true;
        var cat = CategoryFilter.SelectedItem as string;
        var list = _app.Templates.List(SearchBox.Text, cat == AllCategories ? null : cat);
        _templates.Clear();
        foreach (var t in list) _templates.Add(t);
        EmptyText.Visibility = _templates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = SearchBox.Text.Length > 0 || cat != AllCategories ? "No template matches." : "No templates yet. Click New to write your first ready message.";
        var id = select ?? _current.Id;
        TemplateList.SelectedItem = _templates.FirstOrDefault(t => t.Id == id);
        _loading = false;
    }

    private void LoadPreviewContacts()
    {
        PreviewAs.Items.Clear();
        PreviewAs.Items.Add(new ComboBoxItem { Content = "Sample: Ravi Kumar", Tag = Sample });
        foreach (var c in _app.Contacts.List(new ContactFilter()).Take(100))
            PreviewAs.Items.Add(new ComboBoxItem { Content = $"{c.DisplayName}  {(c.Name.Length > 0 ? c.PhonePretty : "")}".Trim(), Tag = c });
        PreviewAs.SelectedIndex = 0;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => LoadList();
    private void CategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) LoadList(); }

    private async void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TemplateList.SelectedItem is not Template t || t.Id == _current.Id) return;
        if (!await LeaveCurrent()) { _loading = true; TemplateList.SelectedItem = _templates.FirstOrDefault(x => x.Id == _current.Id); _loading = false; return; }
        Edit(_app.Templates.Get(t.Id) ?? t);
    }

    /// <summary>Unsaved changes? Ask to save them. False = stay on the current template.</summary>
    private async Task<bool> LeaveCurrent()
    {
        if (!_dirty) return true;
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Save your changes?", Content = $"“{(NameBox.Text.Trim().Length > 0 ? NameBox.Text.Trim() : "New template")}” has changes that are not saved.",
            PrimaryButtonText = "Save", SecondaryButtonText = "Don't save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        var r = await d.ShowAsync();
        if (r == ContentDialogResult.None) return false;
        if (r == ContentDialogResult.Primary) return Save();
        _dirty = false;
        return true;
    }

    // ── Editor ───────────────────────────────────────────────────
    private void Edit(Template t)
    {
        _loading = true;
        _current = t;
        NameBox.Text = t.Name;
        SetCategory(t.Category);
        BodyBox.Text = t.Body;
        _loading = false;
        _dirty = false;
        Error.IsOpen = false;
        SavedText.Text = t.Id == 0 ? "New template" : t.Uses > 0 ? $"Used {t.Uses:N0} times" : "";
        DuplicateButton.IsEnabled = DeleteButton.IsEnabled = t.Id != 0;
        ShowAttachment();
        UpdatePreview();
    }

    private void SetCategory(string cat)
    {
        var match = CategoryBox.Items.OfType<string>().FirstOrDefault(i => string.Equals(i, cat, StringComparison.OrdinalIgnoreCase));
        if (match != null) CategoryBox.SelectedItem = match;
        else { CategoryBox.SelectedIndex = -1; CategoryBox.Text = cat; }
    }

    private Template ReadEditor() => new()
    {
        Id = _current.Id, Name = NameBox.Text, Category = CategoryBox.Text is { Length: > 0 } ct ? ct : CategoryBox.SelectedItem as string ?? "", Body = BodyBox.Text,
        MediaId = _current.MediaId, MediaName = _current.MediaName, Uses = _current.Uses,
    };

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        ShowDirty();
    }

    private void ShowDirty() => SavedText.Text = "Not saved yet";

    private void Field_Changed(object sender, TextChangedEventArgs e) => MarkDirty();
    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => MarkDirty();
    private void CategoryBox_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args) => MarkDirty();
    private void Body_Changed(object sender, TextChangedEventArgs e) { MarkDirty(); UpdatePreview(); }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        if (!await LeaveCurrent()) return;
        _loading = true; TemplateList.SelectedItem = null; _loading = false;
        var cat = CategoryFilter.SelectedItem as string;
        Edit(new Template { Category = cat is null or AllCategories ? "General" : cat });
        NameBox.Focus(FocusState.Programmatic);
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private bool Save()
    {
        var t = ReadEditor();
        try
        {
            _app.Templates.Save(t);
            _dirty = false;
            _current = _app.Templates.Get(t.Id) ?? t;
            LoadCategories();
            LoadList(t.Id);
            Edit(_current);
            SavedText.Text = "Saved ✓";
            return true;
        }
        catch (ArgumentException ex)
        {
            Error.Title = "Can't save";
            Error.Message = ex.Message;
            Error.IsOpen = true;
            return false;
        }
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (_current.Id == 0 || (_dirty && !Save())) return;
        var id = _app.Templates.Duplicate(_current.Id);
        LoadList(id);
        Edit(_app.Templates.Get(id)!);
        NameBox.Focus(FocusState.Programmatic);
        NameBox.SelectAll();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current.Id == 0) return;
        if (!await Ui.Confirm(XamlRoot, $"Delete “{_current.Name}”?", "The template is removed. Campaigns already sent with it are not changed.", "Delete", danger: true)) return;
        _app.Templates.Delete(_current.Id);
        _dirty = false;
        _current = new Template();
        LoadCategories();
        LoadList();
        if (_templates.Count > 0) TemplateList.SelectedIndex = 0; else Edit(new Template());
    }

    // ── Text tools ───────────────────────────────────────────────
    private void Insert(string text)
    {
        var at = BodyBox.SelectionStart;
        BodyBox.SelectedText = text;
        BodyBox.SelectionStart = at + text.Length;
        BodyBox.SelectionLength = 0;
        BodyBox.Focus(FocusState.Programmatic);
    }

    private void Wrap(string mark)
    {
        var at = BodyBox.SelectionStart;
        var sel = BodyBox.SelectedText;
        BodyBox.SelectedText = mark + sel + mark;
        BodyBox.SelectionStart = sel.Length == 0 ? at + mark.Length : at;
        BodyBox.SelectionLength = sel.Length == 0 ? 0 : sel.Length + 2 * mark.Length;
        BodyBox.Focus(FocusState.Programmatic);
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => Wrap("*");
    private void Italic_Click(object sender, RoutedEventArgs e) => Wrap("_");
    private void Strike_Click(object sender, RoutedEventArgs e) => Wrap("~");
    private void Mono_Click(object sender, RoutedEventArgs e) => Wrap("```");

    private void Variation_Click(object sender, RoutedEventArgs e)
    {
        var sel = BodyBox.SelectedText;
        var at = BodyBox.SelectionStart;
        var text = sel.Length > 0 ? "{" + sel + "|}" : "{Hi|Hello|Namaste}";
        BodyBox.SelectedText = text;
        // Caret where the next choice goes
        BodyBox.SelectionStart = sel.Length > 0 ? at + text.Length - 1 : at + 1;
        BodyBox.SelectionLength = sel.Length > 0 ? 0 : 2;
        BodyBox.Focus(FocusState.Programmatic);
    }

    // ── Attachment ───────────────────────────────────────────────
    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        var file = await Ui.PickFile(".jpg", ".jpeg", ".png", ".webp", ".pdf", ".mp4", ".mp3", ".ogg", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".zip");
        if (file == null) return;
        try
        {
            var m = _app.Media.Add(file);
            _current.MediaId = m.Id;
            _current.MediaName = m.Name;
            MarkDirty();
            ShowAttachment();
            UpdatePreview();
        }
        catch (Exception ex) { Error.Title = "Can't attach"; Error.Message = ex.Message; Error.IsOpen = true; }
    }

    private void RemoveAttach_Click(object sender, RoutedEventArgs e)
    {
        _current.MediaId = null;
        _current.MediaName = null;
        MarkDirty();
        ShowAttachment();
        UpdatePreview();
    }

    private MediaItem? CurrentMedia => _current.MediaId is { } id ? _app.Media.Get(id) : null;

    private void ShowAttachment()
    {
        var m = CurrentMedia;
        AttachText.Text = m == null ? "Attach photo, PDF or file…" : $"{m.Name}  ({m.SizeText})";
        RemoveAttachButton.Visibility = m == null ? Visibility.Collapsed : Visibility.Visible;
        if (m is { Exists: false }) AttachText.Text += " — file missing";
    }

    // ── Preview ──────────────────────────────────────────────────
    /// <summary>Preview beside the editor on wide windows, below it otherwise.</summary>
    private void EditorGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= 1000;
        PreviewColumn.Width = wide ? new GridLength(340) : new GridLength(0);
        Grid.SetColumn(PreviewPanel, wide ? 1 : 0);
        Grid.SetRow(PreviewPanel, wide ? 0 : 1);
        EditorGrid.ColumnSpacing = wide ? 16 : 0;
    }

    private Contact PreviewContact => (PreviewAs.SelectedItem as ComboBoxItem)?.Tag as Contact ?? Sample;
    private void PreviewAs_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void Shuffle_Click(object sender, RoutedEventArgs e) { _seed++; UpdatePreview(); }

    private void UpdatePreview()
    {
        if (PreviewText == null) return;
        var body = BodyBox.Text;
        var c = PreviewContact;
        var text = MessageText.Render(body, c, new Random(_seed));

        PreviewText.Blocks.Clear();
        var p = new Paragraph();
        foreach (var s in MessageText.Format(text))
        {
            var run = new Run { Text = s.Text };
            if (s.Bold) run.FontWeight = FontWeights.Bold;
            if (s.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
            if (s.Strike) run.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
            if (s.Mono) run.FontFamily = new FontFamily("Consolas");
            p.Inlines.Add(run);
        }
        if (text.Length == 0) p.Inlines.Add(new Run { Text = "Your message appears here…", Foreground = new SolidColorBrush(Microsoft.UI.Colors.Gray) });
        PreviewText.Blocks.Add(p);
        PreviewTime.Text = DateTime.Now.ToString("h:mm tt") + "  ✓✓";

        var m = CurrentMedia;
        PreviewImage.Visibility = PreviewFile.Visibility = Visibility.Collapsed;
        if (m is { Exists: true, IsImage: true })
        {
            PreviewImage.Source = new BitmapImage(new Uri(m.Path));
            PreviewImage.Visibility = Visibility.Visible;
        }
        else if (m != null)
        {
            PreviewFileName.Text = m.Name;
            PreviewFile.Visibility = Visibility.Visible;
        }

        var variations = MessageText.Variations(body);
        CharCount.Text = $"{body.Length:N0} / {MessageText.MaxLength:N0}" + (variations > 1 ? $" · {variations:N0} versions" : "");
        ShuffleButton.IsEnabled = variations > 1;
        var missing = MessageText.MissingFields(body, c);
        var warn = new List<string>();
        if (missing.Count > 0) warn.Add($"{c.DisplayName} has no {string.Join(", ", missing.Select(f => "{" + f + "}"))} — that part stays empty. Use {{{missing[0]}|something}} for a fallback.");
        if (body.Length > MessageText.MaxLength) warn.Add($"Too long: WhatsApp allows {MessageText.MaxLength:N0} characters.");
        PreviewWarning.Text = string.Join(" ", warn);
    }
}
