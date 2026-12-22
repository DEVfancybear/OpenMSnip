namespace OpenMSnip.Native;

/// <summary>Synthetic wheel and keyboard input. Used only for actions the user started.</summary>
public static unsafe class InputSimulator
{
    public const ushort Control = 0x11, Shift = 0x10, Alt = 0x12, LeftWin = 0x5B, RightWin = 0x5C;

    public static void Wheel(int delta, bool horizontal = false)
    {
        var input = new Win32.INPUT();
        input.u.mi.mouseData = horizontal ? -delta : delta;
        input.u.mi.dwFlags = horizontal ? 0x1000u : 0x0800u;
        Win32.SendInput(1, &input, sizeof(Win32.INPUT));
    }

    /// <summary>Turns the wheel with the Shift key held. All in one call, so that no other input comes between.</summary>
    public static void ShiftWheel(int delta)
    {
        var inputs = stackalloc Win32.INPUT[3];
        (inputs[0], inputs[1], inputs[2]) = (new() { type = 1 }, new(), new() { type = 1 });
        inputs[0].u.ki.wVk = inputs[2].u.ki.wVk = Shift;
        inputs[1].u.mi.mouseData = delta;
        inputs[1].u.mi.dwFlags = 0x0800;
        inputs[2].u.ki.dwFlags = 2;
        Win32.SendInput(3, inputs, sizeof(Win32.INPUT));
    }

    static void Key(ushort vk, bool up)
    {
        var input = new Win32.INPUT { type = 1 };
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = up ? 2u : 0;
        Win32.SendInput(1, &input, sizeof(Win32.INPUT));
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
