#if DEBUG
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task CheckProperties(string output, string fixtures)
    {
        Directory.CreateDirectory(output); var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new Exception(name); checks.Add(name); }
        void Capture(string name) { var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96)); bitmap.Render(this); bitmap.Save(Path.Combine(output, name + ".png")); }
        async Task Idle() => await Task.Delay(150);
        try
        {
            var caps = new PlatformCapabilities { Version = "8.3.27.2342" }; foreach (var file in Directory.GetFiles(fixtures, "*.txt")) if (Path.GetFileName(file) != "root.txt") CapabilityProvider.ParseHelp(caps, Path.GetFileNameWithoutExtension(file), File.ReadAllText(file));
            var profile = new RacRecord { ["name"] = "Типовой профиль", ["descr"] = "Ограничения для повседневной работы", ["config"] = "yes", ["crypto"] = "no", ["priv"] = "no", ["directory"] = "list" };
            var editor = new RecordEditor(caps.OptionsFor("profile update").Values, profile, "name", new Dictionary<string, string>(), new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555"), kind: "profile");
            var save = Ui.Button("Сохранить", () => Task.CompletedTask); var shown = ShowCard("Профиль безопасности: Типовой профиль", editor, save); await Idle();
            var description = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.Tag?.ToString() == "descr"); description.Text = "Изменено пользователем"; description.Focus(); MinWidth = 820; MinHeight = 540;
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = theme;
                foreach (var (w,h) in new[] { (1440,900),(1000,620),(820,540),(1440,900) })
                {
                    Width = w; Height = h; await Idle(); for(var attempt=0;attempt<12 && Math.Abs(Bounds.Width-w)>2;attempt++){await Task.Delay(200);Width=w;Height=h;} await Idle(); Capture("profile-" + theme.Key + "-" + w);
                    Check(description.Text == "Изменено пользователем" && description.IsFocused && editor.Groups?.SelectedIndex == 0, "resize retains input tab focus " + theme.Key + w);
                    var card = overlay.Children.OfType<Border>().Single(); var button = save.TranslatePoint(new Point(), card)!.Value;
                    Check(button.X >= 16 && button.Y + save.Bounds.Height <= card.Bounds.Height - 12, "footer is inset " + theme.Key + w);
                    Check(card.Bounds.Width <= overlay.Bounds.Width - 47 && card.Bounds.Height <= overlay.Bounds.Height - 47, "card follows live bounds " + theme.Key + w);
                    Check(editor.GetVisualDescendants().OfType<ResponsiveFields>().First(p=>p.IsVisible).Columns == (w == 820 ? 1 : 2), "fields follow available width " + theme.Key + w);
                }
            }
            var extra=editor.Groups!.ItemsSource!.Cast<TabItem>().Single(t=>t.Header?.ToString()=="Расширения и роли");editor.Groups.SelectedItem=extra;await Idle();var right=editor.GetVisualDescendants().OfType<CheckBox>().Single(b=>b.Tag?.ToString()=="right-extension");right.IsChecked=true;right.Focus();
            foreach(var(w,h)in new[]{(1000,620),(820,540),(1440,900)}){Width=w;Height=h;await Task.Delay(350);Check(editor.Groups.SelectedItem==extra&&right.IsChecked==true&&right.IsFocused,"resize retains nondefault tab and focused control "+w);}editor.Groups.SelectedIndex=0;await Idle();
            description.Text = ""; editor.GetVisualDescendants().OfType<CheckBox>().Single(b=>b.Tag?.ToString()=="config").IsChecked = false;
            Check(editor.Values().GetValueOrDefault("descr") == "" && editor.Values().GetValueOrDefault("config") == "no", "explicit clear and false are preserved"); HideCard(); await shown;
            var counter = new RacRecord { ["name"]="Счётчик потребления",["collection-time"]="60",["group"]="users",["filter-type"]="all",["filter"]="",["duration"]="analyze",["cpu-time"]="not-analyze" };
            var analysisNames=caps.OptionsFor("counter update").Values.Where(s=>s.BooleanValues?.Yes=="analyze").Select(s=>s.Name).ToArray();
            foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark})
            {
                Application.Current!.RequestedThemeVariant=theme;
                var form=new RecordEditor(caps.OptionsFor("counter update").Values,counter,"name",new Dictionary<string,string>(),new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555"),kind:"counter");var display=ShowCard("Счётчик потребления",form);
                form.Groups!.SelectedItem=form.Groups.ItemsSource!.Cast<TabItem>().Single(t=>t.Header?.ToString()=="Показатели");await Idle();
                var inputs=form.GetVisualDescendants().OfType<CheckBox>().Where(b=>analysisNames.Contains(b.Tag?.ToString())).ToDictionary(b=>b.Tag!.ToString()!);
                Check(inputs.Count==11,"all analysis fields render as checkboxes "+theme.Key);
                var duration=inputs["duration"];var cpu=inputs["cpu-time"];var memory=inputs["memory"];
                Check(duration.IsChecked==true&&cpu.IsChecked==false&&memory.IsChecked is null,"analysis positive negative and unknown states "+theme.Key);
                Check(!form.Values().ContainsKey("memory")&&!form.Values().ContainsKey("duration"),"viewing a counter writes no analysis changes "+theme.Key);
                duration.IsChecked=false;cpu.IsChecked=true;
                Check(form.Values().GetValueOrDefault("duration")=="not-analyze"&&form.Values().GetValueOrDefault("cpu-time")=="analyze","counter checkbox changes preserve RAC tokens "+theme.Key);
                form.Reload(counter);
                Check(duration.IsChecked==true&&cpu.IsChecked==false&&memory.IsChecked is null&&!form.Values().ContainsKey("cpu-time"),"counter reload restores baseline and unknown "+theme.Key);
                foreach(var(w,h)in new[]{(1440,900),(1000,620),(820,540)}){Width=w;Height=h;await Task.Delay(350);Capture($"counter-{theme.Key}-{w}");Check(form.Bounds.Width<=overlay.Bounds.Width,"counter form fits available width "+theme.Key+w);}
                HideCard();await display;
            }
            foreach (var (kind,key,command,record) in new[] {
                ("cluster","cluster","cluster update",new RacRecord { ["cluster"]="11111111-2222-3333-4444-555555555555",["name"]="Рабочий кластер",["host"]="server-01",["port"]="1541",["kill-by-memory-with-dump"]="no" }),
                ("acl","alias","profile acl directory update",new RacRecord { ["alias"]="/temp",["descr"]="Временные файлы",["physicalPath"]="/srv/1c/temp",["allowedRead"]="yes",["allowedWrite"]="no" }),
                ("process","process","",new RacRecord { ["process"]="11111111-2222-3333-4444-555555555555",["host"]="server-01",["port"]="1560",["running"]="yes",["pid"]="4210" }),
                ("infobase","infobase","infobase update",new RacRecord { ["infobase"]="21111111-2222-3333-4444-555555555555",["name"]="Информационная база",["descr"]="Рабочая база",["sessions-deny"]="off",["dbms"]="PostgreSQL" }) })
            foreach(var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant=theme; Width=1000;Height=620;
                var form = new RecordEditor(command.Length==0?PropertySchema.ReadOnly(record):caps.OptionsFor(command).Values,record,key,new Dictionary<string,string>(),new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555"),readOnly:command.Length==0,kind:kind); var display=ShowCard("Свойства: "+record.DisplayName,form); await Idle();Capture(kind+"-"+theme.Key);
                if(form.Groups is not null) foreach(TabItem tab in form.Groups.ItemsSource!) { form.Groups.SelectedItem=tab;await Idle();Capture(kind+"-"+theme.Key+"-"+form.Groups.SelectedIndex); }
                HideCard();await display;
            }
            var probe = new PropertyProbe { Fail = true }; var service = new AdministrationService(probe,caps,new()); connections["property-check"] = new(service,new()); current = new("Типовой профиль","property-check",Sections.Profiles,new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555"),profile);
            Application.Current!.RequestedThemeVariant=ThemeVariant.Light; var opening=EditRecord(false); await Task.Delay(70); Check(overlay.IsVisible && !overlay.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Применить").IsEnabled,"card opens before delayed read and blocks saving"); Capture("loading-Light"); await Task.Delay(400);
            var retry=overlay.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Повторить чтение");Check(retry.IsVisible,"read error offers retry");Capture("read-error-Light");probe.Fail=false;retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(450);Check(overlay.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Применить").IsEnabled,"retry enables save after read");HideCard();await opening;
            probe.Delay=800;var cancelled=EditRecord(false);await Task.Delay(50);HideCard();await cancelled;Check(probe.Cancelled,"closing the card cancels pending read");
            probe.Delay=30;service.InfobaseAuthentication=c=>vault.Find("property-check",c.Cluster!,c.Infobase!);var context=new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555");
            var database=new Nav("Информационная база","property-check",Sections.Infobases,context with{Infobase="21111111-2222-3333-4444-555555555555"},new RacRecord { ["infobase"]="21111111-2222-3333-4444-555555555555",["name"]="Информационная база" });var other=new Nav("База без доступа","property-check",Sections.Infobases,context with{Infobase="31111111-2222-3333-4444-555555555555"},new RacRecord{["infobase"]="31111111-2222-3333-4444-555555555555"});
            roots.Clear();var root=new Nav("Серверы");roots.Add(root);var parent=root;foreach(var title in new[]{"server-01:1545","Кластеры","Рабочий кластер","Информационные базы"}){var child=new Nav(title,"property-check");parent.Children.Add(child);parent=child;}parent.Children.Add(database);parent.Children.Add(other);await Idle();
            Check(probe.InfobaseReads==0,"expanding base list does not read every infobase");tree.SelectedItem=database;await Task.Delay(150);Check(probe.InfobaseReads==1&&database.Restrictions!.SessionsDenied is null,"selection reads only the chosen base and preserves unknown on denied access");
            await vault.SaveBaseAsync("property-check",context.Cluster!,database.Context.Infobase!,"BaseAdmin","test-password",false);tree.SelectedItem=other;await Task.Delay(150);tree.SelectedItem=database;await Task.Delay(150);Check(database.Restrictions!.ScheduledJobsDenied==true&&database.Restrictions.SessionsDenied==false&&other.Restrictions!.SessionsDenied is null,"tree indicators use per-base credentials without opening properties");
            Check(records.Single().Get("scheduled-jobs-deny")=="on"&&records.Single().Get("sessions-deny")=="off"&&database.Restrictions.ScheduledJobsDenied==true&&database.Restrictions.SessionsDenied==false,"detail table and tree use the same restriction values");
            parent.Children.Clear();var examples=new List<Nav>();
            foreach(var (jobs,sessions,label) in new[]{("off","off","Свободная база"),("on","off","Регламентные задания"),("off","on","Начало сеансов"),("on","on","Оба запрета"),("","","Неизвестное состояние")})
            {
                var node=new Nav(label+" с очень длинным названием для проверки дерева","property-check",Sections.Infobases,context,new RacRecord{["name"]=label});
                node.Restrictions!.Load(new RacRecord{["scheduled-jobs-deny"]=jobs,["sessions-deny"]=sessions});if(jobs.Length==0)node.Restrictions.Unavailable();parent.Children.Add(node);examples.Add(node);
            }
            foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark}) foreach(var width in new[]{300,220})
            {
                Application.Current!.RequestedThemeVariant=theme;Width=1000;Height=620;workspace.ColumnDefinitions[0].Width=new GridLength(width);await Idle();Capture($"tree-icons-{theme.Key}-{width}");
                foreach(var example in examples)
                {
                    var item=tree.GetVisualDescendants().OfType<TreeViewItem>().Single(t=>ReferenceEquals(t.DataContext,example)||ReferenceEquals(t.Header,example));
                    var name=item.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text==example.Caption);var icon=item.GetVisualDescendants().OfType<RestrictionIcon>().Single();var hover=(Border)icon.Parent!;
                    Check(!icon.Focusable&&!icon.IsHitTestVisible&&icon.Visual!.Kind==example.Restrictions!.Icon.Kind,"one readonly icon represents the combined state "+example.Restrictions!.State);
                    var namePosition=name.TranslatePoint(new Point(),tree)!.Value;var position=hover.TranslatePoint(new Point(),tree)!.Value;
                    Check(position.X>=namePosition.X+name.Bounds.Width&&Math.Abs(position.Y+hover.Bounds.Height/2-namePosition.Y-name.Bounds.Height/2)<2,"icon stays beside the name on the same row "+theme.Key+width);
                    Check(position.X+hover.Bounds.Width<=tree.Bounds.Width+1,"icon remains inside the narrow tree "+theme.Key+width);
                    Check(hover.IsHitTestVisible&&ToolTip.GetTip(hover)!.ToString()!.StartsWith(example.Restrictions.Icon.Summary,StringComparison.Ordinal),"readonly icon keeps the exact combined hover summary");
                }
            }
            examples[0].Restrictions!.Unavailable();await Idle();
            var firstItem=tree.GetVisualDescendants().OfType<TreeViewItem>().Single(t=>ReferenceEquals(t.DataContext,examples[0])||ReferenceEquals(t.Header,examples[0]));
            Check(firstItem.GetVisualDescendants().OfType<RestrictionIcon>().Single().Visual!.Kind=="restriction-unknown","failed read replaces green availability with unknown");            Check(true,"properties matrix completed"); await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=true,checks},new JsonSerializerOptions{WriteIndented=true}));
        }
        catch(Exception ex) { await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=false,checks,error=ex.ToString()},new JsonSerializerOptions{WriteIndented=true})); }
        Close();
    }
    private sealed class PropertyProbe : IRacTransport
    {
        public bool Fail,Cancelled; public int Delay=300,InfobaseReads;
        public async Task<string> ExecuteAsync(IReadOnlyList<string> command,IReadOnlyDictionary<string,string>? options=null,CancellationToken cancellationToken=default)
        { try { await Task.Delay(Delay,cancellationToken); } catch(OperationCanceledException) { Cancelled=true;throw; } if(Fail)throw new IOException("Сервер недоступен. Повторите чтение.");var row=new Dictionary<string,string>{["name"]="Типовой профиль",["descr"]="Свойства прочитаны",["config"]="yes",["crypto"]="no"};if(string.Join(' ',command)=="infobase info"){InfobaseReads++;if(options?.GetValueOrDefault("infobase-pwd")!="test-password")throw new RacException("Ошибка авторизации базы");row=new(){["infobase"]=options["infobase"],["name"]="Информационная база",["scheduled-jobs-deny"]="on",["sessions-deny"]="off"};}return string.Join("\n",row.Select(p=>p.Key.PadRight(42)+" : "+p.Value))+"\n"; }
    }
}

#endif
