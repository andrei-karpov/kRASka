global using System.Collections.Concurrent;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using RasConsole.Core.Com;
global using RasConsole.Core.Models;
global using RasConsole.Core.Operations;
global using RasConsole.Core.Platform;
global using RasConsole.Core.Profiles;
global using RasConsole.Core.Rac;

internal static class Program
{
    internal static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    static readonly object Output = new();
    static readonly ConcurrentDictionary<int, CancellationTokenSource> Requests = new();
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--com-worker"] && OperatingSystem.IsWindows()) return WindowsComWorker.Run();
        if (args is not ["--pipe", var dir]) return 2;
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        return Serve(dir).GetAwaiter().GetResult();
    }

    internal static void Send(object message)
    {
        var line = JsonSerializer.Serialize(message, Wire);
        lock (Output) Console.WriteLine(line);
    }

    static async Task<int> Serve(string dir)
    {
        Directory.CreateDirectory(dir);
        using var engine = new Engine(dir);
        while (await Console.In.ReadLineAsync() is { } line)
        {
            var input = JsonNode.Parse(line)!.AsObject();
            if (input["complete"] is not null) { RustRac.Complete(input); continue; }
            if (input["cancel"] is not null)
            {
                if (Requests.TryGetValue(input["cancel"]!.GetValue<int>(), out var old))
                    try { old.Cancel(); } catch (ObjectDisposedException) { }
                continue;
            }
            var id = input["id"]!.GetValue<int>();
            var source = new CancellationTokenSource();
            if (!Requests.TryAdd(id, source)) { source.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try
                {
                    var value = await engine.Handle(input.Str("op"), input["data"]!.AsObject(), source.Token);
                    Send(new { id, value });
                }
                catch (Exception e)
                {
                    var message = e is OperationCanceledException ? "Действие отменено." : e.Message;
                    Send(new { id, error = message });
                }
                finally
                {
                    Requests.TryRemove(id, out _); source.Dispose();
                }
            });
        }
        foreach (var source in Requests.Values) try { source.Cancel(); } catch (ObjectDisposedException) { }
        return 0;
    }
    internal static string Str(this JsonObject o, string key, string def = "") => o[key]?.GetValue<string>() ?? def;
    internal static bool Flag(this JsonObject o, string key) => o[key]?.GetValue<bool>() ?? false;
    internal static T Get<T>(this JsonObject o, string key) where T : new() => o[key] is { } node ? node.Deserialize<T>(Wire) ?? new T() : new T();
}

// Core builds trusted RAC invocations. Rust owns execution, deadlines and cancellation.
internal sealed class RustRac(ConnectionSettings settings) : IRacTransport
{
    static int sequence;
    static readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> Calls = new();
    readonly SemaphoreSlim slots = new(4);
    internal static void Complete(JsonObject response)
    {
        if (Calls.TryGetValue(response["complete"]!.GetValue<int>(), out var call)) call.TrySetResult(response);
    }
    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        await slots.WaitAsync(cancellationToken);
        var id = Interlocked.Increment(ref sequence);
        try
        {
            var args = command.ToList();
            if (options != null) foreach (var pair in options)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(pair.Key, "^[A-Za-z][A-Za-z0-9-]*$")) throw new InvalidDataException("Проверьте имя параметра RAC.");
                args.Add("--" + pair.Key + (pair.Value == RacTransport.Flag ? "" : "=" + pair.Value));
            }
            if (args[0] != "help") args.Add(settings.Endpoint);
            var call = Calls[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.ThrowIfCancellationRequested();
            Program.Send(new { run = id, exe = settings.RacPath, args });
            using var cancel = cancellationToken.Register(() => Program.Send(new { stop = id }));
            var result = await call.Task.WaitAsync(cancellationToken);
            if (result["error"] != null) throw new RacException(CommandTools.Mask(result.Str("error"), settings, options), null, result.Flag("unknown"));
            return result.Str("output");
        }
        finally { Calls.TryRemove(id, out _); slots.Release(); }
    }
}
