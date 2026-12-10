using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private partial async Task RunStartupMode()
    {
        string? Argument(string name) { var index = Array.IndexOf(arguments, name); return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null; }
#if DEBUG
        if (Argument("--servers-output") is { } serverOutput) { await CheckServers(serverOutput); return; }
        if (Argument("--counters-output") is { } counterOutput) { await CheckCounters(counterOutput, Argument("--fixtures")!); return; }
        if (Argument("--properties-output") is { } propertyOutput) { await CheckProperties(propertyOutput, Argument("--fixtures")!); return; }
#endif
        if (Argument("--smoke-output") is not { } output) return;
        if (int.TryParse(Argument("--width"), out var width)) Width = Math.Max(1000, width);
        if (int.TryParse(Argument("--height"), out var height)) Height = Math.Max(620, height);
        Directory.CreateDirectory(output); var checks = new Dictionary<string, object>();
        try
        {
            await Task.Delay(300); SaveImage("main.png"); checks["nativeLinux"] = OperatingSystem.IsLinux(); checks["window"] = Title!; checks["passwordsDefaultOff"] = !new ConnectionBookmark().SavePasswords;
            if (Argument("--rac") is { } rac)
            {
                var server = new ConnectionBookmark { Name = "Локальный кластер", Settings = new() { RacPath = rac, Endpoint = Argument("--endpoint") ?? "localhost:2545" } };
                preferences.Connections.Add(server); await ConnectServer(server, server.Settings, s => status.Text = s);
                checks["serverConnectedState"] = records.Single(r=>r.Get("server-id")==server.Id).Get("state")=="Подключён";
                if(checks["serverConnectedState"] is not true) throw new InvalidOperationException("Completed connection remained pending in the server list.");
                var service = connections[server.Id].Service; checks["commands"] = service.Capabilities.Commands.Count;
                var clusters = await service.ListAsync(Sections.Clusters, new()); checks["clusters"] = clusters.Count;
                var list = roots[0].Children.Single(n => n.ServerId == server.Id).Children[0]; tree.SelectedItem = list; await Refresh();
                if (list.Children.FirstOrDefault() is { } cluster)
                {
                    tree.SelectedItem = cluster.Children.First(n => n.Section == Sections.Infobases); await Refresh();
                    checks["infobases"] = records.Count; await Task.Delay(200); checks["cellsRendered"] = records.Count == 0 || grid.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == records[0].Get("name")); SaveImage("cluster.png");
                    if (records.Count > 0)
                    {
                        grid.SelectedItem = VisibleRows()[0]; var properties = EditRecord(false); await Task.Delay(500); checks["infobaseCardVisible"] = overlay.IsVisible; SaveImage("infobase.png");
                        if (arguments.Contains("--exercise-auth"))
                        {
                            var fields = overlay.GetVisualDescendants().OfType<CredentialFields>().Single(); fields.Mode.SelectedIndex = 1; fields.User.Text = "BaseAdmin"; fields.Secret.Text = "gui-test-password";
                            var read = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Прочитать свойства"); read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            var submit = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Применить"); for (var n = 0; n < 100 && !submit.IsEnabled; n++) await Task.Delay(50);
                            checks["authReadSucceeded"] = submit.IsEnabled; if (!submit.IsEnabled) throw new InvalidOperationException("Infobase properties remained disabled after authentication");
                            SaveImage("infobase-properties.png"); var description = overlay.GetVisualDescendants().OfType<RecordEditor>().Single().GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "Чтение разрешено"); description.Text = "Изменено";
                            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            for (var n = 0; n < 100 && overlay.IsVisible; n++) await Task.Delay(50); checks["propertiesSaved"] = !overlay.IsVisible; if (overlay.IsVisible) { SaveImage("save-error.png"); throw new InvalidOperationException("Infobase properties did not save: " + string.Join(" | ", overlay.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text))); }
                        }
                        HideCard(); await properties;
                    }
                    if (Argument("--profile") is { } profileName)
                    {
                        var profileService = new RasConsole.Core.Profiles.ProfileService(service); var context = new AdminContext(Cluster: clusters[0].Get("cluster"));
                        var document = await profileService.ExportAsync(context, profileName); var file = Path.Combine(output, "profile.json"); await RasConsole.Core.Profiles.ProfileDocument.SaveAsync(document, file, true);
                        var parsed = RasConsole.Core.Profiles.ProfileDocument.Parse(await File.ReadAllTextAsync(file)); var plan = await profileService.PlanAsync(context, profileName, true, parsed); checks["profileRoundTripNoChanges"] = plan.NoChanges;
                    }
                }
            }
            var showing = ServerEditor(preferences.Connections.FirstOrDefault()); await Task.Delay(200); SaveImage("connection.png"); checks["connectionCardVisible"] = overlay.IsVisible; HideCard(); await showing;
            checks["passed"] = true;
        }
        catch (Exception ex) { checks["passed"] = false; checks["error"] = ex.ToString(); }
        await File.WriteAllTextAsync(Path.Combine(output, "result.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true })); Close();
        void SaveImage(string name) { var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96)); bitmap.Render(this); bitmap.Save(Path.Combine(output, name)); }
    }
}
