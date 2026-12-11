using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace IXTouchDesk.Core
{
    public enum ProjectorMapKind { None = 0, LegacyHand4 = 1, TablePlane = 2, Full3D = 3 }

    /// <summary>
    /// Kinect → projector mapping. uv is normalised (0..1) inside the client area of the Projector Surface window.
    /// TablePlane: homography from table-plane 2D (mm) to uv (calibrated on the table only).
    /// Full3D: 3x4 projection matrix from 3D (mm) to uv (calibrated on two heights, DLT).
    /// LegacyHand4: V4.0-style 4-point homography from depth pixels to uv (hand held over 4 targets).
    /// </summary>
    public sealed class ProjectorMap
    {
        public ProjectorMapKind Kind = ProjectorMapKind.None;
        public Homography2D PlaneH;      // plane 2D mm -> uv
        public ProjectionDLT Dlt;        // 3D mm -> uv
        public Homography2D LegacyH;     // depth px -> uv
        public double RmsPx;             // reprojection RMS in projector pixels
        public int Points;
        public Rectangle CalibratedClient = Rectangle.Empty;
        public string PlaneAtCalibration = "";

        public bool IsValid { get { return Kind != ProjectorMapKind.None; } }

        public string Describe()
        {
            switch (Kind)
            {
                case ProjectorMapKind.Full3D: return "3D (2 levels), " + Points + " pts, RMS " + RmsPx.ToString("0.0", CultureInfo.InvariantCulture) + " px";
                case ProjectorMapKind.TablePlane: return "TABLE PLANE, " + Points + " pts, RMS " + RmsPx.ToString("0.0", CultureInfo.InvariantCulture) + " px";
                case ProjectorMapKind.LegacyHand4: return "HAND 4PT (legacy)";
                default: return "NOT CALIBRATED";
            }
        }

        /// <summary>Maps a hand point. foot = perpendicular projection on the table, rawPx = depth pixel.</summary>
        public bool Map(Vec3 foot, PointF rawPx, Plane plane, out PointF uv)
        {
            uv = PointF.Empty;
            switch (Kind)
            {
                case ProjectorMapKind.Full3D:
                    if (Dlt == null) return false; uv = Dlt.Map(foot); break;
                case ProjectorMapKind.TablePlane:
                    if (PlaneH == null || plane == null) return false; uv = PlaneH.Map(plane.To2D(foot)); break;
                case ProjectorMapKind.LegacyHand4:
                    if (LegacyH == null) return false; uv = LegacyH.Map(rawPx); break;
                default: return false;
            }
            return !float.IsNaN(uv.X) && !float.IsNaN(uv.Y);
        }

        /// <summary>Point on the table plane under projector coordinate uv (for automatic work area).</summary>
        public bool InverseOnPlane(PointF uv, Plane plane, out Vec3 p)
        {
            p = new Vec3();
            if (plane == null) return false;
            if (Kind == ProjectorMapKind.Full3D && Dlt != null) return Dlt.InverseOnPlane(uv, plane, out p);
            if (Kind == ProjectorMapKind.TablePlane && PlaneH != null)
            {
                var inv = PlaneH.Inverse(); if (inv == null) return false;
                var q = inv.Map(uv); if (float.IsNaN(q.X)) return false;
                p = plane.From2D(q.X, q.Y); return true;
            }
            return false;
        }

        public void Store(KeyValueFile f)
        {
            f.Set("Projector.Kind", (int)Kind);
            f.Set("Projector.PlaneH", PlaneH != null ? PlaneH.Serialize() : "");
            f.Set("Projector.Dlt", Dlt != null ? Dlt.Serialize() : "");
            f.Set("Projector.LegacyH", LegacyH != null ? LegacyH.Serialize() : "");
            f.Set("Projector.RmsPx", RmsPx); f.Set("Projector.Points", Points);
            f.Set("Projector.Client", CalibratedClient.X + "," + CalibratedClient.Y + "," + CalibratedClient.Width + "," + CalibratedClient.Height);
            f.Set("Projector.Plane", PlaneAtCalibration ?? "");
        }

        public static ProjectorMap Load(KeyValueFile f)
        {
            var m = new ProjectorMap();
            m.Kind = (ProjectorMapKind)LinAlg.Clamp(f.GetInt("Projector.Kind", 0), 0, 3);
            m.PlaneH = Homography2D.Parse(f.Get("Projector.PlaneH", ""));
            m.Dlt = ProjectionDLT.Parse(f.Get("Projector.Dlt", ""));
            m.LegacyH = Homography2D.Parse(f.Get("Projector.LegacyH", ""));
            m.RmsPx = f.GetDouble("Projector.RmsPx", 0); m.Points = f.GetInt("Projector.Points", 0);
            var a = f.Get("Projector.Client", "").Split(','); int x, y, w, h;
            if (a.Length == 4 && int.TryParse(a[0], out x) && int.TryParse(a[1], out y) && int.TryParse(a[2], out w) && int.TryParse(a[3], out h)) m.CalibratedClient = new Rectangle(x, y, w, h);
            m.PlaneAtCalibration = f.Get("Projector.Plane", "");
            if ((m.Kind == ProjectorMapKind.Full3D && m.Dlt == null) || (m.Kind == ProjectorMapKind.TablePlane && m.PlaneH == null) || (m.Kind == ProjectorMapKind.LegacyHand4 && m.LegacyH == null)) m.Kind = ProjectorMapKind.None;
            return m;
        }
    }

    /// <summary>One correspondence: 3D point seen by the Kinect ↔ dot position in projector uv.</summary>
    public struct CalPair { public Vec3 P; public PointF Uv; public PointF ColorPx; public bool Elevated; }

    public static class ProjectorCalibration
    {
        /// <summary>
        /// Finds a projected white dot as the bright difference between an image with the dot and one without.
        /// Luminance images are CW x CH bytes. Returns false with a reason if no single clear dot is found.
        /// </summary>
        public static bool DetectDot(byte[] on, byte[] off, int w, int h, out PointF center, out string reason)
        {
            center = PointF.Empty; reason = "";
            int n = w * h; int max = 0, maxI = -1;
            var diff = new short[n];
            for (int i = 0; i < n; i++)
            {
                int d = on[i] - off[i]; diff[i] = (short)d;
            }
            // light 3x3 box blur on the max search to avoid single-pixel noise
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    int s = diff[i] + diff[i - 1] + diff[i + 1] + diff[i - w] + diff[i + w];
                    if (s > max) { max = s; maxI = i; }
                }
            max /= 5;
            if (maxI < 0 || max < 25) { reason = "dot not visible (contrast " + max + ")"; return false; }
            int thr = Math.Max(15, max / 2);
            // weighted centroid of the connected bright region around the maximum
            var seen = new bool[n]; var q = new Queue<int>(); q.Enqueue(maxI); seen[maxI] = true;
            double sw = 0, sx = 0, sy = 0; int count = 0;
            while (q.Count > 0 && count < 20000)
            {
                int i = q.Dequeue(); int x = i % w, y = i / w; double wgt = diff[i] - thr + 1;
                sw += wgt; sx += wgt * x; sy += wgt * y; count++;
                int[] nb = { i - 1, i + 1, i - w, i + w };
                foreach (int j in nb)
                {
                    if (j < 0 || j >= n || seen[j]) continue;
                    if ((j == i - 1 && x == 0) || (j == i + 1 && x == w - 1)) continue;
                    if (diff[j] >= thr) { seen[j] = true; q.Enqueue(j); }
                }
            }
            if (count < 4) { reason = "dot too small"; return false; }
            if (count > w * h / 20) { reason = "bright area too large (" + count + " px) - lighting changed?"; return false; }
            center = new PointF((float)(sx / sw), (float)(sy / sw));
            // reject if another bright region of similar strength exists far away
            int far = 0;
            for (int i = 0; i < n; i += 2)
            {
                if (diff[i] < thr || seen[i]) continue;
                double dx = i % w - center.X, dy = i / w - center.Y;
                if (dx * dx + dy * dy > 60 * 60) far++;
            }
            if (far > Math.Max(20, count / 2)) { reason = "second bright region (" + far + " px)"; return false; }
            return true;
        }

        /// <summary>
        /// 3D point under a colour pixel: finds the depth pixel that the SDK maps closest to the colour pixel,
        /// then takes the median depth of its 5x5 neighbourhood.
        /// </summary>
        public static bool Locate3D(CalCapture cap, PointF colorPx, out Vec3 p, out string why)
        {
            p = new Vec3(); why = "";
            if (cap.ColorOfDepth == null) { why = "colour→depth mapping unavailable"; return false; }
            const int W = 320, H = 240;
            int best = -1; double bd = double.MaxValue;
            for (int i = 0; i < W * H; i++)
            {
                if (cap.DepthMm[i] <= 0) continue;
                double dx = cap.ColorOfDepth[i].X - colorPx.X, dy = cap.ColorOfDepth[i].Y - colorPx.Y, d = dx * dx + dy * dy;
                if (d < bd) { bd = d; best = i; }
            }
            if (best < 0 || bd > 8 * 8) { why = "no depth under the dot (" + Math.Sqrt(bd).ToString("0") + " px)"; return false; }
            int bx = best % W, by = best / W; var zs = new List<float>();
            for (int oy = -2; oy <= 2; oy++) for (int ox = -2; ox <= 2; ox++)
                {
                    int x = bx + ox, y = by + oy; if (x < 0 || y < 0 || x >= W || y >= H) continue;
                    float z = cap.DepthMm[y * W + x]; if (z > 0) zs.Add(z);
                }
            if (zs.Count < 5) { why = "depth holes under the dot"; return false; }
            zs.Sort();
            p = DepthCamera.Point(bx, by, zs[zs.Count / 2]);
            return true;
        }

        /// <summary>Builds the best available mapping from the collected pairs.</summary>
        public static ProjectorMap Solve(List<CalPair> pairs, Plane plane, Size clientPx, out string report)
        {
            report = "";
            var m = new ProjectorMap();
            if (plane == null) { report = "no table plane"; return m; }
            double minH = double.MaxValue, maxH = double.MinValue;
            foreach (var p in pairs) { double hh = plane.Height(p.P); if (hh < minH) minH = hh; if (hh > maxH) maxH = hh; }
            double scaleX = Math.Max(1, clientPx.Width), scaleY = Math.Max(1, clientPx.Height);
            int elevated = 0; foreach (var p in pairs) if (p.Elevated) elevated++;
            if (pairs.Count >= 8 && elevated >= 4 && maxH - minH > 40)
            {
                var X = new List<Vec3>(); var uv = new List<PointF>();
                foreach (var p in pairs) { X.Add(p.P); uv.Add(p.Uv); }
                var dlt = ProjectionDLT.Fit(X, uv);
                if (dlt != null)
                {
                    double rms = 0;
                    foreach (var p in pairs) { var r = dlt.Map(p.P); double dx = (r.X - p.Uv.X) * scaleX, dy = (r.Y - p.Uv.Y) * scaleY; rms += dx * dx + dy * dy; }
                    m.Dlt = dlt; m.Kind = ProjectorMapKind.Full3D; m.RmsPx = Math.Sqrt(rms / pairs.Count); m.Points = pairs.Count;
                    report = "3D matrix from " + pairs.Count + " points (height range " + (maxH - minH).ToString("0") + " mm)";
                }
            }
            if (m.Kind == ProjectorMapKind.None)
            {
                var src = new List<PointF>(); var dst = new List<PointF>();
                foreach (var p in pairs) if (!p.Elevated) { src.Add(plane.To2D(plane.Foot(p.P))); dst.Add(p.Uv); }
                if (src.Count < 4) { report = "too few table points (" + src.Count + ")"; return m; }
                var hm = Homography2D.Fit(src, dst);
                if (hm == null) { report = "homography failed"; return m; }
                double rms = 0;
                for (int i = 0; i < src.Count; i++) { var r = hm.Map(src[i]); double dx = (r.X - dst[i].X) * scaleX, dy = (r.Y - dst[i].Y) * scaleY; rms += dx * dx + dy * dy; }
                m.PlaneH = hm; m.Kind = ProjectorMapKind.TablePlane; m.RmsPx = Math.Sqrt(rms / src.Count); m.Points = src.Count;
                report = "table-plane homography from " + src.Count + " points";
            }
            m.PlaneAtCalibration = plane.Serialize();
            return m;
        }
    }
}
