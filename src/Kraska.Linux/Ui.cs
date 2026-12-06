using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using RasConsole.Core.Models;

namespace Kraska.Linux;

internal static class Ui
{
    public static TextBlock Text(string text, bool muted = false) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = muted ? .72 : 1, VerticalAlignment = VerticalAlignment.Center };
    public static TextBox Input(string value = "", bool password = false) => new() { Text = value, PasswordChar = password ? '●' : '\0', MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
    public static Button Button(string caption, Func<Task> click) { var icon = Glyph.Shapes.ContainsKey(caption); var button = new Button { Content = icon ? new Glyph(caption) : caption, MinHeight = 32, Margin = new(0, 0, 8, 0) }; if (icon) { button.Width = 32; button.Padding = new(8); } button.Click += async (_, _) => await click(); return button; }
    public static StackPanel Field(string title, Control control) => new() { Spacing = 4, Margin = new(0, 0, 0, 10), Children = { Text(title, true), control } };
    public static Grid Pair(Control left, Control right)
    { var grid = new Grid { ColumnDefinitions = new("*,16,*") }; grid.Children.Add(left); Grid.SetColumn(right, 2); grid.Children.Add(right); return grid; }
    public static string Label(string name) => FieldLabels.Label(name);
    public static async Task<string?> Pick(Window owner, bool save, string title, string? extension = null, string? suggested = null)
    {
        var type = extension is null ? FilePickerFileTypes.All : new FilePickerFileType(extension) { Patterns = ["*." + extension] };
        if (save)
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new() { Title = title, SuggestedFileName = suggested, DefaultExtension = extension, FileTypeChoices = [type], ShowOverwritePrompt = true });
            return file?.TryGetLocalPath();
        }
        var files = await owner.StorageProvider.OpenFilePickerAsync(new() { Title = title, AllowMultiple = false, FileTypeFilter = [type] }); return files.FirstOrDefault()?.TryGetLocalPath();
    }
}

internal sealed class Glyph(string symbol) : Control
{
    public static readonly Dictionary<string, string> Shapes = new()
    {
        ["＋"] = "M8 2V14M2 8H14", ["✎"] = "M3 10L10 3 13 6 6 13 2 14ZM9 4L12 7",
        ["⎘"] = "M5 5H14V14H5ZM2 10V2H10V4", ["↔"] = "M5 1V5M11 1V5M3 5H13V8Q13 12 8 12V15M6 8H10",
        ["×"] = "M3 3L13 13M13 3L3 13", ["↻"] = "M13 5A6 6 0 1 0 14 10M13 1V5H9",
        ["⇧"] = "M8 12V2M3 7L8 2 13 7M2 10V14H14V10", ["⇩"] = "M8 2V12M3 7L8 12 13 7M2 10V14H14V10",
        ["⋯"] = "M3 7V9M8 7V9M13 7V9", ["◉"] = "M1 8Q8 -1 15 8Q8 17 1 8ZM8 5A3 3 0 1 1 8 11A3 3 0 1 1 8 5",
        ["…"] = "M1 4H6L8 6H15L13 14H1ZM1 4V2H6L8 4H14V6",
        ["server"] = "M2 2H14V7H2ZM2 10H14V15H2ZM5 4H6M5 12H6",
        ["cluster"] = "M6 1H10V5H6ZM2 11H6V15H2ZM10 11H14V15H10ZM8 5V8M4 11V8H12V11",
        ["database"] = "M2 4A6 2 0 1 1 14 4A6 2 0 1 1 2 4M2 4V12A6 2 0 0 0 14 12V4M2 8A6 2 0 0 0 14 8",
        ["profile"] = "M8 1L14 3V8Q13 13 8 15Q3 13 2 8V3ZM5 8L7 10 11 6",
        ["folder"] = "M1 4H6L8 6H15V14H1ZM1 4V2H6L8 4H14V6"
    };
    public override void Render(DrawingContext context)
    { base.Render(context); using (context.PushTransform(Avalonia.Matrix.CreateScale(Bounds.Width / 16, Bounds.Height / 16))) context.DrawGeometry(null, new Pen(Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light ? Brushes.DimGray : Brushes.Gainsboro, 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(Shapes[symbol])); }
    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize) => new(16, 16);
}

internal sealed class CredentialFields : StackPanel
{
    public ComboBox Mode { get; } = new() { ItemsSource = new[] { "Без учётных данных", "Логин и пароль", "Приватный ключ" }, SelectedIndex = 0, MinWidth = 210 };
    public TextBox User { get; } = Ui.Input();
    public TextBox Secret { get; } = Ui.Input(password: true);
    public TextBox Key { get; } = Ui.Input();
    public CredentialFields(Window owner, string title, string user = "", string password = "", string key = "", bool allowKey = true)
    {
        Spacing = 8; User.Text = user; Secret.Text = password; Key.Text = key;
        if (!allowKey) Mode.ItemsSource = new[] { "Без учётных данных", "Логин и пароль" };
        var header = new DockPanel(); DockPanel.SetDock(Mode, Dock.Right); header.Children.Add(Mode); header.Children.Add(Ui.Text(title)); Children.Add(header);
        var secretRow = new Grid { ColumnDefinitions = new("*,8,32") }; secretRow.Children.Add(Secret); secretRow.Children.Add(Key);
        var reveal = Ui.Button("◉", () => { Secret.PasswordChar = Secret.PasswordChar == '\0' ? '●' : '\0'; return Task.CompletedTask; }); reveal.Margin = new(0); Grid.SetColumn(reveal, 2); secretRow.Children.Add(reveal);
        var browse = Ui.Button("…", async () => { if (await Ui.Pick(owner, false, "Приватный ключ") is { } path) Key.Text = path; }); browse.Margin = new(0); Grid.SetColumn(browse, 2); secretRow.Children.Add(browse);
        var inputs = Ui.Pair(Ui.Field("Имя администратора", User), Ui.Field("Пароль / файл ключа", secretRow)); Children.Add(inputs);
        void Update() { inputs.IsVisible = Mode.SelectedIndex != 0; Secret.IsVisible = reveal.IsVisible = Mode.SelectedIndex == 1; Key.IsVisible = browse.IsVisible = Mode.SelectedIndex == 2; }
        Mode.SelectionChanged += (_, _) => Update(); Mode.SelectedIndex = key.Length > 0 && allowKey ? 2 : user.Length + password.Length > 0 ? 1 : 0; Update();
    }
    public (string User, string Password, string Key) Read()
    {
        if (Mode.SelectedIndex == 0) return ("", "", "");
        if (Mode.SelectedIndex == 2 && !File.Exists(Key.Text)) throw new ArgumentException("Выберите существующий приватный ключ.");
        if (string.IsNullOrWhiteSpace(User.Text) && (Mode.SelectedIndex == 2 || !string.IsNullOrEmpty(Secret.Text))) throw new ArgumentException("Укажите имя администратора.");
        return (User.Text ?? "", Mode.SelectedIndex == 1 ? Secret.Text ?? "" : "", Mode.SelectedIndex == 2 ? Key.Text ?? "" : "");
    }
}
