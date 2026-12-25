using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenMSnip.Core;

public sealed class UpdateException(string message) : Exception(message);

/// <summary>What the installer leaves for the program that starts after it.</summary>
public sealed record UpdateResult([property: JsonPropertyName("Succeeded")] bool Succeeded, [property: JsonPropertyName("Version")] string Version, [property: JsonPropertyName("Error")] string Error);

/// <summary>
/// Downloads a package, checks it, and replaces the program files. The replacing is done by the new program, started
/// from the unpacked package, after the old one has ended. Every replaced file is kept until all of them are in place.
/// The target is either the folder of an unpacked package, or a program file that was downloaded alone.
/// </summary>
public static class UpdateInstaller
{
    public const string Executable = "OpenMSnip.exe";
    /// <summary>List of the files of a package, one relative path per line.</summary>
    public const string Manifest = "OpenMSnip.files";
    const long MaxUnpacked = 1_500_000_000;
    static readonly SearchValues<char> s_random = SearchValues.Create("0123456789abcdef");

    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenMSnip", "update");
    static string ResultPath => Path.Combine(Folder, "result.json");

    /// <summary>What an update replaces for the program at this path.</summary>
    public static string TargetOf(string program)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(program))!;
        return File.Exists(Path.Combine(folder, Manifest)) && ReadManifest(folder).Contains(Path.GetFileName(program), StringComparer.OrdinalIgnoreCase) ? folder : program;
    }

    static string FolderOf(string target) => File.Exists(target) ? Path.GetDirectoryName(target)! : target;

    /// <summary>The program and the folder must exist, and this user must be allowed to write there.</summary>
    public static bool CanReplace(string target)
    {
        if (!File.Exists(target) && (!File.Exists(Path.Combine(target, Manifest)) || !File.Exists(Path.Combine(target, Executable)))) return false;
        var probe = Path.Combine(FolderOf(target), $".write-test-{Guid.NewGuid():N}");
        try { using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { } return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- download ----

    /// <summary>Returns the folder with the checked and unpacked package.</summary>
    public static async Task<string> PrepareAsync(HttpClient http, ReleaseInfo release, IProgress<double>? progress, CancellationToken cancel)
    {
        var asset = release.Asset ?? throw new UpdateException(L.T("This release has no package for this computer"));
        var work = Path.Combine(Folder, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(work);
        try
        {
            var zip = Path.Combine(work, "package.zip");
            await DownloadAsync(http, asset, zip, progress, cancel);
            var files = Path.Combine(work, "files");
            await Task.Run(() => { Unpack(zip, files); Check(files, release.Version); File.Delete(zip); }, cancel);
            return files;
        }
        catch { TryDelete(work); throw; }
    }

    /// <summary>Pauses before the second and the third try. Tests make them shorter.</summary>
    internal static TimeSpan[] Pauses { get; set; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>Gets the package. When the connection breaks, the rest is asked for and what is there already is kept.</summary>
    static async Task DownloadAsync(HttpClient http, UpdateAsset asset, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        for (int i = 0; ; i++)
        {
            Exception problem;
            try
            {
                if (await DownloadRestAsync(http, asset, output, hash, progress, cancel)) break;
                problem = new UpdateException(L.T("The downloaded file is damaged. Nothing was changed"));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { problem = new UpdateException(L.T("The service did not answer in time")); }
            catch (HttpRequestException e) when (e.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError) { problem = e; }
            if (i >= Pauses.Length) ExceptionDispatchInfo.Throw(problem);
            Log.Warn("update", $"The download stopped at {output.Position} of {asset.Size} bytes and goes on", problem);
            await Task.Delay(Pauses[i], cancel);
        }
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != asset.Sha256) throw new UpdateException(L.T("The downloaded file is damaged. Nothing was changed"));
    }

    /// <summary>One request for everything that is still missing. False when the answer ended too early.</summary>
    static async Task<bool> DownloadRestAsync(HttpClient http, UpdateAsset asset, FileStream output, IncrementalHash hash, IProgress<double>? progress, CancellationToken cancel)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stall.CancelAfter(TimeSpan.FromSeconds(60));
        using var request = new HttpRequestMessage(HttpMethod.Get, asset.Url);
        request.Headers.UserAgent.ParseAdd("OpenMSnip");
        if (output.Position > 0) request.Headers.Range = new(output.Position, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();
        // A server that does not know parts sends everything once more.
        if (output.Position > 0 && !(response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == output.Position))
        {
            output.SetLength(0);
            hash.GetHashAndReset();
            if (response.StatusCode == HttpStatusCode.PartialContent) return false;
        }
        await using var input = await response.Content.ReadAsStreamAsync(stall.Token);
        var buffer = new byte[1 << 16];
        while (true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(60));
            int n;
            // Problems of the disk have the same type, but another try does not help against them.
            try { n = await input.ReadAsync(buffer, stall.Token); } catch (IOException e) { throw new HttpRequestException(e.Message, e); }
            if (n == 0) return output.Position == asset.Size;
            if (output.Position + n > asset.Size) throw new UpdateException(L.T("The downloaded file is damaged. Nothing was changed"));
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), cancel);
            progress?.Report((double)output.Position / asset.Size);
        }
    }

    static void Unpack(string zip, string folder)
    {
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Sum(e => e.Length) > MaxUnpacked) throw new UpdateException(L.T("The package is not valid"));
        // Refuses entries that would land outside the folder.
        archive.ExtractToDirectory(folder);
    }

    /// <summary>The package must hold this program in exactly the announced version.</summary>
    internal static void Check(string folder, Version version)
    {
        try
        {
            var files = ReadManifest(folder);
            bool complete = files.Contains(Executable) && files.All(f => File.Exists(Path.Combine(folder, f)));
            if (complete && FileVersionInfo.GetVersionInfo(Path.Combine(folder, Executable)) is var v && new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) == version) return;
        }
        catch (IOException e) { Log.Warn("update", "Checking the package failed", e); }
        throw new UpdateException(L.T("The package is not valid"));
    }

    // ---- replace ----

    /// <summary>Relative paths inside the folder. Entries that point elsewhere are ignored.</summary>
    internal static List<string> ReadManifest(string folder)
    {
        var path = Path.Combine(folder, Manifest);
        if (!File.Exists(path)) return [];
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        return [.. File.ReadAllLines(path).Select(l => l.Trim().Replace('/', '\\')).Where(l => l.Length > 0 && !Path.IsPathRooted(l) && Path.GetFullPath(Path.Combine(root, l)).StartsWith(root, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Replaces the files of the old package with those of the new one. Files that belong to neither stay untouched.
    /// When anything fails, the old files are put back. A program file that was downloaded alone keeps its name and gets no company.
    /// </summary>
    public static void Replace(string package, string target, int waitMilliseconds = 8000)
    {
        List<string> fresh = [.. ReadManifest(package).Append(Manifest).Distinct(StringComparer.OrdinalIgnoreCase)], old = [];
        if (fresh.Count < 2) throw new UpdateException(L.T("The package is not valid"));
        string? alone = null;
        if (File.Exists(target)) (fresh, alone, target) = ([Path.GetFileName(target)], Executable, FolderOf(target)); else old = ReadManifest(target);
        var backup = Path.Combine(target, BackupPrefix + Guid.NewGuid().ToString("N"));
        List<string> moved = [], written = [];
        try
        {
            Directory.CreateDirectory(backup);
            foreach (var file in fresh.Concat(old).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.Combine(target, file))) continue;
                Move(target, backup, file, waitMilliseconds);
                moved.Add(file);
            }
            foreach (var file in fresh)
            {
                var path = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                written.Add(file);
                File.Copy(Path.Combine(package, alone ?? file), path, overwrite: false);
            }
        }
        catch (Exception e)
        {
            Log.Error("update", "Replacing files failed; putting the old ones back", e);
            // One stubborn file must not keep the others from returning. The backup stays when something is missing.
            bool complete = true;
            foreach (var file in written) complete &= Try(() => Retry(() => File.Delete(Path.Combine(target, file)), waitMilliseconds));
            foreach (var file in moved) complete &= Try(() => Move(backup, target, file, waitMilliseconds));
            if (complete) TryDelete(backup);
            throw;
        }
        TryDelete(backup);
        // Folders of files that no longer exist, such as those of an older runtime.
        foreach (var folder in moved.Select(Path.GetDirectoryName).Where(d => !string.IsNullOrEmpty(d)).Distinct().OrderByDescending(d => d!.Length))
            for (var d = folder; !string.IsNullOrEmpty(d) && Path.Combine(target, d) is var full && Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any(); d = Path.GetDirectoryName(d))
                if (!Try(() => Directory.Delete(full))) break;
    }

    const string BackupPrefix = ".old-";

    static void Move(string from, string to, string file, int waitMilliseconds)
    {
        var path = Path.Combine(to, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Retry(() => File.Move(Path.Combine(from, file), path), waitMilliseconds);
    }

    /// <summary>Virus scanners and the ending program can hold a file for a moment.</summary>
    static void Retry(Action action, int waitMilliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (true)
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && clock.ElapsedMilliseconds < waitMilliseconds) { Thread.Sleep(100); }
    }

    static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("update", "A file could not be restored or removed", e); return false; }
    }

    // ---- hand-over between the two programs ----

    /// <summary>Starts the new program in installer mode. The caller must end itself right afterwards.</summary>
    public static void Launch(string package, string target, IEnumerable<string> restartArguments)
    {
        var start = new ProcessStartInfo(Path.Combine(package, Executable)) { WorkingDirectory = package, UseShellExecute = false };
        foreach (var a in (string[])["--apply-update", target, Environment.ProcessId.ToString(), Folder, .. restartArguments]) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new UpdateException(L.T("The installer could not be started"));
    }

    /// <summary>Installer mode: "--apply-update target pid folder [arguments for the restarted program]".</summary>
    public static int Run(string[] args)
    {
        if (args.Length < 4 || !int.TryParse(args[2], out int pid)) return 2;
        string package = AppContext.BaseDirectory.TrimEnd('\\'), target = Path.GetFullPath(args[1]);
        Folder = Path.GetFullPath(args[3]);
        var version = typeof(UpdateInstaller).Assembly.GetName().Version is { } v ? v.ToString(3) : "";
        var result = new UpdateResult(true, version, "");
        try
        {
            if (!CanReplace(target)) throw new UpdateException(L.T("The program folder cannot be changed"));
            if (!WaitForExit(pid, 30_000)) throw new UpdateException(L.T("OpenMSnip was still running"));
            Replace(package, target);
            Log.Info("update", $"Installed {version}");
        }
        catch (Exception e)
        {
            Log.Error("update", "The update was not installed", e);
            result = new UpdateResult(false, version, e.Message);
        }
        try { File.WriteAllText(ResultPath, JsonSerializer.Serialize(result, CoreJson.Default.UpdateResult)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("update", "Writing the result failed", e); }
        var start = new ProcessStartInfo(File.Exists(target) ? target : Path.Combine(target, Executable)) { WorkingDirectory = FolderOf(target), UseShellExecute = false };
        foreach (var a in args[4..]) start.ArgumentList.Add(a);
        try { Process.Start(start)?.Dispose(); } catch (System.ComponentModel.Win32Exception e) { Log.Error("update", "Starting the program failed", e); return 1; }
        return result.Succeeded ? 0 : 1;
    }

    static bool WaitForExit(int pid, int milliseconds)
    {
        try { using var p = Process.GetProcessById(pid); return p.WaitForExit(milliseconds); }
        catch (ArgumentException) { return true; }
    }

    /// <summary>The outcome of an update that has just run, once.</summary>
    public static UpdateResult? TakeResult()
    {
        try
        {
            if (!File.Exists(ResultPath)) return null;
            var result = JsonSerializer.Deserialize(File.ReadAllText(ResultPath), CoreJson.Default.UpdateResult);
            File.Delete(ResultPath);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Warn("update", "Reading the result failed", e); return null; }
    }

    /// <summary>Removes earlier downloads, and after a success the replaced files. The installer itself may still be ending, so this tries for a while.</summary>
    public static async Task CleanUpAsync(string? updated = null)
    {
        List<string> old = [.. Named(Folder, "", 12), .. updated is null ? [] : Named(FolderOf(updated), BackupPrefix, 32)];
        for (int i = 0; i < 20 && old.Any(Directory.Exists); i++) { foreach (var d in old) TryDelete(d); await Task.Delay(500); }
    }

    /// <summary>Folders with a prefix and a random hexadecimal name, which is how this class names them. Others are not ours.</summary>
    static IEnumerable<string> Named(string parent, string prefix, int digits) => !Directory.Exists(parent) ? [] :
        Directory.GetDirectories(parent).Where(d => Path.GetFileName(d) is var n && n.StartsWith(prefix, StringComparison.Ordinal) && n.Length == prefix.Length + digits && !n.AsSpan(prefix.Length).ContainsAnyExcept(s_random));

    static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
