using System.Windows;
namespace RasConsole.Desktop;

public partial class App : Application
{
    public static void SetTheme(string theme) => Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("/kRASka;component/Themes/" + (theme == "Light" ? "Light" : "Dark") + ".xaml", UriKind.Relative) };
}
