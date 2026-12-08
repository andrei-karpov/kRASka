using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Core.Operations;

namespace RasConsole.Desktop.Views;

public static class Ui
{
    public static readonly Dictionary<string, string> Labels = FieldLabels.Labels;
    public static string Label(string key) => FieldLabels.Label(key);
    public static TextBlock Text(string text, double size = 13, bool muted = false)
    { var b = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }; b.SetResourceReference(TextBlock.ForegroundProperty, muted ? "Muted" : "Ink"); return b; }
    public static Button Button(string text, RoutedEventHandler action, bool primary = false)
    { var b = new Button { Content = text }; if (primary) b.SetResourceReference(FrameworkElement.StyleProperty, "Primary"); b.Click += action; return b; }
    public static TextBox Field(Panel panel, string title, string value = "", bool password = false)
    { panel.Children.Add(Text(title, 12, true)); var box = new TextBox { Text = value, Margin = new(0, 5, 0, 14) }; panel.Children.Add(box); return box; }
    public static async Task<bool> ConfirmAsync(MainWindow owner, string message, string title = "Подтверждение", string accept = "Подтвердить")
    {
        var dialog = new FormDialog(owner, title, accept) { Width = 600, Height = 320 };
        dialog.Body.Children.Add(Text(message, 15));
        dialog.Submit.Click += (_, _) => dialog.Close(true);
        return await dialog.ShowAsync();
    }
}
public sealed class TextDialog : FormDialog
{
    public TextDialog(MainWindow owner, string title, string text) : base(owner, title, "Закрыть")
    {
        Width = 950; Height = 680; CancelButton.Visibility = Visibility.Collapsed;
        Body.Children.Add(new TextBox { Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Submit.Click += (_, _) => Close(true);
    }
}
