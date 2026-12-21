using System.Text.Json;
using RasConsole.Core.Rac;
using RasConsole.Core.Platform;

var here = Path.GetFullPath(args.Single());
var input = Path.Combine(here, "../../tests/Fixtures/rac-help");
var commands = new SortedDictionary<string,string[]>();
foreach (var dir in Directory.GetDirectories(input))
{
    var model = await CapabilityProvider.DiscoverCachedAsync(
        Path.Combine(dir, "root.txt"), new HelpFiles(dir), default);
    commands[Path.GetFileName(dir)] = model.Commands.Keys.Order(StringComparer.Ordinal).ToArray();
}
var clusters = RacOutput.Parse(File.ReadAllText(Path.Combine(here, "clusters.txt")))
    .Select(row => new { id = row.Get("cluster"), name = row.Get("name"),
                        host = row.Get("host"), port = int.Parse(row.Get("port")) }).ToArray();
if (clusters.Length != 2 || commands.Count < 3) throw new InvalidDataException("Missing inputs");
File.WriteAllText(Path.Combine(here, "expected.json"),
    JsonSerializer.Serialize(new {commands,clusters}, new JsonSerializerOptions {WriteIndented = true}).Replace("\r\n","\n")+"\n");

sealed class HelpFiles(string directory) : IRacTransport
{
    public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string,string>? options = null, CancellationToken cancellationToken = default)
    {
        if (command[0] != "help") throw new InvalidOperationException();
        return File.ReadAllTextAsync(Path.Combine(directory,(command.Count == 1 ? "root" : command[1]) + ".txt"), cancellationToken);
    }
}
