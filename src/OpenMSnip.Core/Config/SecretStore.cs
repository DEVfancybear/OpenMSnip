using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace OpenMSnip.Core;

/// <summary>API keys in secrets.json, encrypted with Windows data protection for the current user.</summary>
public static partial class SecretStore
{
    static readonly Lock s_lock = new();
    static Dictionary<string, string>? s_items;

    static string FilePath => Path.Combine(AppConfig.Directory, "secrets.json");

    static Dictionary<string, string> Items()
    {
        if (s_items is not null) return s_items;
        try { return s_items = File.Exists(FilePath) ? JsonSerializer.Deserialize(File.ReadAllText(FilePath), CoreJson.Default.DictionaryStringString) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn("secrets", "Reading secrets.json failed", e); return s_items = []; }
    }

    public static string Get(string id)
    {
        lock (s_lock)
        {
            if (!Items().TryGetValue(id, out var text)) return "";
            try { return Encoding.UTF8.GetString(Transform(Convert.FromBase64String(text), protect: false)); }
            catch (Exception e) when (e is Win32Exception or FormatException) { Log.Warn("secrets", "A stored key cannot be decrypted by this user", e); return ""; }
        }
    }

    public static void Set(string id, string value)
    {
        lock (s_lock)
        {
            var items = Items();
            if (value.Length == 0) items.Remove(id); else items[id] = Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(value), protect: true));
            Directory.CreateDirectory(AppConfig.Directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(items, CoreJson.Default.DictionaryStringString));
            File.Move(temp, FilePath, overwrite: true);
        }
    }

    /// <summary>Forgets the cached file, for tests that change the folder.</summary>
    public static void Reload() { lock (s_lock) s_items = null; }

    [StructLayout(LayoutKind.Sequential)] unsafe struct Blob { public int Size; public byte* Data; }
    [LibraryImport("crypt32.dll", SetLastError = true)] private static unsafe partial int CryptProtectData(Blob* input, nint description, nint entropy, nint reserved, nint prompt, uint flags, Blob* output);
    [LibraryImport("crypt32.dll", SetLastError = true)] private static unsafe partial int CryptUnprotectData(Blob* input, nint description, nint entropy, nint reserved, nint prompt, uint flags, Blob* output);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(nint memory);

    // SAFETY: Windows reads the input only during the call, while the array is pinned. The output belongs to this process until LocalFree and is copied before.
    static unsafe byte[] Transform(byte[] data, bool protect)
    {
        const uint noUi = 1;
        fixed (byte* p = data)
        {
            Blob input = new() { Size = data.Length, Data = p }, output;
            int ok = protect ? CryptProtectData(&input, 0, 0, 0, 0, noUi, &output) : CryptUnprotectData(&input, 0, 0, 0, 0, noUi, &output);
            if (ok == 0) throw new Win32Exception();
            try { return new ReadOnlySpan<byte>(output.Data, output.Size).ToArray(); }
            finally { LocalFree((nint)output.Data); }
        }
    }
}
