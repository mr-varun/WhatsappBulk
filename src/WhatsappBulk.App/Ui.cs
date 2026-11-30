using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace WhatsappBulk.App;

/// <summary>Small shared UI helpers: file pickers and yes / no dialogs.</summary>
public static class Ui
{
    private static IntPtr Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(App.Instance!.Window!);

    public static async Task<string?> PickFile(params string[] extensions)
    {
        var p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, ViewMode = PickerViewMode.List };
        foreach (var e in extensions) p.FileTypeFilter.Add(e);
        WinRT.Interop.InitializeWithWindow.Initialize(p, Hwnd);
        return (await p.PickSingleFileAsync())?.Path;
    }

    public static async Task<string?> PickSaveFile(string suggestedName, params (string Label, string Ext)[] types)
    {
        var p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        foreach (var (label, ext) in types) p.FileTypeChoices.Add(label, [ext]);
        WinRT.Interop.InitializeWithWindow.Initialize(p, Hwnd);
        return (await p.PickSaveFileAsync())?.Path;
    }

    public static async Task<bool> Confirm(XamlRoot root, string title, string text, string yes, bool danger = false)
    {
        var d = new ContentDialog
        {
            XamlRoot = root, Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes, CloseButtonText = "Cancel", DefaultButton = danger ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task Alert(XamlRoot root, string title, string text)
    {
        var d = new ContentDialog { XamlRoot = root, Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "OK" };
        await d.ShowAsync();
    }

    /// <summary>Asks for one line of text (a group name…). Null when cancelled.</summary>
    public static async Task<string?> Ask(XamlRoot root, string title, string label, string value = "", string ok = "Save")
    {
        var box = new TextBox { Header = label, Text = value, MinWidth = 320 };
        box.SelectAll();
        var d = new ContentDialog { XamlRoot = root, Title = title, Content = box, PrimaryButtonText = ok, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
        return await d.ShowAsync() == ContentDialogResult.Primary && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }

    /// <summary>The heading the user gave a custom field (Settings), e.g. "Course" instead of "Custom 1".</summary>
    public static string FieldLabel(int n) => App.Instance!.Db.Setting($"field.custom{n}", $"Custom {n}");
}
