using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Rac;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class InfobaseAuthUiChecks
{
    internal static async Task RunAsync(string root, Action<bool, string> check)
    {
        var state = Path.Combine(root, "artifacts", "test-results", "base-auth", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(state);
        var main = new MainWindow(state); var fixture = new ConsoleFixture(); var transport = new AuthTransport();
        var vault = (CredentialVault)typeof(MainWindow).GetField("credentialVault", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
        var service = new AdministrationService(transport, fixture.Service(root).Capabilities, new()) { InfobaseAuthentication = c => vault.Find("connection", c.Cluster ?? "", c.Infobase ?? "") };
        var selected = new RacRecord { ["infobase"] = "21111111-2222-3333-4444-555555555555", ["name"] = "Защищённая база" }; var context = new AdminContext(Cluster: ConsoleFixture.ClusterId);
        var editor = new EditorDialog(main, "Свойства базы", service.Capabilities.OptionsFor("infobase update").Values, selected, "infobase", _ => Task.CompletedTask, new HashSet<string> { "cluster", "infobase-user", "infobase-pwd", "cluster-user", "cluster-pwd", "cluster-key" });
        typeof(MainWindow).GetMethod("AttachInfobaseAuthentication", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [editor, "connection", service, context, selected, (Action<RacRecord>)(_ => { })]);
        var showing = editor.ShowAsync(); editor.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)); for(var wait=0;wait<100&&(editor.IsLoading||editor.Error.Text.Length==0);wait++) await Task.Delay(20);
        var tabs = editor.Body.Children.OfType<TabControl>().Single();
        check(main.Dialogs.Depth == 1 && editor.Error.Text.Length > 0 && !editor.Submit.IsEnabled && ((TabItem)tabs.SelectedItem).Header.ToString() == "Авторизация", "failed infobase read keeps authentication card available and disables property writes");
        var auth = (StackPanel)((TabItem)tabs.Items[1]).Content; var fields = auth.Children.OfType<CredentialFields>().Single(); var persist = auth.Children.OfType<CheckBox>().Single();
        check(persist.IsChecked == false && fields.KeyMode.Visibility == Visibility.Collapsed, "infobase password saving requires explicit opt-in");
        fields.UserName.Text = "BaseAdmin"; fields.Secret.Password = "base-demo-private"; persist.IsChecked = true;
        var read = editor.Actions.Children.OfType<Button>().Single(b => b.Content?.ToString() == "Прочитать свойства"); read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); for(var wait=0;wait<100&&editor.IsLoading;wait++) await Task.Delay(20);
        check(transport.Password == "base-demo-private" && editor.Submit.IsEnabled && editor.Error.Text.Length == 0, "infobase authentication reaches RAC and enables properties after successful read");
        var json = await File.ReadAllTextAsync(Path.Combine(state, "workspace.json")); check(!json.Contains("base-demo-private", StringComparison.Ordinal) && json.Contains("dpapi1:", StringComparison.Ordinal), "infobase settings card persists only encrypted opt-in password");
        Program.Render(main, Path.Combine(root, "artifacts", "ui", "infobase-auth-dark.png"), 1100, 760);
        var restored = new MainWindow(state); var restoredVault = (CredentialVault)typeof(MainWindow).GetField("credentialVault", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(restored)!;
        check(restoredVault.Find("connection", ConsoleFixture.ClusterId, selected.Get("infobase"))?.Password == "base-demo-private", "reopened desktop restores the password for the exact infobase"); restored.Close();
        persist.IsChecked = false; editor.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (await Task.WhenAny(showing, Task.Delay(3000)) != showing) throw new Exception("Infobase save failed: " + editor.Error.Text);
        await showing;
        var cleared = await File.ReadAllTextAsync(Path.Combine(state, "workspace.json")); check(!cleared.Contains("dpapi1:", StringComparison.Ordinal) && vault.Find("connection", ConsoleFixture.ClusterId, selected.Get("infobase"))?.Password == "base-demo-private", "common properties save honors unchecked password flag and keeps the session credential"); main.Close();
    }
    private sealed class AuthTransport : IRacTransport
    {
        public string Password = "";
        public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
        { Password = options?.GetValueOrDefault("infobase-pwd") ?? ""; if (Password != "base-demo-private") throw new RacException("Ошибка авторизации информационной базы"); return Task.FromResult("infobase".PadRight(28) + ": 21111111-2222-3333-4444-555555555555\n" + "name".PadRight(28) + ": Защищённая база\n" + "descr".PadRight(28) + ": Свойства прочитаны\n"); }
    }
}
