using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using RasConsole.Core.Models;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private static Control TreeHeader(Nav node)
    {
        var text = Ui.Text(node.Caption); text.TextWrapping = Avalonia.Media.TextWrapping.NoWrap; text.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis; text.Bind(TextBlock.TextProperty, new Binding(nameof(Nav.Caption)));
        var row = new Grid { ColumnDefinitions = new("16,8,*") }; row.Children.Add(new Glyph(node.Section?.Mode switch { "infobase" => "database", "cluster" => "cluster", "profile" => "profile", null => "server", _ => "folder" })); Grid.SetColumn(text, 2); row.Children.Add(text);
        if (node.Restrictions is not { } state) return row;
        var panel = new StackPanel { Children = { row } };
        panel.Children.Add(new TextBlock { Text = "Блокировки", FontSize = 10, Margin = new(22, 2, 0, 0), Opacity = .8 });
        foreach (var (label, property) in new[] { ("Задания", nameof(state.ScheduledJobsDenied)), ("Сеансы", nameof(state.SessionsDenied)) })
        {
            var flag = new CheckBox { Content = new TextBlock { Text = label, FontSize = 11, MaxWidth = 230, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, IsThreeState = true, IsHitTestVisible = false, Focusable = false, MinHeight = 20, Margin = new(22, 0, 0, 0) };
            flag.Bind(CheckBox.IsCheckedProperty, new Binding(property) { Source = state, Mode = BindingMode.OneWay }); panel.Children.Add(flag);
            Avalonia.Automation.AutomationProperties.SetName(flag,property == nameof(state.ScheduledJobsDenied) ? "Блокировка заданий включена" : "Блокировка начала сеансов включена");
        }
        panel.Bind(ToolTip.TipProperty, new Binding(nameof(state.Details)) { Source = state }); return panel;
    }
}
