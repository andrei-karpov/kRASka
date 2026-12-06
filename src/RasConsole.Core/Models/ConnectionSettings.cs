using System.Text.Json.Serialization;

namespace RasConsole.Core.Models;

public sealed class ConnectionSettings
{
    public string RacPath { get; set; } = "";
    public string RasPath { get; set; } = "";
    public string Endpoint { get; set; } = "127.0.0.1:1545";
    public string AgentEndpoint { get; set; } = "localhost:1540";
    public string Theme { get; set; } = "Dark";
    public bool UseWindowsAuthentication { get; set; }
    public bool LaunchLocalRas { get; set; }
    public string AgentUser { get; set; } = "";
    public string ClusterUser { get; set; } = "";
    [JsonIgnore] public string InfobaseUser { get; set; } = "";
    public string ClusterAuthentication { get; set; } = "";
    public string AgentAuthentication { get; set; } = "";
    [JsonIgnore] public string InfobaseAuthentication { get; set; } = "";
    public string AgentKey { get; set; } = "";
    public string ClusterKey { get; set; } = "";
    [JsonIgnore] public string AgentPassword { get; set; } = "";
    [JsonIgnore] public string ClusterPassword { get; set; } = "";
    [JsonIgnore] public string InfobasePassword { get; set; } = "";
    public ConnectionSettings Clone() => (ConnectionSettings)MemberwiseClone();
    public void Validate()
    {
        if (!UseWindowsAuthentication)
        {
            if (!File.Exists(RacPath)) throw new InvalidOperationException("Выберите существующий rac.exe из платформы 1С.");
            ValidateEndpoint(Endpoint);
        }
        if (UseWindowsAuthentication || LaunchLocalRas) ValidateEndpoint(AgentEndpoint);
    }
    public static void ValidateEndpoint(string value)
    {
        if (!Uri.TryCreate("tcp://" + value, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host)
            || uri.Port is < 1 or > 65535 || uri.AbsolutePath != "/" || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Укажите адрес в формате сервер:порт, например 127.0.0.1:1545.");
    }
}

public sealed record AdminContext(string? Cluster = null, string? Infobase = null, string? Server = null, string? Profile = null, string? Manager = null)
{
    public Dictionary<string, string> Options => new(StringComparer.Ordinal)
    {
        ["cluster"] = Cluster ?? "",
        ["infobase"] = Infobase ?? "",
        ["server"] = Server ?? "",
        ["name"] = Profile ?? ""
    };
}

public sealed class RacRecord : Dictionary<string, string>
{
    public RacRecord() : base(StringComparer.Ordinal) { }
    public RacRecord(IEnumerable<KeyValuePair<string, string>> fields) : base(fields, StringComparer.Ordinal) { }
    public string Get(string key) => TryGetValue(key, out var value) ? value : "";
    public string DisplayName => Get("name") is { Length: > 0 } name ? name : Get("alias") is { Length: > 0 } alias ? alias : Values.FirstOrDefault() ?? "";
    public bool SameAs(RacRecord other) => Count == other.Count && this.All(p => other.TryGetValue(p.Key, out var v) && v == p.Value);
}
