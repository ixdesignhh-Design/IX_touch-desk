using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace IXTouchDesk.Core
{
    public sealed class TraceObject
    {
        public List<PointF> OutlineMm = new List<PointF>();   // closed polygon on the table plane (mm, U/V axes)
        public List<Vec3> Outline3D = new List<Vec3>();       // same points in Kinect 3D (for projection on the desk)
        public List<PointF> OutlinePx = new List<PointF>();   // raw depth pixels (for the preview)
        public double HeightMaxMm, HeightMedianMm, AreaMm2, PerimeterMm;
        public RotRect Rect;
        public int Pixels;
    }

    public sealed class TraceResult
    {
        public readonly List<TraceObject> Objects = new List<TraceObject>();
        public double Scale = 1.0;
        public string Message = "";
        public bool HandsInView;
        public DateTime Time = DateTime.Now;
    }

    /// <summary>
    /// Vector Trace: averaged height map → objects standing on the table → outer contour (not a convex hull)
    /// → millimetres on the fitted table plane → SVG / DXF.
    /// </summary>
    public static class VectorTrace
    {
        public const int W = 320, H = 240;
        public const float MinObjMm = 6, MaxObjMm = 400;
        public const int MinPixels = 60;

        public static TraceResult Compute(float[] avgH, float[] avgZ, byte[] roi, byte[] edge, Plane plane, bool dropEdgeBlobs, double scale)
        {
            var res = new TraceResult { Scale = scale };
            if (plane == null) { res.Message = "No table plane."; return res; }
            int n = W * H;
            var mask = new byte[n];
            for (int i = 0; i < n; i++)
            {
                float h = avgH[i];
                mask[i] = (byte)(roi[i] != 0 && !float.IsNaN(h) && h >= MinObjMm && h <= MaxObjMm ? 1 : 0);
            }
            // morphological opening (3x3) removes flying pixels on depth edges
            mask = Dilate(Erode(mask));
            var labels = new int[n]; var queue = new int[n]; int label = 0;
            for (int s = 0; s < n; s++)
            {
                if (mask[s] == 0 || labels[s] != 0) continue;
                label++;
                int head = 0, tail = 0; queue[tail++] = s; labels[s] = label;
                bool touchesEdge = false; var heights = new List<float>();
                while (head < tail)
                {
                    int idx = queue[head++]; int y = idx / W, x = idx - y * W;
                    if (edge[idx] != 0) touchesEdge = true;
                    heights.Add(avgH[idx]);
                    int[] nb = { x > 0 ? idx - 1 : -1, x < W - 1 ? idx + 1 : -1, y > 0 ? idx - W : -1, y < H - 1 ? idx + W : -1 };
                    foreach (int j in nb) if (j >= 0 && mask[j] != 0 && labels[j] == 0) { labels[j] = label; queue[tail++] = j; }
                }
                if (tail < MinPixels) continue;
                if (dropEdgeBlobs && touchesEdge) continue; // an arm / object leaving the work area
                var obj = BuildObject(labels, label, s, avgZ, plane, scale);
                if (obj == null) continue;
                heights.Sort();
                obj.HeightMedianMm = heights[heights.Count / 2];
                obj.HeightMaxMm = heights[(int)(heights.Count * 0.95)];
                obj.Pixels = tail;
                res.Objects.Add(obj);
            }
            res.Objects.Sort((a, b) => b.AreaMm2.CompareTo(a.AreaMm2));
            res.Message = res.Objects.Count == 0 ? "No object found (objects must stand inside the work area, " + MinObjMm + "–" + MaxObjMm + " mm high)." : res.Objects.Count + " object(s)";
            return res;
        }

        static TraceObject BuildObject(int[] labels, int label, int start, float[] avgZ, Plane plane, double scale)
        {
            var contour = PolyUtil.TraceOuter(labels, label, W, H, start);
            if (contour.Count < 8) return null;
            var o = new TraceObject();
            var mm = new List<PointF>(contour.Count);
            foreach (var p in contour)
            {
                float z = avgZ[p.Y * W + p.X]; if (z <= 0) continue;
                // outer pixel centre → 3D point on top of the object → perpendicular foot on the table
                Vec3 foot = plane.Foot(DepthCamera.Point(p.X, p.Y, z));
                PointF q = plane.To2D(foot);
                mm.Add(new PointF((float)(q.X * scale), (float)(q.Y * scale)));
            }
            if (mm.Count < 8) return null;
            var smooth = PolyUtil.SmoothClosed(mm, 2);
            var simple = PolyUtil.SimplifyClosed(smooth, 1.5);
            if (simple.Count < 3) return null;
            // the contour runs through the centres of the outer pixels: push it out by half a pixel
            double zSum = 0; int zN = 0;
            foreach (var p in contour) { float z = avgZ[p.Y * W + p.X]; if (z > 0) { zSum += z; zN++; } }
            double halfPx = zN > 0 ? 0.5 * DepthCamera.MmPerPixel(zSum / zN) * scale : 0;
            simple = PolyUtil.OffsetClosed(simple, halfPx);
            o.OutlineMm = simple;
            foreach (var q in simple)
            {
                Vec3 p3 = plane.From2D(q.X / scale, q.Y / scale);
                o.Outline3D.Add(p3);
                o.OutlinePx.Add(DepthCamera.Project(p3));
            }
            o.AreaMm2 = PolyUtil.Area(simple); o.PerimeterMm = PolyUtil.Perimeter(simple);
            o.Rect = PolyUtil.MinAreaRect(simple);
            return o;
        }

        static byte[] Erode(byte[] m)
        {
            var r = new byte[m.Length];
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x; if (m[i] == 0) continue;
                    bool all = true;
                    for (int oy = -1; oy <= 1 && all; oy++) for (int ox = -1; ox <= 1; ox++) if (m[i + oy * W + ox] == 0) { all = false; break; }
                    r[i] = (byte)(all ? 1 : 0);
                }
            return r;
        }
        static byte[] Dilate(byte[] m)
        {
            var r = new byte[m.Length];
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x; bool any = false;
                    for (int oy = -1; oy <= 1 && !any; oy++) for (int ox = -1; ox <= 1; ox++) if (m[i + oy * W + ox] != 0) { any = true; break; }
                    r[i] = (byte)(any ? 1 : 0);
                }
            return r;
        }

        // ------------------------------------------------------------------ export
        static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// <summary>SVG in millimetres, seen from above (Y axis flipped for SVG).</summary>
        public static string ToSvg(TraceResult r, bool dimensions)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var o in r.Objects) foreach (var p in o.OutlineMm) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, -p.Y); maxY = Math.Max(maxY, -p.Y); }
            if (minX > maxX) { minX = minY = 0; maxX = maxY = 10; }
            double m = 10; double w = maxX - minX + 2 * m, h = maxY - minY + 2 * m;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<!-- IX TouchDesk " + AppInfo.Version + " Vector Trace, " + r.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ". Units: mm. Kinect v1 accuracy is limited: verify critical dimensions. -->");
            sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"" + F(w) + "mm\" height=\"" + F(h) + "mm\" viewBox=\"0 0 " + F(w) + " " + F(h) + "\">");
            int k = 0;
            foreach (var o in r.Objects)
            {
                k++;
                sb.Append("  <path id=\"object" + k + "\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\" d=\"");
                for (int i = 0; i < o.OutlineMm.Count; i++)
                {
                    var p = o.OutlineMm[i];
                    sb.Append(i == 0 ? "M " : " L ").Append(F(p.X - minX + m)).Append(' ').Append(F(-p.Y - minY + m));
                }
                sb.AppendLine(" Z\"/>");
                if (dimensions)
                {
                    var c = o.Rect.Center;
                    sb.AppendLine("  <text x=\"" + F(c.X - minX + m) + "\" y=\"" + F(-c.Y - minY + m) + "\" font-family=\"Arial\" font-size=\"4\" text-anchor=\"middle\" fill=\"#0077aa\">" +
                        F(Math.Round(o.Rect.Length)) + " x " + F(Math.Round(o.Rect.Width)) + " mm, h " + F(Math.Round(o.HeightMaxMm)) + "</text>");
                }
            }
            sb.AppendLine("</svg>");
            return sb.ToString();
        }

        /// <summary>DXF R12 (ASCII), closed POLYLINE per object, units mm.</summary>
        public static string ToDxf(TraceResult r)
        {
            var sb = new StringBuilder();
            Action<int, string> g = (code, val) => { sb.Append(code).Append("\r\n").Append(val).Append("\r\n"); };
            g(0, "SECTION"); g(2, "HEADER");
            g(9, "$ACADVER"); g(1, "AC1009");
            g(9, "$INSUNITS"); g(70, "4");
            g(0, "ENDSEC");
            g(0, "SECTION"); g(2, "ENTITIES");
            foreach (var o in r.Objects)
            {
                g(0, "POLYLINE"); g(8, "TRACE"); g(66, "1"); g(10, "0.0"); g(20, "0.0"); g(30, "0.0"); g(70, "1");
                foreach (var p in o.OutlineMm)
                {
                    g(0, "VERTEX"); g(8, "TRACE"); g(10, F(p.X)); g(20, F(p.Y)); g(30, "0.0");
                }
                g(0, "SEQEND"); g(8, "TRACE");
            }
            g(0, "ENDSEC"); g(0, "EOF");
            return sb.ToString();
        }

        public static void Save(string path, string content) { File.WriteAllText(path, content, new UTF8Encoding(false)); }
    }
}
