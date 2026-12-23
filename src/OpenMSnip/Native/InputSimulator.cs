namespace OpenMSnip.Native;

/// <summary>Synthetic wheel and keyboard input. Used only for actions the user started.</summary>
public static class InputSimulator
{
    public const ushort Control = 0x11, Shift = 0x10, Alt = 0x12, LeftWin = 0x5B, RightWin = 0x5C;
    /// <summary>Tells the hooks of the app that a key came from here.</summary>
    public const nint Mark = 0x4F4D534E;

    // SAFETY: Windows copies this many structures during the call.
    internal static unsafe void Send(params ReadOnlySpan<Win32.INPUT> inputs) { fixed (Win32.INPUT* first = inputs) Win32.SendInput((uint)inputs.Length, first, sizeof(Win32.INPUT)); }

    public static void Wheel(int delta, bool horizontal = false)
    {
        var input = new Win32.INPUT();
        input.u.mi.mouseData = horizontal ? -delta : delta;
        input.u.mi.dwFlags = horizontal ? 0x1000u : 0x0800u;
        Send(input);
    }

    /// <summary>Turns the wheel with the Shift key held. All in one call, so that no other input comes between.</summary>
    public static void ShiftWheel(int delta)
    {
        Win32.INPUT down = new() { type = 1 }, turn = new(), up = new() { type = 1 };
        down.u.ki.wVk = up.u.ki.wVk = Shift;
        down.u.ki.dwExtraInfo = up.u.ki.dwExtraInfo = Mark;
        up.u.ki.dwFlags = 2;
        turn.u.mi.mouseData = delta;
        turn.u.mi.dwFlags = 0x0800;
        Send(down, turn, up);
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
