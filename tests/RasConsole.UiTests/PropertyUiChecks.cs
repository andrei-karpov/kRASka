using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class PropertyUiChecks
{
    internal static async Task Run(string root, Action<bool,string> check)
    {
        var output = Path.Combine(root, "artifacts", "properties-ui"); Directory.CreateDirectory(Path.Combine(output,"state"));
        var main = new MainWindow(Path.Combine(output, "state")) { ShowInTaskbar = false, Left = -20000, Top = 0 }; main.Show();
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Rect Box(FrameworkElement element) => new(element.TranslatePoint(new Point(), (UIElement)main.Content), element.RenderSize);
        OptionSpec[] specs = [new("name", "<name>", "required"),new("descr", "<descr>", "Описание профиля"),new("config", "yes|no", ""),new("crypto", "yes|no", ""),new("full-privileged-mode", "yes|no", ""),new("right-extension", "yes|no", ""),new("privileged-mode-roles", "<roles>", ""),new("all-modules-extension", "yes|no", "")];
        var original = new RacRecord { ["name"]="Типовой профиль",["descr"]="Ограничения для повседневной работы",["config"]="1",["crypto"]="0",["priv"]="0",["right-extension"]="0",["privileged-mode-roles"]="Администратор",["all-modules-extension"]="0" };
        Dictionary<string,string>? saved = null;
        var editor = new EditorDialog(main, "Профиль безопасности: Типовой профиль", specs, original, "name", values => { saved = values; return Task.CompletedTask; }, kind: "profile"); var shown = editor.ShowAsync(); await Idle();
        var description = (TextBox)editor.Form.FieldInput("descr"); description.Text = "Изменено пользователем"; description.Focus();
        foreach (var theme in new[] { "Dark", "Light" })
        {
            App.SetTheme(theme);
            foreach (var size in new[] { (1440,900),(1000,620),(820,540),(1440,900) })
            {
                Program.Render(main, Path.Combine(output,$"profile-{theme}-{size.Item1}.png"),size.Item1,size.Item2); await Idle();
                check(description.Text == "Изменено пользователем" && editor.Form.Groups?.SelectedIndex == 0 && description.IsKeyboardFocused, "resize preserves profile input tab and focus " + theme + size.Item1);
                var button = Box(editor.Submit); var bounds = Box(editor); check(button.Right <= bounds.Right - 16 && button.Bottom <= bounds.Bottom - 12 && button.Top >= bounds.Top, "property actions stay inset inside card " + theme + size.Item1);
                check(editor.BodyScroll.ScrollableWidth < 1, "properties have no horizontal overflow " + theme + size.Item1);
                var panel = Descendants(editor.Form).OfType<ResponsiveFields>().First(p => p.IsVisible); check(panel.Columns == (size.Item1 == 820 ? 1 : 2), "fields reflow using actual width " + theme + size.Item1);
            }
        }
        editor.Form.Groups!.SelectedIndex=1; var roles=(TextBox)editor.Form.FieldInput("privileged-mode-roles"); roles.Text="Администратор,Оператор"; await Idle();roles.Focus();
        foreach(var size in new[]{(1000,620),(820,540),(1440,900)}) { Program.Render(main,Path.Combine(output,"profile-extra-Light-"+size.Item1+".png"),size.Item1,size.Item2);await Idle();check(editor.Form.Groups.SelectedIndex==1&&roles.Text=="Администратор,Оператор"&&roles.IsKeyboardFocused,"resize retains a nondefault tab and its focused field "+size.Item1); }
        editor.Form.Groups.SelectedIndex=0;
        check(editor.Form.FieldInput("config") is CheckBox && editor.Form.FieldInput("descr") is TextBox, "boolean has one control while description is plain text");
        description.Text = ""; ((CheckBox)editor.Form.FieldInput("config")).IsChecked = false; editor.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(await Task.WhenAny(shown,Task.Delay(3000))!=shown) throw new Exception(editor.Error.Text); await shown;
        check(saved?.GetValueOrDefault("descr") == "" && saved.GetValueOrDefault("config") == "no" && !saved.ContainsKey("crypto"), "property UI saves explicit clears and boolean changes without unrelated fields");
        var caps = new ConsoleFixture().Service(root).Capabilities;
        var counter = new RacRecord { ["name"]="Счётчик потребления",["collection-time"]="60",["group"]="users",["filter-type"]="all",["filter"]="",["duration"]="analyze",["cpu-time"]="not-analyze" };
        var analysisNames = caps.OptionsFor("counter update").Values.Where(s => s.BooleanValues?.Yes == "analyze").Select(s => s.Name).ToArray();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            App.SetTheme(theme);
            var dialog = new FormDialog(main,"Счётчик потребления") { Width=940, Height=double.NaN,MinHeight=280 };
            var form = new PropertyForm(caps.OptionsFor("counter update").Values.Where(s=>s.Name!="cluster"&&!s.Name.StartsWith("cluster-",StringComparison.Ordinal)),counter,"name",kind:"counter"); dialog.Body.Children.Add(form); var display=dialog.ShowAsync();
            form.Groups!.SelectedItem=form.Groups.Items.Cast<TabItem>().Single(t=>t.Header?.ToString()=="Показатели"); await Idle();
            check(analysisNames.Length==11 && analysisNames.All(n=>form.FieldInput(n) is CheckBox), "all analysis fields render as checkboxes " + theme);
            check(form.FieldInput("group") is ComboBox, "two distinct grouping modes remain selectable " + theme);
            var duration=(CheckBox)form.FieldInput("duration"); var cpu=(CheckBox)form.FieldInput("cpu-time"); var memory=(CheckBox)form.FieldInput("memory");
            check(duration.IsChecked==true && cpu.IsChecked==false && memory.IsChecked is null, "analysis checkboxes load positive negative and unknown states " + theme);
            check(!form.Values().ContainsKey("memory") && !form.Values().ContainsKey("duration"), "viewing counter properties writes no analysis changes " + theme);
            duration.IsChecked=false;cpu.IsChecked=true;
            check(form.Values().GetValueOrDefault("duration")=="not-analyze" && form.Values().GetValueOrDefault("cpu-time")=="analyze", "counter checkbox changes preserve RAC wire tokens " + theme);
            form.Reload(counter);
            check(duration.IsChecked==true && cpu.IsChecked==false && memory.IsChecked is null && !form.Values().ContainsKey("cpu-time"), "counter reload restores baseline and unknown state " + theme);
            foreach(var size in new[]{(1440,900),(1000,620),(820,540)}) { Program.Render(main,Path.Combine(output,$"counter-{theme}-{size.Item1}.png"),size.Item1,size.Item2);await Idle();check(dialog.BodyScroll.ScrollableWidth<1,"analysis tab has no horizontal overflow "+theme+size.Item1); }
            dialog.Close();await display;
        }
        var cases = new[] { ("cluster", "Кластер", "cluster", "cluster update", new RacRecord { ["cluster"]="11111111-2222-3333-4444-555555555555",["name"]="Рабочий кластер",["host"]="server-01",["port"]="1541",["security-level"]="0",["lifetime-limit"]="0",["max-memory-size"]="0" }), ("acl", "Виртуальный каталог", "alias", "profile acl directory update", new RacRecord { ["alias"]="/temp",["physicalPath"]="/srv/1c/temp",["descr"]="Временные файлы",["allowedRead"]="yes",["allowedWrite"]="no" }), ("process", "Рабочий процесс", "process", "", new RacRecord { ["process"]="11111111-2222-3333-4444-555555555555",["pid"]="4210",["host"]="server-01",["port"]="1560",["running"]="yes",["memory-size"]="1048576" }), ("infobase","Информационная база","infobase","infobase update",new RacRecord { ["infobase"]="21111111-2222-3333-4444-555555555555",["name"]="Информационная база",["descr"]="Рабочая база",["dbms"]="PostgreSQL",["db-server"]="database-01",["db-name"]="accounting",["sessions-deny"]="off" }) };
        foreach (var (kind,title,key,command,record) in cases) foreach (var theme in new[] { "Light", "Dark" })
        {
            App.SetTheme(theme); var dialog = new FormDialog(main,title) { Width=940, Height=double.NaN,MinHeight=280 }; var form = new PropertyForm(command.Length==0?PropertySchema.ReadOnly(record):caps.OptionsFor(command).Values.Where(s=>!s.Name.EndsWith("pwd",StringComparison.Ordinal) && !s.Name.EndsWith("user",StringComparison.Ordinal)),record,key,readOnly:command.Length==0,kind:kind); dialog.Body.Children.Add(form); dialog.Submit.Visibility=Visibility.Collapsed; dialog.CancelButton.Content="Закрыть"; var display=dialog.ShowAsync();
            Program.Render(main,Path.Combine(output,kind+"-"+theme+".png"),1440,900); await Idle();
            if(form.Groups is not null) foreach(TabItem tab in form.Groups.Items) { tab.IsSelected=true; Program.Render(main,Path.Combine(output,kind+"-"+theme+"-"+form.Groups.SelectedIndex+".png"),1000,620); await Idle(); }
            dialog.Close(); await display;
        }
        App.SetTheme("Light"); var loading = new FormDialog(main,"Чтение параметров") { Width=720,Height=420 }; var pending=loading.ShowAsync(); loading.SetLoading(true); Program.Render(main,Path.Combine(output,"loading-Light.png"),1000,620); check(loading.IsLoading && !loading.Submit.IsEnabled, "loading state is visible and blocks property writes"); loading.SetLoading(false); loading.Close(); await pending;
        await PropertyLoadingChecks.Run(main,root,output,check); main.Close(); App.SetTheme("Dark");
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    { for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var nested in Descendants(child))yield return nested;} }
}
