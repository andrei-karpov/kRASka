using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;

namespace RasConsole.Desktop;

public partial class MainWindow
{
    private sealed record ScheduledCleanup(AdministrationService Service, AdminContext Context, SessionCriteria Criteria, bool DryRun, int Minutes, TimeSpan? Daily, DateTime NextRun, IReadOnlyDictionary<string, string> Bases);
    private ScheduledCleanup? scheduledCleanup;
    private static SectionSpec SessionSection => Sections.ClusterSections.Single(s => s.Mode == "session");
    private AdminContext? ClusterContext() => current is null ? null : current.Context.Cluster is not null ? current.Context : current.Section == Sections.Clusters && current.Object is not null ? new(Cluster: current.Object.Get("cluster")) : null;
    private IReadOnlyDictionary<string, string> CommandVariables(AdminContext context)
    {
        var result = new Dictionary<string, string>(preferences.Variables, StringComparer.Ordinal) { ["cluster"] = context.Cluster ?? "", ["infobase"] = context.Infobase ?? "", ["server"] = context.Server ?? "", ["profile"] = context.Profile ?? "", ["endpoint"] = admin is null ? "" : Address(admin.Settings), ["rac"] = admin?.Settings.RacPath ?? "" };
        return result;
    }
    private async void Variables_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FormDialog(this, "Переменные команд") { Height = 530 };
        dialog.Body.Children.Add(Ui.Text("Одна строка — имя=значение. В полях команд используйте ${имя}. Контекстные имена: cluster, infobase, server, profile, endpoint, rac. Пароли в переменных не сохраняются.", 13, true));
        var text = Ui.Field(dialog.Body, "Переменные", string.Join(Environment.NewLine, preferences.Variables.Select(p => p.Key + "=" + p.Value))); text.AcceptsReturn = true; text.Height = 240; text.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        dialog.Submit.Click += async (_, _) =>
        {
            try
            {
                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var line in text.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
                {
                    var equal = line.IndexOf('='); if (equal < 1) throw new ArgumentException("Укажите имя=значение: " + line);
                    var name = line[..equal].Trim();
                    if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") || CommandTools.Secret(name) || new[] { "cluster", "infobase", "server", "profile", "endpoint", "rac" }.Contains(name)) throw new ArgumentException("Недопустимое или зарезервированное имя: " + name);
                    if (!result.TryAdd(name, line[(equal + 1)..])) throw new ArgumentException("Повторяется переменная: " + name);
                }
                preferences.Variables = result; await SavePreferences(); dialog.Close(true);
            }
            catch (Exception ex) { dialog.Error.Text = ex.Message; }
        };
        await dialog.ShowAsync();
    }
    private async Task RunBatchAsync(AdministrationService service, SectionSpec section, AdminContext context, IReadOnlyList<RacRecord> selected, bool dryRun = false, Func<RacRecord, bool>? guard = null)
    {
        var title = dryRun ? "Проверить выбранные записи" : section.Mode == "session" ? "Завершить выбранные сеансы" : "Отключить выбранные соединения";
        var names = new Dictionary<string, string>();
        try { foreach (var record in await service.ListAsync(Sections.Infobases, context)) names[record.Get("infobase")] = record.Get("name"); } catch { /* UUID остаётся доступен, если список ИБ закрыт правами. */ }
        var dialog = new FormDialog(this, title, dryRun ? "Проверить" : "Выполнить") { Height = 610 };
        dialog.Body.Children.Add(Ui.Text(Address(service.Settings) + " · кластер " + context.Cluster + "\nВыбрано: " + selected.Count, 14));
        dialog.Body.Children.Add(new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, Height = 290, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = string.Join(Environment.NewLine + Environment.NewLine, selected.Select(r => r.Get("user-name") + " · " + names.GetValueOrDefault(r.Get("infobase"), r.Get("infobase")) + " · " + r.Get("host") + " · " + r.Get("app-id") + " · № " + r.Get(section.Mode == "session" ? "session-id" : "conn-id") + "\n" + r.Get(section.Key))) });
        dialog.Body.Children.Add(Ui.Text(dryRun ? "Проверка не выполняет изменяющих команд." : "Действие прервёт работу выбранных подключений. При неопределённом результате оставшаяся часть пакета не запускается.", 12, true));
        IReadOnlyList<BatchResult>? result = null;
        dialog.Submit.Click += async (_, _) =>
        {
            if (writing) return;
            operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); writing = true; dialog.IsBusy = true; dialog.Submit.IsEnabled = dialog.CancelButton.IsEnabled = false; dialog.Body.IsEnabled = false;
            CancelOperationButton.Visibility = Visibility.Visible; UpdateButtons(); SetBusy(true, title);
            var cancel = Ui.Button("Отменить дальнейшие команды", (_, _) => operationCancellation?.Cancel()); dialog.Actions.Children.Insert(0, cancel);
            try { result = await BatchOperations.DeleteAsync(service, section, context, selected, dryRun, new Progress<string>(text => Status.Text = text), operationCancellation.Token, guard); dialog.IsBusy = false; dialog.Close(true); }
            catch (Exception ex) { dialog.Error.Text = ex.Message; }
            finally { writing = false; dialog.IsBusy = false; dialog.Submit.IsEnabled = dialog.CancelButton.IsEnabled = true; dialog.Body.IsEnabled = true; dialog.Actions.Children.Remove(cancel); operationCancellation.Dispose(); operationCancellation = null; CancelOperationButton.Visibility = Visibility.Collapsed; SetBusy(false); UpdateButtons(); }
        };
        if (await dialog.ShowAsync() && result is not null)
        {
            await Refresh();
            await new TextDialog(this, "Результат пакета", FormatBatch(result, selected.Count)).ShowAsync();
        }
    }
    private static string FormatBatch(IReadOnlyList<BatchResult> result, int total) => $"Обработано {result.Count} из {total}. Успешно: {result.Count(r => r.Outcome == "Успешно")}. Проверка: {result.Count(r => r.Outcome == "Проверка")}.\n\n" + string.Join("\n", result.Select(r => r.Key + " · " + r.Outcome + (r.Message.Length > 0 ? " · " + r.Message : "")));
    private async void Cleanup_Click(object sender, RoutedEventArgs e)
    {
        if (admin is null || ClusterContext() is not { } context || writing) return; var service = admin;
        var dialog = new FormDialog(this, "Очистка сеансов", "Запустить") { Height = 740 };
        dialog.Body.Children.Add(Ui.Text(Address(service.Settings) + " · кластер " + context.Cluster, 14));
        var dryRun = new CheckBox { Content = "Dry-Run · только показать кандидатов", IsChecked = true }; dialog.Body.Children.Add(dryRun);
        var readCriteria = BuildCriteriaFields(dialog, new(State: "sleeping", MinSleepMinutes: 90, ExcludedApps: "Designer,BackgroundJob"), true);
        var scheduleFields = new StackPanel { Margin = new(0, 10, 0, 0) };
        var scheduled = new CheckBox { Content = "Включить расписание в открытой консоли" }; scheduleFields.Children.Add(scheduled);
        var minutes = Ui.Field(scheduleFields, "Интервал, минут · либо 0 для времени суток", "15");
        var daily = Ui.Field(scheduleFields, "Ежедневно в HH:mm · при интервале 0", "02:00");
        scheduleFields.Children.Add(Ui.Text("После закрытия приложения расписание прекращается. При запуске оно выключено.", 12, true));
        var scheduleExpander = new Expander { Header = "Расписание · выключено", Content = scheduleFields, Margin = new(0, 12, 0, 0) }; dialog.Body.Children.Add(scheduleExpander);
        void SetActionLabel() { dialog.Submit.Content = scheduled.IsChecked == true ? dryRun.IsChecked == true ? "Включить Dry-Run" : "Включить завершение" : dryRun.IsChecked == true ? "Проверить" : "Завершить сеансы…"; scheduleExpander.Header = scheduled.IsChecked == true ? "Расписание · будет включено после подтверждения" : "Расписание · выключено"; }
        dryRun.Checked += (_, _) => SetActionLabel(); dryRun.Unchecked += (_, _) => SetActionLabel(); scheduled.Checked += (_, _) => SetActionLabel(); scheduled.Unchecked += (_, _) => SetActionLabel(); SetActionLabel();
        if (scheduledCleanup is { } active) dialog.Body.Children.Add(Ui.Button("Остановить расписание: " + Address(active.Service.Settings), (_, _) => { scheduledCleanup = null; Notify("Расписание остановлено."); dialog.Close(); }));
        var preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, Height = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed }; dialog.Body.Children.Add(preview);
        async Task<(SessionCriteria Criteria, IReadOnlyList<RacRecord> Records, Dictionary<string, string> Bases)> Plan()
        {
            var criteria = readCriteria();
            if (criteria.MinCurrentCallSeconds <= 0 && (criteria.State != "sleeping" || criteria.MinSleepMinutes <= 0)) throw new ArgumentException("Укажите положительный порог текущего вызова или сна спящих сеансов.");
            var bases = (await service.ListAsync(Sections.Infobases, context)).ToDictionary(r => r.Get("infobase"), r => r.Get("name"));
            if (service.Transport is ReadCacheTransport cache) cache.Invalidate();
            var records = (await service.ListAsync(SessionSection, context)).Where(r => criteria.Matches(r, bases.GetValueOrDefault(r.Get("infobase"), ""))).ToArray();
            return (criteria, records, bases);
        }
        dialog.Actions.Children.Insert(0, Ui.Button("Показать кандидатов", async (_, _) => { dialog.IsBusy = true; dialog.Actions.IsEnabled = dialog.Body.IsEnabled = false; try { var plan = await Plan(); preview.Text = "Кандидатов: " + plan.Records.Count + "\n" + string.Join("\n", plan.Records.Select(r => r.Get("user-name") + " · " + plan.Bases.GetValueOrDefault(r.Get("infobase"), r.Get("infobase")) + " · " + r.Get("session"))); preview.Visibility = Visibility.Visible; _ = Dispatcher.BeginInvoke(() => preview.BringIntoView()); dialog.Error.Text = ""; } catch (Exception ex) { dialog.Error.Text = ex.Message; } finally { dialog.IsBusy = false; dialog.Actions.IsEnabled = dialog.Body.IsEnabled = true; } }));
        dialog.Submit.Click += async (_, _) =>
        {
            dialog.IsBusy = true; dialog.Actions.IsEnabled = dialog.Body.IsEnabled = false;
            try
            {
                var plan = await Plan();
                if (scheduled.IsChecked == true)
                {
                    if (!int.TryParse(minutes.Text, out var interval) || interval < 0 || interval > 1440) throw new ArgumentException("Интервал: от 1 до 1440 минут, либо 0 для времени суток.");
                    TimeSpan? time = null; if (interval == 0) { if (!TimeSpan.TryParseExact(daily.Text, @"hh\:mm", CultureInfo.InvariantCulture, out var parsed) || parsed.TotalDays >= 1) throw new ArgumentException("Укажите время HH:mm."); time = parsed; }
                    if (!await Ui.ConfirmAsync(this, "Включить " + (dryRun.IsChecked == true ? "проверку" : "завершение сеансов") + " по расписанию?\n" + Address(service.Settings) + " · кластер " + context.Cluster + "\nСейчас кандидатов: " + plan.Records.Count, "Расписание очистки", "Включить")) return;
                    scheduledCleanup = new(service, context, plan.Criteria, dryRun.IsChecked == true, interval, time, NextCleanup(interval, time), plan.Bases);
                    Notify("Расписание включено до закрытия консоли. Следующий запуск: " + scheduledCleanup.NextRun.ToString("g")); dialog.IsBusy = false; dialog.Close(true);
                }
                else { dialog.IsBusy = false; dialog.Close(true); if (plan.Records.Count == 0) Notify("Сеансов, соответствующих правилам, нет."); else await RunBatchAsync(service, SessionSection, context, plan.Records, dryRun.IsChecked == true, r => plan.Criteria.Matches(r, plan.Bases.GetValueOrDefault(r.Get("infobase"), ""))); }
            }
            catch (Exception ex) { dialog.Error.Text = ex.Message; }
            finally { dialog.IsBusy = false; dialog.Actions.IsEnabled = dialog.Body.IsEnabled = true; }
        };
        await dialog.ShowAsync();
    }
    private static DateTime NextCleanup(int minutes, TimeSpan? daily)
    { if (daily is null) return DateTime.Now.AddMinutes(Math.Max(1, minutes)); var next = DateTime.Today + daily.Value; return next > DateTime.Now ? next : next.AddDays(1); }
    private async Task RunScheduledCleanup(ScheduledCleanup schedule)
    {
        writing = true; UpdateButtons(); operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); CancelOperationButton.Visibility = Visibility.Visible;
        try
        {
            if (schedule.Service.Transport is ReadCacheTransport cache) cache.Invalidate();
            var records = (await schedule.Service.ListAsync(SessionSection, schedule.Context, operationCancellation.Token)).Where(r => schedule.Criteria.Matches(r, schedule.Bases.GetValueOrDefault(r.Get("infobase"), ""))).ToArray();
            var result = await BatchOperations.DeleteAsync(schedule.Service, SessionSection, schedule.Context, records, schedule.DryRun, new Progress<string>(text => Status.Text = text), operationCancellation.Token, r => schedule.Criteria.Matches(r, schedule.Bases.GetValueOrDefault(r.Get("infobase"), "")));
            await journal.AppendAsync(new(DateTimeOffset.Now, Address(schedule.Service.Settings), "Очистка по расписанию", schedule.DryRun ? "Проверка" : "Завершено", 0, "Правило очистки · " + schedule.Context.Cluster, FormatBatch(result, records.Length)));
            if (result.Any(r => r.Outcome is "Неопределённо" or "Ошибка") || operationCancellation.IsCancellationRequested) { scheduledCleanup = null; Notify("Расписание остановлено. Проверьте журнал операций.", true); }
            else if (ReferenceEquals(scheduledCleanup, schedule)) scheduledCleanup = schedule with { NextRun = NextCleanup(schedule.Minutes, schedule.Daily) };
        }
        finally { writing = false; operationCancellation.Dispose(); operationCancellation = null; CancelOperationButton.Visibility = Visibility.Collapsed; UpdateButtons(); }
    }
    private async void PhysicalCreate_Click(object sender, RoutedEventArgs e)
    {
        if (admin is null || ClusterContext() is not { } context || writing) return; var service = admin;
        var acknowledge = new CheckBox { Content = "Создать физическую базу на сервере СУБД" };
        var dialog = new EditorDialog(this, "Создать базу СУБД", service.Capabilities.OptionsFor("infobase create").Values, null, "name", async fields =>
        {
            if (acknowledge.IsChecked != true) throw new ArgumentException("Подтвердите физическое создание базы.");
            if (!await Ui.ConfirmAsync(this, $"Создать базу «{fields.GetValueOrDefault("db-name") }» на {fields.GetValueOrDefault("db-server")} и зарегистрировать как «{fields.GetValueOrDefault("name") }»?\n{Address(service.Settings)}", "Физическое создание базы", "Создать")) throw new OperationCanceledException();
            writing = true; UpdateButtons();
            try { await service.CreatePhysicalInfobaseAsync(context, fields); Notify("База создана и зарегистрирована."); } finally { writing = false; UpdateButtons(); }
        }, AuthExcluded(context), fields => service.Preview("infobase create", context, new Dictionary<string, string>(fields) { ["create-database"] = RacTransport.Flag }), CommandVariables(context));
        dialog.Body.Children.Insert(0, Ui.Text(Address(service.Settings) + " · кластер " + context.Cluster + "\nОбычная команда «Создать» в списке баз по-прежнему только регистрирует базу.", 12, true));
        dialog.Body.Children.Insert(1, acknowledge);
        if (await dialog.ShowAsync()) await Refresh();
    }
    private async void RasService_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FormDialog(this, "Служба RAS Windows", "Закрыть") { Height = 580 };
        var name = Ui.Field(dialog.Body, "Имя локальной службы", preferences.RasServiceName); var info = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 230, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; dialog.Body.Children.Add(info);
        var actions = new WrapPanel(); dialog.Body.Children.Add(actions);
        foreach (var action in new[] { ("Статус", "query"), ("Запустить", "start"), ("Остановить", "stop"), ("Перезапустить", "restart") }) actions.Children.Add(Ui.Button(action.Item1, async (_, _) =>
        {
            if (action.Item2 != "query" && !await Ui.ConfirmAsync(this, action.Item1 + " локальную службу «" + name.Text + "»?", "Служба RAS", action.Item1)) return;
            dialog.IsBusy = true; actions.IsEnabled = false; dialog.Error.Text = "";
            try { var status = action.Item2 == "query" ? await InstalledRasService.QueryAsync(name.Text.Trim()) : await InstalledRasService.ChangeAsync(name.Text.Trim(), action.Item2); info.Text = status.Description + "\n\n" + status.Configuration; preferences.RasServiceName = name.Text.Trim(); await SavePreferences(); }
            catch (Exception ex) { dialog.Error.Text = ex.Message; } finally { dialog.IsBusy = false; actions.IsEnabled = true; }
        }));
        dialog.Submit.Click += (_, _) => dialog.Close(true); await dialog.ShowAsync();
    }
    private async void Updates_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FormDialog(this, "Обновления приложения", "Закрыть") { Height = 480 };
        var repository = Ui.Field(dialog.Body, "GitHub-репозиторий выпусков · владелец/репозиторий", string.IsNullOrEmpty(preferences.UpdateRepository) ? "andrei-karpov/kRASka" : preferences.UpdateRepository);
        var message = Ui.Text("Текущая версия: " + Assembly.GetExecutingAssembly().GetName().Version + ". Источник выпусков задаётся владельцем приложения. Проверка выполняется по кнопке."); dialog.Body.Children.Add(message);
        ReleaseUpdate? release = null;
        var download = Ui.Button("Скачать архив…", async (_, _) =>
        {
            if (release?.Download is null || FileDialogs.Pick(this, new(true, ".zip", release.FileName ?? "kRASka-update.zip")) is not { } path) return;
            dialog.IsBusy = true; dialog.Actions.IsEnabled = false;
            try { await ReleaseUpdates.DownloadAsync(release, path); message.Text = "Сохранено: " + path + ". Закройте приложение и распакуйте архив в его папку. Настройки workspace.json/settings.json сохранятся."; } catch (Exception ex) { dialog.Error.Text = ex.Message; } finally { dialog.IsBusy = false; dialog.Actions.IsEnabled = true; }
        }); download.IsEnabled = false; dialog.Body.Children.Add(download);
        dialog.Actions.Children.Insert(0, Ui.Button("Проверить", async (_, _) =>
        {
            dialog.IsBusy = true; dialog.Actions.IsEnabled = false; dialog.Error.Text = "";
            try { release = await ReleaseUpdates.CheckAsync(repository.Text.Trim(), Assembly.GetExecutingAssembly().GetName().Version ?? new(0, 0)); preferences.UpdateRepository = repository.Text.Trim(); await SavePreferences(); message.Text = release is null ? "Доступных более новых стабильных выпусков нет." : "Доступна версия " + release.Version + ". " + (release.Download is null ? "Подходящего архива .NET8 x64 в выпуске нет." : "Можно скачать архив без встроенного .NET."); download.IsEnabled = release?.Download is not null; }
            catch (Exception ex) { dialog.Error.Text = ex.Message; } finally { dialog.IsBusy = false; dialog.Actions.IsEnabled = true; }
        }));
        dialog.Submit.Click += (_, _) => dialog.Close(true); await dialog.ShowAsync();
    }
}
