using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The automatic scrolling against programs that answer the wheel in different ways. Time is simulated.</summary>
public static class ScrollPilotTests
{
    /// <summary>A program with a page. It glides to its target like a browser and remembers what the pilot did.</summary>
    sealed class Program(int view, int length)
    {
        public double PixelsPerUnit = 100.0 / 120, Glide = 0.3;
        public int Place, Least = 1, Offset, Longest, Turns;
        public Func<double, int> Grows = _ => 0;
        public Func<double, int, bool> Strange = (_, _) => false;
        double _at, _target;
        int _seen, _rest;

        public Program At(int offset) { _at = _target = Offset = _seen = offset; return this; }

        public (ScrollEnd End, double Seconds) Run(ScrollPilot pilot)
        {
            bool lost = false;
            for (int tick = 0; tick < 60 * 120; tick++)
            {
                double now = tick / 60.0;
                int end = length + Grows(now) - view;
                switch (pilot.Next(now, 1000 + Offset))
                {
                    case ScrollCommand.Turn(var turn) when pilot.Probe == Place:
                        Turns++;
                        // An old program waits until whole notches have come together.
                        _rest += pilot.Delta(turn);
                        int used = _rest / Least * Least;
                        _rest -= used;
                        _target = Math.Clamp(_target - used * PixelsPerUnit, 0, end);
                        break;
                    case ScrollCommand.Finish(var reason): return (reason, now);
                }
                _at += (_target - _at) * Glide;
                if (Math.Abs(_target - _at) < 0.5) _at = _target;
                Offset = (int)Math.Round(_at);
                if (tick % 2 == 1) continue;
                int move = Offset - _seen;
                Longest = Math.Max(Longest, Math.Abs(move));
                if (Strange(now, Offset)) { pilot.Note(ScrollStep.Lost, 0, view, now); lost = true; continue; }
                _seen = Offset;
                pilot.Note(move == 0 && !lost ? ScrollStep.Unchanged : ScrollStep.Moved, move, view, now);
                lost = false;
            }
            throw new AssertException("the automatic scrolling never ended");
        }
    }

    public static void Run()
    {
        Test("scroll pilot: reaches the end of every kind of page in both directions", () =>
        {
            foreach (int view in (int[])[160, 420, 700, 1400])
                foreach (double unit in (double[])[0.15, 0.4, 100.0 / 120, 2, 5])
                    foreach (bool forward in (bool[])[true, false])
                    {
                        string name = $"view {view}, {unit * 120:0} px for a notch, forward {forward}";
                        var program = new Program(view, 9000) { PixelsPerUnit = unit }.At(forward ? 0 : 9000 - view);
                        var (end, seconds) = program.Run(new ScrollPilot(view, 100.0 / 120, forward));
                        Equal(ScrollEnd.Edge, end, name);
                        Equal(forward ? 9000 - view : 0, program.Offset, name);
                        // A notch may be larger than the view. Otherwise there is always enough overlap.
                        if (unit * 120 < view / 2) True(program.Longest <= view * 0.62, $"{name}: {program.Longest} px between two frames");
                    }
        });
        Test("scroll pilot: notices a wheel that works the other way round", () =>
        {
            var program = new Program(700, 9000) { PixelsPerUnit = -100.0 / 120 }.At(4000);
            var pilot = new ScrollPilot(700, 100.0 / 120);
            Equal(ScrollEnd.Edge, program.Run(pilot).End);
            Equal(8300, program.Offset);
            True(pilot.Inverted && pilot.InvertedProven);
        });
        Test("scroll pilot: tries other places when nothing moves, and gives up soon", () =>
        {
            var program = new Program(700, 5000) { Place = 2 };
            Equal(ScrollEnd.Edge, program.Run(new ScrollPilot(700, 100.0 / 120, probes: 3)).End);
            Equal(4300, program.Offset);
            var (end, seconds) = new Program(700, 700).Run(new ScrollPilot(700, 100.0 / 120, probes: 3));
            Equal(ScrollEnd.NotScrolling, end);
            True(seconds < 6, $"{seconds:0.0} s");
        });
        Test("scroll pilot: waits for a list that loads more at its end", () =>
        {
            double arrived = 0;
            Program program = null!;
            program = new Program(700, 3000) { Grows = now => { if (program.Offset < 2300) arrived = now; return now - arrived > 1.1 ? 2000 : 0; } };
            var (end, _) = program.Run(new ScrollPilot(700, 100.0 / 120));
            Equal(ScrollEnd.Edge, end);
            Equal(4300, program.Offset);
        });
        Test("scroll pilot: small views use parts of a notch, but whole ones for old programs", () =>
        {
            var smooth = new Program(150, 3000);
            Equal(ScrollEnd.Edge, smooth.Run(new ScrollPilot(150, 100.0 / 120)).End);
            True(smooth.Longest <= 90, $"{smooth.Longest} px between two frames");
            var old = new Program(150, 3000) { Least = 120 };
            Equal(ScrollEnd.Edge, old.Run(new ScrollPilot(150, 100.0 / 120)).End);
            Equal(2850, old.Offset);
        });
        Test("scroll pilot: goes back to find its place, but not forever", () =>
        {
            // An animation covers the page for a moment.
            var program = new Program(700, 6000) { Strange = (now, _) => now is > 2 and < 2.5 };
            Equal(ScrollEnd.Edge, program.Run(new ScrollPilot(700, 100.0 / 120)).End);
            // The page looks different from here on until the pilot has gone back.
            int back = 0;
            program = new Program(700, 6000) { Strange = (_, offset) => offset > 2100 && back++ < 80 };
            Equal(ScrollEnd.Edge, program.Run(new ScrollPilot(700, 100.0 / 120)).End);
            Equal(5300, program.Offset);
            program = new Program(700, 6000) { Strange = (_, offset) => offset > 2100 };
            Equal(ScrollEnd.Lost, program.Run(new ScrollPilot(700, 100.0 / 120)).End);
        });
        Test("scroll pilot: stops when the picture is full or the page is dragged back", () =>
        {
            var pilot = new ScrollPilot(700, 1);
            pilot.Next(0, 700);
            pilot.Note(ScrollStep.LimitReached, 100, 700, 0.1);
            Equal<ScrollCommand>(new ScrollCommand.Finish(ScrollEnd.Full), pilot.Next(0.2, 700));
            pilot = new ScrollPilot(700, 1);
            pilot.Next(0, 700);
            pilot.Note(ScrollStep.Appended, 120, 700, 0.1);
            True(!pilot.Contradicted);
            for (int i = 0; i < 3; i++) pilot.Note(ScrollStep.Moved, -90, 700, 0.2);
            True(pilot.Contradicted);
        });
        Test("scroll plan: small selections take more of their window along the scroll direction", () =>
        {
            var region = new AwAUI.PixelRect(300, 400, 500, 200);
            var window = new AwAUI.PixelRect(200, 100, 900, 800);
            Equal(ScrollPlan.Exact(region), ScrollPlan.For(region, null, false, 1000));
            Equal(ScrollPlan.Exact(region), ScrollPlan.For(region, new(350, 100, 900, 800), false, 1000), "a window that does not hold the selection");
            Equal(new ScrollPlan(new(300, 100, 500, 800), 300, 300), ScrollPlan.For(region, window, false, 1000));
            Equal(new ScrollPlan(new(300, 250, 500, 500), 150, 150), ScrollPlan.For(region, window, false, 500));
            Equal(new ScrollPlan(new(200, 400, 900, 200), 100, 300), ScrollPlan.For(region, window, true, 1000));
            Equal(ScrollPlan.Exact(region), ScrollPlan.For(region, window, true, 500), "already long enough");
        });
    }
}
