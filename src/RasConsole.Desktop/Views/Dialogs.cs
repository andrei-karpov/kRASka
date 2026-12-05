using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Core.Operations;

namespace RasConsole.Desktop.Views;

public static class Ui
{
    public static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["name"] = "Имя",
        ["address"] = "Адрес", ["platform"] = "Платформа 1С", ["mode"] = "Подключение", ["state"] = "Состояние",
        ["descr"] = "Описание",
        ["host"] = "Компьютер",
        ["port"] = "Порт",
        ["cluster"] = "Кластер",
        ["infobase"] = "Информационная база",
        ["server"] = "Рабочий сервер",
        ["manager"] = "Менеджер",
        ["process"] = "Рабочий процесс",
        ["session"] = "Сеанс",
        ["connection"] = "Соединение",
        ["user-name"] = "Пользователь",
        ["app-id"] = "Приложение",
        ["started-at"] = "Начало",
        ["last-active-at"] = "Последняя активность",
        ["alias"] = "Псевдоним",
        ["physicalPath"] = "Физический путь",
        ["allowedRead"] = "Разрешить чтение",
        ["allowedWrite"] = "Разрешить запись",
        ["fileName"] = "Имя файла",
        ["id"] = "Идентификатор COM",
        ["hash"] = "SHA-1 (Base64)",
        ["wild"] = "Строка запуска",
        ["url"] = "Адрес",
        ["protocol"] = "Протокол",
        ["config"] = "Для безопасного режима",
        ["priv"] = "Полный привилегированный режим",
        ["full-privileged-mode"] = "Полный привилегированный режим",
        ["privileged-mode-roles"] = "Роли привилегированного режима",
        ["crypto"] = "Криптография",
        ["right-extension"] = "Расширение прав доступа",
        ["right-extension-definition-roles"] = "Роли, ограничивающие расширение прав",
        ["all-modules-extension"] = "Расширение всех модулей",
        ["modules-available-for-extension"] = "Доступные для расширения модули",
        ["modules-not-available-for-extension"] = "Недоступные для расширения модули",
        ["pwd"] = "Пароль",
        ["auth"] = "Способы аутентификации",
        ["os-user"] = "Пользователь ОС",
        ["publickey"] = "Публичный ключ",
        ["dbms"] = "СУБД",
        ["db-server"] = "Сервер СУБД",
        ["db-name"] = "База данных СУБД",
        ["db-user"] = "Пользователь СУБД",
        ["db-pwd"] = "Пароль СУБД",
        ["license-distribution"] = "Выдача клиентских лицензий",
        ["sessions-deny"] = "Блокировка начала сеансов",
        ["scheduled-jobs-deny"] = "Блокировка регламентных заданий",
        ["denied-message"] = "Сообщение блокировки",
        ["denied-from"] = "Начало блокировки",
        ["denied-to"] = "Окончание блокировки",
        ["permission-code"] = "Код разрешения",
        ["safe-mode-security-profile-name"] = "Профиль безопасного режима",
        ["security-profile-name"] = "Профиль безопасности",
        ["access"] = "Режим доступа",
        ["collection-time"] = "Период накопления",
        ["group"] = "Группировка",
        ["filter-type"] = "Тип отбора",
        ["filter"] = "Значение отбора",
        ["action"] = "Действие",
        ["counter"] = "Счётчик",
        ["limit"] = "Ограничение",
        ["rule"] = "Требование",
        ["rule-type"] = "Тип требования",
        ["position"] = "Позиция",
        ["object-type"] = "Объект требования",
        ["service-name"] = "Сервис",
        ["infobase-name"] = "Имя информационной базы",
        ["service-data-dir"] = "Каталог данных сервиса",
        ["restart-schedule"] = "Расписание перезапуска"
    };
    static Ui()
    {
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["agent-host"] = "Компьютер",
            ["agent-port"] = "Порт агента",
            ["cluster-port"] = "Порт менеджера",
            ["security-level"] = "Уровень защиты",
            ["load-balancing-mode"] = "Балансировка",
            ["expiration-timeout"] = "Перезапуск, сек",
            ["lifetime-limit"] = "Срок жизни, сек",
            ["session-id"] = "Сеанс",
            ["conn-id"] = "Соединение",
            ["using"] = "Использование",
            ["infobases-limit"] = "ИБ на процесс",
            ["pid"] = "PID",
            ["memory-size"] = "Память",
            ["is-enable"] = "Включён",
            ["running"] = "Работает",
            ["connected-at"] = "Начало",
            ["hibernate"] = "Спящий сеанс",
            ["directory"] = "Доступ к файлам",
            ["com"] = "Доступ к COM",
            ["addin"] = "Внешние компоненты",
            ["module"] = "Внешние модули",
            ["app"] = "Внешние приложения",
            ["inet"] = "Интернет-ресурсы",
            ["error-message"] = "Сообщение",
            ["full-privileged-mode"] = "Полный привилегированный режим",
            ["main-only"] = "Только главный менеджер"
        }) Labels[key] = value;
    }
    public static string Label(string key) => Labels.GetValueOrDefault(key, key);
    public static TextBlock Text(string text, double size = 13, bool muted = false)
    { var b = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }; b.SetResourceReference(TextBlock.ForegroundProperty, muted ? "Muted" : "Ink"); return b; }
    public static Button Button(string text, RoutedEventHandler action, bool primary = false)
    { var b = new Button { Content = text }; if (primary) b.SetResourceReference(FrameworkElement.StyleProperty, "Primary"); b.Click += action; return b; }
    public static TextBox Field(Panel panel, string title, string value = "", bool password = false)
    { panel.Children.Add(Text(title, 12, true)); var box = new TextBox { Text = value, Margin = new(0, 5, 0, 14) }; panel.Children.Add(box); return box; }
    public static async Task<bool> ConfirmAsync(MainWindow owner, string message, string title = "Подтверждение", string accept = "Подтвердить")
    {
        var dialog = new FormDialog(owner, title, accept) { Width = 600, Height = 320 };
        dialog.Body.Children.Add(Text(message, 15));
        dialog.Submit.Click += (_, _) => dialog.Close(true);
        return await dialog.ShowAsync();
    }
}
public sealed class EditorDialog : FormDialog
{
    private sealed record Entry(OptionSpec Spec, CheckBox Include, Control Input, string Original);
    private readonly List<Entry> entries = [];
    private bool saving;
    public EditorDialog(MainWindow owner, string title, IEnumerable<OptionSpec> options, RacRecord? original, string key,
        Func<Dictionary<string, string>, Task> save, IReadOnlySet<string>? exclude = null,
        Func<Dictionary<string, string>, string>? preview = null, IReadOnlyDictionary<string, string>? variables = null) : base(owner, title)
    {
        foreach (var spec in options.OrderBy(x => x.Name == key ? 0 : x.Name == "name" ? 1 : x.Name == "descr" ? 2 : 3))
        {
            if (exclude?.Contains(spec.Name) == true || spec.Name is "create-database" or "drop-database" || spec.Name == "priv" && options.Any(x => x.Name == "full-privileged-mode")) continue;
            var originalValue = original?.Get(spec.Name == "full-privileged-mode" ? "priv" : spec.Name) ?? "";
            if (spec.Choices.Contains("yes") && spec.Choices.Contains("no")) originalValue = originalValue is "1" ? "yes" : originalValue is "0" ? "no" : originalValue;
            var row = new StackPanel { Margin = new(0, 0, 0, 12) }; Body.Children.Add(row);
            var include = new CheckBox { Content = Ui.Label(spec.Name) + (spec.Required ? " *" : ""), IsChecked = !spec.Secret && (original is not null && original.ContainsKey(spec.Name) || original is not null && spec.Name == "full-privileged-mode" || spec.Required) };
            if (spec.Name == key && original is not null) { include.IsChecked = true; include.IsEnabled = false; }
            var labelRow = new DockPanel();
            var hint = Ui.Text(spec.Description, 12, true); hint.Margin = new(0, 4, 0, 0); hint.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(spec.Description))
            {
                var help = new CommandButton { Content = "Пояснение: " + Ui.Label(spec.Name), Icon = "info", Width = 28, Height = 28, MinHeight = 28 };
                help.Click += (_, _) => hint.Visibility = hint.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                DockPanel.SetDock(help, Dock.Right); labelRow.Children.Add(help);
            }
            labelRow.Children.Add(include); row.Children.Add(labelRow); Control input;
            if (spec.Secret) input = new PasswordBox();
            else if (spec.IsFlag) input = new CheckBox { Content = "Включено", IsChecked = originalValue == RacTransport.Flag };
            else if (spec.Choices.Length > 0)
            {
                var choiceText = new FrameworkElementFactory(typeof(TextBlock));
                choiceText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = OptionLabelConverter.Instance });
                input = new ComboBox { ItemsSource = spec.Choices, SelectedItem = originalValue, ItemTemplate = new DataTemplate { VisualTree = choiceText } };
            }
            else input = new TextBox { Text = originalValue, AcceptsReturn = spec.Name is "descr" or "publickey", MinHeight = spec.Name is "descr" or "publickey" ? 65 : 34, TextWrapping = TextWrapping.Wrap };
            if (spec.Name == key && original is not null) input.IsEnabled = false;
            else { input.IsEnabled = include.IsChecked == true; include.Checked += (_, _) => input.IsEnabled = true; include.Unchecked += (_, _) => input.IsEnabled = false; }
            input.MinHeight = 32;
            row.Children.Add(input); row.Children.Add(hint); entries.Add(new(spec, include, input, originalValue));
        }
        if (preview is not null)
        {
            var panel = new StackPanel(); var output = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 85 };
            panel.Children.Add(Ui.Button("Показать команду", (_, _) =>
            {
                try
                {
                    output.Text = preview(Values());
                }
                catch (Exception ex) { output.Text = ex.Message; }
            }));
            panel.Children.Add(output); panel.Children.Add(Ui.Button("Копировать", (_, _) => Clipboard.SetText(output.Text)));
            Body.Children.Add(new Expander { Header = "Команда RAC", Content = panel, Margin = new(0, 8, 0, 0) });
        }
        Dictionary<string, string> Values()
        {
            Dictionary<string, string> values = [];
                foreach (var e in entries.Where(x => x.Include.IsChecked == true))
                {
                    var value = e.Input switch { PasswordBox p => p.Password, TextBox t => t.Text, ComboBox c => c.SelectedItem?.ToString() ?? "", CheckBox c => c.IsChecked == true ? RacTransport.Flag : "", _ => "" };
                    if (!e.Spec.Secret && variables is not null) value = CommandTools.Expand(value, variables);
                    if (e.Spec.IsFlag && value.Length == 0) continue;
                    if (e.Spec.Required && e.Spec.Name != "filter" && string.IsNullOrEmpty(value)) throw new ArgumentException("Заполните «" + Ui.Label(e.Spec.Name) + "».");
                    if (e.Spec.Syntax == "<uuid>" && value.Length > 0 && !Guid.TryParse(value, out _)) throw new ArgumentException("Укажите UUID: " + Ui.Label(e.Spec.Name));
                    if (value.Length > 0 && value != "current-call" && (e.Spec.Syntax.StartsWith("<number", StringComparison.Ordinal) || e.Spec.Syntax is "<seconds>" or "<port>" or "<Kb>" or "<num>" or "<priority>"))
                    {
                        if (!decimal.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && !decimal.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out number)) throw new ArgumentException("Укажите число: " + Ui.Label(e.Spec.Name));
                        if (e.Spec.Syntax == "<port>" && (number < 0 || number > 65535 || decimal.Truncate(number) != number)) throw new ArgumentException("Порт должен быть целым числом 0..65535.");
                        value = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    if (original is null || e.Spec.Secret || e.Spec.Required || value != e.Original || e.Spec.Name == key) values[e.Spec.Name] = value;
                }
            return values;
        }
        Submit.Click += async (_, _) =>
        {
            Dictionary<string, string> values;
            try { values = Values(); }
            catch (Exception ex) { Error.Text = ex.Message; return; }
            Submit.IsEnabled = false; saving = true; IsBusy = true; Actions.IsEnabled = false; Body.IsEnabled = false;
            try { await save(values); saving = false; IsBusy = false; Close(true); }
            catch (OperationCanceledException) { Submit.IsEnabled = true; Error.Text = ""; }
            catch (Exception ex) { Error.Text = ex.Message + "\nВведённые значения сохранены в карточке. Перед повторной записью закройте её и перечитайте объект."; }
            finally { saving = false; IsBusy = false; Actions.IsEnabled = true; Body.IsEnabled = true; }
        };
        Closing += (_, e) => { if (saving) e.Cancel = true; };
    }
}

public sealed class TextDialog : FormDialog
{
    public TextDialog(MainWindow owner, string title, string text) : base(owner, title, "Закрыть")
    {
        Width = 950; Height = 680; CancelButton.Visibility = Visibility.Collapsed;
        Body.Children.Add(new TextBox { Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Submit.Click += (_, _) => Close(true);
    }
}
