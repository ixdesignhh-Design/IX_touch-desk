using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace IXTouchDesk.Core
{
    /// <summary>3D vector in millimetres (Kinect skeleton space: X left of sensor, Y up, Z forward).</summary>
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, double s) { return new Vec3(a.X * s, a.Y * s, a.Z * s); }
        public double Dot(Vec3 b) { return X * b.X + Y * b.Y + Z * b.Z; }
        public Vec3 Cross(Vec3 b) { return new Vec3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X); }
        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
        public Vec3 Normalized() { double l = Length; return l < 1e-12 ? this : this * (1.0 / l); }
        public override string ToString() { return string.Format(CultureInfo.InvariantCulture, "({0:0.0},{1:0.0},{2:0.0})", X, Y, Z); }
    }

    /// <summary>
    /// Kinect v1 depth camera model, 320x240. Same formula as NuiTransformDepthImageToSkeleton
    /// in Kinect SDK 1.8 (nominal focal length 285.63 px at 320x240).
    /// </summary>
    public static class DepthCamera
    {
        public const int W = 320, H = 240;
        public const double F = 285.63;
        public static double RayX(double x) { return (x - W / 2.0) / F; }
        public static double RayY(double y) { return -(y - H / 2.0) / F; }
        public static Vec3 Point(double x, double y, double zMm) { return new Vec3(RayX(x) * zMm, RayY(y) * zMm, zMm); }
        public static PointF Project(Vec3 p)
        {
            if (p.Z < 1) return new PointF(float.NaN, float.NaN);
            return new PointF((float)(p.X / p.Z * F + W / 2.0), (float)(-p.Y / p.Z * F + H / 2.0));
        }
        /// <summary>Millimetres covered by one depth pixel at distance z.</summary>
        public static double MmPerPixel(double zMm) { return zMm / F; }
    }

    /// <summary>
    /// Table plane: N·P + D = height above the table in mm (N unit, oriented toward the camera).
    /// U,V span the plane; U×V = N, so 2D coordinates are not mirrored when viewed from above.
    /// </summary>
    public sealed class Plane
    {
        public Vec3 N; public double D;
        public Vec3 Origin, U, V;
        public double RmsMm; public int Inliers;

        public double Height(Vec3 p) { return N.Dot(p) + D; }
        public Vec3 Foot(Vec3 p) { return p - N * Height(p); }
        public PointF To2D(Vec3 p) { Vec3 q = p - Origin; return new PointF((float)U.Dot(q), (float)V.Dot(q)); }
        public Vec3 From2D(double x, double y) { return Origin + U * x + V * y; }
        /// <summary>Angle between the camera axis and the table normal (0 = looking straight down).</summary>
        public double TiltDeg { get { return Math.Acos(Math.Min(1.0, Math.Abs(N.Z))) * 180.0 / Math.PI; } }
        /// <summary>Perpendicular distance from the camera centre to the table.</summary>
        public double CameraDistanceMm { get { return D; } }
        /// <summary>n·ray for a depth pixel; height difference = K * (z1 - z2) along that ray.</summary>
        public double RayDot(double x, double y) { return N.X * DepthCamera.RayX(x) + N.Y * DepthCamera.RayY(y) + N.Z; }

        public static Plane FromNormal(Vec3 n, double d)
        {
            double l = n.Length; n = n * (1.0 / l); d /= l;
            if (d < 0) { n = n * -1; d = -d; }
            var p = new Plane { N = n, D = d };
            // origin: where the optical axis meets the plane
            double z = Math.Abs(n.Z) > 1e-6 ? -d / n.Z : 1000;
            p.Origin = new Vec3(0, 0, z);
            Vec3 ax = new Vec3(1, 0, 0);
            Vec3 u = ax - n * n.Dot(ax);
            if (u.Length < 1e-6) { ax = new Vec3(0, 1, 0); u = ax - n * n.Dot(ax); }
            p.U = u.Normalized();
            p.V = n.Cross(p.U).Normalized();
            return p;
        }

        /// <summary>RANSAC + least-squares refinement. Returns null if there are too few points.</summary>
        public static Plane Fit(IList<Vec3> pts, int seed = 12345)
        {
            if (pts.Count < 30) return null;
            var rnd = new Random(seed);
            const double t = 8.0;
            int bestCount = -1; Vec3 bestN = new Vec3(); double bestD = 0;
            for (int it = 0; it < 300; it++)
            {
                Vec3 a = pts[rnd.Next(pts.Count)], b = pts[rnd.Next(pts.Count)], c = pts[rnd.Next(pts.Count)];
                Vec3 n = (b - a).Cross(c - a); double l = n.Length; if (l < 1e-3) continue;
                n = n * (1.0 / l); double d = -n.Dot(a);
                int cnt = 0;
                for (int i = 0; i < pts.Count; i += 2) if (Math.Abs(n.Dot(pts[i]) + d) < t) cnt++;
                if (cnt > bestCount) { bestCount = cnt; bestN = n; bestD = d; }
            }
            if (bestCount <= 0) return null;
            Vec3 nn = bestN; double dd = bestD; double thr = t;
            List<Vec3> inl = new List<Vec3>();
            for (int round = 0; round < 3; round++)
            {
                inl.Clear();
                foreach (var p in pts) if (Math.Abs(nn.Dot(p) + dd) < thr) inl.Add(p);
                if (inl.Count < 10) return null;
                if (!LeastSquaresPlane(inl, out nn, out dd)) return null;
                double s2 = 0; foreach (var p in inl) { double r = nn.Dot(p) + dd; s2 += r * r; }
                double sigma = Math.Sqrt(s2 / inl.Count);
                thr = Math.Max(3.0, 3.0 * sigma);
            }
            var plane = FromNormal(nn, dd);
            double ss = 0; int k = 0;
            foreach (var p in pts) { double r = plane.Height(p); if (Math.Abs(r) < thr) { ss += r * r; k++; } }
            plane.RmsMm = k > 0 ? Math.Sqrt(ss / k) : 0; plane.Inliers = k;
            return plane;
        }

        static bool LeastSquaresPlane(List<Vec3> pts, out Vec3 n, out double d)
        {
            Vec3 c = new Vec3();
            foreach (var p in pts) c = c + p;
            c = c * (1.0 / pts.Count);
            double[,] m = new double[3, 3];
            foreach (var p in pts)
            {
                Vec3 q = p - c;
                m[0, 0] += q.X * q.X; m[0, 1] += q.X * q.Y; m[0, 2] += q.X * q.Z;
                m[1, 1] += q.Y * q.Y; m[1, 2] += q.Y * q.Z; m[2, 2] += q.Z * q.Z;
            }
            m[1, 0] = m[0, 1]; m[2, 0] = m[0, 2]; m[2, 1] = m[1, 2];
            double[] w; double[,] v;
            LinAlg.SymmetricEigen3(m, out w, out v);
            int k = 0; if (w[1] < w[k]) k = 1; if (w[2] < w[k]) k = 2;
            n = new Vec3(v[0, k], v[1, k], v[2, k]).Normalized();
            d = -n.Dot(c);
            return n.Length > 0.5;
        }

        public string Serialize()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:R};{1:R};{2:R};{3:R};{4:R}", N.X, N.Y, N.Z, D, RmsMm);
        }
        public static Plane Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var a = s.Split(';'); if (a.Length < 4) return null;
            double[] v = new double[a.Length];
            for (int i = 0; i < a.Length; i++) if (!double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
            var p = FromNormal(new Vec3(v[0], v[1], v[2]), v[3]);
            if (a.Length > 4) p.RmsMm = v[4];
            return p;
        }
    }

    public static class LinAlg
    {
        public static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>Gaussian elimination with partial pivoting. Returns null if singular.</summary>
        public static double[] Solve(double[,] a, double[] b)
        {
            int n = b.Length;
            double[,] m = new double[n, n + 1];
            for (int r = 0; r < n; r++) { for (int c = 0; c < n; c++) m[r, c] = a[r, c]; m[r, n] = b[r]; }
            for (int k = 0; k < n; k++)
            {
                int piv = k;
                for (int r = k + 1; r < n; r++) if (Math.Abs(m[r, k]) > Math.Abs(m[piv, k])) piv = r;
                if (Math.Abs(m[piv, k]) < 1e-12) return null;
                if (piv != k) for (int c = k; c <= n; c++) { double t = m[k, c]; m[k, c] = m[piv, c]; m[piv, c] = t; }
                double d = m[k, k];
                for (int c = k; c <= n; c++) m[k, c] /= d;
                for (int r = 0; r < n; r++)
                    if (r != k) { double f = m[r, k]; if (f != 0) for (int c = k; c <= n; c++) m[r, c] -= f * m[k, c]; }
            }
            double[] x = new double[n];
            for (int i = 0; i < n; i++) x[i] = m[i, n];
            return x;
        }

        /// <summary>Least squares via normal equations: rows·x ≈ rhs.</summary>
        public static double[] LeastSquares(List<double[]> rows, List<double> rhs, int n)
        {
            double[,] ata = new double[n, n]; double[] atb = new double[n];
            for (int k = 0; k < rows.Count; k++)
            {
                double[] r = rows[k];
                for (int i = 0; i < n; i++)
                {
                    if (r[i] == 0) continue;
                    atb[i] += r[i] * rhs[k];
                    for (int j = 0; j < n; j++) ata[i, j] += r[i] * r[j];
                }
            }
            return Solve(ata, atb);
        }

        /// <summary>Jacobi eigen decomposition of a symmetric 3x3 matrix. Columns of v are eigenvectors.</summary>
        public static void SymmetricEigen3(double[,] a, out double[] w, out double[,] v)
        {
            double[,] m = (double[,])a.Clone();
            v = new double[3, 3]; v[0, 0] = v[1, 1] = v[2, 2] = 1;
            for (int sweep = 0; sweep < 50; sweep++)
            {
                double off = Math.Abs(m[0, 1]) + Math.Abs(m[0, 2]) + Math.Abs(m[1, 2]);
                if (off < 1e-15) break;
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (Math.Abs(m[p, q]) < 1e-300) continue;
                        double theta = (m[q, q] - m[p, p]) / (2 * m[p, q]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < 3; k++)
                        {
                            double mkp = m[k, p], mkq = m[k, q];
                            m[k, p] = c * mkp - s * mkq; m[k, q] = s * mkp + c * mkq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double mpk = m[p, k], mqk = m[q, k];
                            m[p, k] = c * mpk - s * mqk; m[q, k] = s * mpk + c * mqk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq; v[k, q] = s * vkp + c * vkq;
                        }
                    }
            }
            w = new[] { m[0, 0], m[1, 1], m[2, 2] };
        }
    }

    /// <summary>2D projective homography (normalised DLT, least squares).</summary>
    public sealed class Homography2D
    {
        public double[] H = new double[9];

        public PointF Map(PointF p) { return Map(p.X, p.Y); }
        public PointF Map(double x, double y)
        {
            double w = H[6] * x + H[7] * y + H[8];
            if (Math.Abs(w) < 1e-12) return new PointF(float.NaN, float.NaN);
            return new PointF((float)((H[0] * x + H[1] * y + H[2]) / w), (float)((H[3] * x + H[4] * y + H[5]) / w));
        }

        public Homography2D Inverse()
        {
            double[] h = H;
            double a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], hh = h[7], i = h[8];
            double A = e * i - f * hh, B = -(d * i - f * g), C = d * hh - e * g;
            double det = a * A + b * B + c * C;
            if (Math.Abs(det) < 1e-18) return null;
            var r = new Homography2D();
            r.H[0] = A / det; r.H[1] = -(b * i - c * hh) / det; r.H[2] = (b * f - c * e) / det;
            r.H[3] = B / det; r.H[4] = (a * i - c * g) / det; r.H[5] = -(a * f - c * d) / det;
            r.H[6] = C / det; r.H[7] = -(a * hh - b * g) / det; r.H[8] = (a * e - b * d) / det;
            return r;
        }

        static double[,] NormMatrix(IList<PointF> p)
        {
            double cx = 0, cy = 0; foreach (var q in p) { cx += q.X; cy += q.Y; }
            cx /= p.Count; cy /= p.Count;
            double md = 0; foreach (var q in p) md += Math.Sqrt((q.X - cx) * (q.X - cx) + (q.Y - cy) * (q.Y - cy));
            md /= p.Count; double s = md > 1e-12 ? Math.Sqrt(2) / md : 1;
            return new double[,] { { s, 0, -s * cx }, { 0, s, -s * cy }, { 0, 0, 1 } };
        }
        static PointF Apply(double[,] t, PointF p) { return new PointF((float)(t[0, 0] * p.X + t[0, 2]), (float)(t[1, 1] * p.Y + t[1, 2])); }

        public static Homography2D Fit(IList<PointF> src, IList<PointF> dst)
        {
            int n = src.Count; if (n < 4 || dst.Count != n) return null;
            double[,] ts = NormMatrix(src), td = NormMatrix(dst);
            var rows = new List<double[]>(); var rhs = new List<double>();
            for (int k = 0; k < n; k++)
            {
                PointF s = Apply(ts, src[k]), d = Apply(td, dst[k]);
                rows.Add(new double[] { s.X, s.Y, 1, 0, 0, 0, -d.X * s.X, -d.X * s.Y }); rhs.Add(d.X);
                rows.Add(new double[] { 0, 0, 0, s.X, s.Y, 1, -d.Y * s.X, -d.Y * s.Y }); rhs.Add(d.Y);
            }
            double[] h = LinAlg.LeastSquares(rows, rhs, 8); if (h == null) return null;
            double[,] hn = { { h[0], h[1], h[2] }, { h[3], h[4], h[5] }, { h[6], h[7], 1 } };
            double[,] tdi = Inv3(td);
            double[,] full = Mul3(Mul3(tdi, hn), ts);
            var r = new Homography2D();
            double sc = Math.Abs(full[2, 2]) > 1e-12 ? full[2, 2] : 1;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r.H[i * 3 + j] = full[i, j] / sc;
            return r;
        }

        internal static double[,] Mul3(double[,] a, double[,] b)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { double s = 0; for (int k = 0; k < 3; k++) s += a[i, k] * b[k, j]; r[i, j] = s; }
            return r;
        }
        internal static double[,] Inv3(double[,] m)
        {
            double det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
            var r = new double[3, 3];
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det; r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det; r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det; r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det; r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det; r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det; r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return r;
        }

        public string Serialize() { return Ser(H); }
        public static Homography2D Parse(string s)
        {
            var v = Deser(s, 9); if (v == null) return null;
            var r = new Homography2D(); r.H = v; return r;
        }
        internal static string Ser(double[] v)
        {
            var parts = new string[v.Length];
            for (int i = 0; i < v.Length; i++) parts[i] = v[i].ToString("R", CultureInfo.InvariantCulture);
            return string.Join(";", parts);
        }
        internal static double[] Deser(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var a = s.Split(';'); if (a.Length != n) return null;
            var v = new double[n];
            for (int i = 0; i < n; i++) if (!double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
            return v;
        }
    }

    /// <summary>3x4 projection matrix, 11 unknowns (P[11]=1): u=(p0X+p1Y+p2Z+p3)/(p8X+p9Y+p10Z+1).</summary>
    public sealed class ProjectionDLT
    {
        public double[] P = new double[12];

        public PointF Map(Vec3 x)
        {
            double w = P[8] * x.X + P[9] * x.Y + P[10] * x.Z + P[11];
            if (Math.Abs(w) < 1e-12) return new PointF(float.NaN, float.NaN);
            return new PointF((float)((P[0] * x.X + P[1] * x.Y + P[2] * x.Z + P[3]) / w), (float)((P[4] * x.X + P[5] * x.Y + P[6] * x.Z + P[7]) / w));
        }

        public static ProjectionDLT Fit(IList<Vec3> X, IList<PointF> uv)
        {
            int n = X.Count; if (n < 6 || uv.Count != n) return null;
            // normalisation of 3D points
            Vec3 c = new Vec3(); foreach (var px3 in X) c = c + px3; c = c * (1.0 / n);
            double md = 0; foreach (var px3 in X) md += (px3 - c).Length; md /= n;
            double s3 = md > 1e-9 ? Math.Sqrt(3) / md : 1;
            double[,] t3 = { { s3, 0, 0, -s3 * c.X }, { 0, s3, 0, -s3 * c.Y }, { 0, 0, s3, -s3 * c.Z }, { 0, 0, 0, 1 } };
            double cx = 0, cy = 0; foreach (var q in uv) { cx += q.X; cy += q.Y; } cx /= n; cy /= n;
            double m2 = 0; foreach (var q in uv) m2 += Math.Sqrt((q.X - cx) * (q.X - cx) + (q.Y - cy) * (q.Y - cy)); m2 /= n;
            double s2 = m2 > 1e-12 ? Math.Sqrt(2) / m2 : 1;
            double[,] t2 = { { s2, 0, -s2 * cx }, { 0, s2, -s2 * cy }, { 0, 0, 1 } };

            var rows = new List<double[]>(); var rhs = new List<double>();
            for (int k = 0; k < n; k++)
            {
                double x = (X[k].X - c.X) * s3, y = (X[k].Y - c.Y) * s3, z = (X[k].Z - c.Z) * s3;
                double u = (uv[k].X - cx) * s2, v = (uv[k].Y - cy) * s2;
                rows.Add(new double[] { x, y, z, 1, 0, 0, 0, 0, -u * x, -u * y, -u * z }); rhs.Add(u);
                rows.Add(new double[] { 0, 0, 0, 0, x, y, z, 1, -v * x, -v * y, -v * z }); rhs.Add(v);
            }
            double[] p = LinAlg.LeastSquares(rows, rhs, 11); if (p == null) return null;
            double[,] pn = { { p[0], p[1], p[2], p[3] }, { p[4], p[5], p[6], p[7] }, { p[8], p[9], p[10], 1 } };
            double[,] t2i = Homography2D.Inv3(t2);
            // full = t2i * pn * t3
            double[,] a = new double[3, 4];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++) { double s = 0; for (int k = 0; k < 3; k++) s += t2i[i, k] * pn[k, j]; a[i, j] = s; }
            double[,] full = new double[3, 4];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++) { double s = 0; for (int k = 0; k < 4; k++) s += a[i, k] * t3[k, j]; full[i, j] = s; }
            var r = new ProjectionDLT();
            double sc = Math.Abs(full[2, 3]) > 1e-12 ? full[2, 3] : 1;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 4; j++) r.P[i * 4 + j] = full[i, j] / sc;
            return r;
        }

        /// <summary>Point on the plane that is projected onto uv (ray–plane intersection).</summary>
        public bool InverseOnPlane(PointF uv, Plane plane, out Vec3 result)
        {
            // P = O + a*U + b*V ; u*(row3·P) = row1·P ; v*(row3·P) = row2·P  -> linear in a,b
            result = new Vec3();
            double[] r1 = { P[0], P[1], P[2], P[3] }, r2 = { P[4], P[5], P[6], P[7] }, r3 = { P[8], P[9], P[10], P[11] };
            Func<double[], Vec3, double> dotv = (r, v) => r[0] * v.X + r[1] * v.Y + r[2] * v.Z;
            Func<double[], Vec3, double> dotp = (r, v) => r[0] * v.X + r[1] * v.Y + r[2] * v.Z + r[3];
            double[,] m = new double[2, 2]; double[] b = new double[2];
            m[0, 0] = dotv(r1, plane.U) - uv.X * dotv(r3, plane.U); m[0, 1] = dotv(r1, plane.V) - uv.X * dotv(r3, plane.V);
            b[0] = uv.X * dotp(r3, plane.Origin) - dotp(r1, plane.Origin);
            m[1, 0] = dotv(r2, plane.U) - uv.Y * dotv(r3, plane.U); m[1, 1] = dotv(r2, plane.V) - uv.Y * dotv(r3, plane.V);
            b[1] = uv.Y * dotp(r3, plane.Origin) - dotp(r2, plane.Origin);
            var s = LinAlg.Solve(m, b); if (s == null) return false;
            result = plane.From2D(s[0], s[1]); return true;
        }

        public string Serialize() { return Homography2D.Ser(P); }
        public static ProjectionDLT Parse(string s)
        {
            var v = Homography2D.Deser(s, 12); if (v == null) return null;
            var r = new ProjectionDLT(); r.P = v; return r;
        }
    }

    public struct RotRect
    {
        public double Length, Width, AngleDeg; public PointF Center; public PointF[] Corners;
    }

    public static class PolyUtil
    {
        public static bool PointInPolygon(IList<PointF> poly, float x, float y)
        {
            if (poly == null || poly.Count < 3) return false;
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                PointF a = poly[i], b = poly[j];
                if (((a.Y > y) != (b.Y > y)) && (x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)) inside = !inside;
            }
            return inside;
        }

        public static double Area(IList<PointF> p)
        {
            double s = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) s += (double)p[j].X * p[i].Y - (double)p[i].X * p[j].Y;
            return Math.Abs(s) / 2;
        }
        public static double Perimeter(IList<PointF> p)
        {
            double s = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) s += Dist(p[i], p[j]);
            return s;
        }
        public static double Dist(PointF a, PointF b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }

        public static List<PointF> ConvexHull(IList<PointF> pts)
        {
            var p = new List<PointF>(pts);
            p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            if (p.Count < 3) return p;
            var h = new PointF[2 * p.Count]; int k = 0;
            for (int i = 0; i < p.Count; i++) { while (k >= 2 && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--; h[k++] = p[i]; }
            for (int i = p.Count - 2, t = k + 1; i >= 0; i--) { while (k >= t && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--; h[k++] = p[i]; }
            var r = new List<PointF>(k - 1); for (int i = 0; i < k - 1; i++) r.Add(h[i]);
            return r;
        }
        static double Cross(PointF o, PointF a, PointF b) { return (double)(a.X - o.X) * (b.Y - o.Y) - (double)(a.Y - o.Y) * (b.X - o.X); }

        public static RotRect MinAreaRect(IList<PointF> pts)
        {
            var hull = ConvexHull(pts);
            var best = new RotRect { Length = 0, Width = 0, Corners = new PointF[4] };
            if (hull.Count == 0) return best;
            double bestArea = double.MaxValue;
            for (int i = 0; i < Math.Max(1, hull.Count); i++)
            {
                PointF a = hull[i], b = hull[(i + 1) % hull.Count];
                double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                double c = Math.Cos(ang), s = Math.Sin(ang);
                double minU = double.MaxValue, maxU = double.MinValue, minV = double.MaxValue, maxV = double.MinValue;
                foreach (var p in hull)
                {
                    double u = p.X * c + p.Y * s, v = -p.X * s + p.Y * c;
                    if (u < minU) minU = u; if (u > maxU) maxU = u; if (v < minV) minV = v; if (v > maxV) maxV = v;
                }
                double area = (maxU - minU) * (maxV - minV);
                if (area < bestArea)
                {
                    bestArea = area;
                    double du = maxU - minU, dv = maxV - minV;
                    Func<double, double, PointF> back = (u, v) => new PointF((float)(u * c - v * s), (float)(u * s + v * c));
                    best.Corners = new[] { back(minU, minV), back(maxU, minV), back(maxU, maxV), back(minU, maxV) };
                    best.Center = back((minU + maxU) / 2, (minV + maxV) / 2);
                    if (du >= dv) { best.Length = du; best.Width = dv; best.AngleDeg = ang * 180 / Math.PI; }
                    else { best.Length = dv; best.Width = du; best.AngleDeg = ang * 180 / Math.PI + 90; }
                }
            }
            return best;
        }

        public static List<PointF> SmoothClosed(IList<PointF> p, int half)
        {
            int n = p.Count; var r = new List<PointF>(n);
            if (n < 2 * half + 3) return new List<PointF>(p);
            for (int i = 0; i < n; i++)
            {
                double sx = 0, sy = 0;
                for (int k = -half; k <= half; k++) { var q = p[(i + k + n) % n]; sx += q.X; sy += q.Y; }
                r.Add(new PointF((float)(sx / (2 * half + 1)), (float)(sy / (2 * half + 1))));
            }
            return r;
        }

        /// <summary>Moves every vertex of a closed polygon outward by d (miter limited).</summary>
        public static List<PointF> OffsetClosed(IList<PointF> p, double d)
        {
            int n = p.Count; if (n < 3 || d == 0) return new List<PointF>(p);
            double signed = 0;
            for (int i = 0, j = n - 1; i < n; j = i++) signed += (double)p[j].X * p[i].Y - (double)p[i].X * p[j].Y;
            double orient = signed > 0 ? 1 : -1; // CCW: outward normal of edge (dx,dy) is (dy,-dx)
            var r = new List<PointF>(n);
            for (int i = 0; i < n; i++)
            {
                PointF a = p[(i - 1 + n) % n], b = p[i], c = p[(i + 1) % n];
                double e1x = b.X - a.X, e1y = b.Y - a.Y, l1 = Math.Sqrt(e1x * e1x + e1y * e1y);
                double e2x = c.X - b.X, e2y = c.Y - b.Y, l2 = Math.Sqrt(e2x * e2x + e2y * e2y);
                if (l1 < 1e-9 || l2 < 1e-9) { r.Add(b); continue; }
                double n1x = e1y / l1 * orient, n1y = -e1x / l1 * orient, n2x = e2y / l2 * orient, n2y = -e2x / l2 * orient;
                double mx = n1x + n2x, my = n1y + n2y, ml = Math.Sqrt(mx * mx + my * my);
                if (ml < 1e-9) { r.Add(b); continue; }
                mx /= ml; my /= ml;
                double cosHalf = mx * n1x + my * n1y; double k = d / Math.Max(0.5, cosHalf);
                r.Add(new PointF((float)(b.X + mx * k), (float)(b.Y + my * k)));
            }
            return r;
        }

        public static List<PointF> SimplifyClosed(IList<PointF> p, double eps)
        {
            int n = p.Count; if (n < 4) return new List<PointF>(p);
            int far = 0; double fd = -1;
            for (int i = 1; i < n; i++) { double d = Dist(p[0], p[i]); if (d > fd) { fd = d; far = i; } }
            var a = new List<PointF>(); for (int i = 0; i <= far; i++) a.Add(p[i]);
            var b = new List<PointF>(); for (int i = far; i < n; i++) b.Add(p[i]); b.Add(p[0]);
            var ra = DouglasPeucker(a, eps); var rb = DouglasPeucker(b, eps);
            var r = new List<PointF>(ra);
            for (int i = 1; i < rb.Count - 1; i++) r.Add(rb[i]);
            return r;
        }

        public static List<PointF> DouglasPeucker(IList<PointF> p, double eps)
        {
            var keep = new bool[p.Count]; keep[0] = keep[p.Count - 1] = true;
            var stack = new Stack<int[]>(); stack.Push(new[] { 0, p.Count - 1 });
            while (stack.Count > 0)
            {
                var s = stack.Pop(); int i0 = s[0], i1 = s[1];
                double best = -1; int bi = -1;
                for (int i = i0 + 1; i < i1; i++) { double d = SegDist(p[i], p[i0], p[i1]); if (d > best) { best = d; bi = i; } }
                if (bi >= 0 && best > eps) { keep[bi] = true; stack.Push(new[] { i0, bi }); stack.Push(new[] { bi, i1 }); }
            }
            var r = new List<PointF>(); for (int i = 0; i < p.Count; i++) if (keep[i]) r.Add(p[i]);
            return r;
        }
        static double SegDist(PointF p, PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            if (l2 < 1e-12) return Dist(p, a);
            double t = LinAlg.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
            double qx = a.X + t * dx - p.X, qy = a.Y + t * dy - p.Y;
            return Math.Sqrt(qx * qx + qy * qy);
        }

        static readonly int[] DX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        static readonly int[] DY = { 0, 1, 1, 1, 0, -1, -1, -1 };

        /// <summary>
        /// Moore-neighbour tracing of the outer boundary of the component containing <paramref name="start"/>.
        /// start must be the first pixel of the component in raster order. Pixels with mask[i]==label are foreground.
        /// </summary>
        public static List<Point> TraceOuter(int[] labels, int label, int w, int h, int start)
        {
            var res = new List<Point>();
            int sx = start % w, sy = start / w;
            res.Add(new Point(sx, sy));
            Func<int, int, bool> fg = (x, y) => x >= 0 && y >= 0 && x < w && y < h && labels[y * w + x] == label;
            int cx = sx, cy = sy, bDir = 4; // west neighbour is background
            int secondX = int.MinValue, secondY = 0;
            int guard = 0, maxSteps = w * h * 4;
            while (guard++ < maxSteps)
            {
                int nx = 0, ny = 0, nd = -1, prevD = bDir;
                for (int k = 1; k <= 8; k++)
                {
                    int d = (bDir + k) % 8;
                    int tx = cx + DX[d], ty = cy + DY[d];
                    if (fg(tx, ty)) { nx = tx; ny = ty; nd = d; break; }
                    prevD = d;
                }
                if (nd < 0) break; // isolated pixel
                if (cx == sx && cy == sy && secondX != int.MinValue && nx == secondX && ny == secondY) break;
                // backtrack (background) position relative to the new pixel
                int bx = cx + DX[prevD] - nx, by = cy + DY[prevD] - ny;
                int newB = 0;
                for (int d = 0; d < 8; d++) if (DX[d] == bx && DY[d] == by) { newB = d; break; }
                if (secondX == int.MinValue) { secondX = nx; secondY = ny; }
                cx = nx; cy = ny; bDir = newB;
                if (cx == sx && cy == sy) { continue; }
                res.Add(new Point(cx, cy));
            }
            return res;
        }
    }
}
