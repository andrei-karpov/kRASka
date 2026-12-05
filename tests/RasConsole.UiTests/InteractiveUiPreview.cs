using System.Windows.Controls;
using System.Windows.Threading;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;
using RasConsole.Core.Models;
using RasConsole.Core.Profiles;
using System.IO;

internal static class InteractiveUiPreview
{
    internal static async Task RunAsync(string root, bool backup)
    {
        var main = new MainWindow(); var fixture = new ConsoleFixture(); var service = fixture.Service(root); main.InstallWorkspace(service, fixture.Clusters);
        main.ConnectionPane.SetExpanded(false); main.ConnectionBadge.Text = "●  Локальный макет · запись в кластер запрещена";
        App.SetTheme("Dark");
        var closed = new TaskCompletionSource(); main.Closed += (_, _) => closed.SetResult(); main.Show();
        var server = (TreeViewItem)main.Navigation.Items[0]; var agent = (TreeViewItem)server.Items[0]; var clusters = (TreeViewItem)agent.Items[0]; var cluster = (TreeViewItem)clusters.Items[0];
        cluster.IsExpanded = true;
        var profiles = cluster.Items.OfType<TreeViewItem>().Single(n => ConsolePresentation.HeaderText(n) == "Профили безопасности"); profiles.IsSelected = true;
        await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); main.Records.SelectedIndex = 0;
        if (backup)
        {
            var source = Path.Combine(AppContext.BaseDirectory, "security-profile-Типовой профиль.json");
            var document = await new ProfileService(service).ExportAsync(new AdminContext(Cluster: ConsoleFixture.ClusterId), "Типовой профиль");
            await ProfileDocument.SaveAsync(document, source, true);
            var dialog = new ImportDialog(main, new(service), new(Cluster: ConsoleFixture.ClusterId), source, document, "Типовой профиль");
            var opened = dialog.ShowAsync();
            dialog.Body.Children.OfType<TextBox>().Skip(1).First().Text = source;
            _ = opened;
        }
        await closed.Task;
    }
}

