using System.Runtime.InteropServices;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class LiveTests
{
    static async Task SaveTests()
    {
        var region = Target.Region(20, 12, 620, 400);

        await Live("live: a capture is saved in every format", async () =>
        {
            await Target.Set();
            using var expected = ScreenCapture.Capture(region);
            foreach (var format in UiTests.s_always)
            {
                App.Config.ExportFormat = format;
                App.Config.FilenameTemplate = "capture-" + format;
                nint overlay = await Select(GlobalAction.Capture, region);
                await PostKey(overlay, 'S');
                var path = Path.Combine(ImageActions.SaveFolder, $"capture-{format}.{format.Extension()}");
                await Until("the saved file " + path, () => File.Exists(path) && UiTests.Unlocked(path));
                await UiTests.CheckSaved(path, expected, format);
            }
            (App.Config.ExportFormat, App.Config.FilenameTemplate) = (ExportFormat.Png, FilenameTemplate.Default);
        });
        await Live("live: the save dialog of Windows saves under the chosen name and type", async () =>
        {
            await Target.Set();
            using var picture = ScreenCapture.Capture(region);
            var folder = Directory.CreateDirectory(Path.Combine(s_home, "chosen")).FullName;
            // Typed name with extension; name without one; another type from the list; and cancelled.
            Equal(Path.Combine(folder, "ảnh một.png"), await SaveAs(Path.Combine(folder, "ảnh một.png")));
            await UiTests.CheckSaved(Path.Combine(folder, "ảnh một.png"), picture, ExportFormat.Png);
            Equal(Path.Combine(folder, "two.png"), await SaveAs(Path.Combine(folder, "two")));
            await UiTests.CheckSaved(Path.Combine(folder, "two.png"), picture, ExportFormat.Png);
            foreach (var (index, format) in new[] { (1, ExportFormat.Jpeg), (2, ExportFormat.Bmp), (3, ExportFormat.Tiff) })
            {
                App.Config.FilenameTemplate = "type";
                var path = await SaveAs(null, index, folder);
                Equal($"type.{format.Extension()}", Path.GetFileName(path!));
                await UiTests.CheckSaved(path!, picture, format);
            }
            App.Config.FilenameTemplate = FilenameTemplate.Default;
            True(await SaveAs("", cancel: true) is null, "cancelled"); Equal(5, Directory.GetFiles(folder).Length);

            async Task<string?> SaveAs(string? name, int type = 0, string? into = null, bool cancel = false)
            {
                // The dialog runs its own message loop on the UI thread, so it is used from another one.
                var person = Task.Run(() => UseDialog(L.T("Save screenshot"), name, type, into, cancel));
                var result = await ImageActions.SaveAsAsync(picture);
                await person;
                return result;
            }
        });
    }

    /// <summary>Opens the dialogs for a folder and for files, as the settings and the shelf do, and cancels them.</summary>
    static async Task DialogTests() => await Live("live: the dialogs of Windows for a folder and for files open", async () =>
    {
        var files = Application.Current!.Platform.Files;
        var person = Task.Run(() => Cancel("Test of the folder dialog"));
        Equal(PickerStatus.Cancelled, (await files.PickFolderAsync(new FilePickerOptions { Title = "Test of the folder dialog" })).Status); await person;
        person = Task.Run(() => Cancel("Test of the file dialog"));
        Equal(PickerStatus.Cancelled, (await files.PickFilesAsync(new FilePickerOptions { Title = "Test of the file dialog", AllowMultiple = true })).Status); await person;

        static void Cancel(string title)
        {
            nint dialog = Wait("the dialog", () => OwnWindow(title));
            Thread.Sleep(500);
            PostMessageW(dialog, 0x111, 2, 0);
            Wait("the end of the dialog", () => IsWindow(dialog) ? 0 : 1);
        }
    });

    static void UseDialog(string title, string? name, int type, string? into, bool cancel)
    {
        nint dialog = Wait("the save dialog", () => OwnWindow(title));
        try
        {
            nint edit = Wait("its name field", () => Child(dialog, "Edit", _ => true));
            nint types = Wait("its list of types", () => Child(dialog, "ComboBox", c => SendMessageW(c, 0x146, 0, 0) == 4 && Child(c, "Edit", _ => true) == 0));
            Thread.Sleep(400);
            if (type > 0)
            {
                // What a click in the open list does: the entry is chosen, and the dialog hears about it (CBN_SELENDOK, CBN_SELCHANGE).
                SendMessageW(types, 0x14E, type, 0);
                foreach (int message in (int[])[9, 1]) SendMessageW(GetParent(types), 0x111, message << 16 | GetDlgCtrlID(types), types);
                Wait("the chosen type", () => SendMessageW(types, 0x147, 0, 0) == type ? 1 : 0);
                Thread.Sleep(250);
            }
            if (into is not null) name = Path.Combine(into, Read(edit));
            if (name is { Length: > 0 })
            {
                // The dialog only notices keys, not a text that is set from outside.
                SendMessageW(edit, 0xB1, 0, -1);
                foreach (char c in name) PostMessageW(edit, 0x102, c, 1);
                Wait("the typed name", () => Read(edit) == name ? 1 : 0);
            }
            Thread.Sleep(100);
            PostMessageW(dialog, 0x111, cancel ? 2 : 1, 0);
            Wait("the end of the dialog", () => IsWindow(dialog) ? 0 : 1);
        }
        catch { PostMessageW(dialog, 0x111, 2, 0); throw; }
    }

    static nint Wait(string what, Func<nint> probe)
    {
        for (int i = 0; i < 200; i++) { if (probe() is var found && found != 0) return found; Thread.Sleep(40); }
        throw new AssertException("waited in vain for " + what);
    }

    static nint Child(nint parent, string type, Func<nint, bool> wanted)
    {
        for (nint child = 0; (child = FindWindowExW(parent, child, null, null)) != 0;)
        {
            if (Win32.IsWindowVisible(child) == 0) continue;
            if (ClassOf(child) == type && wanted(child)) return child;
            if (Child(child, type, wanted) is var inner && inner != 0) return inner;
        }
        return 0;
    }

    static unsafe string ClassOf(nint window) { char* text = stackalloc char[128]; return new string(text, 0, Win32.GetClassNameW(window, text, 128)); }
    static unsafe string Read(nint edit) { char* text = stackalloc char[512]; return new string(text, 0, (int)SendMessageW(edit, 0x0D, 512, (nint)text)); }

    [DllImport("user32.dll")] static extern nint GetParent(nint window);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(nint window);
    [DllImport("user32.dll")] static extern bool IsWindow(nint window);
}
