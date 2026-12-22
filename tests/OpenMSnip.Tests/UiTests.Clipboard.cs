using System.Text;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>What other programs get when they paste a copied picture.</summary>
public static partial class UiTests
{
    static readonly ActiveProgram s_chat = new(300, 20, "slack", "Chrome_WidgetWin_1"), s_explorer = new(301, 21, "explorer", "CabinetWClass"), s_terminal = new(302, 22, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS"),
        s_editor = new(303, 23, "Code", "Chrome_WidgetWin_1");

    static string? FileOn(FakeClipboard clipboard) => clipboard[FakeClipboard.Files] is { } data ? Encoding.Unicode.GetString(data.AsSpan(20)).Split('\0')[0] : null;

    /// <summary>What the clipboard offers: the picture, a file, a text.</summary>
    static string Offers(FakeClipboard c) => string.Join("+", new[] { c[FakeClipboard.Picture] is null ? null : "picture", FileOn(c) is null ? null : "file", c.Text0 is null ? null : "text" }.OfType<string>());

    static async Task Offered(FakePrograms program, ActiveProgram next, string what)
    {
        program.SwitchTo(next);
        await WaitFor(() => Offers(program.Raw) == what, $"{what} in {next.Name}, not {Offers(program.Raw)}");
    }

    static void SamePicture(Bitmap expected, byte[] dib)
    {
        using var actual = ClipboardBytes.ToBitmap(dib);
        True(ImageActions.OpaqueBgra(expected).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(actual)), "another picture");
    }

    static async Task ClipboardScenarios()
    {
        await TestAsync("ui selection: a copied picture is a picture in chats, a file in Explorer and a path in terminals", () => WithProgram(async (program, _) =>
        {
            using var picture = Article();
            var raw = program.Raw;
            True(await ImageActions.CopyImageAsync(picture)); Equal("picture", Offers(raw)); SamePicture(picture, raw[FakeClipboard.Picture]!);
            True(!raw.Has("ExcludeClipboardContentFromMonitorProcessing"), "the history of Windows gets the picture"); True(!raw.Has("PNG"), "a picture without transparency needs no second format");
            uint version = raw.Version;
            program.SwitchTo(s_chat); await Frames(150); Equal(version, raw.Version, "nothing to change for a chat");

            await Offered(program, s_explorer, "picture+file");
            var file = FileOn(raw)!; await CheckSaved(file, picture, ExportFormat.Png); True(raw[raw.Format("Preferred DropEffect")] is [1, 0, 0, 0], "Explorer copies"); True(raw.Has("ExcludeClipboardContentFromMonitorProcessing"), "but only once");
            await Offered(program, s_terminal, "picture+file+text"); Equal(file.Contains(' ') ? $"\"{file}\"" : file, raw.Text0);
            await Offered(program, s_chat, "picture"); SamePicture(picture, raw[FakeClipboard.Picture]!);
            // The terminal inside an editor counts, its text does not.
            program.Terminal = true; await Offered(program, s_editor, "picture+file+text"); Equal(file, FileOn(raw), "the file is written once");
            program.Terminal = false; await Offered(program, s_editor, "picture");
            // The windows of the app itself change nothing.
            await Offered(program, s_explorer, "picture+file"); version = raw.Version; program.SwitchTo(s_chat with { Process = Environment.ProcessId }); await Frames(150); Equal(version, raw.Version);
            // Something newer stays as it is.
            raw.Write(50, (FakeClipboard.Text, FakeClipboard.Bytes("newer"))); program.SwitchTo(s_terminal); await Frames(200); Equal("newer", raw.Text0); Equal("text", Offers(raw)); Equal(0, program.Watching);
            File.Delete(file);
        }));
        await TestAsync("ui selection: a picture that was put back after reading a text still adapts", () => WithProgram(async (program, _) =>
        {
            using var picture = Article();
            await ImageActions.CopyImageAsync(picture);
            program.Reports = false; program.Select("some words"); True(await OpenMSnip.Translation.SelectionReader.ReadAsync(allowClipboard: true) is { Text: "some words" }); Equal("picture", Offers(program.Raw));
            await Offered(program, s_explorer, "picture+file"); File.Delete(FileOn(program.Raw)!);
        }));
        await TestAsync("ui selection: old files for pasting are removed, one that is still open does no harm", () => WithProgram(async (program, _) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenMSnip", "clipboard")).FullName;
            string open = Path.Combine(folder, "test-open.png"), old = Path.Combine(folder, "test-old.png"), recent = Path.Combine(folder, "test-recent.png");
            foreach (var file in (string[])[open, old, recent]) File.WriteAllText(file, "");
            foreach (var file in (string[])[open, old]) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-3));
            using var picture = Article();
            using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await ImageActions.CopyImageAsync(picture); await Offered(program, s_explorer, "picture+file");
                True(File.Exists(open) && !File.Exists(old) && File.Exists(recent));
            }
            foreach (var file in (string[])[open, recent, FileOn(program.Raw)!]) File.Delete(file);
        }));
        await TestAsync("ui selection: copied pictures stay pictures when the setting is off", () => WithProgram(async (program, _) =>
        {
            using var picture = Article();
            App.Config.SmartPaste = false;
            try { await ImageActions.CopyImageAsync(picture); Equal(0, program.Watching); program.SwitchTo(s_explorer); await Frames(200); Equal("picture", Offers(program.Raw)); }
            finally { App.Config.SmartPaste = true; }
            program.Raw.Busy = true; True(!await ImageActions.CopyImageAsync(picture)); await Says("The clipboard is in use"); program.Raw.Busy = false;
        }));
        await TestAsync("ui selection: transparent pictures keep their transparency", () => WithProgram(async (program, _) =>
        {
            using var picture = Pixels.Render(new PixelSize(40, 30), 1, dc => dc.FillRect(new Rect(0, 0, 20, 30), Color.Parse("#3b82f680")), Color.Transparent);
            await ImageActions.CopyImageAsync(picture);
            using var png = ImageDecoder.Decode(program.Raw[program.Raw.Format("PNG")]!);
            True(png.GetPixel(30, 10).A == 0 && MathF.Abs(png.GetPixel(10, 10).A - 0.5f) < 0.01f, "the format for programs that know it");
            // Without it, a program that does not know transparency would show black.
            True(program.Raw[FakeClipboard.Picture]!.AsSpan(40 + 30 * 4, 3).SequenceEqual((ReadOnlySpan<byte>)[255, 255, 255]), "white for the others");
        }));
        await TestAsync("ui selection: copy with path gives the picture and the path of its file", () => WithSaveFolder(folder => WithProgram(async (program, _) =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, s_from, s_to); await Stroke(w, PhysicalKey.KeyC, Ctrl | Shift);
            Equal(CaptureAction.CopyPath, result()!.Action);
            App.Controller.OnCaptured(result()!);
            await Says("The picture and its path are on the clipboard");
            var file = Path.Combine(folder, SavedNames()[0]); Equal("picture+text", Offers(program.Raw)); Equal(file, program.Raw.Text0);
            using var expected = result()!.Render(); SamePicture(expected, program.Raw[FakeClipboard.Picture]!);
            await Offered(program, s_explorer, "picture+file+text"); Equal(file, FileOn(program.Raw), "the saved file, not a second one");
            await Offered(program, s_chat, "picture+text"); Equal(file, program.Raw.Text0);
        })));
    }
}
