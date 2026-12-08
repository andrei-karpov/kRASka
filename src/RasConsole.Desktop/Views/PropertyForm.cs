using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace RasConsole.Desktop.Views;

public sealed class ResponsiveFields : Panel
{
    public static readonly DependencyProperty FullWidthProperty = DependencyProperty.RegisterAttached("FullWidth", typeof(bool), typeof(ResponsiveFields), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static void SetFullWidth(UIElement element, bool value) => element.SetValue(FullWidthProperty, value);
    public static bool GetFullWidth(UIElement element) => (bool)element.GetValue(FullWidthProperty);
    internal int Columns { get; private set; } = 1;
    private List<(UIElement Child, Rect Rect)> places = [];
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 840 : Math.Max(0, availableSize.Width); Columns = width >= 740 ? 2 : 1;
        places = []; double top = 0, rowHeight = 0; int column = 0; var half = Math.Max(0, (width - 16) / 2);
        foreach (UIElement child in InternalChildren)
        {
            var full = Columns == 1 || GetFullWidth(child); if (full && column > 0) { top += rowHeight + 12; column = 0; rowHeight = 0; }
            var cell = full ? width : half; child.Measure(new Size(cell, double.PositiveInfinity)); var height = child.DesiredSize.Height;
            places.Add((child, new Rect(column == 0 ? 0 : half + 16, top, cell, height))); rowHeight = Math.Max(rowHeight, height);
            if (full || ++column == Columns) { top += rowHeight + 12; column = 0; rowHeight = 0; }
        }
        return new Size(width, Math.Max(0, top + rowHeight - (column == 0 ? 12 : 0)));
    }
    protected override Size ArrangeOverride(Size finalSize) { foreach (var row in places.GroupBy(p => p.Rect.Y)) { var height = row.Max(p => p.Rect.Height); foreach (var (child, rect) in row) child.Arrange(new Rect(rect.X, rect.Y, rect.Width, height)); } return finalSize; }
}

public sealed class PropertyForm : ContentControl
{
    private sealed record Entry(PropertyField Field, Control Input, FrameworkElement Container, TabItem? Tab);
    private readonly List<Entry> entries = [];
    private readonly bool creating;
    private readonly IReadOnlyDictionary<string, string>? variables;
    private bool loading;
    internal TabControl? Groups { get; private set; }
    public PropertyForm(IEnumerable<OptionSpec> options, RacRecord? original, string key, IReadOnlyDictionary<string, string>? variables = null, bool readOnly = false, string? kind = null)
    {
        creating = original is null; this.variables = variables; HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var groups = PropertySchema.Fields(options, original, key, kind).GroupBy(f => f.Group).OrderBy(g => g.Key == "Основное" ? 0 : g.Key == "Дополнительно" ? 10 : 1).ToArray();
        if (groups.Length > 1) { Groups = new TabControl { Margin = new(0, 0, 0, 8) }; Content = Groups; }
        foreach (var group in groups)
        {
            var panel = new ResponsiveFields { Margin = new(0, 12, 0, 4) }; TabItem? tab = null;
            if (Groups is not null) { tab = new TabItem { Header = group.Key, Content = panel }; Groups.Items.Add(tab); } else Content = panel;
            foreach (var field in group)
            {
                var row = new StackPanel(); var label = Ui.Text(field.Label + (field.Spec.Required && creating ? " *" : ""), 12, true); label.Margin = new(0, 0, 0, 5);
                label.ToolTip = field.Name + "\n" + field.Spec.Description; Control input;
                if (field.Boolean || field.Spec.IsFlag)
                {
                    row.VerticalAlignment = VerticalAlignment.Bottom;
                    var box = new CheckBox { Margin = new(0), Content = new TextBlock { Text = field.Label, TextWrapping = TextWrapping.Wrap }, IsThreeState = field.Boolean && field.Value is null, IsChecked = field.Boolean ? field.Value is null ? null : field.Value == field.Yes : false, MinHeight = 32, IsHitTestVisible = !readOnly, Focusable = !readOnly, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = field.Name + "\n" + field.Spec.Description };
                    box.Checked += (_, _) => Changed(field, field.Boolean ? field.Yes : RacTransport.Flag); box.Unchecked += (_, _) => Changed(field, field.Boolean ? field.No : ""); box.Indeterminate += (_, _) => Changed(field, null);
                    input = box; row.Children.Add(box);
                }
                else
                {
                    row.Children.Add(label);
                    if (field.Spec.Secret && !readOnly)
                    {
                        var secret = new PasswordBox(); secret.PasswordChanged += (_, _) => Changed(field, secret.Password); input = secret;
                        var dock = new DockPanel(); var clear = new CommandButton { Icon = "delete", Content = "Очистить пароль", ToolTip = "Передать пустое значение пароля при сохранении" }; clear.Click += (_, _) => { secret.Password = ""; field.Change(""); }; DockPanel.SetDock(clear, Dock.Right); dock.Children.Add(clear); dock.Children.Add(secret); row.Children.Add(dock);
                    }
                    else if (field.Spec.Choices.Length > 0 && !readOnly)
                    {
                        var choiceText = new FrameworkElementFactory(typeof(TextBlock)); choiceText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = OptionLabelConverter.Instance });
                        var choice = new ComboBox { ItemsSource = field.Spec.Choices, SelectedItem = field.Value, ItemTemplate = new DataTemplate { VisualTree = choiceText } }; choice.SelectionChanged += (_, _) => Changed(field, choice.SelectedItem?.ToString()); input = choice; row.Children.Add(input);
                    }
                    else
                    {
                        var text = new TextBox { Text = field.Spec.Secret ? "" : field.Value ?? "", IsReadOnly = readOnly || field.IsKey && !creating, AcceptsReturn = field.Name is "descr" or "publickey", MinHeight = field.Name is "descr" or "publickey" ? 60 : 32, TextWrapping = field.FullWidth ? TextWrapping.Wrap : TextWrapping.NoWrap };
                        text.TextChanged += (_, _) => Changed(field, text.Text); input = text; row.Children.Add(input);
                    }
                }
                input.Tag = field.Name; input.ToolTip = field.Name + "\n" + field.Spec.Description; System.Windows.Automation.AutomationProperties.SetName(input, field.Label); ResponsiveFields.SetFullWidth(row, field.FullWidth); panel.Children.Add(row); entries.Add(new(field, input, row, tab));
            }
        }
    }
    private void Changed(PropertyField field, string? value) { if (!loading && field.Value != value) field.Change(value); }
    internal void Reload(RacRecord record)
    {
        loading = true;
        try { foreach (var entry in entries.Where(e => !e.Field.Spec.Secret)) { var field = entry.Field; field.Load(record); switch (entry.Input) { case TextBox text: text.Text = field.Value ?? ""; break; case ComboBox choice: choice.SelectedItem = field.Value; break; case CheckBox box: box.IsThreeState = field.Boolean && field.Value is null; box.IsChecked = field.Boolean ? field.Value is null ? null : field.Value == field.Yes : false; break; } } }
        finally { loading = false; }
    }
    internal Dictionary<string, string> Values()
    {
        var values = new Dictionary<string, string>();
        foreach (var entry in entries) try { if (entry.Field.Read(creating, variables) is { } value) values[entry.Field.Name] = value; }
            catch { if (entry.Tab is not null) entry.Tab.IsSelected = true; entry.Input.Focus(); entry.Container.BringIntoView(); throw; }
        return values;
    }
    internal Control FieldInput(string name) => entries.Single(e => e.Field.Name == name).Input;
}
