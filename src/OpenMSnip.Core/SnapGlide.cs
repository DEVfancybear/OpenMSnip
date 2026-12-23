using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Moves a frame to its goal like a critically damped spring: quick, without overshoot and independent of the frame rate.</summary>
public struct SnapGlide
{
    public const float Hover = 52, Level = 40;

    Rect _goal;
    Edge _left, _top, _right, _bottom;
    bool _started;

    struct Edge(float at)
    {
        public float At = at;
        float _speed;

        /// <summary>Returns true when the edge rests.</summary>
        public bool Step(float goal, float pull, float dt)
        {
            float d = At - goal, a = _speed + pull * d, e = MathF.Exp(-pull * dt);
            At = goal + (d + a * dt) * e;
            _speed = (_speed - a * pull * dt) * e;
            if (MathF.Abs(At - goal) >= 0.45f || MathF.Abs(_speed) >= 10) return false;
            (At, _speed) = (goal, 0);
            return true;
        }
    }

    public readonly Rect Shown => new(_left.At, _top.At, _right.At - _left.At, _bottom.At - _top.At);
    public bool Resting { get; private set; }

    /// <summary>Sets a new goal. Tiny changes and the first frame jump.</summary>
    public void To(Rect goal, bool jump)
    {
        if (_started && goal == _goal) return;
        bool tiny = MathF.Abs(goal.X - _left.At) + MathF.Abs(goal.Y - _top.At) + MathF.Abs(goal.Right - _right.At) + MathF.Abs(goal.Bottom - _bottom.At) < 0.75f;
        (_goal, Resting) = (goal, false);
        if (_started && !jump && !tiny) return;
        (_left, _top, _right, _bottom, _started, Resting) = (new(goal.X), new(goal.Y), new(goal.Right), new(goal.Bottom), true, true);
    }

    public void Step(float pull, float seconds)
    {
        float dt = Math.Clamp(seconds, 0.001f, 0.033f);
        Resting = _left.Step(_goal.X, pull, dt) & _top.Step(_goal.Y, pull, dt) & _right.Step(_goal.Right, pull, dt) & _bottom.Step(_goal.Bottom, pull, dt);
    }
}
