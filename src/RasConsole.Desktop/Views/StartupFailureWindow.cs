using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RasConsole.Desktop.Views;

internal sealed class StartupFailureWindow : Window
{
    public StartupFailureWindow(string message)
    {
        Title = "RAS Console"; Width = 660; Height = 410; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = new SolidColorBrush(Color.FromRgb(22, 27, 35));
        Foreground = Brushes.White; FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        var root = new DockPanel { Margin = new(28) };
        var title = new TextBlock { Text = "Не удалось открыть RAS Console", FontSize = 23, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 18), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);
        var close = new Button { Content = "Закрыть", Padding = new(20, 10, 20, 10), HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 18, 0, 0) };
        close.Click += (_, _) => Close(); DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close);
        root.Children.Add(new TextBox { Text = message + "\n\nРаспакуйте выпуск в папку с доступом на запись и повторите запуск. Подробности сохранены в startup-error.txt рядом с EXE.", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Background, Foreground = Foreground, BorderThickness = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root; MouseLeftButtonDown += (_, _) => DragMove();
    }
}
