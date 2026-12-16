using System.Security.Cryptography;
using System.IO;
using System.Text;
using System.Text.Json;
using WpfApp1.Models;

namespace WpfApp1.Services;

public sealed record AppSettings(BitgetAccountApi AccountApi, string ApiKey, string ApiSecret,
    string ApiPassphrase, string SqlConnectionString)
{
    private const string EntropyText = "WpfApp1.BitgetAnalytics.v1";
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WpfApp1", "BitgetAnalytics", "settings.json");

    public BitgetCredentials Credentials => new(ApiKey, ApiSecret, ApiPassphrase);
    public IReadOnlyList<BitgetAccountProfile> Accounts { get; init; } = [];
    public IReadOnlyList<BitgetAccountProfile> EffectiveAccounts => Accounts.Count > 0
        ? Accounts : string.IsNullOrWhiteSpace(ApiKey) ? [] : [new BitgetAccountProfile("main", "主帳號", AccountApi, ApiKey, ApiSecret, ApiPassphrase)];

    public static AppSettings Empty { get; } = new(BitgetAccountApi.Classic, "", "", "", "");

    public static AppSettings Load()
    {
        if (!File.Exists(SettingsPath)) return Empty;
        var stored = JsonSerializer.Deserialize<StoredSettings>(File.ReadAllText(SettingsPath));
        if (stored is null) return Empty;
        var settings = new AppSettings(Enum.TryParse<BitgetAccountApi>(stored.AccountApi, out var api) ? api : BitgetAccountApi.Classic,
            Unprotect(stored.ProtectedApiKey), Unprotect(stored.ProtectedApiSecret),
            Unprotect(stored.ProtectedPassphrase), Unprotect(stored.ProtectedSqlConnection));
        if (stored.ProtectedAccounts is null) return settings;
        return settings with
        {
            Accounts = stored.ProtectedAccounts.Select(a => new BitgetAccountProfile(a.Id, a.Name,
                Enum.TryParse<BitgetAccountApi>(a.AccountApi, out var accountApi) ? accountApi : BitgetAccountApi.Classic,
                Unprotect(a.ProtectedApiKey), Unprotect(a.ProtectedApiSecret), Unprotect(a.ProtectedPassphrase))).ToArray()
        };
    }

    public void Save()
    {
        var stored = new StoredSettings(AccountApi.ToString(), Protect(ApiKey), Protect(ApiSecret),
            Protect(ApiPassphrase), Protect(SqlConnectionString), Accounts.Select(a => new StoredAccount(a.Id, a.Name,
                a.AccountApi.ToString(), Protect(a.ApiKey), Protect(a.ApiSecret), Protect(a.Passphrase))).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(stored, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static byte[] Entropy => Encoding.UTF8.GetBytes(EntropyText);
    private static string Protect(string value) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
    private static string Unprotect(string value) => string.IsNullOrEmpty(value)
        ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));

    private sealed record StoredAccount(string Id, string Name, string AccountApi, string ProtectedApiKey,
        string ProtectedApiSecret, string ProtectedPassphrase);
    private sealed record StoredSettings(string AccountApi, string ProtectedApiKey, string ProtectedApiSecret,
        string ProtectedPassphrase, string ProtectedSqlConnection, StoredAccount[]? ProtectedAccounts = null);
}

public sealed record BitgetAccountProfile(string Id, string Name, BitgetAccountApi AccountApi,
    string ApiKey, string ApiSecret, string Passphrase)
{
    public BitgetCredentials Credentials => new(ApiKey, ApiSecret, Passphrase);
}
