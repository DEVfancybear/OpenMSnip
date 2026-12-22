using System.Runtime.InteropServices;
using System.Text;
using AwAUI;
using AwAUI.Platform;
using OpenMSnip.Native;

namespace OpenMSnip.Tests;

/// <summary>A desktop with one program that holds a text. It answers like a real one, but the mouse, the keys and the clipboard of the user stay untouched.</summary>
sealed class FakePrograms : IOtherPrograms
{
    public string Document = "", Control = "1.2";
    public int Start, Length;
    public ActiveProgram Active { get; set; } = new(100, 7, "notes", "Notes");
    public FakeClipboard Raw { get; } = new();
    /// <summary>Without it, only the clipboard of the headless platform is there.</summary>
    public bool HasClipboard { get; init; } = true;
    public IRawClipboard? Clipboard => HasClipboard ? Raw : null;

    /// <summary>Whether the program answers questions about its selection, whether its text can be changed, and whether the control hides what is typed.</summary>
    public bool Reports { get; set; } = true;
    public bool Secret { get; set; }
    public bool? Editable { get; set; } = true;
    public int Parts { get; set; } = 1;
    public PixelRect? Bounds { get; set; }
    public PixelRect WindowBounds { get; set; } = new(0, 0, 1000, 700);
    public bool TextPointer { get; set; } = true;
    public KeyModifiers Modifiers { get; set; }
    public bool Terminal { get; set; }
    public string Keys = "";
    /// <summary>Browsers report a line break in another way than they copy it.</summary>
    public string? LineBreak { get; set; }
    /// <summary>What the program does before it handles a key.</summary>
    public Action<char>? Pressed { get; set; }

    public string Selection => Document.Substring(Start, Length);
    public FakePrograms Select(string text) { (Document, Start, Length) = (text, 0, text.Length); return this; }
    public FakePrograms Select(int start, int length) { (Start, Length) = (start, length); return this; }

    /// <summary>Windows sometimes keeps another window in front.</summary>
    public bool StaysBehind { get; set; }
    public string NameOf(nint window) => window == 0 ? "" : Active.Name;

    public nint WindowAt(int x, int y) => Active.Window;
    public PixelRect BoundsOf(nint window) => WindowBounds;
    public bool FocusIsTerminal() => Terminal;
    /// <summary>The window that got the keyboard back last.</summary>
    public nint Activated { get; set; }
    public void Activate(nint window) { if (!StaysBehind) (Activated, Active) = (window, Active with { Window = window }); }
    /// <summary>The program that opens every kind of file.</summary>
    public string? Editor { get; set; }
    public string? DefaultProgram(string extension) => Editor;
    public bool MayRun(string extension) => extension == ".risky";

    public SelectionReading Read(int limit) =>
        Secret ? new SelectionReading.Secret() : !Reports ? new SelectionReading.Unknown() : Length == 0 ? new SelectionReading.Empty(Control, Editable == true)
        : new SelectionReading.Selected(Told(Selection[..Math.Min(limit, Length)]), Length <= limit, Bounds, Control, Editable, Parts);

    string Told(string text) => LineBreak is { } lines ? text.ReplaceLineEndings(lines) : text;

    public Task PressAsync(char key)
    {
        Keys += key;
        Pressed?.Invoke(key);
        switch (key)
        {
            case 'A': (Start, Length) = (0, Document.Length); break;
            case 'C' when Length > 0: Raw.Write(Active.Process, (FakeClipboard.Text, FakeClipboard.Bytes(Selection))); break;
            case 'V' when Editable != false && Raw.Text0 is { } text: Document = Document.Remove(Start, Length).Insert(Start, text); (Start, Length) = (Start + text.Length, 0); break;
        }
        return Task.CompletedTask;
    }

    // ---- input ----

    sealed record Watcher(Action<MouseInput>? Mouse, Action<int, bool>? Key, Action<nint>? Focus, List<Watcher> All) : IDisposable { public void Dispose() => All.Remove(this); }
    readonly List<Watcher> _watchers = [];
    public int Watching => _watchers.Count;
    public IDisposable Watch(Action<MouseInput>? mouse, Action<int, bool>? key, Action<nint>? focus) { var w = new Watcher(mouse, key, focus, _watchers); _watchers.Add(w); return w; }

    public void Mouse(MouseKind kind, int x, int y, int button = 0) { foreach (var w in _watchers.ToList()) w.Mouse?.Invoke(new MouseInput(kind, button, x, y, 0)); }
    public void Type(int key) { foreach (bool down in (bool[])[true, false]) foreach (var w in _watchers.ToList()) w.Key?.Invoke(key, down); }
    public void SwitchTo(ActiveProgram program) { Active = program; foreach (var w in _watchers.ToList()) w.Focus?.Invoke(program.Window); }
}

/// <summary>Keeps formats like the clipboard of Windows: a program replaces everything at once and every change has a new number.</summary>
sealed class FakeClipboard : IRawClipboard, IClipboardContent
{
    public const uint Text = 13, Picture = 8, Files = 15;

    readonly List<string> _names = [];
    public List<ClipboardItem> Items { get; private set; } = [];
    public int Owner { get; private set; }
    public uint Version { get; private set; } = 1;
    public bool Busy { get; set; }
    public int Replaced { get; private set; }

    public uint Format(string name) { if (!_names.Contains(name)) _names.Add(name); return 0xC000 + (uint)_names.IndexOf(name); }
    public IReadOnlyList<uint> Formats => [.. Items.Select(i => i.Format)];
    public bool Has(string name) => Items.Any(i => i.Format == Format(name));
    public byte[]? this[uint format] => Items.Where(i => i.Format == format).Select(i => i.Data).FirstOrDefault();
    public string? Text0 => this[Text] is { } data ? Encoding.Unicode.GetString(data).TrimEnd('\0') : null;
    public static byte[] Bytes(string text) => Encoding.Unicode.GetBytes(text + "\0");

    public bool Use(Action<IClipboardContent> action) { if (Busy) return false; action(this); return true; }
    public bool TryRead(uint format, long limit, out byte[]? data) { data = this[format]; return data is null || data.Length <= limit; }
    public void Replace(IReadOnlyList<ClipboardItem> items) { Write(Environment.ProcessId, [.. items.Select(i => (i.Format, i.Data))]); Replaced++; }

    /// <summary>Another program copies something.</summary>
    public void Write(int process, params (uint Format, byte[] Data)[] items) { Items = [.. items.Select(i => new ClipboardItem(i.Format, i.Data))]; Owner = process; Version++; }
}
