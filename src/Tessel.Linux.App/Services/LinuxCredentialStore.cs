using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tessel.Core;

namespace Tessel.Linux.App.Services;

/// <summary>
/// Secure Linux remote-agent pairing token store backed primarily by FreeDesktop Secret Service
/// (<c>secret-tool</c> over <c>org.freedesktop.secrets</c>, passing secrets exclusively over stdin)
/// with an authenticated AES-256-GCM (<c>0600</c>) fallback store at
/// <c>$XDG_DATA_HOME/tessel/credentials.enc</c> when no Secret Service keyring daemon is active.
/// Tokens are never written in plaintext or stored inside <c>settings.json</c>.
/// </summary>
public sealed class LinuxCredentialStore : ICredentialStore
{
    public const string ServiceName = "com.tessel.remote-agent.tokens";

    private readonly object _sync = new();
    private readonly string _fallbackStorePath;
    private readonly string _fallbackKeyPath;
    private readonly bool _useSecretTool;

    public LinuxCredentialStore()
        : this(GetDefaultDataDir(), useSecretTool: OperatingSystem.IsLinux())
    {
    }

    public LinuxCredentialStore(string dataDirectory, bool useSecretTool = false)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("Data directory cannot be empty.", nameof(dataDirectory));
        }

        string root = Path.GetFullPath(dataDirectory);
        _fallbackStorePath = Path.Combine(root, "credentials.enc");
        _fallbackKeyPath = Path.Combine(root, ".keyring.key");
        _useSecretTool = useSecretTool && OperatingSystem.IsLinux();
    }

    public string FallbackStorePath => _fallbackStorePath;

    public string? GetToken(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return null;
        string id = deviceId.Trim();

        lock (_sync)
        {
            if (_useSecretTool && TrySecretToolLookup(id, out string? secret) && !string.IsNullOrEmpty(secret))
            {
                return secret;
            }

            Dictionary<string, string> fallback = LoadEncryptedMap();
            return fallback.TryGetValue(id, out string? token) ? token : null;
        }
    }

    public void SaveToken(string deviceId, string token)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) throw new ArgumentException("Device ID cannot be empty.", nameof(deviceId));
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Token cannot be empty.", nameof(token));
        string id = deviceId.Trim();

        lock (_sync)
        {
            if (_useSecretTool && TrySecretToolStore(id, token))
            {
                // Remove any stale fallback copy when primary Secret Service succeeds
                Dictionary<string, string> existing = LoadEncryptedMap();
                if (existing.Remove(id))
                {
                    SaveEncryptedMap(existing);
                }

                return;
            }

            Dictionary<string, string> map = LoadEncryptedMap();
            map[id] = token;
            SaveEncryptedMap(map);
        }
    }

    public void DeleteToken(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        string id = deviceId.Trim();

        lock (_sync)
        {
            if (_useSecretTool)
            {
                TrySecretToolClear(id);
            }

            Dictionary<string, string> map = LoadEncryptedMap();
            if (map.Remove(id))
            {
                SaveEncryptedMap(map);
            }
        }
    }

    public static string GetDefaultDataDir()
    {
        string? xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgData))
        {
            return Path.Combine(xdgData.Trim(), "tessel");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            return Path.Combine(home, ".local", "share", "tessel");
        }

        return Path.Combine(AppContext.BaseDirectory, "tessel-data");
    }

    private static bool TrySecretToolLookup(string deviceId, out string? token)
    {
        token = null;
        try
        {
            var psi = new ProcessStartInfo("secret-tool")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("lookup");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("device-id");
            psi.ArgumentList.Add(deviceId);

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;
            string output = proc.StandardOutput.ReadToEnd().TrimEnd('\r', '\n');
            if (!proc.WaitForExit(3000) || proc.ExitCode != 0)
            {
                return false;
            }

            token = output;
            return !string.IsNullOrEmpty(output);
        }
        catch
        {
            return false;
        }
    }

    private static bool TrySecretToolStore(string deviceId, string token)
    {
        try
        {
            var psi = new ProcessStartInfo("secret-tool")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("store");
            psi.ArgumentList.Add($"--label=Tessel Agent Token ({deviceId})");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("device-id");
            psi.ArgumentList.Add(deviceId);

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;

            // Pass token strictly via stdin (never command-line argv)
            proc.StandardInput.Write(token);
            proc.StandardInput.Close();

            return proc.WaitForExit(3000) && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TrySecretToolClear(string deviceId)
    {
        try
        {
            var psi = new ProcessStartInfo("secret-tool")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("clear");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("device-id");
            psi.ArgumentList.Add(deviceId);

            using Process? proc = Process.Start(psi);
            proc?.WaitForExit(3000);
        }
        catch
        {
            // Ignore missing secret-tool daemon
        }
    }

    private Dictionary<string, string> LoadEncryptedMap()
    {
        if (!File.Exists(_fallbackStorePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            byte[] blob = File.ReadAllBytes(_fallbackStorePath);
            // Layout: [12-byte nonce][16-byte tag][ciphertext]
            if (blob.Length < 28)
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            byte[] key = GetOrCreateEncryptionKey();
            ReadOnlySpan<byte> nonce = blob.AsSpan(0, 12);
            ReadOnlySpan<byte> tag = blob.AsSpan(12, 16);
            ReadOnlySpan<byte> cipher = blob.AsSpan(28);
            byte[] plain = new byte[cipher.Length];

            using var aes = new AesGcm(key, tagSizeInBytes: 16);
            aes.Decrypt(nonce, cipher, tag, plain);

            return JsonSerializer.Deserialize(plain, AppSettingsJsonContext.Default.DictionaryStringString)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void SaveEncryptedMap(Dictionary<string, string> map)
    {
        string? dir = Path.GetDirectoryName(_fallbackStorePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            SetOwnerOnlyDirPermissions(dir);
        }

        byte[] key = GetOrCreateEncryptionKey();
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(map, AppSettingsJsonContext.Default.DictionaryStringString);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] cipher = new byte[plain.Length];

        using (var aes = new AesGcm(key, tagSizeInBytes: 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        byte[] blob = new byte[12 + 16 + cipher.Length];
        nonce.CopyTo(blob, 0);
        tag.CopyTo(blob, 12);
        cipher.CopyTo(blob, 28);

        string tempPath = $"{_fallbackStorePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, blob);
            SetOwnerOnlyFilePermissions(tempPath);
            File.Move(tempPath, _fallbackStorePath, overwrite: true);
            SetOwnerOnlyFilePermissions(_fallbackStorePath);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private byte[] GetOrCreateEncryptionKey()
    {
        string? dir = Path.GetDirectoryName(_fallbackKeyPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            SetOwnerOnlyDirPermissions(dir);
        }

        byte[] seed;
        if (File.Exists(_fallbackKeyPath))
        {
            seed = File.ReadAllBytes(_fallbackKeyPath);
        }
        else
        {
            seed = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(_fallbackKeyPath, seed);
            SetOwnerOnlyFilePermissions(_fallbackKeyPath);
        }

        // Bind derived key to local machine-id when available alongside user-owned 0600 seed
        string machineId = string.Empty;
        try
        {
            if (File.Exists("/etc/machine-id"))
            {
                machineId = File.ReadAllText("/etc/machine-id").Trim();
            }
        }
        catch
        {
            // Optional machine binding
        }

        byte[] salt = Encoding.UTF8.GetBytes($"tessel-linux-cred-v1:{Environment.UserName}:{machineId}");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(seed);
        sha.AppendData(salt);
        return sha.GetHashAndReset();
    }

    private static void SetOwnerOnlyFilePermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch
            {
                // Ignore unsupported filesystem chmod
            }
        }
    }

    private static void SetOwnerOnlyDirPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch
            {
                // Ignore unsupported filesystem chmod
            }
        }
    }
}
