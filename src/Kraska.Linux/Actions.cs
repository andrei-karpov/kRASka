using System.Data;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task EditRecord(bool creating, bool physical = false)
    {
        if (Service is not { } service || current?.Section is not { } section) return;
        var node = current; var context = node.Context; RacRecord? original = creating ? null : Selected(); if (!creating && original is null) return;
        var database = section == Sections.Infobases && original is not null;
        if (original is not null && !database) original = await service.ReadAsync(section, context, original);
        var command = creating ? section.CreateCommand : section.UpdateCommand;
        IEnumerable<RasConsole.Core.Platform.OptionSpec> options = command is not null ? service.Capabilities.OptionsFor(command).Values : [];
        var editor = new RecordEditor(options, original, section.Key, preferences.Variables, context);
        var feedback = Ui.Text("", true); var panel = new StackPanel { Children = { editor, feedback } };
        var preview = Ui.Input(); preview.IsReadOnly = true; preview.AcceptsReturn = true; preview.MinHeight = 80;
        editor.Children.Add(new Expander { Header = "Команда RAC", Content = new StackPanel { Children = { Ui.Button("Показать", () => { try { preview.Text = service.PreviewSave(section, context, original, editor.Values()); } catch (Exception ex) { preview.Text = ex.Message; } return Task.CompletedTask; }), preview } } });
        if (command is null) { editor.IsEnabled = false; panel.Children.Insert(0, Ui.Text(JsonSerializer.Serialize(original, new JsonSerializerOptions { WriteIndented = true }))); }
        string? confirmation = null; Button submit = null!; Func<Task>? saveAuthentication = null;
        submit = Ui.Button("Сохранить", async () =>
        {
            if (writing) return;
            try
            {
                var values = editor.Values();
                var fingerprint = JsonSerializer.Serialize(values);
                if (confirmation != fingerprint) { feedback.Text = (physical ? "Будет создана физическая база СУБД. " : "") + service.PreviewSave(section, context, original, values) + "\nПовторное нажатие «Применить» выполнит запись."; confirmation = fingerprint; return; }
                writing = true; panel.IsEnabled = submit.IsEnabled = false;
                if (saveAuthentication is not null) await saveAuthentication();
                if (physical) await service.CreatePhysicalInfobaseAsync(context, values); else await service.SaveAsync(section, context, original, values);
                writing = false; HideCard(true); await Refresh();
            }
            catch (Exception ex) { feedback.Text = ex.Message; confirmation = null; }
            finally { writing = false; panel.IsEnabled = submit.IsEnabled = true; }
        });
        submit.Content = "Применить"; submit.IsVisible = command is not null;
        if (database)
        {
            panel.Children.Remove(editor);
            var id = original!.Get("infobase"); var saved = vault.Find(node.ServerId, context.Cluster!, id);
            var credentials = new CredentialFields(this, "Администратор информационной базы", saved?.UserName ?? "", saved?.Password ?? "", allowKey: false);
            var persist = new CheckBox { Content = "Сохранять пароли", IsChecked = saved?.SavePasswords == true };
            saveAuthentication = async () => { var value = credentials.Read(); await vault.SaveBaseAsync(node.ServerId, context.Cluster!, id, value.User, value.Password, persist.IsChecked == true); await SavePreferences(); };
            var authStatus = Ui.Text("", true); var properties = new TabItem { Header = "Свойства", Content = editor, IsEnabled = false }; var auth = new TabItem { Header = "Авторизация" };
            var tabs = new TabControl { ItemsSource = new[] { properties, auth }, SelectedItem = auth };
            submit.IsEnabled = false; Button read = null!;
            async Task Load(bool apply)
            {
                read.IsEnabled = credentials.IsEnabled = persist.IsEnabled = false; authStatus.Text = "Чтение свойств…";
                try
                {
                    if (apply) await saveAuthentication();
                    original = await service.ReadAsync(section, context, original!); editor.Reload(original); properties.IsEnabled = true; submit.IsEnabled = true; tabs.SelectedItem = properties; authStatus.Text = "Свойства прочитаны";
                }
                catch (Exception ex) { properties.IsEnabled = submit.IsEnabled = false; tabs.SelectedItem = auth; authStatus.Text = ex.Message; }
                finally { read.IsEnabled = credentials.IsEnabled = persist.IsEnabled = true; }
            }
            read = Ui.Button("Прочитать свойства", async () => await Load(true));
            auth.Content = new StackPanel { Spacing = 12, Children = { credentials, persist, read, authStatus } }; panel.Children.Clear(); panel.Children.Add(tabs); panel.Children.Add(feedback);
            var show = ShowCard("Информационная база: " + original.DisplayName, panel, submit); await Load(false); await show;
        }
        else await ShowCard((creating ? physical ? "Создать физическую базу" : "Создать" : "Свойства") + " · " + section.Title, panel, submit);
    }
    private IReadOnlyList<RacRecord> SelectedRows() => current?.Record is { } record ? [record] : grid.SelectedItems.OfType<RacRecord>().ToArray();
    private async Task DeleteRecords()
    {
        if (Service is not { } service || current?.Section is not { } section || section.DeleteCommand is null) return;
        var rows = SelectedRows(); var context = current.Context;
        if (section.Mode is not "session" and not "connection") { var originals = new List<RacRecord>(); foreach (var row in rows) originals.Add(await service.ReadAsync(section, context, row)); rows = originals; }
        if (rows.Count == 0 || !await Confirm("Выполнить «" + section.DeleteCommand + "» для " + rows.Count + " записей?" + (section == Sections.Infobases ? " Данные СУБД сохраняются." : ""), "Выполнить")) return;
        writing = true;
        try
        {
            if (section.Mode is "session" or "connection") { var result = await BatchOperations.DeleteAsync(service, section, context, rows, progress: new Progress<string>(s => status.Text = s)); writing = false; await Results(result); }
            else { foreach (var row in rows) await service.DeleteAsync(section, context, row); }
        }
        finally { writing = false; await Refresh(); }
    }
    private async Task ExportProfile()
    {
        if (Service is not { } service || current is null || Selected() is not { } row) return;
        var document = await new ProfileService(service).ExportAsync(current.Context, row.Get("name"));
        if (await Ui.Pick(this, true, "Сохранить профиль", "json", row.Get("name") + ".json") is not { } path) return;
        await ProfileDocument.SaveAsync(document, path, true); status.Text = "Профиль сохранён: " + path;
    }
    private async Task ImportProfile()
    {
        if (Service is not { } service || current is null || await Ui.Pick(this, false, "Загрузить профиль", "json") is not { } path) return;
        var context = current.Context; var document = ProfileDocument.Parse(await File.ReadAllTextAsync(path)); var profiles = new ProfileService(service);
        var name = Ui.Input(Selected()?.Get("name") ?? Path.GetFileNameWithoutExtension(path)); var update = new CheckBox { Content = "Обновить существующий профиль", IsChecked = Selected() is not null };
        var summary = Ui.Input(); summary.AcceptsReturn = true; summary.IsReadOnly = true; summary.MinHeight = 210;
        var body = new StackPanel { Spacing = 10, Children = { Ui.Field("Имя профиля", name), update, summary } }; ImportPlan? plan = null; var error = Ui.Text("", true); body.Children.Add(error); Button apply = null!;
        void Invalidate() { plan = null; apply.IsEnabled = false; } name.TextChanged += (_, _) => Invalidate(); update.IsCheckedChanged += (_, _) => Invalidate();
        var inspect = Ui.Button("Проверить изменения", async () => { try { plan = await profiles.PlanAsync(context, name.Text ?? "", update.IsChecked == true, document); summary.Text = plan.Summary + "\n\n" + string.Join("\n", plan.Changes.Select(c => c.Kind + ": " + c.Key + " · " + (c.After is null ? "удалить" : c.Before is null ? "добавить" : "изменить"))); apply.IsEnabled = !plan.NoChanges; error.Text = ""; } catch (Exception ex) { Invalidate(); error.Text = ex.Message; } });
        apply = Ui.Button("Применить", async () =>
        {
            if (plan is null) return; string? backup = null;
            if (plan.Update) { backup = await Ui.Pick(this, true, "Резервная копия перед импортом", "json", plan.Name + "-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"); if (backup is null) return; }
            writing = true; body.IsEnabled = apply.IsEnabled = inspect.IsEnabled = false;
            try { status.Text = await profiles.ApplyAsync(plan, backup, path, new Progress<string>(s => error.Text = s)); writing = false; HideCard(true); await Refresh(); }
            catch (Exception ex) { error.Text = ex.Message; plan = null; }
            finally { writing = false; body.IsEnabled = inspect.IsEnabled = true; }
        }); apply.IsEnabled = false; await ShowCard("Импорт профиля безопасности", body, inspect, apply);
    }
    private async Task Results(IReadOnlyList<BatchResult> rows)
    { await TextCard("Результат операции", string.Join("\n", rows.Select(r => r.Key + " · " + r.Outcome + " · " + r.Message))); }
    private async Task TextCard(string title, string text)
    { var box = Ui.Input(text); box.IsReadOnly = true; box.AcceptsReturn = true; box.MinHeight = 280; await ShowCard(title, box); }
}
