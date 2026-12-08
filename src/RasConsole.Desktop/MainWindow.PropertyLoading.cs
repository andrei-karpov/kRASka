using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;

namespace RasConsole.Desktop;

public partial class MainWindow
{
    private async Task<bool> ShowObjectProperties(FormDialog dialog, AdministrationService service, SectionSpec section, AdminContext context, RacRecord selected, Action<RacRecord> apply)
    {
        using var lifetime = new CancellationTokenSource(); bool loading = false; Task running = Task.CompletedTask;
        EventHandler<CancelEventArgs> closing = (_, _) => lifetime.Cancel(); dialog.Closing += closing;
        System.Windows.Controls.Button retry = null!; retry = Ui.Button("Повторить чтение", async (_, _) => await Start()); retry.Visibility = Visibility.Collapsed; dialog.Actions.Children.Insert(0, retry);
        void NeedsRead() => retry.Visibility = Visibility.Visible;
        if (dialog is EditorDialog editor) editor.RereadNeeded += NeedsRead;
        async Task Load()
        {
            if (loading || lifetime.IsCancellationRequested) return; loading = true; retry.IsEnabled = false; dialog.Error.Text = ""; dialog.SetLoading(true);
            await Dispatcher.Yield(DispatcherPriority.Background);
            try { var values = await service.ReadAsync(section, context, selected, lifetime.Token); lifetime.Token.ThrowIfCancellationRequested(); apply(values); dialog.Submit.IsEnabled = true; retry.Visibility = Visibility.Collapsed; }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { dialog.Error.Text = ex.Message; retry.Visibility = Visibility.Visible; }
            finally { loading = false; retry.IsEnabled = true; dialog.SetLoading(false); }
        }
        Task Start() { running = Load(); return running; }
        try { var shown = dialog.ShowAsync(); _ = Start(); var result = await shown; lifetime.Cancel(); await running; return result; }
        finally { dialog.Closing -= closing; if (dialog is EditorDialog finishedEditor) finishedEditor.RereadNeeded -= NeedsRead; }
    }
    private async Task ReadOnlyProperties(AdministrationService service, SectionSpec section, AdminContext context, RacRecord selected)
    {
        var dialog = new FormDialog(this, "Свойства: " + selected.DisplayName) { Width = 940, Height = double.NaN, MinHeight = 280 }; dialog.Submit.Visibility = Visibility.Collapsed; dialog.CancelButton.Content = "Закрыть";
        await ShowObjectProperties(dialog, service, section, context, selected, values => { dialog.Body.Children.Clear(); dialog.Body.Children.Add(new PropertyForm(PropertySchema.ReadOnly(values), values, section.Key, readOnly: true, kind: section.Mode)); });
    }
}
