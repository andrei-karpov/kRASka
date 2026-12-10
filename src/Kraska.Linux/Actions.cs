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
        var command = creating ? section.CreateCommand : section.UpdateCommand;
        var options = command is not null ? service.Capabilities.OptionsFor(command).Values.AsEnumerable() : PropertySchema.ReadOnly(original!);
        var editor = new RecordEditor(options, original, section.Key, preferences.Variables, context, readOnly: command is null, kind: section.ListCommand.StartsWith("profile acl ") ? "acl" : section.Mode);
        var feedback = Ui.Text("", true); var panel = new StackPanel { Spacing = 12 };
        var content = new Grid(); content.Children.Add(editor); panel.Children.Add(content);
        var waiting = new StackPanel { Spacing = 12, Margin = new(0, 16), IsVisible = false };
        var progress = new ProgressBar { IsIndeterminate = true, Width = 160, Height = 4, HorizontalAlignment = HorizontalAlignment.Center };
        var loadingText = Ui.Text("Чтение свойств…"); loadingText.HorizontalAlignment = HorizontalAlignment.Center; waiting.Children.Add(progress); waiting.Children.Add(loadingText); panel.Children.Add(waiting); panel.Children.Add(feedback);
        var preview = Ui.Input(); preview.IsReadOnly = true; preview.AcceptsReturn = true; preview.MinHeight = 80;
        if (command is not null) editor.Children.Add(new Expander { Header = "Команда RAC", Content = new StackPanel { Children = { Ui.Button("Показать", () => { try { preview.Text = service.PreviewSave(section, context, original, editor.Values()); } catch (Exception ex) { preview.Text = ex.Message; } return Task.CompletedTask; }), preview } } });
        using var lifetime = new CancellationTokenSource(); void CancelRead() => lifetime.Cancel(); CardClosed += CancelRead;
        bool loading = false; Task running = Task.CompletedTask; string? confirmation = null; Func<Task>? saveAuthentication = null;
        TabControl? tabs = null; TabItem? properties = null, auth = null; CredentialFields? credentials = null; CheckBox? persist = null; Button read = null!, submit = null!;
        void Busy(bool value, string text = "Чтение свойств…") { content.IsEnabled = !value; content.Opacity = value ? .25 : 1; waiting.IsVisible = value; loadingText.Text = text; if (value) submit.IsEnabled = false; }
        async Task Load(bool apply)
        {
            if (loading || lifetime.IsCancellationRequested) return; loading = true; read.IsEnabled = false; feedback.Text = ""; Busy(true); await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            try
            {
                if (apply && saveAuthentication is not null) await saveAuthentication();
                original = await service.ReadAsync(section, context, original!, lifetime.Token); lifetime.Token.ThrowIfCancellationRequested();
                if(command is null) { editor=new RecordEditor(PropertySchema.ReadOnly(original),original,section.Key,preferences.Variables,context,readOnly:true,kind:section.Mode);content.Children.Clear();content.Children.Add(editor); } else editor.Reload(original);
                submit.IsEnabled = command is not null; if (properties is not null) { properties.IsEnabled = true; tabs!.SelectedItem = properties; } node.Restrictions?.Load(original); read.IsVisible = database;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { feedback.Text = ex.Message; read.IsVisible = true; if (auth is not null) { properties!.IsEnabled = false; tabs!.SelectedItem = auth; } }
            finally { loading = false; read.IsEnabled = true; Busy(false); }
        }
        Task StartRead(bool apply) { running = Load(apply); return running; }
        read = Ui.Button(database ? "Прочитать свойства" : "Повторить чтение", () => StartRead(database)); read.IsVisible = database;
        submit = Ui.Button("Применить", async () =>
        {
            if (writing || loading) return;
            try
            {
                var values = editor.Values(); var fingerprint = JsonSerializer.Serialize(values);
                if (physical && confirmation != fingerprint) { feedback.Text = "Будет создана физическая база СУБД. Повторное нажатие «Применить» выполнит запись."; confirmation = fingerprint; return; }
                writing = true; Busy(true, "Сохранение изменений…"); read.IsEnabled = false;
                if (saveAuthentication is not null) await saveAuthentication();
                if (physical) await service.CreatePhysicalInfobaseAsync(context, values); else await service.SaveAsync(section, context, original, values);
                writing = false; HideCard(true); await Refresh();
            }
            catch (Exception ex) { feedback.Text = ex.Message + "\nПеред повторной записью перечитайте свойства объекта."; confirmation = null; read.IsVisible = !creating; }
            finally { writing = false; read.IsEnabled = true; Busy(false); }
        });
        submit.IsVisible = command is not null; submit.IsEnabled = creating;
        if (database)
        {
            var id = original!.Get("infobase"); var saved = vault.Find(node.ServerId, context.Cluster!, id);
            credentials = new CredentialFields(this, "Администратор информационной базы", saved?.UserName ?? "", saved?.Password ?? "", allowKey: false);
            persist = new CheckBox { Content = "Сохранять пароли", IsChecked = saved?.SavePasswords == true };
            saveAuthentication = async () => { var value = credentials.Read(); await vault.SaveBaseAsync(node.ServerId, context.Cluster!, id, value.User, value.Password, persist.IsChecked == true); await SavePreferences(); };
            properties = new TabItem { Header = "Свойства", Content = editor, IsEnabled = false }; auth = new TabItem { Header = "Авторизация", Content = new StackPanel { Spacing = 12, Children = { credentials, persist, read } } };
            content.Children.Clear(); tabs = new TabControl { ItemsSource = new[] { properties, auth }, SelectedItem = auth }; content.Children.Add(tabs);
        }
        try
        {
            var shown = database ? ShowCard("Информационная база: " + original!.DisplayName, panel, submit) : ShowCard((creating ? physical ? "Создать физическую базу" : "Создать" : "Свойства") + " · " + section.Title, panel, read, submit);
            if (!creating) _ = StartRead(false); await shown; lifetime.Cancel(); await running;
        }
        finally { CardClosed -= CancelRead; }
    }
    private IReadOnlyList<RacRecord> SelectedGridRows() => grid.SelectedItems.OfType<RacRecord>().ToArray();
    private IReadOnlyList<RacRecord> SelectedRows() => current?.Record is { } record ? [record] : SelectedGridRows();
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
            else
            {
                foreach (var row in rows) await service.DeleteAsync(section, context, row);
                if (section == Sections.Counters && current?.Record is not null)
                {
                    Nav? Parent(Nav root) => root.Children.Contains(current) ? root : root.Children.Select(Parent).FirstOrDefault(n=>n is not null);
                    if (roots.Select(Parent).FirstOrDefault(n=>n is not null) is { } parent) tree.SelectedItem = parent;
                }
            }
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
