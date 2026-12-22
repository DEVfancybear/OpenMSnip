using System.Text;
using AwAUI.Headless;
using AwAUI.Platform;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Text that is selected in another program, the clipboard and the messages of the app.</summary>
public static partial class UiTests
{
    /// <summary>Runs with a program of our own instead of the desktop of the user, and with a translator on this computer.</summary>
    static async Task WithProgram(Func<FakePrograms, LocalModel, Task> body)
    {
        using var model = new LocalModel();
        var before = (App.Config.Translators, App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond);
        (App.Config.Translators, App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond) =
            ([new TranslatorProfile { Id = "test", Kind = TranslatorKind.OpenAiChat, Name = "Local model", Endpoint = model.Address, Model = "m" }], Languages.Auto, "vi", "en");
        var (others, programs) = (OtherPrograms.Current, new FakePrograms());
        OtherPrograms.Current = programs;
        try { await body(programs, model); }
        finally
        {
            // The clipboard is put back a moment after a text was replaced.
            for (int i = 0; i < 100 && TextReplacement.IsRunning; i++) await Task.Delay(20);
            SmartClipboard.Forget(); Toast.Close(); CloseAll();
            OtherPrograms.Current = others;
            (App.Config.Translators, App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond) = before;
        }
    }

    static HeadlessWindow? MessageWindow => s_platform.Windows.LastOrDefault(w => !w.IsClosed && w.Options.Title == "OpenMSnip");
    /// <summary>The words of the message on the screen.</summary>
    static string Message() => MessageWindow is { } w ? string.Join(" ", Tree(w).OfType<AwAUI.UI.TextElement>().Select(t => t.TextContent)) : "";
    static async Task Says(string text)
    {
        for (int i = 0; i < 200 && !Message().Contains(text); i++) await Task.Delay(40);
        True(Message().Contains(text), $"no \"{text}\", but \"{Message()}\"");
        await Frames();
    }

    static void ReplaceSelection() => App.Controller.Run(GlobalAction.TranslateReplace);

    static async Task SelectionScenarios()
    {
        await ReplaceScenarios();
        await SelectionBarScenarios();
        await ClipboardScenarios();
        await MessageScenarios();
    }

    static async Task ReplaceScenarios()
    {
        await TestAsync("ui selection: a text that is too long is not replaced at all", () => WithProgram(async (program, model) =>
        {
            var text = string.Concat(Enumerable.Range(0, 2500).Select(i => $"word{i:0000} "));
            program.Select(text);
            ReplaceSelection();
            await Says("At most 12,000 characters");
            Save(MessageWindow!, "message-too-long");
            True(program.Document == text, "the text changed"); Equal("", program.Keys); Equal(0, model.Requests.Count, "nothing is sent");
            // The same from the window, which shows more than can be replaced.
            App.Controller.Run(GlobalAction.TextTranslate);
            await Says("Only the first 20,000 characters");
            True(!Has(Newest, "Replace the selected text"));
        }));
        await TestAsync("ui selection: the selection is replaced, and spaces and the clipboard stay as they were", () => WithProgram(async (program, _) =>
        {
            uint html = program.Raw.Format("HTML Format"), cells = program.Raw.Format("Biff12");
            program.Raw.Write(50, (html, [1, 2, 3]), (FakeClipboard.Text, FakeClipboard.Bytes("mine")), (cells, [9, 8]), (program.Raw.Format("DataObject"), [1]));
            program.Document = "One.  Good morning\r\n Two."; program.Select(4, 16);
            ReplaceSelection();
            await Says("Replaced with the translation");
            Equal("One.  Dịch: Good morning\r\n Two.", program.Document); Equal("V", program.Keys);
            True(program.Raw[html] is [1, 2, 3] && program.Raw[cells] is [9, 8] && program.Raw.Text0 == "mine", "every format is back");
            True(!program.Raw.Has("DataObject") && program.Raw.Has("ExcludeClipboardContentFromMonitorProcessing"), "and stays out of the history");
            Equal(0, program.Watching);
            // What was put back can be borrowed again.
            program.Select("Good night");
            ReplaceSelection();
            await WaitFor(() => program.Document == "Dịch: Good night", "the second translation"); await Frames(450);
            Equal("mine", program.Raw.Text0);
        }));
        await TestAsync("ui selection: several lines are pasted with the line breaks of Windows", () => WithProgram(async (program, _) =>
        {
            program.Select("first\r\nsecond");
            ReplaceSelection();
            await WaitFor(() => program.Document.Contains("second") && program.Document.StartsWith("Dịch"), "the translation");
            Equal("Dịch: first\r\nDịch: second", program.Document);
        }));
        foreach (var (what, change, reason) in new (string, Action<FakePrograms>, string)[]
        {
            ("typing", p => p.Type('X'), "You typed or clicked meanwhile"), ("a click", p => p.Mouse(MouseKind.Down, 5, 5), "You typed or clicked meanwhile"),
            ("another window", p => p.Active = p.Active with { Window = 200 }, "Another window is active now"), ("another text box", p => p.Control = "1.3", "The selection changed"),
            ("another selection", p => p.Select(0, 4), "The selection changed"), ("a change by the program", p => p.Document = "Good evening", "The selection changed"),
        })
            await TestAsync($"ui selection: nothing is replaced after {what}, but the translation can be copied", () => WithProgram(async (program, model) =>
            {
                program.Select("Good morning");
                var ready = new TaskCompletionSource(); model.Ready = ready.Task;
                ReplaceSelection();
                await WaitFor(() => Message().Contains("Translating and replacing") && program.Watching > 0, "the start");
                change(program);
                var text = program.Document;
                ready.SetResult();
                await Says(reason);
                Equal(text, program.Document); True(!program.Keys.Contains('V'), program.Keys);
                await Push(MessageWindow!, "Copy translation");
                Equal("Dịch: Good morning", await Copied());
            }));
        // Browsers prepare their answers only after the first question, so the first reading is a copy and the second one is not.
        await TestAsync("ui selection: a program that begins to answer meanwhile has the same selection", () => WithProgram(async (program, model) =>
        {
            program.Select("Good morning\r\nand good night"); program.Reports = false;
            var ready = new TaskCompletionSource(); model.Ready = ready.Task;
            ReplaceSelection();
            await WaitFor(() => Message().Contains("Translating and replacing") && program.Watching > 0, "the start");
            program.Reports = true; program.LineBreak = "\n";
            ready.SetResult();
            await Says("Replaced with the translation");
            True(program.Document.StartsWith("Dịch: "), program.Document);
        }));
        await TestAsync("ui selection: a translation can be cancelled", () => WithProgram(async (program, model) =>
        {
            program.Select("Good morning");
            var ready = new TaskCompletionSource(); model.Ready = ready.Task;
            ReplaceSelection();
            await Says("Translating and replacing");
            await Push(MessageWindow!, "Cancel");
            ready.SetResult();
            await Frames(700);
            Equal("Good morning", program.Document); Equal("", Message()); Equal(0, program.Watching);
        }));
        await TestAsync("ui selection: text that cannot be changed is translated in the window", () => WithProgram(async (program, model) =>
        {
            program.Select("Good morning"); program.Editable = false;
            ReplaceSelection();
            await Says("This text cannot be changed");
            Equal(0, model.Requests.Count);
            await Push(MessageWindow!, "Show translation");
            await WaitFor(() => model.Requests.Contains("Good morning"), "the request");
            True(!Has(Newest, "Replace the selected text"), "the window offers to replace a text that is fixed");
            // Some programs do not say it. Then the text is still there after the paste.
            CloseAll(); program.Editable = null; program.Pressed = k => { if (k == 'V') program.Editable = false; };
            program.Reports = true;
            var before = program.Document;
            ReplaceSelection();
            await WaitFor(() => program.Keys.Contains('V'), "the paste");
            await Says("This text cannot be changed"); Equal(before, program.Document);
        }));
        await TestAsync("ui selection: without a selection the whole message is translated, but not a source file", () => WithProgram(async (program, _) =>
        {
            program.Document = "Good morning"; program.Select(12, 0);
            ReplaceSelection();
            await Says("Replaced with the translation"); Equal("Dịch: Good morning", program.Document);
            foreach (var name in new[] { "Code", "WINWORD", "WindowsTerminal" })
            {
                (program.Document, program.Keys) = ("int x;", ""); program.Select(3, 0); program.Active = program.Active with { Name = name };
                ReplaceSelection();
                await Says("Select some text first");
                Equal("int x;", program.Document); True(!program.Keys.Contains('A') && (name != "WindowsTerminal" || program.Keys == ""), $"{name}: {program.Keys}");
                Toast.Close();
            }
        }));
        await TestAsync("ui selection: several selections and passwords are left alone", () => WithProgram(async (program, model) =>
        {
            program.Select("Good morning"); program.Parts = 2;
            ReplaceSelection(); await Says("several places"); Toast.Close();
            program.Parts = 1; program.Secret = true;
            ReplaceSelection(); await Says("Passwords are never read"); Toast.Close();
            program.Secret = false; program.Active = program.Active with { Name = "KeePassXC" };
            ReplaceSelection(); await Says("Passwords are never read");
            Equal("Good morning", program.Document); Equal("", program.Keys); Equal(0, model.Requests.Count);
        }));
        await TestAsync("ui selection: a program that reports nothing is asked with a copy that leaves no trace", () => WithProgram(async (program, _) =>
        {
            program.Reports = false; program.Raw.Write(50, (FakeClipboard.Text, FakeClipboard.Bytes("mine")), (0xC123, [7]));
            program.Select("Good morning");
            ReplaceSelection();
            await Says("Replaced with the translation");
            Equal("Dịch: Good morning", program.Document); Equal("mine", program.Raw.Text0); True(program.Raw[0xC123] is [7]);
            // Terminals would stop their command, remote computers answer later, and a password on the clipboard must be able to expire.
            foreach (var name in new[] { "WindowsTerminal", "mstsc", "Photoshop" })
            {
                (program.Active, program.Keys) = (program.Active with { Name = name }, ""); program.Select("Good morning");
                ReplaceSelection(); await Says("Select some text first"); Toast.Close(); Equal("", program.Keys, name);
            }
            program.Active = new(300, 9, "python", "ConsoleWindowClass");
            ReplaceSelection(); await Says("Select some text first"); Toast.Close(); Equal("", program.Keys, "a console");
            program.Active = new(100, 7, "notes", "Notes");
            program.Raw.Write(60, (FakeClipboard.Text, FakeClipboard.Bytes("secret")), (program.Raw.Format("ExcludeClipboardContentFromMonitorProcessing"), [0]));
            uint version = program.Raw.Version;
            ReplaceSelection(); await Says("Select some text first"); Equal("", program.Keys); Equal(version, program.Raw.Version);
        }));
        await TestAsync("ui selection: a newer copy wins, and a late one of the program is taken back", () => WithProgram(async (program, _) =>
        {
            program.Raw.Write(50, (FakeClipboard.Text, FakeClipboard.Bytes("mine")));
            program.Select("Good morning"); program.Pressed = k => { if (k == 'V') OpenMSnip.Controls.Ui.After(200, () => program.Raw.Write(80, (FakeClipboard.Text, FakeClipboard.Bytes("newer")))); };
            ReplaceSelection();
            await Says("Replaced with the translation"); Equal("newer", program.Raw.Text0);
            program.Pressed = null; program.Reports = false; program.Select("");
            var task = SelectionReader.ReadAsync(allowClipboard: true);
            True(await task is null);
            program.Raw.Write(program.Active.Process, (FakeClipboard.Text, FakeClipboard.Bytes("late")));
            await WaitFor(() => program.Raw.Text0 == "newer", "the content from before", 2);
        }));
        await TestAsync("ui selection: a busy clipboard is not fought over", () => WithProgram(async (program, _) =>
        {
            program.Select("Good morning"); program.Raw.Busy = true;
            ReplaceSelection();
            await Says("The clipboard is in use"); Equal("Good morning", program.Document); Equal("", program.Keys);
        }));
        await TestAsync("ui selection: the window replaces the text it was opened with, and no other", () => WithProgram(async (program, model) =>
        {
            program.Select("Good morning");
            App.Controller.Run(GlobalAction.TextTranslate);
            await WaitFor(() => model.Requests.Contains("Good morning"), "the request"); await Frames(300);
            await Push(Newest, "Replace the selected text");
            await WaitFor(() => program.Document == "Dịch: Good morning", "the translation");
            await Frames(500);
            program.Select("Good night");
            App.Controller.Run(GlobalAction.TextTranslate);
            await WaitFor(() => model.Requests.Contains("Good night"), "the request"); await Frames(300);
            program.Select("Something else");
            await Push(Newest, "Replace the selected text");
            await Says("The selection changed"); Equal("Something else", program.Document);
        }));
        await TestAsync("ui selection: without a selection the text is written at the cursor, and never over words selected since", () => WithProgram(async (program, _) =>
        {
            program.Document = "ab"; program.Select(1, 0);
            True(await SelectionReader.ReadAsync(allowClipboard: true) is null); program.Keys = "";
            await SelectionReader.ReplaceAsync("-"); Equal("a-b", program.Document);
            program.Select(0, 3);
            await SelectionReader.ReplaceAsync("lost"); await Says("The selection changed"); Equal("a-b", program.Document); Equal("V", program.Keys);
        }));
    }
}
