using System.Net;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>Looks for a newer release, by request or when a window or the tray menu is opened, and installs it. <see cref="AutoUpdate"/> does so without a request. Used from the UI thread only.</summary>
public static class Updater
{
    static readonly TimeSpan s_fresh = TimeSpan.FromMinutes(10);
    static DateTime s_checked, s_tried;
    static CancellationTokenSource? s_download;

    public static event Action? Changed;
    public static UpdateState State { get; private set; } = new UpdateState.Idle();
    /// <summary>The newer release, if there is one.</summary>
    public static Offer? Offer => State switch
    {
        UpdateState.Available a => a.Offer, UpdateState.Downloading d => d.Offer, UpdateState.Ready r => r.Offer, UpdateState.Failed f => f.Offer,
        UpdateState.Idle or UpdateState.Checking or UpdateState.Current or UpdateState.NoRelease => null,
    };

    // Replaced by tests.
    internal static HttpClient Http = CreateHttp();
    internal static string Target = UpdateInstaller.TargetOf(Environment.ProcessPath!);
    /// <summary>Only the native program is a whole one. A build with the .NET runtime beside it is for development.</summary>
    internal static bool Replaceable = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
    /// <summary>Gets the folder of the package and the arguments for the program that starts afterwards.</summary>
    internal static Action<string, string[]> Install = InstallNow;
    internal static Func<bool> Busy = () => Recording.RecordingSession.IsActive || Recording.ClipEditor.IsOpen || Capture.CaptureSession.IsActive || LongShot.LongShotSession.IsActive;

    /// <summary>False for copies built from source and for folders that need an administrator.</summary>
    public static bool CanInstall => Replaceable && Offer?.Release.Asset is not null && UpdateInstaller.CanReplace(Target);

    static void Set(UpdateState state) { State = state; Changed?.Invoke(); }

    public static async Task CheckAsync()
    {
        if (Settled) return;
        Set(new UpdateState.Checking());
        try { Take(await AskAsync()); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { Set(new UpdateState.Failed(L.T("Could not check: {0}", e.Message), null)); }
    }

    /// <summary>For the moments when the settings or the tray menu open. Asks at most every ten minutes, and a failure stays unmentioned.</summary>
    public static void LookQuietly() => LookQuietly(TimeSpan.FromMinutes(1));

    /// <param name="retry">The time to wait after an attempt without an answer.</param>
    internal static void LookQuietly(TimeSpan retry)
    {
        var now = DateTime.UtcNow;
        if (!App.Config.LookForUpdates || Settled || now - s_checked < s_fresh || now - s_tried < retry) return;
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

    internal static bool IsOlderThan(TimeSpan age) => DateTime.UtcNow - s_checked > age;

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
        Set(release is null ? new UpdateState.NoRelease() : release.Version > Version.Parse(App.Version) ? new UpdateState.Available(new Offer(release, ReleaseNotes.Read(answer!))) : new UpdateState.Current());
    }

    /// <summary>Looks again when the last answer is old, so that nobody installs a release that was replaced meanwhile.</summary>
    public static Task RefreshAsync() => DateTime.UtcNow - s_checked > s_fresh ? CheckAsync() : Task.CompletedTask;

    /// <summary>Downloads and checks the package, then installs it unless something is being captured or recorded.</summary>
    /// <param name="quietly">Only prepares the update, and leaves the release on offer when that fails.</param>
    public static async Task DownloadAsync(bool quietly = false)
    {
        if (State is not UpdateState.Available { Offer: { Release.Asset: not null } offer }) return;
        using var cancel = s_download = new CancellationTokenSource();
        Set(new UpdateState.Downloading(offer, 0));
        int shown = 0;
        // Reports arrive from other threads; only whole percents are worth a redraw.
        var progress = new Relay(p => { int percent = (int)(p * 100); if (Interlocked.Exchange(ref shown, percent) != percent) Ui.Post(() => { if (State is UpdateState.Downloading now) Set(now with { Percent = percent }); }); });
        try
        {
            Set(new UpdateState.Ready(offer, await UpdateInstaller.PrepareAsync(Http, offer.Release, progress, cancel.Token)));
        }
        catch (OperationCanceledException) { Set(new UpdateState.Available(offer)); return; }
        catch (Exception e) when (e is HttpRequestException or UpdateException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn("update", "Downloading failed", e);
            Set(quietly ? new UpdateState.Available(offer) : new UpdateState.Failed(L.T("The update was not installed: {0}", e.Message), offer));
            return;
        }
        finally { s_download = null; }
        if (!quietly && !Busy()) Restart();
    }

    public static void Cancel() => s_download?.Cancel();

    public static void Restart() => Restart([]);

    internal static void Restart(params string[] arguments)
    {
        if (State is not UpdateState.Ready ready) return;
        if (Busy()) { Changed?.Invoke(); return; }
        try { Install(ready.Package, arguments); }
        catch (Exception e) when (e is UpdateException or System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error("update", "Starting the installer failed", e);
            Set(new UpdateState.Failed(L.T("The update was not installed: {0}", e.Message), ready.Offer));
        }
    }

    static void InstallNow(string package, string[] command)
    {
        List<string> arguments = [.. command];
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--allow-second")) arguments.Add("--allow-second");
        if (Array.IndexOf(args, "--data") >= 0) arguments.AddRange(["--data", AppConfig.Directory]);
        Log.Info("update", $"Installing {Offer?.Version}");
        UpdateInstaller.Launch(package, Target, arguments);
        App.Controller.Quit();
    }

    /// <summary>Tells how the last update ended and removes what it left.</summary>
    public static void ReportResult()
    {
        var result = UpdateInstaller.TakeResult();
        if (result is { Succeeded: true }) Ui.After(600, () => AutoUpdate.Tell(() => Toast.Show(L.T("Updated to version {0}", result.Version), seconds: 4)));
        else if (result is not null) Ui.After(600, () => AutoUpdate.Tell(() => Toast.Show(L.T("The update was not installed: {0}", result.Error), ToastKind.Error, seconds: 8)));
        _ = Task.Run(() => UpdateInstaller.CleanUpAsync(result is { Succeeded: true } ? Target : null));
    }

    internal static void Reset() { (s_checked, s_tried) = (default, default); AutoUpdate.Reset(); Set(new UpdateState.Idle()); }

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
    static string Program => Quoted(Environment.ProcessPath!);

    static string Quoted(string program) => $"\"{program}\"";

    public static bool IsEnabled
    {
        get { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue(Name) is string s && s.StartsWith(Program, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>Version 0.1.0 wrote the entry without the argument that keeps the window closed.</summary>
    public static void Refresh() { if (IsEnabled) Set(true); }

    /// <summary>The program that starts with Windows, which can be another copy than this one.</summary>
    internal static string? Owner
    {
        get { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return ProgramPlace.FirstQuoted(key?.GetValue(Name) as string); }
    }

    /// <summary>The program lies somewhere else now.</summary>
    internal static void Move(string from, string to)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (key?.GetValue(Name) is string s && s.StartsWith(Quoted(from), StringComparison.OrdinalIgnoreCase)) key.SetValue(Name, Command(to));
    }

    static string Command(string program) => $"{Quoted(program)} {Startup.Background}";

    public static void Set(bool on)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue(Name, Command(Environment.ProcessPath!)); else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
