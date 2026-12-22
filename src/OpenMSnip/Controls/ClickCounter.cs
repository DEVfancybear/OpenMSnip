using AwAUI;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Controls;

/// <summary>Counts quick clicks at one place when the button goes down. AwAUI itself counts them only when it comes up.</summary>
public sealed class ClickCounter
{
    long _time = long.MinValue / 2;
    Point _place;
    int _count;

    public int Press(PointerEvent e)
    {
        long now = Environment.TickCount64;
        bool again = now - _time <= Interval && Geometry.Distance(_place, e.Position) <= 6;
        (_time, _place, _count) = (now, e.Position, again ? _count + 1 : 1);
        return _count;
    }

    /// <summary>The time for a double click from the mouse settings of Windows.</summary>
    public static double Interval => (Application.Current?.Platform.Settings?.DoubleClickTime ?? TimeSpan.FromMilliseconds(500)).TotalMilliseconds;
}
