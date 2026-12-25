using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Release data, download, checks, and replacing of files with rollback. No network.</summary>
static class UpdateTests
{
    const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>What GitHub answers for a release with one package.</summary>
    public static string Json(string tag = "v1.2.0", string? name = null, string? url = null, string digest = "sha256:" + Sha, long size = 1000, string extra = "")
    {
        name ??= $"OpenMSnip-{tag.TrimStart('v')}-win-x64.zip";
        return $$"""{"tag_name":"{{tag}}","html_url":"https://evil.example/x","draft":false,"prerelease":false{{extra}},"assets":[{"name":"notes.txt","size":3},{"name":"{{name}}","size":{{size}},"digest":"{{digest}}","browser_download_url":"{{url ?? $"{UpdateFeed.Repository}/releases/download/{tag}/{name}"}}"}]}""";
    }

    /// <summary>A package with a program of the given version, or without any.</summary>
    public static byte[] Package(string? version, params (string Name, string Text)[] files)
    {
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] data) { using var s = zip.CreateEntry(name).Open(); s.Write(data); }
            if (version is not null) Add(UpdateInstaller.Executable, ProgramFile.Create(version));
            foreach (var (name, text) in files) Add(name, System.Text.Encoding.UTF8.GetBytes(text));
            Add(UpdateInstaller.Manifest, System.Text.Encoding.UTF8.GetBytes(string.Join("\n", files.Select(f => f.Name).Append(UpdateInstaller.Executable))));
        }
        return memory.ToArray();
    }

    public sealed class Server(Func<Uri, byte[]?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(answer(request.RequestUri!) is { } data ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>Sends parts of a file. A number tells after how many bytes the connection breaks, null refuses to send only a part.</summary>
    sealed class Shaky(byte[] data, params int?[] breaks) : HttpMessageHandler
    {
        public readonly List<long?> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            long? from = request.Headers.Range?.Ranges.First().From;
            int? length = Asked.Count < breaks.Length ? breaks[Asked.Count] : data.Length;
            Asked.Add(from);
            if (length is 0) throw new HttpRequestException("no connection");
            int start = length is null ? 0 : (int)(from ?? 0);
            var response = new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(new Breaking(data.AsSpan(start, Math.Min(length ?? data.Length, data.Length - start)).ToArray(), start + (length ?? data.Length) < data.Length)) };
            if (start > 0) response.Content.Headers.ContentRange = new(start, data.Length - 1, data.Length);
            return Task.FromResult(response);
        }

        sealed class Breaking(byte[] data, bool breaks) : MemoryStream(data)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => breaks && Position == Length ? throw new HttpIOException(HttpRequestError.ResponseEnded) : base.ReadAsync(buffer, cancel);
        }
    }

    static ReleaseInfo Release(string version, byte[] zip, string? sha = null, long? size = null) =>
        new(Version.Parse(version), "", new UpdateAsset("p.zip", new Uri(UpdateFeed.Repository + "/releases/download/v/p.zip"), sha ?? Convert.ToHexStringLower(SHA256.HashData(zip)), size ?? zip.Length));

    static string Prepare(byte[] zip, ReleaseInfo release) => UpdateInstaller.PrepareAsync(new HttpClient(new Server(_ => zip)), release, null, default).GetAwaiter().GetResult();

    static void Fails<TException>(Action action, string what) where TException : Exception
    {
        try { action(); } catch (TException) { return; }
        throw new AssertException(what + ": no error");
    }

    static void InFolder(Action<string> body)
    {
        var root = Directory.CreateTempSubdirectory("openmsnip-update").FullName;
        var before = UpdateInstaller.Folder;
        UpdateInstaller.Folder = Path.Combine(root, "update");
        try { body(root); } finally { UpdateInstaller.Folder = before; Directory.Delete(root, true); }
    }

    static string Folder(string root, string name, params (string File, string Text)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        foreach (var (file, text) in files) { var p = Path.Combine(folder, file); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
        return folder;
    }

    static string Contents(string folder) => string.Join(" ", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/') + "=" + File.ReadAllText(f).ReplaceLineEndings("|")).Order(StringComparer.Ordinal));

    public static void Run()
    {
        UpdateInstaller.Pauses = [TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5)];
        Test("app: refuses to start on a thread where drag and drop would not work", () =>
        {
            Exception? error = null;
            var thread = new Thread(() => { try { Fails<InvalidOperationException>(() => new OpenMSnipApplication(null!, null!), "multi-threaded apartment"); } catch (Exception e) { error = e; } });
            thread.SetApartmentState(ApartmentState.MTA); thread.Start(); thread.Join();
            if (error is not null) throw error;
        });
        Test("app: contains the licenses of everything in it", () =>
        {
            var text = OpenMSnip.Services.Notices.Text;
            foreach (var part in new[] { "PolyForm Noncommercial License 1.0.0", "Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)", "Copyright (c) 2026 AwAUI", "Lucide", "Copyright (c) .NET Foundation and Contributors", ".NET Runtime uses third-party libraries" })
                True(text.Contains(part), part);
        });
        Test("update: versions", () =>
        {
            Equal(new Version(1, 2, 0), UpdateFeed.ParseVersion("v1.2")); Equal(new Version(1, 2, 0), UpdateFeed.ParseVersion(" 1.2.0 "));
            True(UpdateFeed.ParseVersion("v1.10.0") > UpdateFeed.ParseVersion("v1.9.9"));
            foreach (var bad in new[] { null, "", "v", "1", "1.2.0-beta", "1.2.0.4", "vv1.2", "latest" }) True(UpdateFeed.ParseVersion(bad) is null, bad);
        });
        Test("update: release data", () =>
        {
            var r = UpdateFeed.Parse(Json(), "x64")!;
            Equal(new Version(1, 2, 0), r.Version); Equal("OpenMSnip-1.2.0-win-x64.zip", r.Asset!.Name); Equal(Sha, r.Asset.Sha256); Equal(1000L, r.Asset.Size);
            // The page never comes from the answer.
            Equal("https://github.com/FablePeak/OpenMSnip/releases/tag/v1.2.0", r.Page);
            True(UpdateFeed.Parse(Json(), "x86")!.Asset is null, "other computers");
            foreach (var bad in new[] { "", "[]", "{", "{}", Json("v1.2.0-beta"), Json(extra: ",\"draft\":false"), Json().Replace("\"prerelease\":false", "\"prerelease\":true"), Json().Replace("\"draft\":false", "\"draft\":true") }) True(UpdateFeed.Parse(bad, "x64") is null, bad);
        });
        Test("update: only packages of this repository with a digest are accepted", () =>
        {
            const string file = "/OpenMSnip-1.2.0-win-x64.zip";
            foreach (var url in new[] { "https://evil.example/FablePeak/OpenMSnip/releases/download/v1.2.0" + file, "http://github.com/FablePeak/OpenMSnip/releases/download/v1.2.0" + file, "https://github.com/someone/OpenMSnip/releases/download/v1.2.0" + file,
                "https://github.com:444/FablePeak/OpenMSnip/releases/download/v1.2.0" + file, "https://github.com@evil.example/FablePeak/OpenMSnip/releases/download" + file, "https://github.com/FablePeak/OpenMSnip/releases/download/../../../../someone/x" + file, "file:///c:/x.zip", "" })
                True(UpdateFeed.Parse(Json(url: url), "x64") is { Asset: null }, url);
            foreach (var digest in new[] { "", "sha256:short", "md5:" + Sha, "sha256:" + Sha[..63] + "g" }) True(UpdateFeed.Parse(Json(digest: digest), "x64") is { Asset: null }, digest);
            foreach (long size in new[] { 0, -1, UpdateFeed.MaxSize + 1 }) True(UpdateFeed.Parse(Json(size: size), "x64") is { Asset: null }, size.ToString());
        });
        Test("update: a good package is unpacked, anything else is refused and removed", () => InFolder(root =>
        {
            var zip = Package("2.0.0", ("runtime/a.dll", "a"));
            var files = Prepare(zip, Release("2.0.0", zip));
            True(File.Exists(Path.Combine(files, "runtime", "a.dll"))); True(!File.Exists(Path.Combine(files, "..", "package.zip")));
            Directory.Delete(UpdateInstaller.Folder, true);
            Fails<UpdateException>(() => Prepare(zip, Release("2.0.0", zip, sha: Sha)), "wrong hash");
            Fails<UpdateException>(() => Prepare(zip, Release("2.0.0", zip, size: zip.Length - 1)), "longer than announced");
            Fails<UpdateException>(() => Prepare(zip, Release("2.0.0", zip, size: zip.Length + 1)), "shorter than announced");
            Fails<UpdateException>(() => Prepare(zip, Release("2.0.1", zip)), "other version inside");
            var incomplete = Package(null, ("runtime/a.dll", "a")); Fails<UpdateException>(() => Prepare(incomplete, Release("2.0.0", incomplete)), "no program");
            var escaping = Package("2.0.0", ("../../../escaped.txt", "x")); Fails<IOException>(() => Prepare(escaping, Release("2.0.0", escaping)), "path outside");
            True(!File.Exists(Path.Combine(root, "escaped.txt"))); byte[] junk = [1, 2, 3]; Fails<InvalidDataException>(() => Prepare(junk, Release("2.0.0", junk)), "not a zip");
            Equal(0, Directory.GetDirectories(UpdateInstaller.Folder).Length);
        }));
        Test("update: a broken download goes on where it stopped", () => InFolder(root =>
        {
            var zip = Package("2.0.0", ("runtime/a.dll", "a"));
            string Asked(params int?[] breaks)
            {
                var server = new Shaky(zip, breaks);
                var files = UpdateInstaller.PrepareAsync(new HttpClient(server), Release("2.0.0", zip), null, default).GetAwaiter().GetResult();
                True(File.Exists(Path.Combine(files, UpdateInstaller.Executable)));
                return string.Join(" ", server.Asked.Select(a => a?.ToString() ?? "all"));
            }
            Equal("all", Asked()); Equal("all 100", Asked(100)); Equal("all 100 150", Asked(100, 50)); Equal("all all", Asked(0));
            // A server that sends everything again must not spoil the file.
            Equal("all 100", Asked(100, null));
            Fails<HttpRequestException>(() => Asked(100, 0, 0), "the third failure is the last one");
            Fails<HttpRequestException>(() => UpdateInstaller.PrepareAsync(new HttpClient(new Server(_ => null)), Release("2.0.0", zip), null, default).GetAwaiter().GetResult(), "a file that is not there");
        }));
        Test("update: files are replaced, old ones removed, foreign ones kept", () => InFolder(root =>
        {
            var target = Folder(root, "app", ("OpenMSnip.exe", "1"), ("gone.dll", "1"), ("runtime/1/x.dll", "1"), ("my notes.txt", "mine"), (UpdateInstaller.Manifest, "OpenMSnip.exe\ngone.dll\nruntime/1/x.dll\n..\\outside.txt\nC:\\outside.txt"));
            File.WriteAllText(Path.Combine(root, "outside.txt"), "safe");
            var package = Folder(root, "new", ("OpenMSnip.exe", "2"), ("added.dll", "2"), ("runtime/2/x.dll", "2"), (UpdateInstaller.Manifest, "OpenMSnip.exe\nadded.dll\nruntime/2/x.dll"));
            True(UpdateInstaller.CanReplace(target)); True(!UpdateInstaller.CanReplace(root), "no package");
            UpdateInstaller.Replace(package, target);
            Equal("OpenMSnip.exe=2 OpenMSnip.files=OpenMSnip.exe|added.dll|runtime/2/x.dll added.dll=2 my notes.txt=mine runtime/2/x.dll=2", Contents(target));
            Equal("safe", File.ReadAllText(Path.Combine(root, "outside.txt"))); Equal(1, Directory.GetDirectories(target).Length); Equal(1, Directory.GetDirectories(Path.Combine(target, "runtime")).Length);
        }));
        Test("update: a program that was downloaded alone is replaced under its own name", () => InFolder(root =>
        {
            var folder = Folder(root, "Downloads", ("OpenMSnip (1).exe", "1"), ("OpenMSnip.exe", "other copy"), ("photo.png", "mine"));
            var package = Folder(root, "new", ("OpenMSnip.exe", "2"), ("LICENSE", "2"), (UpdateInstaller.Manifest, "OpenMSnip.exe\nLICENSE"));
            var target = UpdateInstaller.TargetOf(Path.Combine(folder, "OpenMSnip (1).exe"));
            Equal(Path.Combine(folder, "OpenMSnip (1).exe"), target); True(UpdateInstaller.CanReplace(target)); True(!UpdateInstaller.CanReplace(target + ".missing"));
            UpdateInstaller.Replace(package, target);
            Equal("OpenMSnip (1).exe=2 OpenMSnip.exe=other copy photo.png=mine", Contents(folder)); Equal(0, Directory.GetDirectories(folder).Length);
            using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read)) Fails<IOException>(() => UpdateInstaller.Replace(package, target, 300), "file in use");
            Equal("OpenMSnip (1).exe=2 OpenMSnip.exe=other copy photo.png=mine", Contents(folder)); Equal(0, Directory.GetDirectories(folder).Length);
            // The same file inside of an unpacked package: the whole package is replaced. A stranger beside a package: only itself.
            Equal(package, UpdateInstaller.TargetOf(Path.Combine(package, "OpenMSnip.exe"))); Equal(Path.Combine(package, "x.exe"), UpdateInstaller.TargetOf(Path.Combine(package, "x.exe")));
        }));
        Test("update: a failure puts every old file back", () => InFolder(root =>
        {
            var target = Folder(root, "app", ("OpenMSnip.exe", "1"), ("a.dll", "1"), ("sub/z.dll", "1"), (UpdateInstaller.Manifest, "OpenMSnip.exe\na.dll\nsub/z.dll"));
            var before = Contents(target);
            var package = Folder(root, "new", ("OpenMSnip.exe", "2"), ("a.dll", "2"), ("sub/z.dll", "2"), (UpdateInstaller.Manifest, "OpenMSnip.exe\na.dll\nsub/z.dll"));
            using (File.Open(Path.Combine(target, "sub", "z.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)) Fails<IOException>(() => UpdateInstaller.Replace(package, target, 300), "file in use");
            Equal(before, Contents(target)); Equal(1, Directory.GetDirectories(target).Length);
            File.Delete(Path.Combine(package, "sub", "z.dll"));
            Fails<IOException>(() => UpdateInstaller.Replace(package, target, 300), "file missing in the package");
            Equal(before, Contents(target)); Equal(1, Directory.GetDirectories(target).Length);
        }));
        Test("update: cleaning up touches only folders that the updater made", () => InFolder(root =>
        {
            var target = Folder(root, "app", (".old-0123456789abcdef0123456789abcdef/a", "1"), (".old-mine/a", "1"), ("data/a", "1"));
            Folder(UpdateInstaller.Folder, "0123456789ab", ("a", "1")); Folder(UpdateInstaller.Folder, "photos", ("a", "1"));
            UpdateInstaller.CleanUpAsync(target).GetAwaiter().GetResult();
            Equal(".old-mine/a=1 data/a=1", Contents(target)); Equal("photos/a=1", Contents(UpdateInstaller.Folder));
        }));
        Test("update: the result is read once", () => InFolder(root =>
        {
            Folder(root, "update", ("result.json", """{"Succeeded":false,"Version":"2.0.0","Error":"x"}"""));
            Equal(new UpdateResult(false, "2.0.0", "x"), UpdateInstaller.TakeResult()!); True(UpdateInstaller.TakeResult() is null);
        }));
    }
}
