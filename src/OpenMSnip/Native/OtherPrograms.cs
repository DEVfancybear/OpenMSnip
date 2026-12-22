using AwAUI;
using AwAUI.Platform;

namespace OpenMSnip.Native;

/// <summary>The window with the keyboard focus and the program behind it. The name has no ".exe".</summary>
public readonly record struct ActiveProgram(nint Window, int Process, string Name, string WindowClass);

/// <summary>What the focused control of another program tells about its selected text.</summary>
public closed record SelectionReading
{
    /// <summary>
    /// <paramref name="Complete"/> is false when more is selected than was asked for, <paramref name="Editable"/> is null when the
    /// program does not say, <paramref name="Control"/> tells one text box from another and <paramref name="Parts"/> counts separate selections.
    /// </summary>
    public sealed record Selected(string Text, bool Complete = true, PixelRect? Bounds = null, string Control = "", bool? Editable = null, int Parts = 1) : SelectionReading;
    /// <summary>The control has text, but none of it is selected.</summary>
    public sealed record Empty(string Control = "", bool Editable = false) : SelectionReading;
    /// <summary>Many programs do not answer at all.</summary>
    public sealed record Unknown : SelectionReading;
    /// <summary>A password box.</summary>
    public sealed record Secret : SelectionReading;
}

/// <summary>Everything the app needs from other programs. Tests replace it, so that they never touch the desktop of the user.</summary>
public interface IOtherPrograms
{
    ActiveProgram Active { get; }
    /// <summary>The name of the program that owns a window, like <see cref="ActiveProgram.Name"/>. Empty when Windows does not tell it.</summary>
    string NameOf(nint window);
    /// <summary>The top window at a point of the screen.</summary>
    nint WindowAt(int x, int y);
    PixelRect BoundsOf(nint window);
    /// <summary>True while the pointer has the shape for text.</summary>
    bool TextPointer { get; }
    KeyModifiers Modifiers { get; }
    /// <summary>Asks the focused control. Waits for the other program, so call it on a background thread.</summary>
    SelectionReading Read(int limit);
    /// <summary>True when the keyboard goes to a terminal inside a larger program. Waits like <see cref="Read"/>.</summary>
    bool FocusIsTerminal();
    /// <summary>Presses Ctrl and a letter in the active program.</summary>
    Task PressAsync(char key);
    void Activate(nint window);
    /// <summary>The name of the program that opens files with this extension.</summary>
    string? DefaultProgram(string extension);
    /// <summary>Whether Windows counts files with this extension among those that can do harm.</summary>
    bool MayRun(string extension);
    /// <summary>Handlers run on another thread and must return quickly. Keys pressed by <see cref="PressAsync"/> are not reported.</summary>
    IDisposable Watch(Action<MouseInput>? mouse = null, Action<int, bool>? key = null, Action<nint>? focus = null);
    /// <summary>Null when only the clipboard of the framework is there.</summary>
    IRawClipboard? Clipboard { get; }
}

public static class OtherPrograms
{
    public static IOtherPrograms Current { get => field ??= new WindowsPrograms(); set; }
}

/// <summary>One format of the clipboard with its bytes.</summary>
public readonly record struct ClipboardItem(uint Format, byte[] Data);

/// <summary>The clipboard with every format, as Windows sees it. Can wait for other programs.</summary>
public interface IRawClipboard
{
    /// <summary>Changes with every new content.</summary>
    uint Version { get; }
    /// <summary>The number of a format that has a name.</summary>
    uint Format(string name);
    /// <summary>Runs the action while no other program can change the content. False when another program keeps the clipboard busy.</summary>
    bool Use(Action<IClipboardContent> action);
}

public interface IClipboardContent
{
    /// <summary>The process that put it there, 0 when unknown.</summary>
    int Owner { get; }
    /// <summary>In the order of the program that wrote them, the best one first.</summary>
    IReadOnlyList<uint> Formats { get; }
    /// <summary>False when it is larger than the limit. The data is null when a format cannot be carried over.</summary>
    bool TryRead(uint format, long limit, out byte[]? data);
    void Replace(IReadOnlyList<ClipboardItem> items);
}
