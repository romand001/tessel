using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Persists remote agent pairing tokens encrypted with Windows DPAPI (CurrentUser scope)
/// under <c>%LocalAppData%\Tessel\credentials.bin.json</c> so tokens never appear in plaintext settings.
/// </summary>
public sealed class DpapiCredentialStore : ICredentialStore
{
    private const uint CryptProtectUiForbidden = 0x01;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Tessel.RemoteAgent.Credentials.v1");

    private readonly object _sync = new();
    private readonly string _filePath;

    public DpapiCredentialStore()
        : this(GetDefaultCredentialsPath())
    {
    }

    public DpapiCredentialStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Credentials file path cannot be empty.", nameof(filePath));
        }
        _filePath = Path.GetFullPath(filePath);
    }

    public string? GetToken(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return null;
        lock (_sync)
        {
            Dictionary<string, string> blobs = ReadMap();
            if (!blobs.TryGetValue(deviceId, out string? base64) || string.IsNullOrWhiteSpace(base64))
            {
                return null;
            }

            try
            {
                byte[] encrypted = Convert.FromBase64String(base64);
                byte[]? plain = UnprotectBytes(encrypted);
                return plain is not null ? Encoding.UTF8.GetString(plain) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public void SaveToken(string deviceId, string token)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrEmpty(token)) return;
        lock (_sync)
        {
            Dictionary<string, string> blobs = ReadMap();
            byte[] plain = Encoding.UTF8.GetBytes(token);
            byte[]? encrypted = ProtectBytes(plain);
            if (encrypted is null) return;

            blobs[deviceId] = Convert.ToBase64String(encrypted);
            WriteMapAtomic(blobs);
        }
    }

    public void DeleteToken(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (_sync)
        {
            Dictionary<string, string> blobs = ReadMap();
            if (blobs.Remove(deviceId))
            {
                WriteMapAtomic(blobs);
            }
        }
    }

    private Dictionary<string, string> ReadMap()
    {
        try
        {
            if (!File.Exists(_filePath)) return new Dictionary<string, string>(StringComparer.Ordinal);
            string json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void WriteMapAtomic(Dictionary<string, string> blobs)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(blobs));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch
        {
            // Best-effort atomic persist
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch { /* ignore */ }
            }
        }
    }

    private static string GetDefaultCredentialsPath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root)) root = AppContext.BaseDirectory;
        return Path.Combine(root, "Tessel", "credentials.bin.json");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[]? ProtectBytes(byte[] plain)
    {
        DataBlob inBlob = AllocBlob(plain);
        DataBlob entropyBlob = AllocBlob(Entropy);
        DataBlob outBlob = default;
        try
        {
            if (!CryptProtectData(ref inBlob, "TesselAgentToken", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return null;
            }
            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static byte[]? UnprotectBytes(byte[] encrypted)
    {
        DataBlob inBlob = AllocBlob(encrypted);
        DataBlob entropyBlob = AllocBlob(Entropy);
        DataBlob outBlob = default;
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return null;
            }
            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DataBlob AllocBlob(byte[] data)
    {
        IntPtr ptr = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, ptr, data.Length);
        return new DataBlob { cbData = data.Length, pbData = ptr };
    }

    private static void FreeHGlobalBlob(DataBlob blob)
    {
        if (blob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(blob.pbData);
    }
}
