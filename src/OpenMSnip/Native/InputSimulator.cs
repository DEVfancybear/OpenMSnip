namespace OpenMSnip.Native;

/// <summary>Synthetic wheel and keyboard input. Used only for actions the user started.</summary>
public static class InputSimulator
{
    public const ushort Control = 0x11, Shift = 0x10, Alt = 0x12, LeftWin = 0x5B, RightWin = 0x5C;
    /// <summary>Tells the hooks of the app that a key came from here.</summary>
    public const nint Mark = 0x4F4D534E;

    static unsafe void Send(params ReadOnlySpan<Win32.INPUT> inputs) { fixed (Win32.INPUT* first = inputs) Win32.SendInput((uint)inputs.Length, first, sizeof(Win32.INPUT)); }

    public static void Wheel(int delta, bool horizontal = false)
    {
        var input = new Win32.INPUT();
        input.u.mi.mouseData = horizontal ? -delta : delta;
        input.u.mi.dwFlags = horizontal ? 0x1000u : 0x0800u;
        Send(input);
    }

    static void Key(ushort vk, bool up)
    {
        var input = new Win32.INPUT { type = 1 };
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = up ? 2u : 0;
        input.u.ki.dwExtraInfo = Mark;
        Send(input);
    }

    static bool IsDown(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Sends Ctrl+key. Modifiers still held from the shortcut that triggered this are waited for first.</summary>
    public static async Task ControlKeyAsync(char key)
    {
        for (int i = 0; i < 60 && (IsDown(Alt) || IsDown(Shift) || IsDown(LeftWin) || IsDown(RightWin) || IsDown(Control)); i++) await Task.Delay(15);
        foreach (ushort held in (ushort[])[Alt, Shift, LeftWin, RightWin]) if (IsDown(held)) Key(held, up: true);
        Key(Control, false); Key(char.ToUpperInvariant(key), false); Key(char.ToUpperInvariant(key), true); Key(Control, true);
    }
}
