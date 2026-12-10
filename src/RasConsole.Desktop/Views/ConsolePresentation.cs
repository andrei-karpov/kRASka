using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Globalization;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Desktop.Views;

public static class ConsolePresentation
{
    private static readonly Dictionary<string, string[]> Columns = new()
    {
        ["cluster"] = ["name", "host", "port", "security-level", "load-balancing-mode"],
        ["infobase"] = ["name", "descr", "dbms", "db-server", "db-name", "security-profile-name", "safe-mode-security-profile-name"],
        ["server"] = ["name", "agent-host", "agent-port", "cluster-port", "using", "infobases-limit"],
        ["manager"] = ["host", "port", "using", "pid", "descr"],
        ["process"] = ["host", "port", "pid", "is-enable", "running", "memory-size", "started-at"],
        ["session"] = ["session-id", "user-name", "app-id", "host", "started-at", "last-active-at", "hibernate"],
        ["connection"] = ["conn-id", "session-id", "host", "app-id", "connected-at", "process"],
        ["lock"] = ["descr", "locked-at", "session", "connection", "object"],
        ["profile"] = ["name", "descr", "config", "directory", "com", "addin", "module", "app", "inet", "crypto"],
        ["counter"] = ["name", "descr", "group", "collection-time"],
        ["limit"] = ["name", "descr", "action", "counter", "error-message"],
        ["rule"] = ["position", "object-type", "infobase-name", "rule-type", "priority"],
        ["service"] = ["name", "descr", "main-only"]
    };
    public static IEnumerable<string> OrderedColumns(SectionSpec? section, IEnumerable<string> fields)
    {
        var all = fields.Distinct(StringComparer.Ordinal).ToArray();
        var preferred = section is null ? ["name", "descr"] : section == Sections.CounterValues ? ["object", "infobase", "user", "user-name", "data-separation", "time", "duration", "cpu-time", "memory", "read", "write", "duration-dbms", "dbms-bytes", "service", "call", "number-of-active-sessions", "number-of-sessions"] : section.ListCommand.StartsWith("profile acl ", StringComparison.Ordinal)
            ? new[] { "alias", "name", "descr", "physicalPath", "allowedRead", "allowedWrite", "id", "fileName", "protocol", "url", "port", "hash", "wild" }
            : Columns.GetValueOrDefault(section.Mode, ["name", "descr"]);
        var first = preferred.Where(all.Contains).ToArray();
        var ids = all.Where(k => k == section?.Key && k != "name" && k != "alias" && section != Sections.CounterValues).ToArray();
        return first.Concat(all.Except(first).Except(ids)).Concat(ids.Except(first));
    }

    public static Grid TreeHeader(string text, string kind)
    {
        var panel = new Grid { Tag = text, ToolTip = text };
        panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        panel.Children.Add(new ConsoleIcon { Kind = kind, Width = 16, Height = 16, Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        Grid.SetColumn(label, 1); panel.Children.Add(label);
        return panel;
    }
    public static string Kind(SectionSpec section) => section.ListCommand.StartsWith("profile acl ", StringComparison.Ordinal) ? "folder" : section.Mode;
    public static string HeaderText(TreeViewItem item) => item.Header is FrameworkElement { Tag: string title } ? title : item.Header is StackPanel p ? p.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "" : item.Header?.ToString() ?? "";

    public static FrameworkElement InfobaseHeader(string title, InfobaseStatus state)
    {
        var row = new Grid { Tag = title, DataContext = state, MinHeight = 18 };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(new ConsoleIcon { Kind = "infobase", Width = 16, Height = 16, Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        var text = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, ToolTip = title };
        Grid.SetColumn(text, 1); row.Children.Add(text);
        var icon = new ConsoleIcon { Width = 18, Height = 18, IsHitTestVisible = false, Focusable = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetBinding(ConsoleIcon.KindProperty, new Binding("Icon.Kind"));
        icon.SetBinding(ConsoleIcon.PathDataProperty, new Binding("Icon.Path"));
        icon.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new Binding(nameof(state.RestrictionToolTip)));
        var hover = new Border { Width = 22, Height = 18, Margin = new(6, 0, 0, 0), Background = Brushes.Transparent, Child = icon };
        hover.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(state.RestrictionToolTip)));
        Grid.SetColumn(hover, 2); row.Children.Add(hover);
        return row;
    }

    public static DataGridTemplateColumn NameColumn(string field, string label)
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        var icon = new FrameworkElementFactory(typeof(ConsoleIcon)); icon.SetValue(FrameworkElement.WidthProperty, 16d); icon.SetValue(FrameworkElement.HeightProperty, 16d);
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0)); icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icon.SetValue(DockPanel.DockProperty, Dock.Left);
        icon.SetBinding(ConsoleIcon.KindProperty, new Binding("[__icon]")); row.AppendChild(icon);
        var text = new FrameworkElementFactory(typeof(TextBlock)); text.SetBinding(TextBlock.TextProperty, new Binding("[" + field + "]"));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); row.AppendChild(text);
        return new DataGridTemplateColumn { Header = label, CellTemplate = new DataTemplate { VisualTree = row }, SortMemberPath = field, Width = 260, MinWidth = 160, CanUserSort = true };
    }
}

public sealed class OptionLabelConverter : IValueConverter
{
    public static readonly OptionLabelConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value?.ToString() switch
    {
        "yes" => "Да", "no" => "Нет", "full" => "Полный доступ", "list" => "По списку", "main" => "Центральный", "normal" => "Рабочий",
        "performance" => "Производительность", "memory" => "Память", _ => value?.ToString() ?? ""
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ConsoleValueConverter : IValueConverter
{
    public static readonly ConsoleValueConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value?.ToString() ?? ""; var field = parameter?.ToString() ?? "";
        if (field is "config" or "crypto" or "priv" or "is-enable" or "running" or "hibernate" or "main-only" or "allowedRead" or "allowedWrite" or "sessions-deny" or "scheduled-jobs-deny")
            return text switch { "yes" or "1" => "Да", "no" or "0" => "Нет", _ => text };
        if (field is "directory" or "com" or "addin" or "module" or "app" or "inet")
            return text switch { "full" => "Полный доступ", "list" => "По списку", _ => text };
        if (field == "using") return text switch { "main" => "Центральный", "normal" => "Рабочий", _ => text };
        return text;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ConsoleIcon : FrameworkElement
{
    public static readonly DependencyProperty PathDataProperty = DependencyProperty.Register(nameof(PathData), typeof(string), typeof(ConsoleIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public string? PathData { get => (string?)GetValue(PathDataProperty); set => SetValue(PathDataProperty, value); }
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(ConsoleIcon), new FrameworkPropertyMetadata("folder", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ConsoleIcon)d).ApplyBrush()));
    private static readonly DependencyProperty PenBrushProperty = DependencyProperty.Register("PenBrush", typeof(Brush), typeof(ConsoleIcon), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public ConsoleIcon() => ApplyBrush();
    private void ApplyBrush() => SetResourceReference(PenBrushProperty, Kind switch { "restriction-free" => "Good", "restriction-jobs" => "IconGold", "restriction-sessions" => "Accent", "restriction-all" => "Danger", "restriction-unknown" => "Muted", "folder" or "infobase" => "IconGold", "profile" or "lock" => "Good", _ => "IconBlue" });
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var pen = new Pen((Brush)GetValue(PenBrushProperty), Kind.StartsWith("restriction-", StringComparison.Ordinal) ? 1.4 : 1.2);
        var geometry = PathData ?? (Kind switch
        {
            "server" or "agent" => "M3,1 L13,1 13,15 3,15Z M3,6 L13,6 M3,10 L13,10 M5,3.5 L6,3.5 M5,8 L6,8 M5,12 L6,12",
            "cluster" => "M6,1 L10,1 10,5 6,5Z M1,10 L5,10 5,14 1,14Z M11,10 L15,10 15,14 11,14Z M8,5 L8,8 3,8 3,10 M8,8 L13,8 13,10",
            "infobase" => "M2,4 C2,1 14,1 14,4 L14,12 C14,15 2,15 2,12Z M2,4 C2,7 14,7 14,4 M2,8 C2,11 14,11 14,8",
            "profile" or "lock" => "M8,1 L14,3 13,10 Q12,13 8,15 Q4,13 3,10 L2,3Z M5,8 L7,10 11,6",
            "session" or "connection" or "agent-admin" => "M5,2 A2,2 0 1 1 5,6 A2,2 0 1 1 5,2 M1,14 L1,11 Q5,6 9,11 L9,14 M11,3 A2,2 0 1 1 11,7 M11,10 Q15,10 15,14",
            "process" or "manager" => "M3,3 L13,3 13,13 3,13Z M6,0 L6,3 M10,0 L10,3 M6,13 L6,16 M10,13 L10,16 M0,6 L3,6 M13,6 L16,6 M0,10 L3,10 M13,10 L16,10",
            "counter" or "limit" => "M2,14 L2,2 M2,14 L15,14 M5,12 L5,8 M9,12 L9,5 M13,12 L13,1",
            _ => "M1,4 L6,4 8,6 15,6 14,14 1,14Z M1,4 L1,2 6,2 8,4 14,4 14,6"
        });
        dc.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        dc.DrawGeometry(null, pen, Geometry.Parse(geometry)); dc.Pop();
    }
}
