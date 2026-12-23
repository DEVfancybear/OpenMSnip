namespace OpenMSnip.Core;

/// <summary>Why the automatic scrolling stopped.</summary>
public enum ScrollEnd { Edge, NotScrolling, Lost, Full }

/// <summary>What the automatic scrolling does next.</summary>
public closed record ScrollCommand
{
    /// <summary>Turns the wheel. Positive goes on in the chosen direction, negative goes back. 120 is one notch.</summary>
    public sealed record Turn(int Delta) : ScrollCommand;
    public sealed record Wait : ScrollCommand { public static readonly Wait Longer = new(); }
    public sealed record Finish(ScrollEnd End) : ScrollCommand;
}

/// <summary>
/// The rhythm of the automatic scrolling: one step, wait until the page rests, look at the result, next step. It only
/// decides; the session asks about 60 times a second, turns the wheel and reports what the frames showed. How far a
/// notch scrolls differs from program to program, so it is measured. When the place gets lost, the pilot first waits for
/// animations to end and then goes back the way it came.
/// </summary>
/// <param name="view">Pixels along the scroll direction that really scroll.</param>
/// <param name="pixelsPerUnit">First guess of what one unit of the wheel moves.</param>
/// <param name="inverted">The wheel is known to work the other way round here.</param>
/// <param name="probes">Places of the pointer to try when nothing moves at first.</param>
public sealed class ScrollPilot(int view, double pixelsPerUnit, bool forward = true, bool inverted = false, int probes = 1)
{
    public const int Notch = 120;
    /// <summary>The first step is small because the size of a notch is only guessed. Later steps still leave more than half of the view as overlap.</summary>
    const double FirstStep = 0.25, Step = 0.4, OneTurn = 0.05;
    /// <summary>A notch that moves more than this part of the view is split, although some programs wait for a whole one.</summary>
    const double Coarse = 0.45;
    const double MinSettle = 0.25, Quiet = 0.18, MaxSettle = 1.2;
    /// <summary>Lists that load more at their end need this long until they go on.</summary>
    const double EndTime = 1.5;
    const int EndSteps = 2;
    const double LostTime = 0.8, FoundTime = 1.5, BackFirst = 0.7;

    closed record Phase;
    sealed record Moving : Phase;
    sealed record Settling(double Since) : Phase;
    sealed record Backing(int Left) : Phase;
    sealed record Awaiting(double Since) : Phase;

    /// <summary>The wheel looked inverted during this step, or this step has to prove it.</summary>
    enum Doubt { None, Raised, Tested }

    Phase _phase = new Moving();
    int _view = Math.Max(1, view), _quota, _sent, _moved, _backLater, _idle, _stalled, _against;
    int? _lengthAtLoss;
    double _lastMotion = double.NegativeInfinity;
    double? _lostSince;
    bool _astray, _progress, _everMoved, _checkedDirection, _whole, _full;
    Doubt _doubt;

    public bool Forward => forward;
    public bool Inverted { get; private set; } = inverted;
    /// <summary>True when the page really followed the inverted wheel, so that it may be remembered.</summary>
    public bool InvertedProven { get; private set; }
    /// <summary>Number of the pointer place to use.</summary>
    public int Probe { get; private set; }
    public double PixelsPerUnit { get; private set; } = Math.Clamp(pixelsPerUnit, 0.02, 40);
    /// <summary>The page moves the other way although nobody turned the wheel, for example because the scroll bar is dragged.</summary>
    public bool Contradicted => _against > _view / 3;

    /// <summary>Unit in which the wheel is turned.</summary>
    int Unit => _whole || Notch * PixelsPerUnit <= _view * Coarse ? Notch : 30;
    int Units(double part) => Math.Max(1, (int)(_view * part / PixelsPerUnit / Unit)) * Unit;

    /// <summary>The wheel delta for a turn, with the sign that Windows expects.</summary>
    public int Delta(int turn) => forward != Inverted ? -turn : turn;

    /// <summary>Takes the result of a frame.</summary>
    /// <param name="movement">Pixels the page moved, positive when it scrolled forward.</param>
    public void Note(ScrollStep step, int movement, int body, double now)
    {
        if (body > 0) _view = body;
        _full |= step == ScrollStep.LimitReached;
        bool recovering = _phase is Backing or Awaiting;
        if (step == ScrollStep.Lost)
        {
            _astray = true;
            if (recovering) return;
            _lostSince ??= now;
            // Something may have changed before the first turn arrived. Then a small turn shows whether the place comes back.
            if (_phase is Moving) { if (_sent == 0) _quota = Math.Min(_quota, Units(OneTurn)); else _phase = new Settling(now); }
            return;
        }
        int progress = forward ? movement : -movement;
        if (step is ScrollStep.Appended or ScrollStep.Moved)
        {
            _lastMotion = now;
            if (movement != 0)
            {
                _progress = _everMoved = true;
                if (!recovering) _against = progress > 0 ? 0 : _against - progress;
            }
        }
        _moved += movement;
        if (_astray)
        {
            _astray = false;
            _lostSince = null;
            if (!recovering) return;
            _quota = Math.Max(Unit, _quota / 2 / Unit * Unit);
            _idle = 0;
            Begin();
            return;
        }
        if (movement == 0) return;
        if (Inverted && progress > 0) (InvertedProven, _doubt) = (true, Doubt.None);
        // Only the first movement tells whether the wheel is inverted. Later the page may move back for other reasons.
        if (_checkedDirection || _sent == 0) return;
        _checkedDirection = true;
        if (progress > 0) return;
        Inverted = !Inverted;
        (_doubt, _against) = (Inverted ? Doubt.Raised : Doubt.None, 0);
    }

    void Begin()
    {
        (_sent, _moved, _progress, _phase) = (0, 0, false, new Moving());
        if (_doubt == Doubt.Raised) _doubt = Doubt.Tested;
    }

    /// <summary>The next command.</summary>
    /// <param name="length">Current length of the whole picture.</param>
    public ScrollCommand Next(double now, int length)
    {
        if (_full) return new ScrollCommand.Finish(ScrollEnd.Full);
        if (_quota == 0) _quota = Units(FirstStep);
        switch (_phase)
        {
            case Moving when _sent < _quota:
                int turn = Math.Min(Units(OneTurn), _quota - _sent);
                _sent += turn;
                return new ScrollCommand.Turn(turn);
            case Moving:
                _phase = new Settling(now);
                break;
            case Settling(var since) when now - since >= MaxSettle || now - since >= MinSettle && now - _lastMotion >= Quiet:
                return _lostSince is { } lost ? now - lost >= LostTime ? GoBack(now, length) : ScrollCommand.Wait.Longer : GoOn(now);
            case Backing(> 0 and var left):
                int back = Math.Min(Units(OneTurn), left);
                _phase = new Backing(left - back);
                return new ScrollCommand.Turn(-back);
            case Backing:
                _phase = new Awaiting(now);
                break;
            case Awaiting(var since) when now - since >= FoundTime:
                if (_backLater == 0) return new ScrollCommand.Finish(ScrollEnd.Lost);
                (_phase, _backLater) = (new Backing(_backLater), 0);
                break;
        }
        return ScrollCommand.Wait.Longer;
    }

    /// <summary>The page rests and its place is known.</summary>
    ScrollCommand GoOn(double now)
    {
        if (_doubt == Doubt.Tested)
        {
            // The page did not follow the inverted wheel, so the movement before was something else.
            (Inverted, _doubt, _idle) = (false, Doubt.None, 0);
        }
        else if (_progress)
        {
            _idle = 0;
            // Halfway to the measured value, because one step can be cut short by the end of the page.
            if (_moved != 0 && _sent > 0) PixelsPerUnit = Math.Clamp((PixelsPerUnit + Math.Abs(_moved) / (double)_sent) / 2, 0.02, 40);
            _quota = Units(Step);
        }
        else if (!_everMoved && Probe + 1 < probes) Probe++;
        else if (!_everMoved && Unit < Notch) (_whole, _quota, Probe) = (true, Notch, 0);
        else if (++_idle >= EndSteps && now - _lastMotion >= EndTime) return new ScrollCommand.Finish(_everMoved ? ScrollEnd.Edge : ScrollEnd.NotScrolling);
        Begin();
        return ScrollCommand.Wait.Longer;
    }

    /// <summary>The page rests, but the frames show something that does not fit to the picture.</summary>
    ScrollCommand GoBack(double now, int length)
    {
        _lostSince = null;
        int moved = forward ? _moved : -_moved;
        // The whole step was followed and the page changed only afterwards. A small turn often shows a part that is still known.
        if (_sent == _quota && moved >= _view / 5 && Math.Abs(moved - _sent * PixelsPerUnit) <= _sent * PixelsPerUnit * 0.02)
        {
            _quota = Units(FirstStep / 2);
            Begin();
            _lostSince = now;
            return ScrollCommand.Wait.Longer;
        }
        if (_lengthAtLoss is { } before && length <= before) _stalled++; else (_lengthAtLoss, _stalled) = (length, 0);
        // Not to and fro forever at the same place.
        if (_sent == 0 || _stalled >= 2) return new ScrollCommand.Finish(ScrollEnd.Lost);
        (_checkedDirection, _against) = (true, 0);
        int first = Math.Max(Unit, (int)Math.Round(_sent * BackFirst / Unit) * Unit);
        (_phase, _backLater) = (new Backing(first), Math.Max(0, _sent - first));
        return ScrollCommand.Wait.Longer;
    }

    /// <summary>Places for the pointer inside of the region: next to the middle first, then in the left and right half, for windows that scroll in parts.</summary>
    public static (float X, float Y)[] Probes(int width) => width < 120 ? [(0.5f, 0.55f)] : [(0.56f, 0.55f), (0.3f, 0.52f), (0.78f, 0.52f)];
}
