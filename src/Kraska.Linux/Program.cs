using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Kraska.Linux;

internal static class Program
{
    [STAThread] public static void Main(string[] args) => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
}
public sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        var light = new Avalonia.Controls.ResourceDictionary();
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundPointerOver" }) light[key] = Avalonia.Media.Brushes.White;
        foreach (var key in new[] { "TextControlBorderBrush", "ComboBoxBorderBrush" }) light[key] = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#7B8DA5"));
        light["TextControlForeground"] = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#152039"));
        Resources.ThemeDictionaries[ThemeVariant.Light] = light;
        Resources["SystemAccentColor"] = Avalonia.Media.Color.Parse("#D9763B");
        Resources["SystemAccentColorLight1"] = Avalonia.Media.Color.Parse("#F5AD70");
        Resources["SystemAccentColorDark1"] = Avalonia.Media.Color.Parse("#B75E2D");
        Styles.Add(new StyleInclude(new Uri("avares://kRASka.Linux/")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
        var buttons = new Style(x => x.OfType<Avalonia.Controls.Button>());
        buttons.Setters.Add(new Setter(Avalonia.Controls.Button.MinHeightProperty, 32d)); buttons.Setters.Add(new Setter(Avalonia.Controls.Button.PaddingProperty, new Thickness(10, 4))); Styles.Add(buttons);
        var text = new Style(x => x.OfType<Avalonia.Controls.TextBox>()); text.Setters.Add(new Setter(Avalonia.Controls.TextBox.MinHeightProperty, 32d)); Styles.Add(text);
        var combo = new Style(x => x.OfType<Avalonia.Controls.ComboBox>()); combo.Setters.Add(new Setter(Avalonia.Controls.ComboBox.MinHeightProperty, 32d)); Styles.Add(combo);
        var tabs = new Style(x => x.OfType<Avalonia.Controls.TabItem>()); tabs.Setters.Add(new Setter(Avalonia.Controls.TabItem.FontSizeProperty, 14d)); tabs.Setters.Add(new Setter(Avalonia.Controls.TabItem.MinHeightProperty, 36d)); Styles.Add(tabs);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow(desktop.Args ?? []);
        base.OnFrameworkInitializationCompleted();
    }
}
