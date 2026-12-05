using System.Text.Json;
using RasConsole.Core.Models;

namespace RasConsole.Core.Com;

public static class ComRecordWire
{
    public const string Prefix = "RasConsole.ComRecords/1 ";
    public static string Encode(IEnumerable<RacRecord> records) => Prefix + JsonSerializer.Serialize(records.ToArray());
    public static IReadOnlyList<RacRecord> Decode(string text) =>
        JsonSerializer.Deserialize<List<RacRecord>>(text[Prefix.Length..]) ?? throw new FormatException("Пустой список COM.");
}
