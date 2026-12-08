using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

internal sealed class ResponsiveFields : Panel
{
    public static readonly AttachedProperty<bool> FullWidthProperty = AvaloniaProperty.RegisterAttached<ResponsiveFields, Control, bool>("FullWidth");
    public static void SetFullWidth(Control child, bool value) => child.SetValue(FullWidthProperty, value);
    internal int Columns { get; private set; }
    private readonly List<(Control Child, Rect Rect)> places = [];
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 840 : Math.Max(0, availableSize.Width); Columns = width >= 740 ? 2 : 1;
        places.Clear(); double top = 0, rowHeight = 0; int column = 0; var half = Math.Max(0, (width - 16) / 2);
        foreach (var child in Children)
        {
            var full = Columns == 1 || child.GetValue(FullWidthProperty); if (full && column > 0) { top += rowHeight + 12; column = 0; rowHeight = 0; }
            var cell = full ? width : half; child.Measure(new Size(cell, double.PositiveInfinity)); var height = child.DesiredSize.Height;
            places.Add((child, new Rect(column == 0 ? 0 : half + 16, top, cell, height))); rowHeight = Math.Max(rowHeight, height);
            if (full || ++column == Columns) { top += rowHeight + 12; column = 0; rowHeight = 0; }
        }
        return new Size(width, Math.Max(0, top + rowHeight - (column == 0 ? 12 : 0)));
    }
    protected override Size ArrangeOverride(Size finalSize) { foreach (var row in places.GroupBy(p => p.Rect.Y)) { var height = row.Max(p => p.Rect.Height); foreach (var (child, rect) in row) child.Arrange(new Rect(rect.X, rect.Y, rect.Width, height)); } return finalSize; }
}

internal sealed class RecordEditor : StackPanel
{
    private sealed record Entry(PropertyField Field, Control Input, TabItem? Tab);
    private readonly List<Entry> entries = [];
    private readonly bool creating;
    private readonly IReadOnlyDictionary<string, string> variables;
    private bool loading;
    internal TabControl? Groups { get; }
    public static readonly HashSet<string> Excluded = ["infobase-user", "infobase-pwd", "agent-user", "agent-pwd", "agent-key", "cluster-user", "cluster-pwd", "cluster-key", "create-database", "drop-database"];
    public RecordEditor(IEnumerable<OptionSpec> options, RacRecord? original, string key, IReadOnlyDictionary<string, string> variables, AdminContext? context = null, bool readOnly = false, string? kind = null)
    {
        creating = original is null; this.variables = variables;
        var fields = PropertySchema.Fields(options.Where(spec => !Excluded.Contains(spec.Name) && !(spec.Name != key && (spec.Name == "cluster" && context?.Cluster is not null || spec.Name == "server" && context?.Server is not null || spec.Name == "infobase" && context?.Infobase is not null || spec.Name == "manager" && context?.Manager is not null))), original, key, kind);
        var groups = fields.GroupBy(f => f.Group).OrderBy(g => g.Key == "Основное" ? 0 : g.Key == "Дополнительно" ? 10 : 1).ToArray();
        if (groups.Length > 1) { Groups = new TabControl { SelectedIndex = 0 }; Children.Add(Groups); }
        var tabs = new List<TabItem>();
        foreach (var group in groups)
        {
            var panel = new ResponsiveFields { Margin = new(0, 12, 0, 4) }; TabItem? tab = null;
            if (Groups is not null) { tab = new TabItem { Header = group.Key, Content = panel }; tabs.Add(tab); } else Children.Add(panel);
            foreach (var field in group)
            {
                var row = new StackPanel { Spacing = 5 }; Control input;
                if (field.Boolean || field.Spec.IsFlag)
                {
                    row.VerticalAlignment = VerticalAlignment.Bottom;
                    var box = new CheckBox { Margin = new(0), Content = Ui.Text(field.Label), IsThreeState = field.Boolean && field.Value is null, IsChecked = field.Boolean ? field.Value is null ? null : field.Value == field.Yes : false, MinHeight = 32, IsHitTestVisible = !readOnly, Focusable = !readOnly };
                    box.IsCheckedChanged += (_, _) => Changed(field, box.IsChecked is null ? null : box.IsChecked == true ? field.Boolean ? field.Yes : RacTransport.Flag : field.Boolean ? field.No : ""); input = box; row.Children.Add(box);
                }
                else
                {
                    row.Children.Add(Ui.Text(field.Label + (field.Spec.Required && creating ? " *" : ""), true));
                    if (field.Spec.Choices.Length > 0 && !readOnly)
                    {
                        var choice = new ComboBox { ItemsSource = field.Spec.Choices, SelectedItem = field.Value, HorizontalAlignment = HorizontalAlignment.Stretch }; choice.SelectionChanged += (_, _) => Changed(field, choice.SelectedItem?.ToString()); input = choice; row.Children.Add(input);
                    }
                    else
                    {
                        var text = Ui.Input(field.Value ?? "", field.Spec.Secret); text.IsReadOnly = readOnly || field.IsKey && !creating;
                        if (field.Name is "descr" or "publickey") { text.AcceptsReturn = true; text.MinHeight = 60; }
                        text.TextChanged += (_, _) => Changed(field, text.Text ?? ""); input = text;
                        if (field.Spec.Secret && !readOnly) { var grid = new Grid { ColumnDefinitions = new("*,8,Auto") }; grid.Children.Add(text); var clear = Ui.Button("Очистить", () => { text.Text = ""; field.Change(""); return Task.CompletedTask; }); Grid.SetColumn(clear, 2); grid.Children.Add(clear); row.Children.Add(grid); } else row.Children.Add(input);
                    }
                }
                input.Tag = field.Name; ToolTip.SetTip(input, field.Name + "\n" + field.Spec.Description); Avalonia.Automation.AutomationProperties.SetName(input, field.Label); ResponsiveFields.SetFullWidth(row, field.FullWidth); panel.Children.Add(row); entries.Add(new(field, input, tab));
            }
        }
        if (Groups is not null) Groups.ItemsSource = tabs;
    }
    private void Changed(PropertyField field, string? value) { if (!loading && field.Value != value) field.Change(value); }
    public void Reload(RacRecord record)
    {
        loading = true;
        try { foreach (var entry in entries.Where(e => !e.Field.Spec.Secret)) { var field = entry.Field; field.Load(record); switch (entry.Input) { case TextBox text: text.Text = field.Value ?? ""; break; case ComboBox choice: choice.SelectedItem = field.Value; break; case CheckBox box: box.IsThreeState = field.Boolean && field.Value is null; box.IsChecked = field.Boolean ? field.Value is null ? null : field.Value == field.Yes : false; break; } } }
        finally { loading = false; }
    }
    public Dictionary<string, string> Values()
    {
        var values = new Dictionary<string, string>();
        foreach (var entry in entries) try
            {
                switch(entry.Input)
                {
                    case TextBox text: Changed(entry.Field,text.Text ?? ""); break;
                    case ComboBox { SelectedItem: not null } choice: Changed(entry.Field,choice.SelectedItem.ToString()); break;
                    case CheckBox box: Changed(entry.Field,box.IsChecked is null ? null : box.IsChecked == true ? entry.Field.Boolean ? entry.Field.Yes : RacTransport.Flag : entry.Field.Boolean ? entry.Field.No : ""); break;
                }
                if (entry.Field.Read(creating, variables) is { } value) values[entry.Field.Name] = value;
            }
            catch { if (entry.Tab is not null) Groups!.SelectedItem = entry.Tab; entry.Input.Focus(); throw; }
        return values;
    }
}
