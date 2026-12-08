using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;

namespace RasConsole.Desktop;

public partial class MainWindow
{
    private void AttachInfobaseAuthentication(EditorDialog editor, string connectionId, AdministrationService service, AdminContext context, RacRecord selected, Action<RacRecord> loaded)
    {
        var cluster = context.Cluster ?? throw new InvalidOperationException("Выберите кластер.");
        var database = selected.Get("infobase");
        var saved = credentialVault.Find(connectionId, cluster, database);
        var fields = new CredentialFields { Purpose = "Администратор информационной базы" };
        fields.Configure(saved?.UserName ?? "", saved?.Password ?? "", allowKey: false, showPasswordByDefault: true);
        var savePasswords = new CheckBox { Content = "Сохранять пароли", IsChecked = saved?.SavePasswords == true, Margin = new(0, 12, 0, 8), ToolTip = "Сохранить зашифрованный пароль только для этой базы и текущей учётной записи ОС" };
        async Task SaveAuthentication()
        {
            var value = fields.Read();
            await credentialVault.SaveBaseAsync(connectionId, cluster, database, value.User, value.Password, savePasswords.IsChecked == true);
            await SavePreferences(true);
        }
        editor.BeforeSave = SaveAuthentication;
        var authBody = new StackPanel(); authBody.Children.Add(fields); authBody.Children.Add(savePasswords);
        authBody.Children.Add(Ui.Text("Учётные данные применяются только к этой информационной базе. Параметры СУБД задаются в свойствах отдельно.", 12, true));
        var propertiesBody = new StackPanel();
        foreach (var child in editor.Body.Children.Cast<UIElement>().ToArray()) { editor.Body.Children.Remove(child); propertiesBody.Children.Add(child); }
        propertiesBody.Visibility = Visibility.Collapsed;
        var tabs = new TabControl(); var propertiesTab = new TabItem { Header = "Свойства", Content = propertiesBody }; var authTab = new TabItem { Header = "Авторизация", Content = authBody };
        tabs.Items.Add(propertiesTab); tabs.Items.Add(authTab); editor.Body.Children.Add(Ui.Text(selected.DisplayName + " · " + database, 12, true)); editor.Body.Children.Add(tabs);
        editor.Submit.IsEnabled = false;
        var status = Ui.Text("Чтение свойств…", 12, true); editor.Body.Children.Insert(1, status);
        var lifetime = new CancellationTokenSource(); editor.Closing += (_, _) => lifetime.Cancel();
        Button read = null!; read = Ui.Button("Прочитать свойства", async (_, _) => await Load(true)); editor.Actions.Children.Insert(0, read);
        async Task Load(bool applyCredentials)
        {
            if (editor.IsLoading || lifetime.IsCancellationRequested) return;
            read.IsEnabled = editor.Submit.IsEnabled = false; editor.SetLoading(true); editor.Error.Text = ""; status.Text = "Чтение свойств…";
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            try
            {
                if (applyCredentials)
                {
                    await SaveAuthentication();
                }
                var record = await service.ReadAsync(Sections.Infobases, context with { Infobase = database }, selected, lifetime.Token); lifetime.Token.ThrowIfCancellationRequested();
                loaded(record); editor.ReloadValues(record); propertiesBody.Visibility = Visibility.Visible; propertiesTab.IsSelected = true; editor.Submit.IsEnabled = true;
                status.Text = "Свойства прочитаны. Авторизация привязана к этой базе.";
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { editor.Error.Text = ex.Message; status.Text = "Не удалось прочитать свойства. Уточните адрес, доступность сервера и параметры входа."; authTab.IsSelected = true; }
            finally { read.IsEnabled = true; editor.SetLoading(false); }
        }
        var started = false; editor.Loaded += async (_, _) => { if (started) return; started = true; await Load(false); };
    }
}
