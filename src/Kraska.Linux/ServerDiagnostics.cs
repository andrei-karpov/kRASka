#if DEBUG
using System.Text.Json;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task CheckServers(string output)
    {
        Directory.CreateDirectory(output);var checks=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new Exception(name);checks.Add(name);}
        try
        {
            preferences.Connections.Clear();
            preferences.Connections.Add(new(){Id="connected",Name="Сервер A",Settings=new(){Endpoint="localhost:2545",RacPath="/opt/1cv8/x86_64/8.3.27.2342/rac"}});
            var waiting=new ConnectionBookmark{Id="waiting",Name="Сервер B",Settings=new(){Endpoint="localhost:2546",RacPath="/opt/1cv8/x86_64/8.3.25.1633/rac"}};preferences.Connections.Add(waiting);
            connections["connected"]=new(new AdministrationService(new CounterProbe(),new PlatformCapabilities{Version="8.3.27.2342"},new()),new());
            ServerTree();await Refresh();
            Check(records.Count==2&&columns.Contains("platform")&&records.Single(r=>r["server-id"]=="connected")["platform"]=="8.3.27.2342","server list contains platform and connection metadata");
            using var attempt=new CancellationTokenSource();attempts["waiting"]=attempt;
            try
            {
                waiting.Settings.Endpoint="localhost:3545";await SavePreferences();ServerTree();
                Check(records.Single(r=>r["server-id"]=="waiting")["state"]=="Подключение…"&&records.Single(r=>r["server-id"]=="connected")["state"]=="Подключён","saving one server preserves both independent states");
                Check(columns.Contains("platform")&&records.All(r=>r.ContainsKey("platform"))&&records.Single(r=>r["server-id"]=="waiting")["address"]=="localhost:3545","saving server settings preserves the platform column and updates its address");
                await Refresh();Check(records.Single(r=>r["server-id"]=="waiting")["state"]=="Подключение…"&&columns.Contains("platform"),"refresh uses the same server schema and pending state");
                tree.SelectedItem=roots[0].Children.Single(n=>n.ServerId=="waiting");await Refresh();ServerTree();
                Check(records.Count==1&&records[0]["server-id"]=="waiting"&&records[0]["state"]=="Подключение…"&&columns.Contains("platform"),"selected server view retains its metadata after tree rebuild");
                var saved=OperatorPreferences.Load(preferencesFile);Check(saved.Connections.Count==2&&saved.Connections.Single(p=>p.Id=="waiting").Settings.Endpoint=="localhost:3545","server settings restore from disk");
            }
            finally{attempts.Remove("waiting");}
            ServerTree();Check(records.Single()["state"]=="Не подключён"&&columns.Contains("platform"),"completed attempt updates state without removing platform metadata");
            await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=true,checks},new JsonSerializerOptions{WriteIndented=true}));
        }
        catch(Exception ex){await File.WriteAllTextAsync(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=false,checks,error=ex.ToString()}));}
        Close();
    }
}
#endif
