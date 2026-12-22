using System.Net;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

public enum UpdateState { Idle, Checking, Current, NoRelease, Available, Downloading, Ready, Failed }

/// <summary>Looks for a newer release, by request or when a window or the tray menu is opened, and installs it only when the user asks. Used from the UI thread only.</summary>
public static class Updater
{
    static readonly TimeSpan s_fresh = TimeSpan.FromMinutes(10);
    static DateTime s_checked, s_tried;
    static CancellationTokenSource? s_download;
    static string? s_package;

    public static event Action? Changed;
    public static UpdateState State { get; private set; }
    /// <summary>The newer release, if there is one.</summary>
    public static ReleaseInfo? Release { get; private set; }
    /// <summary>What is new in it, as plain text.</summary>
    public static string Notes { get; private set; } = "";
    public static double Progress { get; private set; }
    public static string? Error { get; private set; }

    // Replaced by tests.
    internal static HttpClient Http = CreateHttp();
    internal static string Target = UpdateInstaller.TargetOf(Environment.ProcessPath!);
    /// <summary>Only the native program is a whole one. A build with the .NET runtime beside it is for development.</summary>
    internal static bool Replaceable = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
    internal static Action<string> Install = InstallNow;
    internal static Func<bool> Busy = () => Recording.RecordingSession.IsActive || Recording.ClipEditor.IsOpen || Capture.CaptureSession.IsActive || LongShot.LongShotSession.IsActive;

    /// <summary>False for copies built from source and for folders that need an administrator.</summary>
    public static bool CanInstall => Replaceable && Release?.Asset is not null && UpdateInstaller.CanReplace(Target);

    static void Set(UpdateState state, string? error = null) { (State, Error) = (state, error); Changed?.Invoke(); }

    public static async Task CheckAsync()
    {
        if (Settled) return;
        Release = null;
        Set(UpdateState.Checking);
        try { Take(await AskAsync()); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { Set(UpdateState.Failed, L.T("Could not check: {0}", e.Message)); }
    }

    /// <summary>For the moments when the settings or the tray menu open. Asks at most every ten minutes, and a failure stays unmentioned.</summary>
    public static void LookQuietly()
    {
        var now = DateTime.UtcNow;
        if (!App.Config.LookForUpdates || Settled || now - s_checked < s_fresh || now - s_tried < TimeSpan.FromMinutes(1)) return;
        s_tried = now;
        Ui.Run("update", async () =>
        {
            try
            {
                var answer = await AskAsync();
                // The user may have started something in the meantime.
                if (!Settled) Take(answer);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { Log.Info("update", "The quiet check got no answer"); }
        });
    }

    static bool Settled => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready;

    static async Task<string?> AskAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateFeed.LatestRelease);
        request.Headers.UserAgent.ParseAdd("OpenMSnip");
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    static void Take(string? answer)
    {
        s_checked = DateTime.UtcNow;
        var release = answer is null ? null : UpdateFeed.Parse(answer, UpdateFeed.Architecture);
        bool newer = release is not null && release.Version > Version.Parse(App.Version);
        (Release, Notes) = newer ? (release, ReleaseNotes.Read(answer!)) : (null, "");
        Set(release is null ? UpdateState.NoRelease : newer ? UpdateState.Available : UpdateState.Current);
    }

    /// <summary>Looks again when the last answer is old, so that nobody installs a release that was replaced meanwhile.</summary>
    public static Task RefreshAsync() => DateTime.UtcNow - s_checked > s_fresh ? CheckAsync() : Task.CompletedTask;

    /// <summary>Downloads and checks the package, then installs it unless something is being captured or recorded.</summary>
    public static async Task DownloadAsync()
    {
        if (State != UpdateState.Available || Release is not { Asset: not null } release) return;
        using var cancel = s_download = new CancellationTokenSource();
        Progress = 0;
        Set(UpdateState.Downloading);
        int shown = 0;
        // Reports arrive from other threads; only whole percents are worth a redraw.
        var progress = new Relay(p => { int percent = (int)(p * 100); if (Interlocked.Exchange(ref shown, percent) != percent) Ui.Post(() => { if (State == UpdateState.Downloading) { Progress = p; Changed?.Invoke(); } }); });
        try
        {
            s_package = await UpdateInstaller.PrepareAsync(Http, release, progress, cancel.Token);
            Set(UpdateState.Ready);
        }
        catch (OperationCanceledException) { Set(UpdateState.Available); return; }
        catch (Exception e) when (e is HttpRequestException or UpdateException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn("update", "Downloading failed", e);
            Set(UpdateState.Failed, L.T("The update was not installed: {0}", e.Message));
            return;
        }
        finally { s_download = null; }
        if (!Busy()) Restart();
    }

    public static void Cancel() => s_download?.Cancel();

    public static void Restart()
    {
        if (State != UpdateState.Ready || s_package is not { } package) return;
        if (Busy()) { Changed?.Invoke(); return; }
        try { Install(package); }
        catch (Exception e) when (e is UpdateException or System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error("update", "Starting the installer failed", e);
            Set(UpdateState.Failed, L.T("The update was not installed: {0}", e.Message));
        }
    }

    static void InstallNow(string package)
    {
        List<string> arguments = [];
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--allow-second")) arguments.Add("--allow-second");
        if (Array.IndexOf(args, "--data") >= 0) arguments.AddRange(["--data", AppConfig.Directory]);
        Log.Info("update", $"Installing {Release?.Version.ToString(3)}");
        UpdateInstaller.Launch(package, Target, arguments);
        App.Controller.Quit();
    }

    /// <summary>Tells how the last update ended and removes what it left.</summary>
    public static void ReportResult()
    {
        var result = UpdateInstaller.TakeResult();
        if (result is { Succeeded: true }) Ui.After(600, () => Toast.Show(L.T("Updated to version {0}", result.Version), seconds: 4));
        else if (result is not null) Ui.After(600, () => Toast.Show(L.T("The update was not installed: {0}", result.Error), ToastKind.Error, seconds: 8));
        _ = Task.Run(() => UpdateInstaller.CleanUpAsync(result is { Succeeded: true } ? Target : null));
    }

    internal static void Reset() { (Release, Notes, s_package, s_checked, s_tried) = (null, "", null, default, default); Set(UpdateState.Idle); }

    sealed class Relay(Action<double> report) : IProgress<double> { public void Report(double value) => report(value); }

    static HttpClient CreateHttp()
    {
#if DEBUG
        // Lets a debug build update itself from a folder with "latest.json" and the package. Not part of release builds.
        if (Environment.GetEnvironmentVariable("OPENMSNIP_UPDATE_FOLDER") is { Length: > 0 } folder) return new HttpClient(new FolderHandler(folder));
#endif
        return Translator.SharedHttp;
    }

#if DEBUG
    internal sealed class FolderHandler(string folder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var url = request.RequestUri!;
            var path = Path.Combine(folder, url.AbsoluteUri == UpdateFeed.LatestRelease ? "latest.json" : Path.GetFileName(url.AbsolutePath));
            return Task.FromResult(File.Exists(path) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(path)) } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
#endif
}

/// <summary>Entry in the current user's Run key.</summary>
public static class Autostart
{
    const string Name = "OpenMSnip";
    // Replaced by tests.
    internal static string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Program => $"\"{Environment.ProcessPath}\"";
    static string Command => $"{Program} {Startup.Background}";

    public static bool IsEnabled
    {
        get { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue(Name) is string s && s.StartsWith(Program, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>Version 0.1.0 wrote the entry without the argument that keeps the window closed.</summary>
    public static void Refresh() { if (IsEnabled) Set(true); }

    public static void Set(bool on)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue(Name, Command); else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
