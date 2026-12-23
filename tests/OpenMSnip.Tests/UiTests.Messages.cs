using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Shelf;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The buttons in messages, and the card after a capture.</summary>
public static partial class UiTests
{
    static HeadlessWindow? Card => Floating("OpenMSnip Preview");

    static async Task WithOpener(Func<List<string>, Task> body)
    {
        var opened = new List<string>();
        Opener.Opened = (way, target) => opened.Add($"{way} {target}");
        try { await body(opened); } finally { Opener.Opened = null; }
    }

    static CaptureResult Taken(CaptureAction action, Bitmap picture) =>
        new(action, new Display(1, "test", new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 680), 1, true), picture, new Rect(20, 20, 200, 120), [], new ExportOptions());

    static async Task MessageScenarios()
    {
        await TestAsync("ui selection: the message about a saved picture opens its folder", () => WithSaveFolder(folder => WithOpener(async opened =>
        {
            using var picture = Article();
            var path = await ImageActions.QuickSaveAsync(picture); await Says("Saved: "); True(Message().Contains(folder), Message()); Save(MessageWindow!, "message-saved");
            await Push(MessageWindow!, "Show in folder"); Equal("Reveal " + path, opened[^1]); Equal("", Message());
        })));
        await TestAsync("ui selection: after a failure the picture can be saved elsewhere, or the settings changed", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            var blocked = Path.Combine(folder, "a file"); File.WriteAllText(blocked, "mine");
            App.Config.SaveDirectory = blocked;
            using var picture = Article();
            await ImageActions.QuickSaveAsync(picture); await Says("Could not save"); Save(MessageWindow!, "message-not-saved");
            var other = Path.Combine(folder, "rescued.png"); File.WriteAllText(other, "old");
            var storage = s_platform.HeadlessStorageProvider; storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(other));
            await Push(MessageWindow!, "Save as"); await Says("Saved: rescued.png"); await CheckSaved(other, picture, ExportFormat.Png);
            await ImageActions.QuickSaveAsync(picture); await Says("Could not save"); await Push(MessageWindow!, "Settings"); await Frames(200); True(Has(Newest, "Change"), "the page with the folder");
        }));
        await TestAsync("ui selection: while the drive of the folder is missing, pictures go to the usual one", () =>
        {
            var letter = Enumerable.Range('D', 23).Select(c => (char)c).First(c => !Directory.Exists($"{c}:\\"));
            Equal(ImageActions.DefaultFolder, ImageActions.Reachable($"{letter}:\\shots")); Equal(AppConfig.Directory, ImageActions.Reachable(AppConfig.Directory));
            return Task.CompletedTask;
        });
        await TestAsync("ui selection: a folder that is used again moves to the front of the save menu", () => WithSaveFolder(async folder =>
        {
            string a = folder + "-a", b = folder + "-b"; App.Config.RecentFolders = [a, b];
            using var picture = Article();
            await ImageActions.QuickSaveAsync(picture, b); Equal($"{b}|{a}", string.Join("|", App.Config.RecentFolders)); Equal(1, Directory.GetFiles(b).Length);
            App.Config.RecentFolders = [];
        }));
        await TestAsync("ui selection: adding to the shelf can be undone", async () =>
        {
            // Other tests leave this picture on the shelf, and an equal one is only moved. So this test has one of its own.
            using (var there = Article()) await Library.AddPictureAsync(Library.Shelf, there);
            int before = Library.Shelf.Items.Count;
            App.Controller.AddTextToShelf("Added by mistake"); await Says("Added to the shelf"); await Push(MessageWindow!, "Undo"); True(Library.Shelf.Items.All(i => i.Text != "Added by mistake")); Equal(before, Library.Shelf.Items.Count);
            App.Controller.AddToShelf(Desktop(337, 211)); await Says("Added to the shelf"); Equal(before + 1, Library.Shelf.Items.Count); await Push(MessageWindow!, "Undo"); Equal(before, Library.Shelf.Items.Count);
        });
        await TestAsync("ui selection: undo leaves what was on the shelf before", async () =>
        {
            using (var there = Desktop(341, 213)) await Library.AddPictureAsync(Library.Shelf, there);
            Library.Shelf.AddText("Written down before"); Library.Shelf.AddText("The newest"); Toast.Close();
            var before = Library.Shelf.Items;
            App.Controller.AddToShelf(Desktop(341, 213)); await Says("Added to the shelf"); Equal(before[2].Id, Library.Shelf.Items[0].Id, "the same picture comes to the front"); Equal(before.Count, Library.Shelf.Items.Count);
            await Push(MessageWindow!, "Undo"); True(before.SequenceEqual(Library.Shelf.Items), "the picture is back at its place"); True(File.Exists(before[2].Path), "with its file");
            App.Controller.AddTextToShelf("Written down before"); await Says("Added to the shelf"); Equal("Written down before", Library.Shelf.Items[0].Text); await Push(MessageWindow!, "Undo"); True(before.SequenceEqual(Library.Shelf.Items), "a text too");
            Library.Shelf.Remove(before.Take(3).Select(i => i.Id));
        });
        await TestAsync("ui selection: messages are at the bottom, but a picked colour is told beside the pointer", async () =>
        {
            var display = new Display(1, "test", new PixelRect(0, 0, 3840, 2160), new PixelRect(0, 0, 3840, 2080), 2, true);
            Equal(new PixelRect(1720, 1868, 400, 100), Toast.Place(display, 400, 100, null)); Equal(new PixelRect(800, 880, 400, 100), Toast.Place(display, 400, 100, (1000, 1000)));
            // The toolbar stands there too: the message is above it, or below it when the toolbar is at the top.
            Equal(new PixelRect(1720, 1700, 400, 100), Toast.Place(display, 400, 100, null, new PixelRect(1500, 1840, 800, 156))); Equal(new PixelRect(1720, 1868, 400, 100), Toast.Place(display, 400, 100, null, new PixelRect(100, 1840, 800, 156)), "the toolbar is elsewhere");
            Equal(new PixelRect(100, 104, 200, 50), Toast.Place(new Display(1, "low", new PixelRect(0, 0, 400, 160), new PixelRect(0, 0, 400, 160), 1, true), 200, 50, null, new PixelRect(0, 20, 400, 64)), "no room above");
            var corner = Toast.Place(display, 400, 100, (3830, 4)); True(corner.X + corner.Width <= 3840 && corner.Y > 4, corner.ToString());
            Toast.Show("Color #3B82F6 copied", swatch: new Rgb(59, 130, 246)); await Says("Color #3B82F6"); Save(MessageWindow!, "message-color"); Toast.Show("Just so you know", ToastKind.Info); await Frames(); Save(MessageWindow!, "message-info"); Toast.Close();
        });
        await TestAsync("ui selection: only links that cannot start a program are opened", () => WithOpener(opened =>
        {
            foreach (var link in (string[])["https://example.com/a", "mailto:a@example.com", "tel:+84123", "file:///C:/Windows/notepad.exe", "ms-settings:display", "javascript:alert(1)", "C:\\Windows\\notepad.exe", "example"]) Opener.Link(link);
            Equal("Link https://example.com/a|Link mailto:a@example.com|Link tel:+84123", string.Join("|", opened));
            return Task.CompletedTask;
        }));
        await TestAsync("ui selection: without everyday messages, errors and questions still come", async () =>
        {
            double seconds = App.Config.ToastSeconds; App.Config.ToastSeconds = 0;
            try
            {
                var button = new ToastAction("Do it", () => { });
                Toast.Show("done"); Toast.Show("done", ToastKind.Success, actions: button); Toast.Show("by the way", ToastKind.Info); Equal("", Message());
                Toast.Show("a question", ToastKind.Info, actions: button); await Says("a question"); Toast.Show("a problem", ToastKind.Error); await Says("a problem");
            }
            finally { App.Config.ToastSeconds = seconds; Toast.Close(); }
        });
        await TestAsync("ui selection: the card comes after saving, or after every picture, or never", () => WithSaveFolder(folder => WithProgram(async (_, _) =>
        {
            foreach (var (mode, copy, unseen, save) in new[] { (QuickAccessMode.Off, false, false, false), (QuickAccessMode.SaveOnly, false, true, true), (QuickAccessMode.SaveAndCapture, true, true, true) })
            {
                App.Config.QuickAccess = mode;
                foreach (var (what, expected, act) in new (string, bool, Action)[]
                {
                    ("a copy", copy, () => App.Controller.OnCaptured(Taken(CaptureAction.Copy, Desktop(1280, 720)))),
                    ("the whole screen", unseen, () => App.Controller.OnCaptured(Taken(CaptureAction.Copy, Desktop(1280, 720)) with { Selection = new Rect(0, 0, 1280, 720) })),
                    ("saving", save, () => App.Controller.OnCaptured(Taken(CaptureAction.QuickSave, Desktop(1280, 720)))),
                })
                {
                    QuickCard.Close(); Toast.Close(); act();
                    await WaitFor(() => Message().Length > 0, what); await Frames(250);
                    Equal(expected, Card is not null, $"{mode}: a card after {what}");
                }
            }
            QuickCard.Close();
        })));
        await TestAsync("ui selection: the card copies again, draws, saves and closes by itself", () => WithSaveFolder(folder => WithProgram(async (program, _) => await WithOpener(async opened =>
        {
            QuickCard.Show(Article(), 1, null); var card = Card!; await Frames(200); Save(card, "card");
            Equal("Copy|Save|Draw on the picture|Pin to desktop|Recognize text|Add to shelf|Close", Names(card));
            uint version = program.Raw.Version; await Click(card, new Point(130, 60)); await WaitFor(() => program.Raw.Version != version, "a copy by a click on the picture");
            await Push(card, "Save"); await WaitFor(() => Has(card, "Show in folder"), "the saved picture"); await Push(card, "Show in folder"); Equal($"Reveal {Path.Combine(folder, SavedNames()[0])}", opened[^1]);
            int windows = s_platform.Windows.Count(w => !w.IsClosed);
            await Push(card, "Draw on the picture"); await Frames(200); True(card.IsClosed); True(s_platform.Windows.Any(w => !w.IsClosed && w.Options.Title != "OpenMSnip Preview" && w != MessageWindow), "the picture is open for drawing");
            CloseAll(); App.Controller.Pins.CloseAll();

            QuickCard.Show(Article(), 1, null); card = Card!; await Frames(3000); True(!card.IsClosed, "too early"); await Frames(900); True(card.IsClosed, "it stays");
            QuickCard.Show(Article(), 1, null); card = Card!; await Frames(100); Pointer(card, RawPointerEventType.Move, new Point(130, 60)); await Frames(3900); True(!card.IsClosed, "it closes under the pointer"); Save(card, "card-hovered");
            Pointer(card, RawPointerEventType.Leave, new Point(-10, 60)); await Frames(1100); True(!card.IsClosed, "too early"); await Frames(900); True(card.IsClosed, "it stays after the pointer left");
        }))));
        await TestAsync("ui selection: the card of a recording has the file", () => WithSaveFolder(folder => WithOpener(async opened =>
        {
            Directory.CreateDirectory(folder); var clip = Path.Combine(folder, "clip.gif"); File.WriteAllBytes(clip, [1]);
            QuickCard.Show(Article(), 1, clip); var card = Card!; await Frames(200); Save(card, "card-recording"); Equal("Copy file|Show in folder|Open file|Close", Names(card));
            await Push(card, "Show in folder"); Equal("Reveal " + clip, opened[^1]);
            await Push(card, "Copy file"); await Says("Copied the file"); Equal(clip, (await s_platform.Clipboard.GetFilesAsync())[0].Path);
            await Click(card, new Point(130, 60)); await Frames(); True(!card.IsClosed); await Push(card, "Open file"); Equal("File " + clip, opened[^1]); True(card.IsClosed);
        })));
    }
}
