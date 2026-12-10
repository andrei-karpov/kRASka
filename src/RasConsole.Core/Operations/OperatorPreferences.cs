using System.Text.Json;
using System.Text.Json.Serialization;
using RasConsole.Core.Models;

namespace RasConsole.Core.Operations;

public sealed class ConnectionBookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public ConnectionSettings Settings { get; set; } = new();
    public List<string> ReserveEndpoints { get; set; } = [];
    public bool SavePasswords { get; set; }
    public string ProtectedAgentPassword { get; set; } = "";
    public string ProtectedClusterPassword { get; set; } = "";
    public override string ToString() => Name;
}
public sealed class GridPreferences
{
    public List<string> Order { get; set; } = [];
    public List<string> Hidden { get; set; } = [];
    public Dictionary<string, double> Widths { get; set; } = [];
    public List<string> Stretch { get; set; } = [];
    public string Sort { get; set; } = "";
}
public sealed class OperatorPreferences
{
    public string SecretVaultId { get; set; } = Guid.NewGuid().ToString("N");
    public List<InfobaseAuthentication> InfobaseAuthentication { get; set; } = [];
    public List<ConnectionBookmark> Connections { get; set; } = [];
    public string SelectedConnectionId { get; set; } = "";
    public int ServerProfilesVersion { get; set; }
    public Dictionary<string, GridPreferences> Grids { get; set; } = [];
    public Dictionary<string, string> Variables { get; set; } = [];
    public int AutoRefreshSeconds { get; set; }
    public double TreeWidth { get; set; } = 320;
    public string RasServiceName { get; set; } = "1C:Enterprise 8.3 Remote Server";
    public string UpdateRepository { get; set; } = "";
    public static OperatorPreferences Load(string file) => File.Exists(file)
        ? JsonSerializer.Deserialize<OperatorPreferences>(File.ReadAllText(file)) ?? new() : new();
    public async Task SaveAsync(string file)
    {
        var temp = file + ".tmp";
        try { await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })).ConfigureAwait(false); File.Move(temp, file, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static string ConnectionKey(ConnectionSettings settings) => (settings.UseWindowsAuthentication ? "COM|" + settings.AgentEndpoint : "RAS|" + settings.Endpoint + "|" + settings.RacPath + "|" + settings.AgentUser + "|" + settings.ClusterUser + "|" + settings.InfobaseUser + "|" + settings.AgentKey + "|" + settings.ClusterKey).ToUpperInvariant();
}

public sealed class InfobaseAuthentication
{
    public string ConnectionId { get; set; } = "";
    public string Cluster { get; set; } = "";
    public string Infobase { get; set; } = "";
    public string UserName { get; set; } = "";
    public bool SavePasswords { get; set; }
    public string ProtectedPassword { get; set; } = "";
    [JsonIgnore] public string Password { get; set; } = "";
}
