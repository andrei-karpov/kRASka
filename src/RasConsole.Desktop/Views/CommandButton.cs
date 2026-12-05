using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace RasConsole.Desktop.Views;

public sealed class CommandButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(CommandButton), new PropertyMetadata("more"));
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public CommandButton()
    {
        SetBinding(AutomationProperties.NameProperty, new Binding(nameof(Content)) { Source = this });
        var tip = new ToolTip(); tip.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Content)) { Source = this });
        ToolTip = tip;
        GotKeyboardFocus += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) { tip.PlacementTarget = this; tip.IsOpen = true; } };
        LostKeyboardFocus += (_, _) => tip.IsOpen = false;
        Click += (_, _) => tip.IsOpen = false;
        ToolTipService.SetShowOnDisabled(this, true);
    }
}

public sealed class ActionGlyph : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(ActionGlyph), new FrameworkPropertyMetadata("more", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(ActionGlyph), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    private static readonly IReadOnlyDictionary<string, Geometry> Shapes = new Dictionary<string, string>
    {
        ["add"] = "M8,2 L8,14 M2,8 L14,8",
        ["copy"] = "M5,5 L14,5 14,14 5,14Z M2,10 L2,2 10,2 10,4",
        ["edit"] = "M3,10 L10,3 13,6 6,13 2,14Z M9,4 L12,7",
        ["delete"] = "M2,4 L14,4 M6,4 L6,2 10,2 10,4 M4,4 L5,14 11,14 12,4 M7,7 L7,11 M9,7 L9,11",
        ["stop"] = "M4,4 L12,4 12,12 4,12Z",
        ["disconnect"] = "M5,2 L5,6 M9,2 L9,6 M3,6 L11,6 11,9 Q11,12 7,12 L7,15 M12,2 L15,5 M15,2 L12,5",
        ["connect"] = "M5,1 L5,5 M11,1 L11,5 M3,5 L13,5 13,8 Q13,12 8,12 L8,15 M6,8 L10,8",
        ["refresh"] = "M13,5 A6,6 0 1 0 14,10 M13,1 L13,5 9,5",
        ["info"] = "M8,1 A7,7 0 1 1 8,15 A7,7 0 1 1 8,1 M8,7 L8,12 M8,4 L8,4.4",
        ["theme"] = "M11,2 A6,6 0 1 0 14,10 A7,7 0 0 1 11,2Z",
        ["down"] = "M3,6 L8,11 13,6", ["up"] = "M3,10 L8,5 13,10",
        ["right"] = "M6,3 L11,8 6,13",
        ["filter"] = "M1,2 L15,2 10,8 10,13 6,15 6,8Z",
        ["servers"] = "M2,2 L12,2 12,7 2,7Z M2,10 L12,10 12,15 2,15Z M5,4.5 L6,4.5 M5,12.5 L6,12.5 M14,4 L15,4 M14,12 L15,12",
        ["close"] = "M3,3 L13,13 M13,3 L3,13",
        ["search"] = "M7,1 A5,5 0 1 1 7,11 A5,5 0 1 1 7,1 M11,11 L15,15",
        ["open"] = "M3,13 L13,3 M5,3 L13,3 13,11",
        ["eye"] = "M1,8 Q8,-1 15,8 Q8,17 1,8Z M8,5 A3,3 0 1 1 8,11 A3,3 0 1 1 8,5",
        ["eye-off"] = "M1,8 Q8,-1 15,8 Q8,17 1,8 M2,2 L14,14",
        ["folder"] = "M1,4 L6,4 8,6 15,6 13,14 1,14Z M1,4 L1,2 6,2 8,4 14,4 14,6",
        ["minimize"] = "M3,8 L13,8", ["maximize"] = "M3,3 L13,3 13,13 3,13Z",
        ["more"] = "M3,7.5 L3,8.5 M8,7.5 L8,8.5 M13,7.5 L13,8.5"
    }.ToDictionary(p => p.Key, p => Geometry.Parse(p.Value));
    protected override void OnRender(DrawingContext dc)
    {
        var pen = new Pen(Foreground, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(ActualWidth / 16, ActualHeight / 16));
        dc.DrawGeometry(null, pen, Shapes.GetValueOrDefault(Kind, Shapes["more"])); dc.Pop();
    }
}
