using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Profiles;

namespace RasConsole.Desktop.Views;

public sealed class ImportDialog : FormDialog
{
    private ImportPlan? plan;
    private bool applying;
    private int revision;
    private CancellationTokenSource? checking;
    public ImportDialog(MainWindow owner, ProfileService service, AdminContext context, string source, JsonObject document, string? selectedName) : base(owner, "Загрузить профиль из JSON", "Применить импорт")
    {
        Width = 820; Height = 770;
        Body.Children.Add(Ui.Text(source, 12, true));
        var name = Ui.Field(Body, "Имя профиля в кластере", selectedName ?? Path.GetFileNameWithoutExtension(source).Replace("security-profile-", "", StringComparison.Ordinal));
        var update = new CheckBox { Content = "Обновить существующий профиль", IsChecked = selectedName is not null }; Body.Children.Add(update);
        var backup = Ui.Field(Body, "Резервная копия перед обновлением (новый файл)");
        var choose = Ui.Button("Выбрать файл копии…", (_, _) =>
        {
            if (owner.FileDialogs.Pick(owner, new(true, ".json", backup.Text, true, "Сохранить резервную копию профиля")) is { } path) backup.Text = path;
        }); Body.Children.Add(choose);
        var preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 245, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 20, 0, 10) }; Body.Children.Add(preview);
        var check = new Button { Content = "Проверить изменения" }; check.Click += async (_, _) => await Check(); Actions.Children.Insert(0, check);
        void Reset()
        {
            revision++; checking?.Cancel(); plan = null; Submit.IsEnabled = false; preview.Text = "Нажмите «Проверить изменения», затем проверьте сводку перед применением.";
            var safe = string.Concat(name.Text.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            backup.Text = Path.Combine(Path.GetDirectoryName(source)!, "security-profile-" + safe + ".before-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            backup.IsEnabled = choose.IsEnabled = update.IsChecked == true;
        }
        async Task Check()
        {
            Error.Text = ""; Submit.IsEnabled = false; check.IsEnabled = false; var request = revision; checking?.Cancel(); checking = new(); var token = checking.Token;
            try { var result = await service.PlanAsync(context, name.Text, update.IsChecked == true, document, token); if (request != revision) return; plan = result; preview.Text = plan.Summary; Submit.IsEnabled = true; }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Error.Text = ex.Message; plan = null; }
            finally { check.IsEnabled = true; }
        }
        name.TextChanged += (_, _) => Reset(); update.Checked += (_, _) => Reset(); update.Unchecked += (_, _) => Reset(); Reset();
        Loaded += async (_, _) => await Check();
        Submit.Click += async (_, _) =>
        {
            if (plan is null || plan.Name != name.Text || plan.Update != (update.IsChecked == true)) return; var selectedPlan = plan; plan = null; applying = true; IsBusy = true; Actions.IsEnabled = false; Body.IsEnabled = false; Submit.IsEnabled = check.IsEnabled = false; name.IsEnabled = update.IsEnabled = false; Error.Text = "";
            try { var result = await service.ApplyAsync(selectedPlan, backup.Text, source, new Progress<string>(v => preview.Text = v)); applying = false; IsBusy = false; Owner.Notify(result); Close(true); }
            catch (Exception ex) { Error.Text = ex.Message; preview.Text = "Импорт не завершён. Проверьте состояние профиля и заново нажмите «Проверить изменения»."; }
            finally { applying = false; IsBusy = false; Actions.IsEnabled = true; Body.IsEnabled = true; check.IsEnabled = name.IsEnabled = update.IsEnabled = true; }
        };
        Closing += (_, e) => { if (applying) { e.Cancel = true; return; } checking?.Cancel(); };
    }
}
