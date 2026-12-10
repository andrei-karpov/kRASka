using System.Data;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Styling;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task Tools()
    {
        Func<Task>? next = null; var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string caption, Func<Task> action, bool enabled = true) { var button = Ui.Button(caption, () => { next = action; HideCard(true); return Task.CompletedTask; }); button.IsEnabled = enabled; button.Margin = new(0, 0, 8, 8); panel.Children.Add(button); }
        Add("Экспорт списка", ExportRows, records.Count > 0); Add("Колонки", Columns, columns.Length > 0); Add("Фильтр сеансов", () => SessionSettings(false), current?.Section?.Mode == "session"); Add("Очистка сеансов", () => SessionSettings(true), current?.Context.Cluster is not null && Service?.Capabilities.Supports("session terminate") == true);
        Add("Создать физическую базу", () => EditRecord(true, true), current?.Section == Sections.Infobases && Service?.Capabilities.Supports("infobase create") == true);
        Add("Команда RAC", Command, Service is not null); Add("Переменные", Variables); Add("Журнал", Journal); Add("Настройки", Settings); Add("Обновления", Updates);
        Add("Остановить расписание", () => { schedule = null; status.Text = "Расписание остановлено"; return Task.CompletedTask; }, schedule is not null);
        await ShowCard("Инструменты", panel); if (next is not null) await next();
    }
    private IReadOnlyList<RacRecord> VisibleRows() => grid.ItemsSource?.Cast<RacRecord>().ToArray() ?? [];
    private async Task ExportRows()
    {
        var format = new ComboBox { ItemsSource = new[] { "xlsx", "csv", "json", "jsonl" }, SelectedIndex = 0 }; var selected = new CheckBox { Content = "Только выбранные строки", IsChecked = grid.SelectedItems.Count > 0 };
        var body = new StackPanel { Spacing = 10, Children = { Ui.Field("Формат", format), selected } };
        var save = Ui.Button("Сохранить", async () => { try { var ext = format.SelectedItem!.ToString()!; if (await Ui.Pick(this, true, "Экспорт списка", ext, "export." + ext) is not { } path) return; var rows = selected.IsChecked == true ? SelectedGridRows() : VisibleRows(); await RecordExport.SaveAsync(path, rows, grid.Columns.Where(c => c.IsVisible).Select(c => columns[grid.Columns.IndexOf(c)]).ToArray(), Ui.Label); HideCard(true); status.Text = "Сохранено: " + path; } catch (Exception ex) { status.Text = ex.Message; } });
        await ShowCard("Экспорт списка", body, save);
    }
    private string GridKey => ShowingCounterValues ? Sections.CounterValues.ListCommand : current?.Section?.ListCommand ?? "servers";
    private async Task Columns()
    {
        var controls = grid.Columns.Select(c => new CheckBox { Content = c.Header, IsChecked = c.IsVisible, Margin = new(0, 4) }).ToArray(); var body = new StackPanel(); foreach (var box in controls) body.Children.Add(box);
        var save = Ui.Button("Сохранить", async () => { var state = preferences.Grids.GetValueOrDefault(GridKey) ?? new GridPreferences(); state.Hidden.Clear(); state.Order.Clear(); state.Widths.Clear(); state.Stretch.Clear(); for (var i = 0; i < columns.Length; i++) { grid.Columns[i].IsVisible = controls[i].IsChecked == true; if (!grid.Columns[i].IsVisible) state.Hidden.Add(columns[i]); state.Order.Add(columns[i]); state.Widths[columns[i]] = grid.Columns[i].ActualWidth; if(grid.Columns[i].Width.IsStar)state.Stretch.Add(columns[i]); } preferences.Grids[GridKey] = state; await SavePreferences(); HideCard(true); });
        await ShowCard("Видимые колонки", body, save);
    }
    private async Task SessionSettings(bool cleanup)
    {
        var criteria = sessionFilter; var database = Ui.Input(criteria.Base); var user = Ui.Input(criteria.User); var app = Ui.Input(criteria.App); var state = new ComboBox { ItemsSource = new[] { "Все", "Активные", "Спящие", "Выполняющие вызов" }, SelectedIndex = Array.IndexOf(new[] { "all", "active", "sleeping", "long" }, criteria.State) };
        var call = Ui.Input(criteria.MinCurrentCallSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)); var sleep = Ui.Input(criteria.MinSleepMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var excludedUsers = Ui.Input(criteria.ExcludedUsers); var excludedBases = Ui.Input(criteria.ExcludedBases); var excludedApps = Ui.Input(criteria.ExcludedApps);
        var dry = new CheckBox { Content = "Dry-Run · команды завершения не выполняются", IsChecked = true };
        var periodic = new CheckBox { Content = "Повторять по расписанию" }; var minutes = Ui.Input("15"); var daily = Ui.Input(); daily.Watermark = "ЧЧ:ММ или пусто";
        var body = new StackPanel { Children = { Ui.Pair(Ui.Field("База · имя или UUID", database), Ui.Field("Пользователь", user)), Ui.Pair(Ui.Field("Приложение", app), Ui.Field("Состояние", state)), Ui.Pair(Ui.Field("Текущий вызов · от секунд", call), Ui.Field("Сон · от минут", sleep)), Ui.Field("Исключить пользователей · через запятую", excludedUsers), Ui.Pair(Ui.Field("Исключить базы", excludedBases), Ui.Field("Исключить приложения", excludedApps)) } };
        if (cleanup) { body.Children.Add(dry); body.Children.Add(periodic); body.Children.Add(Ui.Pair(Ui.Field("Интервал · минуты", minutes), Ui.Field("Ежедневно · местное время", daily))); }
        var feedback = Ui.Text("", true); body.Children.Add(feedback);
        SessionCriteria Read() { if (!decimal.TryParse(call.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) || seconds < 0 || !decimal.TryParse(sleep.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var min) || min < 0) throw new ArgumentException("Пороги должны быть неотрицательными числами."); return new(database.Text ?? "", user.Text ?? "", app.Text ?? "", new[] { "all", "active", "sleeping", "long" }[state.SelectedIndex], seconds, min, excludedUsers.Text ?? "", excludedBases.Text ?? "", excludedApps.Text ?? ""); }
        string? confirmation = null;
        var apply = Ui.Button(cleanup ? "Проверить / выполнить" : "Применить", async () =>
        {
            try
            {
                var rule = Read(); if (!cleanup) { sessionFilter = rule; HideCard(true); BindRecords(); return; }
                if (!rule.Active) throw new ArgumentException("Задайте условия очистки.");
                var fingerprint = JsonSerializer.Serialize(new { rule, schedule = periodic.IsChecked, interval = minutes.Text, at = daily.Text });
                if (confirmation != fingerprint && dry.IsChecked != true) { feedback.Text = "Будут завершены соответствующие условиям сеансы. Повторите нажатие для подтверждения."; confirmation = fingerprint; return; }
                if (current is null || Service is not { } service) return; var context = current.Context with { Infobase = current.Context.Infobase }; var serverId = current.ServerId;
                if (periodic.IsChecked == true)
                {
                    if (!int.TryParse(minutes.Text, out var interval) || interval < 1) throw new ArgumentException("Интервал должен быть не меньше минуты.");
                    TimeSpan? at = string.IsNullOrWhiteSpace(daily.Text) ? null : TimeSpan.TryParseExact(daily.Text, "hh\\:mm", null, out var time) ? time : throw new ArgumentException("Время: ЧЧ:ММ.");
                    schedule = (serverId, context, rule, dry.IsChecked == true, interval, at, NextRun(interval, at)); HideCard(true); status.Text = "Расписание: " + schedule.Value.Next; return;
                }
                HideCard(true); var result = await Cleanup(service, context, rule, dry.IsChecked == true); await Results(result); await Refresh();
            }
            catch (Exception ex) { feedback.Text = ex.Message; }
        }); await ShowCard(cleanup ? "Очистка сеансов" : "Фильтр сеансов", body, apply);
    }
    private static DateTime NextRun(int minutes, TimeSpan? daily) { if (daily is null) return DateTime.Now.AddMinutes(minutes); var next = DateTime.Today + daily.Value; return next <= DateTime.Now ? next.AddDays(1) : next; }
    private async Task<IReadOnlyList<BatchResult>> Cleanup(AdministrationService service, AdminContext context, SessionCriteria rule, bool dry)
    {
        writing = true;
        try { var section = Sections.ClusterSections.Single(s => s.Mode == "session"); if (service.Transport is ReadCacheTransport cache) cache.Invalidate(); var bases = await service.ListAsync(Sections.Infobases, context with { Infobase = null }); string BaseName(RacRecord r) => bases.FirstOrDefault(b => b.Get("infobase") == r.Get("infobase"))?.Get("name") ?? ""; var rows = (await service.ListAsync(section, context)).Where(r => rule.Matches(r, BaseName(r))).ToArray(); return await BatchOperations.DeleteAsync(service, section, context, rows, dry, new Progress<string>(s => status.Text = s), guard: r => rule.Matches(r, BaseName(r))); }
        finally { writing = false; }
    }
    private async Task RunSchedule()
    {
        if (schedule is not { } rule) return;
        if (!connections.TryGetValue(rule.Server, out var runtime)) { schedule = null; return; }
        schedule = rule with { Next = NextRun(rule.Minutes, rule.Daily) };
        try { var results = await Cleanup(runtime.Service, rule.Context, rule.Criteria, rule.DryRun); status.Text = "Очистка: " + results.Count + " · " + (rule.DryRun ? "Dry-Run" : "выполнено"); if (results.Any(r => r.Outcome is "Ошибка" or "Неопределённо")) { schedule = null; status.Text += " · расписание остановлено"; } }
        catch (Exception ex) { schedule = null; status.Text = "Расписание остановлено: " + ex.Message; }
    }
    private async Task Command()
    {
        if (Service is not { } service || current is null) return; var context = current.Context with { Profile = current.Context.Profile ?? (current.Section == Sections.Profiles ? Selected()?.Get("name") : null) };
        var command = new ComboBox { ItemsSource = service.Capabilities.Commands.Keys.Order().ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch }; var fields = new StackPanel(); var output = Ui.Input(); output.IsReadOnly = true; output.AcceptsReturn = true; output.MinHeight = 120; RecordEditor? editor = null; string? confirmed = null;
        command.SelectionChanged += (_, _) => { fields.Children.Clear(); confirmed = null; if (command.SelectedItem is string selected) { editor = new(service.Capabilities.OptionsFor(selected).Values, null, "", preferences.Variables, context); fields.Children.Add(editor); } };
        Button run = null!; run = Ui.Button("Выполнить", async () => { if (writing) return; if (command.SelectedItem is not string selected || editor is null) return; try { var values = editor.Values(); var preview = service.Preview(selected, context, values); var readOnly = CommandTools.Read(selected.Split(' ')); var fingerprint = selected + JsonSerializer.Serialize(values); if (!readOnly && confirmed != fingerprint) { confirmed = fingerprint; output.Text = preview + "\nПовторите нажатие для выполнения."; return; } writing = true; run.IsEnabled = command.IsEnabled = fields.IsEnabled = false; output.Text = await service.ExecuteAsync(selected, context, values); confirmed = null; } catch (Exception ex) { output.Text = ex.Message; confirmed = null; } finally { writing = false; run.IsEnabled = command.IsEnabled = fields.IsEnabled = true; } });
        await ShowCard("Команда RAC", new StackPanel { Children = { command, fields, output } }, run);
    }
    private async Task Variables()
    {
        var input = Ui.Input(string.Join("\n", preferences.Variables.Select(p => p.Key + "=" + p.Value))); input.AcceptsReturn = true; input.MinHeight = 220; var error = Ui.Text("Подстановка ${NAME}. Пароли в переменных не храните.", true);
        var save = Ui.Button("Сохранить", async () => { try { var values = new Dictionary<string, string>(); foreach (var line in (input.Text ?? "").Split('\n').Where(l => l.Trim().Length > 0)) { var pair = line.Split('=', 2); if (pair.Length != 2 || !System.Text.RegularExpressions.Regex.IsMatch(pair[0], "^[A-Za-z_][A-Za-z0-9_]*$")) throw new ArgumentException("Формат: NAME=значение"); values.Add(pair[0], pair[1]); } preferences.Variables = values; await SavePreferences(); HideCard(true); } catch (Exception ex) { error.Text = ex.Message; } }); await ShowCard("Переменные команд", new StackPanel { Spacing = 8, Children = { input, error } }, save);
    }
    private async Task Journal()
    {
        var snapshot = journal.Snapshot(); var input = Ui.Input(string.Join("\n\n", snapshot.Select(e => e.Time.ToLocalTime() + " · " + e.Server + " · " + e.Outcome + " · " + e.Milliseconds + " мс\n" + e.Preview + "\n" + e.Details))); input.AcceptsReturn = true; input.IsReadOnly = true; input.MinHeight = 300;
        var save = Ui.Button("Экспорт JSONL", async () => { if (await Ui.Pick(this, true, "Сохранить журнал", "jsonl", "operations.jsonl") is { } path) await File.WriteAllLinesAsync(path, snapshot.Select(e => JsonSerializer.Serialize(e))); }); await ShowCard("Журнал операций", input, save);
    }
    private async Task Settings()
    {
        var refresh = Ui.Input(preferences.AutoRefreshSeconds.ToString()); var theme = new ComboBox { ItemsSource = new[] { "Тёмная", "Светлая" }, SelectedIndex = Avalonia.Application.Current!.RequestedThemeVariant == ThemeVariant.Light ? 1 : 0 }; var repository = Ui.Input(string.IsNullOrEmpty(preferences.UpdateRepository) ? "andrei-karpov/kRASka" : preferences.UpdateRepository); var error = Ui.Text("", true);
        var save = Ui.Button("Сохранить", async () => { try { if (!int.TryParse(refresh.Text, out var seconds) || seconds < 0) throw new ArgumentException("Интервал: 0 или положительное число секунд."); preferences.AutoRefreshSeconds = seconds; preferences.UpdateRepository = repository.Text?.Trim() ?? ""; var value = theme.SelectedIndex == 1 ? "Light" : "Dark"; Avalonia.Application.Current!.RequestedThemeVariant = value == "Light" ? ThemeVariant.Light : ThemeVariant.Dark; await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), JsonSerializer.Serialize(new ConnectionSettings { Theme = value })); await SavePreferences(); HideCard(true); } catch (Exception ex) { error.Text = ex.Message; } });
        await ShowCard("Настройки", new StackPanel { Children = { Ui.Pair(Ui.Field("Автообновление · секунды, 0 — выключено", refresh), Ui.Field("Тема", theme)), Ui.Field("Репозиторий обновлений", repository), error } }, save);
    }
    private async Task Updates()
    { var update = await ReleaseUpdates.CheckAsync(string.IsNullOrEmpty(preferences.UpdateRepository) ? "andrei-karpov/kRASka" : preferences.UpdateRepository, new Version(1, 10, 1)); if (update is null) { await TextCard("Обновления", "Установлена актуальная версия."); return; } var download = Ui.Button("Скачать", async () => { if (update.Download is null) return; if (await Ui.Pick(this, true, "Скачать обновление", suggested: update.FileName) is { } path) { await ReleaseUpdates.DownloadAsync(update, path); HideCard(true); status.Text = "Сохранено: " + path; } }); await ShowCard("Обновления", Ui.Text("Версия " + update.Version + "\n" + update.Page + "\nЗамените файлы приложения после закрытия, сохранив настройки."), download); }
}
