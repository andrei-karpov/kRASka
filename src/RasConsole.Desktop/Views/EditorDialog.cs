using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;

namespace RasConsole.Desktop.Views;

public sealed class EditorDialog : FormDialog
{
    internal Func<Task>? BeforeSave { get; set; }
    internal PropertyForm Form { get; }
    internal event Action? RereadNeeded;
    public EditorDialog(MainWindow owner, string title, IEnumerable<OptionSpec> options, RacRecord? original, string key,
        Func<Dictionary<string, string>, Task> save, IReadOnlySet<string>? exclude = null,
        Func<Dictionary<string, string>, string>? preview = null, IReadOnlyDictionary<string, string>? variables = null, string? kind = null) : base(owner, title)
    {
        Width = 940; Height = double.NaN; MinHeight = 280;
        Form = new(options.Where(s => exclude?.Contains(s.Name) != true), original, key, variables, kind: kind); Body.Children.Add(Form);
        if (preview is not null)
        {
            var panel = new StackPanel(); var output = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 75 };
            panel.Children.Add(Ui.Button("Показать команду", (_, _) => { try { output.Text = preview(Form.Values()); } catch (Exception ex) { output.Text = ex.Message; } }));
            panel.Children.Add(output); panel.Children.Add(Ui.Button("Копировать", (_, _) => Clipboard.SetText(output.Text)));
            Body.Children.Add(new Expander { Header = "Команда RAC", Content = panel, Margin = new(0, 12, 0, 0) });
        }
        Submit.Click += async (_, _) =>
        {
            if (IsBusy || IsLoading) return; Dictionary<string, string> values;
            try { values = Form.Values(); } catch (Exception ex) { Error.Text = ex.Message; return; }
            Submit.IsEnabled = false; IsBusy = true; Actions.IsEnabled = false; SetLoading(true, "Сохранение изменений…");
            try { if (BeforeSave is not null) await BeforeSave(); await save(values); IsBusy = false; Close(true); }
            catch (OperationCanceledException) { Submit.IsEnabled = true; Error.Text = ""; }
            catch (Exception ex) { Error.Text = ex.Message + "\nПеред повторной записью перечитайте свойства объекта."; RereadNeeded?.Invoke(); }
            finally { IsBusy = false; SetLoading(false); Actions.IsEnabled = true; }
        };
    }
    internal void ReloadValues(RacRecord values) => Form.Reload(values);
}
