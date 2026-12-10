#if DEBUG
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task CheckCounters(string output,string fixtures)
    {
        Directory.CreateDirectory(output);var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
        async Task Idle(){await Task.Delay(180);for(var n=0;n<100&&refreshing;n++)await Task.Delay(20);}
        try
        {
            var caps=new PlatformCapabilities();CapabilityProvider.ParseHelp(caps,"counter",File.ReadAllText(Path.Combine(fixtures,"counter.txt")));
            var probe=new CounterProbe();connections["counters"]=new(new AdministrationService(probe,caps,new()),new());
            var folder=new Nav("Счётчики потребления","counters",Sections.Counters,new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555"));
            roots.Clear();var root=new Nav("Серверы");var server=new Nav("localhost:1545");var cluster=new Nav("Кластер");root.Children.Add(server);server.Children.Add(cluster);cluster.Children.Add(folder);roots.Add(root);
            tree.SelectedItem=folder;await Idle();Check(folder.Children.Count==2,"counter definitions appear in the tree");
            tree.SelectedItem=folder.Children[0];await Idle();
            Check(records.Count==2&&records.All(r=>r.ContainsKey("object")&&!r.ContainsKey("collection-time"))&&probe.LastCounter=="Потребление по пользователям","counter selection loads consumer rows");
            Check(grid.Columns[0].Width.IsStar&&grid.GetVisualDescendants().OfType<TextBlock>().Any(t=>ToolTip.GetTip(t)?.ToString()==records[0]["object"]),"consumer column grows and exposes the full value on hover");
            var row=records[0];grid.SelectedItem=row;var reads=probe.Reads;await Refresh();
            Check(probe.Reads>reads&&grid.SelectedItems.OfType<RacRecord>().Single().Get("object")==row["object"],"refresh reloads values and preserves the consumer selection");
            Check(ReferenceEquals(Selected(),current!.Record)&&Selected()!.Get("name")==probe.LastCounter,"consumer selection retains the counter as command target");
            var exported=Path.Combine(output,"selected-consumer.json");await RecordExport.SaveAsync(exported,SelectedGridRows(),columns,Ui.Label);
            using(var json=JsonDocument.Parse(await File.ReadAllTextAsync(exported)))Check(json.RootElement.GetArrayLength()==1&&json.RootElement[0].GetProperty("object").GetString()==row["object"]&&!json.RootElement[0].TryGetProperty("name",out _),"selected export writes the consumer rather than the counter definition");
            var properties=EditRecord(false);await Task.Delay(300);var editor=overlay.GetVisualDescendants().OfType<RecordEditor>().Single();
            Check(editor.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Tag?.ToString()=="name").Text==probe.LastCounter,"properties open for the counter");HideCard();await properties;
            MinWidth=820;MinHeight=540;
            foreach(var theme in new[]{ThemeVariant.Light,ThemeVariant.Dark})foreach(var width in new[]{1440,1000,820})
            {
                Application.Current!.RequestedThemeVariant=theme;Width=width;Height=width==820?540:720;await Task.Delay(350);
                var bitmap=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));bitmap.Render(this);bitmap.Save(Path.Combine(output,$"consumers-{theme.Key}-{width}.png"));
            }
            tree.SelectedItem=folder.Children[1];await Idle();Check(records.Count==0&&edit.IsEnabled&&probe.LastCounter=="Счётчик без потребителей","empty counter clears the consumers and retains properties");
            tree.SelectedItem=folder;await Idle();Check(records.Count==2&&folder.Children.Count==2,"counter folder restores definitions without duplicates");
            await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=true,checks},new JsonSerializerOptions{WriteIndented=true}));
        }
        catch(Exception ex){await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=false,checks,error=ex.ToString()}));}
        Close();
    }
    private sealed class CounterProbe:IRacTransport
    {
        internal int Reads;internal string LastCounter="";
        public Task<string> ExecuteAsync(IReadOnlyList<string> command,IReadOnlyDictionary<string,string>? options=null,CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();var path=string.Join(' ',command);
            if(path=="counter values"){Reads++;LastCounter=options!["counter"];return Task.FromResult(LastCounter=="Счётчик без потребителей"?"":$"object        : infobase=accounting;user=Оператор\nduration      : {900+Reads}\ncpu-time      : 12\nmemory        : 1048576\n\nobject        : infobase=accounting;user=Администратор\nduration      : 10000\ncpu-time      : 100\nmemory        : 2097152\n");}
            if(path=="counter list")return Task.FromResult("name            : Потребление по пользователям\ncollection-time : 60000\ngroup           : users\n\nname            : Счётчик без потребителей\ncollection-time : 60000\ngroup           : users\n");
            if(path=="counter info")return Task.FromResult("name            : "+options!["counter"]+"\ncollection-time : 60000\ngroup           : users\nfilter-type     : all\nfilter          : \nduration        : analyze\n");
            throw new InvalidOperationException("Unexpected counter command: "+path);
        }
    }
}
#endif
