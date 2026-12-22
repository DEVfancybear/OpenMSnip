namespace OpenMSnip.Core;

/// <summary>What the pointer does at one moment. The shelf looks a few times a second.</summary>
/// <param name="Time">Milliseconds from any beginning.</param>
/// <param name="AtEdge">In the middle of the top edge of a display.</param>
/// <param name="AtTop">Where windows have their title bars and tabs, but not on the shelf.</param>
/// <param name="Near">On the shelf or not far from it.</param>
/// <param name="Inside">On the shelf.</param>
/// <param name="Held">The left button is pressed.</param>
/// <param name="Clicked">The left button was pressed since the last look.</param>
/// <param name="Carrying">Files, a picture or text are being dragged. Moving a window or selecting text is something else.</param>
public readonly record struct ShelfMoment(
    long Time, bool AtEdge = false, bool AtTop = false, bool Near = false, bool Inside = false, bool Held = false, bool Clicked = false, bool Carrying = false, bool Alt = false, bool Escape = false);

/// <summary>Decides when the shelf opens at the top edge and when it closes again by itself.</summary>
public sealed class ShelfWatch
{
    /// <summary>Milliseconds of rest at the edge; with Alt or something to drop it is meant for sure.</summary>
    public const int Rest = 550, QuickRest = 80;
    /// <summary>Milliseconds beside the shelf before it closes, and how long a click at the top keeps it away.</summary>
    public const int Away = 500, Blocked = 1200;

    long? _resting;
    long _lastNear, _blockedUntil;
    bool _untouched;

    /// <summary>The pointer is at the edge and the shelf may open soon.</summary>
    public bool IsResting => _resting is not null;

    /// <param name="byHand">After a shortcut or a button the pointer may be anywhere, so the shelf waits until it has come once.</param>
    public void Opened(long time, bool byHand) => (_lastNear, _untouched, _resting) = (time, byHand, null);

    public bool ShouldOpen(in ShelfMoment m, bool empty)
    {
        Block(m);
        bool sure = m.Alt || m.Carrying;
        if (!m.AtEdge || m.Time < _blockedUntil || m.Held && !m.Carrying || empty && !sure) { _resting = null; return false; }
        _resting ??= m.Time;
        return m.Time - _resting >= (sure ? QuickRest : Rest);
    }

    public bool ShouldClose(in ShelfMoment m)
    {
        if (m.Escape || Block(m)) return true;
        if (m.Inside) _untouched = false;
        if (m.Near || m.Held || _untouched) { _lastNear = m.Time; return false; }
        return m.Time - _lastNear >= Away;
    }

    /// <summary>Someone who clicks a tab or a title bar does not want the shelf in front of it.</summary>
    bool Block(in ShelfMoment m)
    {
        if (!m.Clicked || !m.AtTop) return false;
        _blockedUntil = m.Time + Blocked;
        return true;
    }
}
