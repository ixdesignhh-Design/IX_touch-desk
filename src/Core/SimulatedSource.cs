using System;
using System.Drawing;
using System.Threading;

namespace IXTouchDesk.Core
{
    /// <summary>
    /// Synthetic Kinect for demos and UI checks without hardware (start with --simulate).
    /// Tilted table ~950 mm away, a box 150 x 100 x 55 mm, one arm moving in a circle 90 mm above the table,
    /// from time to time a second hand. Not a substitute for a hardware test.
    /// </summary>
    public sealed class SimulatedSource : IFrameSource, IDisposable
    {
        const int DW = 320, DH = 240, CW = 640, CH = 480;
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly object sync = new object();
        readonly short[] depth = new short[DW * DH];
        readonly byte[] color = new byte[CW * CH * 4];
        long seq, cseq, recv;
        readonly Timer timer; readonly Random rnd = new Random(7);
        readonly Plane table = Plane.FromNormal(new Vec3(0, Math.Sin(6 * Math.PI / 180), -Math.Cos(6 * Math.PI / 180)), 950);
        double t;

        public SimulatedSource() { timer = new Timer(Tick, null, 0, 33); }
        public WaitHandle DepthSignal { get { return signal; } }
        public long DepthReceived { get { return Interlocked.Read(ref recv); } }
        public long ColorReceived { get { return Interlocked.Read(ref recv); } }
        public bool IsRunning { get { return true; } }
        public string StatusText { get { return "SIMULATED (no Kinect)"; } }

        void Tick(object state)
        {
            t += 1 / 30.0;
            double scanDelay = 4.0; // empty table first so that the automatic scan succeeds
            PointF bottom = new PointF(0, 330);
            PointF palm = new PointF((float)(60 * Math.Cos(t * 0.8)), (float)(40 + 50 * Math.Sin(t * 0.8)));
            bool hand = t > scanDelay, second = hand && (t % 20) > 12;
            double spread = 150 + 60 * Math.Sin(t * 1.5);
            var d = new short[DW * DH];
            for (int y = 0; y < DH; y++)
                for (int x = 0; x < DW; x++)
                {
                    double nr = table.RayDot(x, y), z = -table.D / nr;
                    Vec3 p0 = DepthCamera.Point(x, y, z); PointF q0 = table.To2D(p0);
                    if (t > scanDelay && q0.X > -220 && q0.X < -70 && q0.Y > -60 && q0.Y < 40) z = (55 - table.D) / nr;
                    if (hand)
                    {
                        double zh = (90 - table.D) / nr; PointF qh = table.To2D(DepthCamera.Point(x, y, zh));
                        if (!second && Seg(qh, new PointF(bottom.X + palm.X * 0.3f, bottom.Y), palm) < 40) z = zh;
                        if (second && (Seg(qh, new PointF((float)-spread, bottom.Y), new PointF((float)-spread, 20)) < 38 || Seg(qh, new PointF((float)spread, bottom.Y), new PointF((float)spread, 20)) < 38)) z = zh;
                    }
                    z += (rnd.NextDouble() - 0.5) * 3;
                    d[y * DW + x] = (short)(z < 800 ? 0 : z);
                }
            lock (sync)
            {
                Array.Copy(d, depth, d.Length); seq++;
                for (int y = 0; y < CH; y++)
                    for (int x = 0; x < CW; x++)
                    {
                        int i = (y * CW + x) * 4, sx = x / 2, sy = y / 2, di = sy * DW + sx;
                        int v = d[di] > 0 ? 40 + (1000 - d[di]) : 30;
                        v = Math.Max(20, Math.Min(230, v));
                        color[i] = (byte)(v * 0.8); color[i + 1] = (byte)(v * 0.9); color[i + 2] = (byte)v;
                    }
                cseq++;
            }
            Interlocked.Increment(ref recv);
            signal.Set();
        }

        static double Seg(PointF p, PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double u = l2 > 0 ? Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2)) : 0;
            double qx = a.X + u * dx - p.X, qy = a.Y + u * dy - p.Y; return Math.Sqrt(qx * qx + qy * qy);
        }

        public bool TryGetDepth(ref long s, short[] dst) { lock (sync) { if (s == seq) return false; Array.Copy(depth, dst, depth.Length); s = seq; return true; } }
        public bool TryGetColor(ref long s, byte[] dst) { lock (sync) { if (s == cseq) return false; Buffer.BlockCopy(color, 0, dst, 0, color.Length); s = cseq; return true; } }
        public bool MapDepthToColor(short[] depthMm, PointF[] pts)
        {
            for (int i = 0; i < DW * DH; i++) pts[i] = new PointF((i % DW) * 2, (i / DW) * 2);
            return true;
        }
        public void Dispose() { timer.Dispose(); }
    }
}
