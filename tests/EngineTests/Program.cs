using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using IXTouchDesk.Core;

// Synthetic tests of the IX TouchDesk core. They prove the algorithms on generated data only —
// they are NOT a hardware test (no Kinect, no projector, no Windows input).
static class Program
{
    static int failed, passed;
    static void Check(bool ok, string what)
    {
        if (ok) { passed++; Console.WriteLine("  PASS  " + what); }
        else { failed++; Console.WriteLine("  FAIL  " + what); }
    }

    static int Main()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "ixtd_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        Log.Init(tmp);
        Console.WriteLine("IX TouchDesk core tests (synthetic data)");
        TestPlaneFit();
        TestHomography();
        TestDlt();
        TestMinRectAndContour();
        TestGestures();
        TestDotDetection();
        TestEngine(tmp);
        TestSettingsRoundTrip(tmp);
        Console.WriteLine();
        Console.WriteLine("passed " + passed + ", failed " + failed);
        return failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ synthetic scene
    sealed class Scene
    {
        public Plane Table;
        public List<Tuple<RectangleF, double>> Boxes = new List<Tuple<RectangleF, double>>(); // plane 2D rect (mm), height
        public List<Tuple<PointF, PointF, double, double>> Capsules = new List<Tuple<PointF, PointF, double, double>>(); // a, b, radius mm, height mm
        public Random Rnd = new Random(1);
        public double Noise = 1.5;

        public short[] Render()
        {
            var mm = new short[320 * 240];
            for (int y = 0; y < 240; y++)
                for (int x = 0; x < 320; x++)
                {
                    double nr = Table.RayDot(x, y);
                    double best = (0 - Table.D) / nr; // table: height 0
                    foreach (var b in Boxes) best = Math.Min(best, Hit(x, y, nr, b.Item2, q => b.Item1.Contains(q)));
                    foreach (var c in Capsules) best = Math.Min(best, Hit(x, y, nr, c.Item4, q => SegDist(q, c.Item1, c.Item2) <= c.Item3));
                    double z = best + Gauss() * Noise;
                    mm[y * 320 + x] = (short)(z < 800 ? 0 : Math.Round(z)); // Kinect v1 default range starts at 800 mm
                }
            return mm;
        }
        double Hit(int x, int y, double nr, double h, Func<PointF, bool> inside)
        {
            double z = (h - Table.D) / nr;
            var p = DepthCamera.Point(x, y, z);
            return inside(Table.To2D(p)) ? z : double.MaxValue;
        }
        double Gauss() { double u = 1 - Rnd.NextDouble(), v = Rnd.NextDouble(); return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v); }
        static double SegDist(PointF p, PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2)) : 0;
            double qx = a.X + t * dx - p.X, qy = a.Y + t * dy - p.Y; return Math.Sqrt(qx * qx + qy * qy);
        }
    }

    static Plane TiltedTable(double tiltDeg, double dist)
    {
        double a = tiltDeg * Math.PI / 180;
        // camera looks down the +Z axis; table normal points back to the camera, tilted around X
        var n = new Vec3(0, Math.Sin(a), -Math.Cos(a));
        return Plane.FromNormal(n, dist);
    }

    sealed class FakeSource : IFrameSource
    {
        readonly AutoResetEvent ev = new AutoResetEvent(false);
        public WaitHandle DepthSignal { get { return ev; } }
        public bool TryGetDepth(ref long seq, short[] dst) { return false; }
        public bool TryGetColor(ref long seq, byte[] dst) { return false; }
        public long DepthReceived { get { return 0; } }
        public long ColorReceived { get { return 0; } }
        public bool IsRunning { get { return true; } }
        public string StatusText { get { return "FAKE"; } }
        public bool MapDepthToColor(short[] d, PointF[] c) { return false; }
    }

    sealed class FakeInput : IInputSink
    {
        public int X = 1000, Y = 500; public readonly List<string> Log = new List<string>();
        readonly HashSet<MouseBtn> down = new HashSet<MouseBtn>(); bool shift;
        public void MoveTo(int x, int y) { X = x; Y = y; }
        public void MoveBy(int dx, int dy) { X += dx; Y += dy; Log.Add("move"); }
        public bool GetCursor(out int x, out int y) { x = X; y = Y; return true; }
        public void ButtonDown(MouseBtn b) { if (down.Add(b)) Log.Add("down " + b); }
        public void ButtonUp(MouseBtn b) { if (down.Remove(b)) Log.Add("up " + b); }
        public void Wheel(int d) { Log.Add("wheel " + d); }
        public void ModifierDown(bool s, bool c) { if (s && !shift) { shift = true; Log.Add("shift down"); } }
        public void ModifierUp(bool s, bool c) { if (s && shift) { shift = false; Log.Add("shift up"); } }
        public bool SendKeys(string combo) { Log.Add("keys " + combo); return true; }
        public void ReleaseAll() { foreach (var b in new List<MouseBtn>(down)) ButtonUp(b); if (shift) ModifierUp(true, false); }
        public bool AnyPressed { get { return down.Count > 0 || shift; } }
        public bool IsDown(MouseBtn b) { return down.Contains(b); }
        public int Count(string s) { int n = 0; foreach (var l in Log) if (l.StartsWith(s)) n++; return n; }
    }

    // ------------------------------------------------------------------ tests
    static void TestPlaneFit()
    {
        Console.WriteLine("Plane fit (RANSAC, tilted Kinect)");
        var truth = TiltedTable(8, 930);
        var rnd = new Random(3); var pts = new List<Vec3>();
        for (int k = 0; k < 6000; k++)
        {
            double x = rnd.Next(40, 280), y = rnd.Next(30, 210);
            double z = -truth.D / truth.RayDot(x, y) + (rnd.NextDouble() - 0.5) * 4;
            if (k % 10 == 0) z -= 60 + rnd.Next(100); // 10 % outliers (objects)
            pts.Add(DepthCamera.Point(x, y, z));
        }
        var p = Plane.Fit(pts);
        Check(p != null, "plane found");
        Check(Math.Abs(p.TiltDeg - 8) < 0.3, "tilt " + p.TiltDeg.ToString("0.00") + "° (truth 8°)");
        Check(Math.Abs(p.D - 930) < 3, "distance " + p.D.ToString("0.0") + " mm (truth 930)");
        Check(p.RmsMm < 2.0, "RMS " + p.RmsMm.ToString("0.00") + " mm");
        var u = p.U.Cross(p.V); Check((u - p.N).Length < 1e-6, "U×V = N (not mirrored)");
    }

    static void TestHomography()
    {
        Console.WriteLine("Homography 2D");
        var h = new Homography2D { H = new double[] { 0.0021, 0.0002, 0.48, -0.0001, 0.0019, 0.52, 0.00001, -0.00002, 1 } };
        var src = new List<PointF>(); var dst = new List<PointF>();
        for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) { var s = new PointF(i * 90, j * 70); src.Add(s); dst.Add(h.Map(s)); }
        var f = Homography2D.Fit(src, dst);
        double err = 0; for (int i = 0; i < src.Count; i++) err = Math.Max(err, PolyUtil.Dist(f.Map(src[i]), dst[i]));
        Check(err < 1e-5, "fit max error " + err.ToString("E1"));
        var inv = f.Inverse(); var back = inv.Map(dst[7]);
        Check(PolyUtil.Dist(back, src[7]) < 1e-2, "inverse");
    }

    static void TestDlt()
    {
        Console.WriteLine("Projector 3x4 matrix (DLT, two heights)");
        var table = TiltedTable(6, 950);
        // synthetic projector: pinhole above the table, 1024x768, normalised uv
        Vec3 c = new Vec3(120, 200, 20); // projector centre in Kinect space
        Func<Vec3, PointF> proj = p =>
        {
            Vec3 q = p - c; // looking roughly along +Z
            double u = 0.5 + 1.05 * q.X / q.Z + 0.02 * q.Y / q.Z, v = 0.5 - 1.1 * q.Y / q.Z;
            return new PointF((float)u, (float)v);
        };
        var X = new List<Vec3>(); var uv = new List<PointF>(); var pairs = new List<CalPair>();
        foreach (double h in new[] { 0.0, 95.0 })
            for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++)
                {
                    var p = table.From2D(-300 + i * 200, -180 + j * 180) + table.N * h;
                    X.Add(p); uv.Add(proj(p)); pairs.Add(new CalPair { P = p, Uv = proj(p), Elevated = h > 0 });
                }
        var dlt = ProjectionDLT.Fit(X, uv);
        double e = 0; for (int i = 0; i < X.Count; i++) e = Math.Max(e, PolyUtil.Dist(dlt.Map(X[i]), uv[i]) * 1024);
        Check(e < 0.05, "reprojection max " + e.ToString("0.000") + " px");
        Vec3 onPlane; Check(dlt.InverseOnPlane(uv[5], table, out onPlane) && (onPlane - X[5]).Length < 0.5, "ray–plane inverse");
        string rep; var map = ProjectorCalibration.Solve(pairs, table, new Size(1024, 768), out rep);
        Check(map.Kind == ProjectorMapKind.Full3D && map.RmsPx < 0.1, "Solve → Full3D, RMS " + map.RmsPx.ToString("0.000") + " px");
        var tableOnly = pairs.FindAll(q => !q.Elevated);
        var map2 = ProjectorCalibration.Solve(tableOnly, table, new Size(1024, 768), out rep);
        Check(map2.Kind == ProjectorMapKind.TablePlane && map2.RmsPx < 0.1, "Solve table only → TablePlane, RMS " + map2.RmsPx.ToString("0.000") + " px");
        // a hand 100 mm above the table: the table-plane map is used on the perpendicular foot point
        var hand = table.From2D(50, 40) + table.N * 100;
        PointF a, b; map.Map(table.Foot(hand), PointF.Empty, table, out a); map2.Map(table.Foot(hand), PointF.Empty, table, out b);
        Check(PolyUtil.Dist(a, b) * 1024 < 0.5, "both maps agree for the foot point of a raised hand");
    }

    static void TestMinRectAndContour()
    {
        Console.WriteLine("Contour / min-area rectangle / simplification");
        int w = 320, h = 240; var labels = new int[w * h];
        // rotated rectangle 80 x 40 px at 30°
        double ang = 30 * Math.PI / 180; int start = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                double dx = x - 160, dy = y - 120, u = dx * Math.Cos(ang) + dy * Math.Sin(ang), v = -dx * Math.Sin(ang) + dy * Math.Cos(ang);
                if (Math.Abs(u) <= 40 && Math.Abs(v) <= 20) { labels[y * w + x] = 1; if (start < 0) start = y * w + x; }
            }
        var c = PolyUtil.TraceOuter(labels, 1, w, h, start);
        Check(c.Count > 150 && c.Count < 400, "outer contour length " + c.Count);
        bool allBorder = true;
        foreach (var p in c) { bool b = false; for (int k = 0; k < 4; k++) { int xx = p.X + (k == 0 ? 1 : k == 1 ? -1 : 0), yy = p.Y + (k == 2 ? 1 : k == 3 ? -1 : 0); if (xx < 0 || yy < 0 || xx >= w || yy >= h || labels[yy * w + xx] != 1) b = true; } if (!b) allBorder = false; }
        Check(allBorder, "every contour pixel is on the border");
        var pts = c.ConvertAll(p => new PointF(p.X, p.Y));
        var r = PolyUtil.MinAreaRect(pts);
        Check(Math.Abs(r.Length - 80) < 3 && Math.Abs(r.Width - 40) < 3, "min rect " + r.Length.ToString("0.0") + " x " + r.Width.ToString("0.0") + " (truth 80 x 40, pixel centres)");
        var s = PolyUtil.SimplifyClosed(pts, 1.5);
        Check(s.Count >= 4 && s.Count <= 12, "simplified to " + s.Count + " vertices");
        // L-shape keeps the concave corner (it is not a convex hull)
        var l = new int[w * h]; start = -1;
        for (int y = 50; y < 150; y++) for (int x = 50; x < 150; x++) if (x < 90 || y > 110) { l[y * w + x] = 1; if (start < 0) start = y * w + x; }
        var lc = PolyUtil.TraceOuter(l, 1, w, h, start).ConvertAll(p => new PointF(p.X, p.Y));
        double area = PolyUtil.Area(PolyUtil.SimplifyClosed(lc, 1.0)), hull = PolyUtil.Area(PolyUtil.ConvexHull(lc));
        Check(area < hull * 0.85, "L-shape area " + area.ToString("0") + " < hull " + hull.ToString("0") + " (concave outline kept)");
    }

    static void TestGestures()
    {
        Console.WriteLine("Gesture detector");
        var g = new GestureDetector(); GestureKind got = GestureKind.None;
        for (int i = 0; i < 30; i++) { var r = g.Update(1, i / 30.0, 100, 100, 120 - (i > 20 ? (i - 20) * 9 : 0)); if (r != GestureKind.None) got = r; }
        Check(got == GestureKind.Push, "PUSH detected (" + got + ")");
        g.Reset(); got = GestureKind.None;
        for (int i = 0; i < 30; i++) { var r = g.Update(2, 2 + i / 30.0, 100 + (i > 18 ? (i - 18) * 20 : 0), 100, 100); if (r != GestureKind.None) got = r; }
        Check(got == GestureKind.SwipeRight, "SWIPE → detected (" + got + ")");
        g.Reset(); got = GestureKind.None;
        for (int i = 0; i < 60; i++) { var r = g.Update(3, 5 + i / 30.0, 100 + i * 0.8, 100 + Math.Sin(i) * 3, 100 + Math.Sin(i * 0.7) * 6); if (r != GestureKind.None) got = r; }
        Check(got == GestureKind.None, "slow drift / jitter → no gesture");
    }

    static void TestDotDetection()
    {
        Console.WriteLine("Projector dot detection (RGB difference)");
        int w = 640, h = 480; var off = new byte[w * h]; var on = new byte[w * h]; var rnd = new Random(5);
        for (int i = 0; i < w * h; i++) { off[i] = (byte)(40 + rnd.Next(10)); on[i] = (byte)(40 + rnd.Next(10)); }
        double cx = 213.4, cy = 301.7;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)); if (d < 9) on[y * w + x] = (byte)Math.Min(255, on[y * w + x] + 150 * (1 - d / 12)); }
        PointF c; string why;
        bool ok = ProjectorCalibration.DetectDot(on, off, w, h, out c, out why);
        Check(ok && Math.Abs(c.X - cx) < 0.6 && Math.Abs(c.Y - cy) < 0.6, "dot at " + c + " (truth 213.4, 301.7) " + why);
        ok = ProjectorCalibration.DetectDot(off, off, w, h, out c, out why);
        Check(!ok, "no dot → rejected (" + why + ")");
    }

    static void TestEngine(string dir)
    {
        Console.WriteLine("Depth engine (synthetic frames: tilted Kinect 7°, table ~950 mm)");
        var scene = new Scene { Table = TiltedTable(7, 950) };
        var input = new FakeInput();
        var eng = new DepthEngine(new FakeSource(), input, dir);
        var s = new AppSettings(); s.Mode = ControlMode.Orbit3D; s.Profile = AppProfile.Tinkercad;
        eng.ApplySettings(s); eng.SetInputEnabled(true);
        eng.SetSurface(new Rectangle(100, 100, 1024, 768), new Rectangle(0, 0, 1920, 1080));
        eng.BeginScanForTest();
        double t = 0; var sw = Stopwatch.StartNew(); int frames = 0;
        for (int i = 0; i < DepthEngine.SCAN_FRAMES; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; frames++; }
        Check(eng.TableReadyForTest, "table scan accepted");
        var pl = eng.PlaneForTest;
        Check(pl != null && Math.Abs(pl.TiltDeg - 7) < 0.5 && Math.Abs(pl.D - 950) < 5, "fitted plane: tilt " + (pl != null ? pl.TiltDeg.ToString("0.00") : "-") + "°, distance " + (pl != null ? pl.D.ToString("0.0") : "-") + " mm");

        // scan with movement must be rejected
        var eng2 = new DepthEngine(new FakeSource(), new FakeInput(), Path.Combine(dir, "x"));
        eng2.BeginScanForTest(); var sc2 = new Scene { Table = scene.Table };
        for (int i = 0; i < DepthEngine.SCAN_FRAMES; i++)
        {
            sc2.Capsules.Clear();
            sc2.Capsules.Add(Tuple.Create(new PointF(-200 + i * 4, -400), new PointF(-200 + i * 4, 0), 45.0, 90.0));
            eng2.ProcessForTest(sc2.Render(), i / 30.0);
        }
        Check(!eng2.TableReadyForTest, "scan with a moving arm is rejected");

        // hand: arm from the bottom image edge, palm ~ 90 mm above the table
        var bottom = pl.To2D(pl.Foot(DepthCamera.Point(160, 239, -pl.D / pl.RayDot(160, 239))));
        var palm = new PointF(bottom.X, bottom.Y * 0.2f);
        scene.Capsules.Add(Tuple.Create(new PointF(bottom.X, bottom.Y * 1.3f), palm, 40.0, 90.0));
        FrameSnapshot snap = null;
        for (int i = 0; i < 5; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        snap = eng.TakeLatest();
        var hands = snap.Hands.FindAll(h => !h.IsObject);
        Check(hands.Count == 1, "one hand detected (" + hands.Count + ")");
        if (hands.Count == 1)
        {
            var h = hands[0];
            Check(Math.Abs(h.PalmHeightMm - 90) < 8, "palm height " + h.PalmHeightMm.ToString("0") + " mm (truth 90, perpendicular to tilted table)");
            var tip2 = pl.To2D(h.TipFoot);
            Check(PolyUtil.Dist(tip2, new PointF(palm.X, palm.Y - 40)) < 25, "fingertip at far end of the arm (" + PolyUtil.Dist(tip2, new PointF(palm.X, palm.Y - 40)).ToString("0") + " mm off)");
            Check(h.TouchesEdge, "hand enters from the edge");
        }
        eng.Recycle(snap);

        // orbit: move hand → right button (Tinkercad) pressed only after movement, cursor moves
        int moves0 = input.Count("move");
        for (int i = 0; i < 10; i++)
        {
            scene.Capsules.Clear();
            var p = new PointF(palm.X + i * 6, palm.Y);
            scene.Capsules.Add(Tuple.Create(new PointF(bottom.X + i * 6, bottom.Y * 1.3f), p, 40.0, 90.0));
            eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0;
        }
        Check(input.IsDown(MouseBtn.Right), "orbit drag: right button down (Tinkercad profile)");
        Check(input.Count("move") > moves0 + 3, "orbit drag moves the cursor (" + (input.Count("move") - moves0) + " moves)");

        // second hand → orbit button released before zoom (V4.0 bug fix), spreading hands → wheel
        int wheel0 = input.Count("wheel");
        for (int i = 0; i < 12; i++)
        {
            scene.Capsules.Clear();
            scene.Capsules.Add(Tuple.Create(new PointF(bottom.X - 150 - i * 8, bottom.Y * 1.3f), new PointF(palm.X - 120 - i * 8, palm.Y), 38.0, 90.0));
            scene.Capsules.Add(Tuple.Create(new PointF(bottom.X + 150 + i * 8, bottom.Y * 1.3f), new PointF(palm.X + 120 + i * 8, palm.Y), 38.0, 90.0));
            eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0;
            if (i == 1) Check(!input.IsDown(MouseBtn.Right), "1 → 2 hands releases the orbit button");
        }
        Check(input.Count("wheel") > wheel0, "spreading two hands sends wheel zoom (" + (input.Count("wheel") - wheel0) + " steps)");
        scene.Capsules.Clear();
        for (int i = 0; i < 5; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        Check(!input.AnyPressed, "no hand → nothing left pressed");

        // a static object in the middle (not touching the edge) is not a hand
        scene.Boxes.Add(Tuple.Create(new RectangleF(-60, -40, 150, 100), 55.0));
        for (int i = 0; i < 5; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        snap = eng.TakeLatest();
        Check(snap.Hands.FindAll(h => !h.IsObject).Count == 0 && snap.Hands.Exists(h => h.IsObject), "box on the table → object, not a hand");
        Check(!input.AnyPressed, "box does not press any button");
        eng.Recycle(snap);

        // Vector Trace of the box: 150 x 100 mm, 55 mm high
        var task = eng.CaptureTrace(20);
        for (int i = 0; i < 25 && !task.IsCompleted; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        Check(task.IsCompleted && !task.IsFaulted, "trace finished");
        if (task.IsCompleted && !task.IsFaulted)
        {
            var r = task.Result;
            Check(r.Objects.Count == 1, "trace objects: " + r.Objects.Count);
            if (r.Objects.Count > 0)
            {
                var o = r.Objects[0];
                Console.WriteLine("        measured " + o.Rect.Length.ToString("0.0") + " x " + o.Rect.Width.ToString("0.0") + " mm, height " + o.HeightMaxMm.ToString("0.0") + " mm, " + o.OutlineMm.Count + " vertices");
                Check(Math.Abs(o.Rect.Length - 150) < 6 && Math.Abs(o.Rect.Width - 100) < 6, "box size within ±6 mm (pixel ≈ 3.3 mm at this distance)");
                Check(Math.Abs(o.HeightMaxMm - 55) < 6, "box height within ±6 mm");
                string svg = VectorTrace.ToSvg(r, true), dxf = VectorTrace.ToDxf(r);
                Check(svg.Contains("<path") && svg.Contains("mm"), "SVG export");
                Check(dxf.Contains("POLYLINE") && dxf.EndsWith("EOF\r\n"), "DXF export");
                File.WriteAllText(Path.Combine(dir, "trace.svg"), svg);
            }
        }

        // after ~5 s the box becomes background: an arm reaching over it is not merged with it
        for (int i = 0; i < DepthEngine.ABSORB_FRAMES + 5; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        snap = eng.TakeLatest();
        Check(snap.Hands.Count == 0, "static box absorbed into the background (no object, no hand)");
        eng.Recycle(snap);
        var boxCentre = new PointF(15, 10);
        scene.Capsules.Add(Tuple.Create(new PointF(boxCentre.X, bottom.Y * 1.3f), boxCentre, 40.0, 90.0));
        for (int i = 0; i < 4; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        snap = eng.TakeLatest();
        var over = snap.Hands.FindAll(h => !h.IsObject);
        Check(over.Count == 1 && Math.Abs(over[0].PalmHeightMm - 35) < 10, "hand over the box: palm " + (over.Count > 0 ? over[0].PalmHeightMm.ToString("0") : "-") + " mm above the box top (90 − 55 = 35)");
        eng.Recycle(snap);
        scene.Capsules.Clear();

        var task2 = eng.CaptureTrace(20);
        for (int i = 0; i < 25 && !task2.IsCompleted; i++) { eng.ProcessForTest(scene.Render(), t); t += 1 / 30.0; }
        Check(task2.IsCompleted && !task2.IsFaulted && task2.Result.Objects.Count == 1, "Vector Trace still measures the box after it became background (uses the scanned table)");

        // performance on this machine (indicative only)
        sw.Restart(); int perf = 60;
        var frame = scene.Render();
        for (int i = 0; i < perf; i++) { eng.ProcessForTest(frame, t); t += 1 / 30.0; }
        double ms = sw.Elapsed.TotalMilliseconds / perf;
        Console.WriteLine("        processing time per frame (incl. rendering, this Linux VM): " + ms.ToString("0.00") + " ms");
        Check(ms < 15, "frame processing well under the 33 ms budget");
        eng.Dispose();
    }

    static void TestSettingsRoundTrip(string dir)
    {
        Console.WriteLine("Settings round trip");
        var s = new AppSettings();
        s.TouchArea.Add(new PointF(0.1f, 0.2f)); s.TouchArea.Add(new PointF(0.9f, 0.2f)); s.TouchArea.Add(new PointF(0.5f, 0.8f));
        s.Exclusions.Add(new List<PointF> { new PointF(0.3f, 0.3f), new PointF(0.4f, 0.3f), new PointF(0.4f, 0.4f) });
        s.Mode = ControlMode.Touch; s.GestureKeys[GestureKind.Push] = "CTRL+Z";
        s.Projector = new ProjectorMap { Kind = ProjectorMapKind.TablePlane, PlaneH = new Homography2D { H = new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 1 } }, RmsPx = 1.25, Points = 12, CalibratedClient = new Rectangle(1, 2, 3, 4) };
        s.Save();
        var l = AppSettings.Load();
        Check(l.TouchArea.Count == 3 && l.Exclusions.Count == 1 && l.Mode == ControlMode.Touch && l.GestureKeys[GestureKind.Push] == "CTRL+Z", "areas, mode, gesture keys");
        Check(l.Projector.Kind == ProjectorMapKind.TablePlane && l.Projector.PlaneH.H[7] == 8 && l.Projector.CalibratedClient == new Rectangle(1, 2, 3, 4), "projector calibration");
        var c = l.Clone(); c.GestureKeys[GestureKind.Push] = "X";
        Check(l.GestureKeys[GestureKind.Push] == "CTRL+Z", "Clone does not share gesture keys");
    }
}
