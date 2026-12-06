using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using RasConsole.Core.Models;

namespace RasConsole.Core.Operations;

public sealed class SecretProtection(string vaultId) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1);
    private byte[]? linuxKey;
    private byte[] Scope(string purpose) => Encoding.UTF8.GetBytes("kRASka|" + vaultId + "|" + purpose);
    public async Task<string> ProtectAsync(string value, string purpose)
    {
        if (value.Length == 0) return "";
        var plain = Encoding.UTF8.GetBytes(value);
        try
        {
            if (OperatingSystem.IsWindows()) return "dpapi1:" + Convert.ToBase64String(ProtectedData.Protect(plain, Scope(purpose), DataProtectionScope.CurrentUser));
            var key = await LinuxKeyAsync(true).ConfigureAwait(false); var nonce = RandomNumberGenerator.GetBytes(12); var cipher = new byte[plain.Length]; var tag = new byte[16];
            using var aes = new AesGcm(key, 16); aes.Encrypt(nonce, plain, cipher, tag, Scope(purpose));
            return "aes1:" + Convert.ToBase64String(nonce) + ":" + Convert.ToBase64String(tag) + ":" + Convert.ToBase64String(cipher);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public async Task<string> UnprotectAsync(string value, string purpose)
    {
        if (value.Length == 0) return "";
        byte[] plain;
        if (value.StartsWith("dpapi1:", StringComparison.Ordinal) && OperatingSystem.IsWindows())
            plain = ProtectedData.Unprotect(Convert.FromBase64String(value[7..]), Scope(purpose), DataProtectionScope.CurrentUser);
        else if (value.StartsWith("aes1:", StringComparison.Ordinal) && OperatingSystem.IsLinux())
        {
            var parts = value.Split(':'); if (parts.Length != 4) throw new CryptographicException("Некорректное зашифрованное значение.");
            var cipher = Convert.FromBase64String(parts[3]); plain = new byte[cipher.Length];
            using var aes = new AesGcm(await LinuxKeyAsync(false).ConfigureAwait(false), 16);
            aes.Decrypt(Convert.FromBase64String(parts[1]), cipher, Convert.FromBase64String(parts[2]), plain, Scope(purpose));
        }
        else throw new CryptographicException("Пароль защищён другой учётной записью или операционной системой. Введите его заново.");
        try { return Encoding.UTF8.GetString(plain); } finally { CryptographicOperations.ZeroMemory(plain); }
    }
    private async Task<byte[]> LinuxKeyAsync(bool create)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (linuxKey is not null) return linuxKey;
            var value = await SecretToolAsync(["lookup", "application", "kRASka", "vault", vaultId], null, true).ConfigureAwait(false);
            if (value.Length == 0)
            {
                if (!create) throw new CryptographicException("Ключ kRASka недоступен в системном хранилище. Введите пароль заново.");
                value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                await SecretToolAsync(["store", "--label=kRASka passwords", "application", "kRASka", "vault", vaultId], value, false).ConfigureAwait(false);
            }
            linuxKey = Convert.FromBase64String(value); if (linuxKey.Length != 32) throw new CryptographicException("Некорректный ключ хранилища kRASka."); return linuxKey;
        }
        finally { gate.Release(); }
    }
    private static async Task<string> SecretToolAsync(string[] args, string? secret, bool missingAllowed)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Для сохранения паролей требуется системное хранилище секретов.");
        var start = new ProcessStartInfo("secret-tool") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start }; using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            if (!process.Start()) throw new CryptographicException("Не удалось открыть системное хранилище секретов.");
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token); var error = process.StandardError.ReadToEndAsync(timeout.Token);
            if (secret is not null) await process.StandardInput.WriteLineAsync(secret).ConfigureAwait(false); process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); var result = (await output.ConfigureAwait(false)).Trim(); var diagnostic = await error.ConfigureAwait(false);
            if (process.ExitCode != 0 && !(missingAllowed && process.ExitCode == 1 && diagnostic.Length == 0)) throw new CryptographicException("Системное хранилище секретов недоступно. Разблокируйте связку ключей для сохранения паролей.");
            return result;
        }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw new CryptographicException("Системное хранилище секретов не ответило. Пароль не сохранён."); }
        catch (System.ComponentModel.Win32Exception) { throw new CryptographicException("Для сохранения паролей установите secret-tool и службу Secret Service."); }
    }
    public void Dispose() { if (linuxKey is not null) CryptographicOperations.ZeroMemory(linuxKey); gate.Dispose(); }
}

public sealed class CredentialVault(OperatorPreferences preferences) : IDisposable
{
    private readonly SecretProtection protection = new(preferences.SecretVaultId);
    public async Task<IReadOnlyList<string>> RestoreAsync()
    {
        var errors = new List<string>();
        foreach (var server in preferences.Connections.Where(s => s.SavePasswords))
            try { server.Settings.AgentPassword = await protection.UnprotectAsync(server.ProtectedAgentPassword, server.Id + "/agent").ConfigureAwait(false); server.Settings.ClusterPassword = await protection.UnprotectAsync(server.ProtectedClusterPassword, server.Id + "/cluster").ConfigureAwait(false); }
            catch (Exception ex) when (ex is CryptographicException or FormatException) { errors.Add("Введите пароли сервера «" + server.Name + "» заново: хранилище недоступно."); }
        foreach (var entry in preferences.InfobaseAuthentication.Where(s => s.SavePasswords))
            try { entry.Password = await protection.UnprotectAsync(entry.ProtectedPassword, BasePurpose(entry)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is CryptographicException or FormatException) { errors.Add("Введите пароль администратора базы заново: хранилище недоступно."); }
        return errors;
    }
    public async Task SaveServerAsync(ConnectionBookmark server, ConnectionSettings candidate, bool savePasswords)
    {
        var agent = savePasswords ? await protection.ProtectAsync(candidate.AgentPassword, server.Id + "/agent").ConfigureAwait(false) : "";
        var cluster = savePasswords ? await protection.ProtectAsync(candidate.ClusterPassword, server.Id + "/cluster").ConfigureAwait(false) : "";
        server.ProtectedAgentPassword = agent; server.ProtectedClusterPassword = cluster; server.SavePasswords = savePasswords;
    }
    public InfobaseAuthentication? Find(string connection, string cluster, string infobase) => preferences.InfobaseAuthentication.FirstOrDefault(e => e.ConnectionId == connection && e.Cluster == cluster && e.Infobase == infobase);
    private static string BasePurpose(InfobaseAuthentication entry) => entry.ConnectionId + "/" + entry.Cluster + "/" + entry.Infobase;
    public async Task SaveBaseAsync(string connection, string cluster, string infobase, string user, string password, bool savePasswords)
    {
        var entry = new InfobaseAuthentication { ConnectionId = connection, Cluster = cluster, Infobase = infobase, UserName = user, Password = password, SavePasswords = savePasswords };
        entry.ProtectedPassword = savePasswords ? await protection.ProtectAsync(password, BasePurpose(entry)).ConfigureAwait(false) : "";
        var old = Find(connection, cluster, infobase); if (old is not null) preferences.InfobaseAuthentication.Remove(old); preferences.InfobaseAuthentication.Add(entry);
    }
    public void Dispose() => protection.Dispose();
}
