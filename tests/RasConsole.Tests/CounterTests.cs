using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

internal static class CounterTests
{
    internal static async Task RunAsync(string root, Action<bool,string> check)
    {
        foreach(var version in new[]{"8.3.24.1586","8.3.25.1633","8.3.27.2342"})
        {
            var caps=new PlatformCapabilities { Version=version };CapabilityProvider.ParseHelp(caps,"counter",File.ReadAllText(Path.Combine(root,"tests","Fixtures","rac-help",version,"counter.txt")));
            var transport=new Probe();var service=new AdministrationService(transport,caps,new(){ClusterUser="Admin",ClusterPassword="sample"});
            var context=new AdminContext(Cluster:"11111111-2222-3333-4444-555555555555");var counter=new RacRecord { ["name"]="Счётчик с пробелами" };
            var rows=await service.ReadCounterValuesAsync(context,counter);
            check(transport.Command!.SequenceEqual(new[]{"counter","values"})&&transport.Options!["counter"]==counter["name"]&&transport.Options["cluster"]==context.Cluster&&transport.Options["cluster-user"]=="Admin", version+" values use the chosen counter and cluster authentication");
            check(rows.Count==2&&rows[0].Get("object")=="infobase=demo;user=Оператор"&&rows[1].Get("duration")=="10000"&&rows[1].Get("future-metric")=="42",version+" every consumer and unknown metric is retained");
            using var cancel=new CancellationTokenSource();cancel.Cancel();bool cancelled=false;try{await service.ReadCounterValuesAsync(context,counter,cancel.Token);}catch(OperationCanceledException){cancelled=true;}
            check(cancelled,version+" counter values respect cancellation");
            caps.Commands.Remove("counter values");var calls=transport.Calls;bool unsupported=false;try{await service.ReadCounterValuesAsync(context,counter);}catch(NotSupportedException){unsupported=true;}
            check(unsupported&&calls==transport.Calls,version+" unsupported values never fall back to another command");
        }
    }
    private sealed class Probe : IRacTransport
    {
        internal IReadOnlyList<string>? Command;internal IReadOnlyDictionary<string,string>? Options;internal int Calls;
        public Task<string> ExecuteAsync(IReadOnlyList<string> command,IReadOnlyDictionary<string,string>? options=null,CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();Command=command;Options=options;Calls++;
            return Task.FromResult("object        : infobase=demo;user=Оператор\nduration      : 900\n\nobject        : infobase=demo;user=Администратор\nduration      : 10000\nfuture-metric : 42\n");
        }
    }
}
