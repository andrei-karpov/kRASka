using System.Globalization;
using Avalonia.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

internal sealed class RecordEditor : StackPanel
{
    private sealed record Entry(OptionSpec Spec, CheckBox Include, Control Input, string Before);
    private readonly List<Entry> entries = [];
    private readonly string key;
    private readonly bool creating;
    private readonly IReadOnlyDictionary<string, string> variables;
    public static readonly HashSet<string> Excluded = ["infobase-user", "infobase-pwd", "agent-user", "agent-pwd", "agent-key", "cluster-user", "cluster-pwd", "cluster-key", "create-database", "drop-database"];
    public RecordEditor(IEnumerable<OptionSpec> options, RacRecord? original, string key, IReadOnlyDictionary<string, string> variables, AdminContext? context = null)
    {
        this.key = key; creating = original is null; this.variables = variables; var specs = options.ToArray();
        foreach (var spec in specs.OrderBy(s => s.Name == key ? 0 : s.Name == "name" ? 1 : s.Name == "descr" ? 2 : 3))
        {
            var scoped = spec.Name == "cluster" && context?.Cluster is not null || spec.Name == "server" && context?.Server is not null || spec.Name == "infobase" && context?.Infobase is not null || spec.Name == "manager" && context?.Manager is not null;
            if ((Excluded.Contains(spec.Name) || scoped) && spec.Name != key || spec.Name == "priv" && specs.Any(s => s.Name == "full-privileged-mode")) continue;
            var value = Original(spec, original);
            var include = new CheckBox { Content = Ui.Label(spec.Name) + (spec.Required ? " *" : ""), IsChecked = !spec.Secret && (spec.Required || original?.ContainsKey(spec.Name) == true || spec.Name == "full-privileged-mode" && original is not null) };
            Control input = spec.IsFlag ? new CheckBox { Content = "Включено", IsChecked = value == RacTransport.Flag }
                : spec.Choices.Length > 0 ? new ComboBox { ItemsSource = spec.Choices, SelectedItem = value, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch }
                : Ui.Input(value, spec.Secret);
            if (input is TextBox text && spec.Name is "descr" or "publickey") { text.AcceptsReturn = true; text.MinHeight = 65; }
            if (spec.Name == key && !creating) { include.IsChecked = true; include.IsEnabled = false; input.IsEnabled = false; }
            else { input.IsEnabled = include.IsChecked == true; include.IsCheckedChanged += (_, _) => input.IsEnabled = include.IsChecked == true; }
            ToolTip.SetTip(include, spec.Description); Children.Add(new StackPanel { Margin = new(0, 0, 0, 10), Children = { include, input } }); entries.Add(new(spec, include, input, value));
        }
    }
    private static string Original(OptionSpec spec, RacRecord? row)
    { var value = row?.Get(spec.Name == "full-privileged-mode" ? "priv" : spec.Name) ?? ""; return spec.Choices.Contains("yes") && spec.Choices.Contains("no") ? value is "1" ? "yes" : value is "0" ? "no" : value : value; }
    public void Reload(RacRecord row)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i]; if (e.Spec.Secret) continue; var value = Original(e.Spec, row);
            if (e.Input is TextBox text) text.Text = value; else if (e.Input is ComboBox choice) choice.SelectedItem = value; else if (e.Input is CheckBox flag) flag.IsChecked = value == RacTransport.Flag;
            e.Include.IsChecked = e.Spec.Name == key || row.ContainsKey(e.Spec.Name) || e.Spec.Required; entries[i] = e with { Before = value };
        }
    }
    public Dictionary<string, string> Values()
    {
        var result = new Dictionary<string, string>();
        foreach (var e in entries.Where(e => e.Include.IsChecked == true))
        {
            var value = e.Input switch { TextBox t => t.Text ?? "", ComboBox c => c.SelectedItem?.ToString() ?? "", CheckBox c => c.IsChecked == true ? RacTransport.Flag : "", _ => "" };
            if (!e.Spec.Secret) value = CommandTools.Expand(value, variables);
            if (e.Spec.IsFlag && value.Length == 0) continue;
            if (e.Spec.Required && e.Spec.Name != "filter" && value.Length == 0) throw new ArgumentException("Заполните «" + Ui.Label(e.Spec.Name) + "».");
            if (e.Spec.Syntax == "<uuid>" && value.Length > 0 && !Guid.TryParse(value, out _)) throw new ArgumentException("Укажите UUID: " + Ui.Label(e.Spec.Name));
            if (value.Length > 0 && value != "current-call" && (e.Spec.Syntax.StartsWith("<number", StringComparison.Ordinal) || e.Spec.Syntax is "<seconds>" or "<port>" or "<Kb>" or "<num>" or "<priority>"))
            {
                if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) throw new ArgumentException("Укажите число: " + Ui.Label(e.Spec.Name));
                if (e.Spec.Syntax == "<port>" && (number < 0 || number > 65535 || decimal.Truncate(number) != number)) throw new ArgumentException("Порт: целое число 0..65535.");
                value = number.ToString(CultureInfo.InvariantCulture);
            }
            if (creating || e.Spec.Secret || e.Spec.Required || value != e.Before || e.Spec.Name == key) result[e.Spec.Name] = value;
        }
        return result;
    }
}
