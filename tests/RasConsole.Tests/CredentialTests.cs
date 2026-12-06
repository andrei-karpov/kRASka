using System.Security.Cryptography;
using System.Text.Json;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

internal static class CredentialTests
{
    public static async Task RunAsync(PlatformCapabilities capabilities, Action<bool, string> check)
    {
        var preferences = new OperatorPreferences(); var server = new ConnectionBookmark { Name = "server" }; preferences.Connections.Add(server); using var vault = new CredentialVault(preferences);
        var candidate = new ConnectionSettings { AgentPassword = "agent-secret", ClusterPassword = "cluster-secret" };
        await vault.SaveServerAsync(server, candidate, false); await vault.SaveBaseAsync(server.Id, "cluster", "base-one", "admin-one", "base-secret", false);
        check(!server.SavePasswords && server.ProtectedAgentPassword.Length == 0 && !JsonSerializer.Serialize(preferences).Contains("secret", StringComparison.Ordinal), "password persistence defaults off and serializes no plaintext");
        check(vault.Find(server.Id, "cluster", "base-one")?.Password == "base-secret" && vault.Find(server.Id, "cluster", "base-two") is null && vault.Find("another-server", "cluster", "base-one") is null, "infobase credentials isolated by connection cluster and UUID");
        var capture = new Capture(); var service = new AdministrationService(capture, capabilities, new() { InfobaseUser = "legacy", InfobasePassword = "legacy-secret" }) { InfobaseAuthentication = c => vault.Find(server.Id, c.Cluster ?? "", c.Infobase ?? "") };
        await service.ExecuteAsync("infobase info", new(Cluster: "cluster"), new Dictionary<string, string> { ["infobase"] = "base-one" });
        check(capture.Options?.GetValueOrDefault("infobase-user") == "admin-one" && capture.Options.GetValueOrDefault("infobase-pwd") == "base-secret", "infobase read resolves UUID in fields before injecting credentials");
        await service.ExecuteAsync("infobase info", new(Cluster: "cluster"), new Dictionary<string, string> { ["infobase"] = "base-two" });
        check(capture.Options?.ContainsKey("infobase-user") == false && !capture.Options.ContainsKey("infobase-pwd"), "unconfigured infobase never inherits global credentials");
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("KRASKA_TEST_SECRET_SERVICE") == "1")
        {
            try
            {
                await vault.SaveServerAsync(server, candidate, true); server.Settings = candidate;
                await vault.SaveBaseAsync(server.Id, "cluster", "base-one", "admin-one", "base-secret", true);
                var json = JsonSerializer.Serialize(preferences); check(!json.Contains("-secret", StringComparison.Ordinal) && json.Contains("ProtectedPassword", StringComparison.Ordinal), "opt-in password persistence writes ciphertext only");
                var restored = JsonSerializer.Deserialize<OperatorPreferences>(json)!; using var restoredVault = new CredentialVault(restored); var errors = await restoredVault.RestoreAsync();
                check(errors.Count == 0 && restored.Connections[0].Settings.ClusterPassword == "cluster-secret" && restoredVault.Find(server.Id, "cluster", "base-one")?.Password == "base-secret", "encrypted passwords restore for operations after restart");
                using var protection = new SecretProtection(preferences.SecretVaultId); var cipher = preferences.InfobaseAuthentication[0].ProtectedPassword;
                bool rejected = false; try { await protection.UnprotectAsync(cipher, "wrong-scope"); } catch (CryptographicException) { rejected = true; }
                check(rejected, "ciphertext cannot move to another infobase scope");
                var tampered = cipher[..^4] + "AAAA"; rejected = false; try { await protection.UnprotectAsync(tampered, server.Id + "/cluster/base-one"); } catch (Exception ex) when (ex is CryptographicException or FormatException) { rejected = true; }
                check(rejected, "tampered ciphertext rejected");
                await restoredVault.SaveServerAsync(restored.Connections[0], candidate, false); await restoredVault.SaveBaseAsync(server.Id, "cluster", "base-one", "admin-one", "base-secret", false);
                check(restored.Connections[0].ProtectedClusterPassword.Length == 0 && restored.InfobaseAuthentication[0].ProtectedPassword.Length == 0 && restored.InfobaseAuthentication[0].Password == "base-secret", "unchecking save clears persisted ciphertext and retains session password");
            }
            finally
            {
                if (OperatingSystem.IsLinux()) { using var clear = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("secret-tool") { ArgumentList = { "clear", "application", "kRASka", "vault", preferences.SecretVaultId }, UseShellExecute = false }); if (clear is not null) await clear.WaitForExitAsync(); }
            }
        }
    }
    private sealed class Capture : IRacTransport
    {
        public IReadOnlyDictionary<string, string>? Options;
        public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default) { Options = options; return Task.FromResult(""); }
    }
}
