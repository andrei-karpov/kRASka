using System.Data;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class NativeJsonUiChecks
{
    public static async Task RunAsync(MainWindow main, string root, string rac, Action<bool, string> check)
    {
        // Только агент 2540 через RAS, запущенный тестовым окном на 2546.
        var settings = new ConnectionSettings { RacPath = rac, Endpoint = "127.0.0.1:2546", AgentEndpoint = "127.0.0.1:2540" };
        var transport = new RacTransport(settings); var caps = await CapabilityProvider.DiscoverAsync(transport);
        var admin = new AdministrationService(transport, caps, settings); var clusters = await admin.ListAsync(Sections.Clusters, new());
        if (clusters.Count != 1 || clusters[0].Get("port") != "2541") throw new Exception("Native JSON UI test requires the isolated cluster.");
        var context = new AdminContext(Cluster: clusters[0].Get("cluster")); var profiles = new ProfileService(admin);
        var name = "UiJson_" + Guid.NewGuid().ToString("N")[..10]; var recreated = name + "_FromFile";
        var expected = ProfileDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "tests", "RasConsole.Tests", "Fixtures", "profile-full.json")));
        var exportPath = Path.Combine(root, "artifacts", "integration", name + ".json");
        var originalDialogs = main.FileDialogs;
        main.FileDialogs = new TestFileDialogs(_ => exportPath);
        async Task Until(Func<bool> ready)
        {
            var until = DateTime.UtcNow.AddSeconds(40);
            while (!ready()) { if (DateTime.UtcNow >= until) throw new TimeoutException("JSON UI action did not finish: " + main.Status.Text); await Task.Delay(20); }
        }
        async Task Import(bool update, string target)
        {
            main.ImportButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => main.Dialogs.Children.OfType<ImportDialog>().Any());
            var dialog = main.Dialogs.Children.OfType<ImportDialog>().Single();
            dialog.Body.Children.OfType<TextBox>().First().Text = target;
            dialog.Body.Children.OfType<CheckBox>().Single().IsChecked = update;
            dialog.Actions.Children.OfType<Button>().First(b => b.Content?.ToString() == "Проверить изменения").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => dialog.Submit.IsEnabled || dialog.Error.Text.Length > 0);
            if (dialog.Error.Text.Length > 0) throw new Exception(dialog.Error.Text);
            dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !main.Dialogs.Children.Contains(dialog) || dialog.Error.Text.Length > 0);
            if (dialog.Error.Text.Length > 0) throw new Exception(dialog.Error.Text);
        }
        try
        {
            await profiles.ApplyAsync(await profiles.PlanAsync(context, name, false, expected), null);
            var serverRoot = (TreeViewItem)main.Navigation.Items[0]; var agent = serverRoot.Items.OfType<TreeViewItem>().Single(n => n.ToolTip?.ToString()?.Contains("127.0.0.1:2546", StringComparison.Ordinal) == true); var clusterFolder = (TreeViewItem)agent.Items[0]; var cluster = (TreeViewItem)clusterFolder.Items[0];
            cluster.IsExpanded = true;
            var folder = cluster.Items.OfType<TreeViewItem>().Single(n => ConsolePresentation.HeaderText(n) == "Профили безопасности"); folder.IsSelected = true;
            await Until(() => main.Records.Items.OfType<DataRowView>().Any(row => row.Row.Table.Columns.Contains("name") && row["name"].ToString() == name));
            main.Records.SelectedItem = main.Records.Items.OfType<DataRowView>().Single(row => row["name"].ToString() == name);
            main.ExportButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => File.Exists(exportPath) && main.Status.Text.StartsWith("Сохранён профиль", StringComparison.Ordinal));
            check(JsonNode.DeepEquals(expected, ProfileDocument.Parse(await File.ReadAllTextAsync(exportPath))), "native export menu saves complete profile JSON to disk");
            await admin.ExecuteAsync("profile update", context, new Dictionary<string, string> { ["name"] = name, ["descr"] = "Changed after export" });
            await Import(true, name);
            check(JsonNode.DeepEquals(expected, await profiles.ExportAsync(context, name)), "native import dialog restores an existing profile from its saved JSON");
            await Import(false, recreated);
            check(JsonNode.DeepEquals(expected, await profiles.ExportAsync(context, recreated)), "native import dialog creates a new profile from the saved JSON");
        }
        finally
        {
            main.FileDialogs = originalDialogs;
            main.Dialogs.CloseAll();
            foreach (var target in new[] { name, recreated })
            {
                var existing = (await admin.ListAsync(Sections.Profiles, context)).FirstOrDefault(r => r.Get("name") == target);
                if (existing is not null) await admin.DeleteAsync(Sections.Profiles, context, existing);
            }
        }
    }
}

