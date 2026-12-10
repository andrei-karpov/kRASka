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
        text.Bind(ToolTip.TipProperty, new Binding(nameof(Nav.Caption)) { Source = node });
        var row = new Grid { ColumnDefinitions = new("16,8,*"), MinHeight = 18 }; row.Children.Add(new Glyph(node.Section?.Mode switch { "infobase" => "database", "cluster" => "cluster", "profile" => "profile", null => "server", _ => "folder" })); Grid.SetColumn(text, 2); row.Children.Add(text);
        if (node.Restrictions is not { } state) return row;
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var icon = new RestrictionIcon { IsHitTestVisible = false, Focusable = false, Width = 18, Height = 18, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        icon.Bind(RestrictionIcon.VisualProperty, new Binding(nameof(state.Icon)) { Source = state });
        icon.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Binding(nameof(state.RestrictionToolTip)) { Source = state });
        var hover = new Border { Width = 22, Height = 18, Margin = new(6, 0, 0, 0), Background = Avalonia.Media.Brushes.Transparent, Child = icon };
        hover.Bind(ToolTip.TipProperty, new Binding(nameof(state.RestrictionToolTip)) { Source = state });
        Grid.SetColumn(hover, 3); row.Children.Add(hover);
        return row;
    }
}

internal sealed class RestrictionIcon : Control
{
    public static readonly StyledProperty<InfobaseRestrictionVisual?> VisualProperty = AvaloniaProperty.Register<RestrictionIcon, InfobaseRestrictionVisual?>(nameof(Visual));
    public InfobaseRestrictionVisual? Visual { get => GetValue(VisualProperty); set => SetValue(VisualProperty, value); }
    static RestrictionIcon() => AffectsRender<RestrictionIcon>(VisualProperty);
    public RestrictionIcon() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    public override void Render(Avalonia.Media.DrawingContext context)
    {
        base.Render(context);
        if (Visual is not { } visual) return;
        var light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        var color = (visual.Kind, light) switch {
            ("restriction-free", true) => "#1C5C36", ("restriction-free", false) => "#7FDC8C",
            ("restriction-jobs", true) => "#8B681F", ("restriction-jobs", false) => "#DCC085",
            ("restriction-sessions", true) => "#A8501F", ("restriction-sessions", false) => "#F5AD7A",
            ("restriction-all", true) => "#8C2B1A", ("restriction-all", false) => "#F47461",
            (_, true) => "#48566D", _ => "#969AA3" };
        var pen = new Avalonia.Media.Pen(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(color)), 1.4, lineCap: Avalonia.Media.PenLineCap.Round, lineJoin: Avalonia.Media.PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 16, Bounds.Height / 16)))
            context.DrawGeometry(null, pen, Avalonia.Media.Geometry.Parse(visual.Path));
    }
}