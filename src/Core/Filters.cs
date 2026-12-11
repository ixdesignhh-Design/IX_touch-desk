using System;
using System.Collections.Generic;
using System.Drawing;

namespace IXTouchDesk.Core
{
    /// <summary>One Euro filter (Casiez et al. 2012): low lag when moving fast, strong smoothing when still.</summary>
    public sealed class OneEuro
    {
        readonly double minCutoff, beta, dCutoff;
        double x, dx, lastT; bool init;
        public OneEuro(double minCutoff = 1.2, double beta = 0.015, double dCutoff = 1.0) { this.minCutoff = minCutoff; this.beta = beta; this.dCutoff = dCutoff; }
        public void Reset() { init = false; }
        static double Alpha(double cutoff, double dt) { double tau = 1.0 / (2 * Math.PI * cutoff); return 1.0 / (1.0 + tau / dt); }
        public double Filter(double value, double t)
        {
            if (!init) { init = true; x = value; dx = 0; lastT = t; return value; }
            double dt = t - lastT; if (dt <= 1e-4) dt = 1.0 / 30; lastT = t;
            double d = (value - x) / dt;
            dx = dx + Alpha(dCutoff, dt) * (d - dx);
            double cutoff = minCutoff + beta * Math.Abs(dx);
            x = x + Alpha(cutoff, dt) * (value - x);
            return x;
        }
    }

    public enum GestureKind { None, Push, Pull, SwipeLeft, SwipeRight, SwipeUp, SwipeDown }

    /// <summary>
    /// Detects PUSH / PULL (vertical) and SWIPE (horizontal) gestures of one tracked hand.
    /// Positions are in millimetres in display orientation (x right, y down on the preview);
    /// height is the palm height above the table.
    /// </summary>
    public sealed class GestureDetector
    {
        struct Sample { public double T, X, Y, H; }
        readonly List<Sample> hist = new List<Sample>(64);
        double cooldownUntil;
        int trackedId = -1;
        public double PushMm = 40, SwipeMm = 110, WindowS = 0.40, CooldownS = 0.65, MaxSideMm = 55, MaxVertForSwipeMm = 45;
        public GestureKind Last = GestureKind.None; public double LastTime = -10;

        public void Reset() { hist.Clear(); trackedId = -1; }

        public GestureKind Update(int handId, double t, double xMm, double yMm, double hMm)
        {
            if (handId != trackedId) { hist.Clear(); trackedId = handId; }
            hist.Add(new Sample { T = t, X = xMm, Y = yMm, H = hMm });
            while (hist.Count > 0 && t - hist[0].T > WindowS) hist.RemoveAt(0);
            if (t < cooldownUntil || hist.Count < 4) return GestureKind.None;
            // the hand must have been visible for most of the window (avoid entry jumps)
            if (t - hist[0].T < WindowS * 0.6) return GestureKind.None;

            Sample cur = hist[hist.Count - 1];
            double maxH = double.MinValue, minH = double.MaxValue; int iMax = 0, iMin = 0;
            for (int i = 0; i < hist.Count; i++)
            {
                if (hist[i].H > maxH) { maxH = hist[i].H; iMax = i; }
                if (hist[i].H < minH) { minH = hist[i].H; iMin = i; }
            }
            GestureKind g = GestureKind.None;
            // PUSH: fast drop from the highest point of the window to now
            if (maxH - cur.H >= PushMm && iMax < hist.Count - 2 && Side(hist[iMax], cur) < MaxSideMm) g = GestureKind.Push;
            else if (cur.H - minH >= PushMm && iMin < hist.Count - 2 && Side(hist[iMin], cur) < MaxSideMm) g = GestureKind.Pull;
            else
            {
                Sample s0 = hist[0];
                double dx = cur.X - s0.X, dy = cur.Y - s0.Y;
                if (Math.Abs(cur.H - s0.H) < MaxVertForSwipeMm)
                {
                    if (Math.Abs(dx) >= SwipeMm && Math.Abs(dx) > 2 * Math.Abs(dy)) g = dx > 0 ? GestureKind.SwipeRight : GestureKind.SwipeLeft;
                    else if (Math.Abs(dy) >= SwipeMm && Math.Abs(dy) > 2 * Math.Abs(dx)) g = dy > 0 ? GestureKind.SwipeDown : GestureKind.SwipeUp;
                }
            }
            if (g != GestureKind.None)
            {
                cooldownUntil = t + CooldownS; hist.Clear(); Last = g; LastTime = t;
            }
            return g;
        }
        static double Side(Sample a, Sample b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }
    }

    /// <summary>Short history of cursor positions, used to click where the hand was before a PUSH started.</summary>
    public sealed class PointHistory
    {
        readonly Queue<KeyValuePair<double, Point>> q = new Queue<KeyValuePair<double, Point>>();
        public void Add(double t, Point p) { q.Enqueue(new KeyValuePair<double, Point>(t, p)); while (q.Count > 0 && t - q.Peek().Key > 1.0) q.Dequeue(); }
        public void Clear() { q.Clear(); }
        public bool At(double t, out Point p)
        {
            p = Point.Empty; bool ok = false;
            foreach (var kv in q) { if (kv.Key <= t) { p = kv.Value; ok = true; } else break; }
            if (!ok && q.Count > 0) { p = q.Peek().Value; ok = true; }
            return ok;
        }
    }
}
