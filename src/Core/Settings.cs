using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace IXTouchDesk.Core
{
    public enum ControlMode { Preview = 0, Orbit3D = 1, AirMouse = 2, Touch = 3, Gestures = 4 }
    public enum AppProfile { Windows = 0, Tinkercad = 1, Fusion360 = 2, OrcaSlicer = 3, BambuStudio = 4 }
    public enum DragButton { Left = 0, Right = 1, Middle = 2, ShiftMiddle = 3, ShiftRight = 4 }
    public enum ViewKind { Rgb = 0, Depth = 1, Height = 2, Mask = 3 }

    /// <summary>Simple key=value file (UTF-8). Lines starting with # or ; are comments.</summary>
    public sealed class KeyValueFile
    {
        public readonly SortedDictionary<string, string> Values = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static KeyValueFile Load(string path)
        {
            var f = new KeyValueFile();
            if (!File.Exists(path)) return f;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                int eq = line.IndexOf('='); if (eq <= 0) continue;
                f.Values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return f;
        }
        public void Save(string path, string header)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# " + header);
            foreach (var kv in Values) sb.AppendLine(kv.Key + "=" + kv.Value);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
        public string Get(string k, string def) { string v; return Values.TryGetValue(k, out v) ? v : def; }
        public int GetInt(string k, int def) { int v; return int.TryParse(Get(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def; }
        public double GetDouble(string k, double def) { double v; return double.TryParse(Get(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def; }
        public bool GetBool(string k, bool def) { string v = Get(k, ""); if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true; if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)) return false; return def; }
        public void Set(string k, string v) { Values[k] = v ?? ""; }
        public void Set(string k, int v) { Values[k] = v.ToString(CultureInfo.InvariantCulture); }
        public void Set(string k, double v) { Values[k] = v.ToString("R", CultureInfo.InvariantCulture); }
        public void Set(string k, bool v) { Values[k] = v ? "1" : "0"; }
    }

    /// <summary>All persistent user settings. Owned by the UI thread; the engine receives copies.</summary>
    public sealed class AppSettings
    {
        // orientation (display only — processing always works in raw sensor coordinates)
        public bool Rot180 = true, MirrorX, MirrorY;
        // detection
        public int HandMinMm = 18, HandMaxMm = 220, HandMinPixels = 55;
        public int ActiveMinMm = 28, ActiveMaxMm = 210, TouchMm = 22;
        public bool RequireEdge = true;
        // control
        public ControlMode Mode = ControlMode.Orbit3D;
        public AppProfile Profile = AppProfile.Windows;
        public bool OneHandPan;
        public double OrbitGain = 2.35;
        public DragButton[] OrbitButton = { DragButton.Middle, DragButton.Right, DragButton.Middle, DragButton.Right, DragButton.Right };
        public DragButton[] PanButton = { DragButton.Middle, DragButton.Right, DragButton.Middle, DragButton.Middle, DragButton.Middle };
        public Dictionary<GestureKind, string> GestureKeys = new Dictionary<GestureKind, string>
        {
            { GestureKind.Push, "ENTER" }, { GestureKind.Pull, "ESCAPE" },
            { GestureKind.SwipeLeft, "LEFT" }, { GestureKind.SwipeRight, "RIGHT" },
            { GestureKind.SwipeUp, "UP" }, { GestureKind.SwipeDown, "DOWN" },
        };
        // areas in RAW normalised sensor coordinates (0..1)
        public List<PointF> TouchArea = new List<PointF>();
        public List<List<PointF>> Exclusions = new List<List<PointF>>();
        // projector surface (screen coordinates of the window client area)
        public Rectangle SurfaceClient = Rectangle.Empty;
        public bool SurfaceLocked;
        public ProjectorMap Projector = new ProjectorMap();
        // vector trace
        public double TraceScale = 1.0;
        public ViewKind MainView = ViewKind.Rgb;

        public static string FilePath { get { return Path.Combine(Log.DataDir ?? ".", "settings.ini"); } }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                var f = KeyValueFile.Load(FilePath);
                s.Rot180 = f.GetBool("Orientation.Rot180", s.Rot180);
                s.MirrorX = f.GetBool("Orientation.MirrorX", s.MirrorX);
                s.MirrorY = f.GetBool("Orientation.MirrorY", s.MirrorY);
                s.HandMinMm = f.GetInt("Detect.HandMinMm", s.HandMinMm);
                s.HandMaxMm = f.GetInt("Detect.HandMaxMm", s.HandMaxMm);
                s.HandMinPixels = f.GetInt("Detect.HandMinPixels", s.HandMinPixels);
                s.ActiveMinMm = f.GetInt("Detect.ActiveMinMm", s.ActiveMinMm);
                s.ActiveMaxMm = f.GetInt("Detect.ActiveMaxMm", s.ActiveMaxMm);
                s.TouchMm = f.GetInt("Detect.TouchMm", s.TouchMm);
                s.RequireEdge = f.GetBool("Detect.RequireEdge", s.RequireEdge);
                s.Mode = (ControlMode)LinAlg.Clamp(f.GetInt("Control.Mode", (int)s.Mode), 0, 4);
                s.Profile = (AppProfile)LinAlg.Clamp(f.GetInt("Control.Profile", (int)s.Profile), 0, 4);
                s.OneHandPan = f.GetBool("Control.OneHandPan", s.OneHandPan);
                s.OrbitGain = f.GetDouble("Control.OrbitGain", s.OrbitGain);
                for (int i = 0; i < 5; i++)
                {
                    s.OrbitButton[i] = (DragButton)LinAlg.Clamp(f.GetInt("Profile." + (AppProfile)i + ".Orbit", (int)s.OrbitButton[i]), 0, 4);
                    s.PanButton[i] = (DragButton)LinAlg.Clamp(f.GetInt("Profile." + (AppProfile)i + ".Pan", (int)s.PanButton[i]), 0, 4);
                }
                foreach (GestureKind g in Enum.GetValues(typeof(GestureKind)))
                    if (g != GestureKind.None) s.GestureKeys[g] = f.Get("Gesture." + g, s.GestureKeys[g]);
                s.TouchArea = ParsePoly(f.Get("Area.Touch", ""));
                s.Exclusions = new List<List<PointF>>();
                foreach (var part in f.Get("Area.Exclusions", "").Split('|')) { var p = ParsePoly(part); if (p.Count >= 3) s.Exclusions.Add(p); }
                s.SurfaceClient = ParseRect(f.Get("Surface.Client", ""));
                s.SurfaceLocked = f.GetBool("Surface.Locked", false);
                s.Projector = ProjectorMap.Load(f);
                s.TraceScale = LinAlg.Clamp(f.GetDouble("Trace.Scale", 1.0), 0.5, 1.5);
                s.MainView = (ViewKind)LinAlg.Clamp(f.GetInt("View.Main", 0), 0, 3);
            }
            catch (Exception ex) { Log.Error("Settings.Load", ex); }
            return s;
        }

        public void Save()
        {
            try
            {
                var f = new KeyValueFile();
                f.Set("Orientation.Rot180", Rot180); f.Set("Orientation.MirrorX", MirrorX); f.Set("Orientation.MirrorY", MirrorY);
                f.Set("Detect.HandMinMm", HandMinMm); f.Set("Detect.HandMaxMm", HandMaxMm); f.Set("Detect.HandMinPixels", HandMinPixels);
                f.Set("Detect.ActiveMinMm", ActiveMinMm); f.Set("Detect.ActiveMaxMm", ActiveMaxMm); f.Set("Detect.TouchMm", TouchMm);
                f.Set("Detect.RequireEdge", RequireEdge);
                f.Set("Control.Mode", (int)Mode); f.Set("Control.Profile", (int)Profile); f.Set("Control.OneHandPan", OneHandPan);
                f.Set("Control.OrbitGain", OrbitGain);
                for (int i = 0; i < 5; i++) { f.Set("Profile." + (AppProfile)i + ".Orbit", (int)OrbitButton[i]); f.Set("Profile." + (AppProfile)i + ".Pan", (int)PanButton[i]); }
                foreach (var kv in GestureKeys) f.Set("Gesture." + kv.Key, kv.Value);
                f.Set("Area.Touch", FormatPoly(TouchArea));
                var ex = new List<string>(); foreach (var p in Exclusions) ex.Add(FormatPoly(p));
                f.Set("Area.Exclusions", string.Join("|", ex.ToArray()));
                f.Set("Surface.Client", FormatRect(SurfaceClient)); f.Set("Surface.Locked", SurfaceLocked);
                Projector.Store(f);
                f.Set("Trace.Scale", TraceScale);
                f.Set("View.Main", (int)MainView);
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                f.Save(FilePath, AppInfo.Title + " settings (areas are in raw sensor coordinates 0..1)");
            }
            catch (Exception ex) { Log.Error("Settings.Save", ex); }
        }

        public AppSettings Clone()
        {
            var c = (AppSettings)MemberwiseClone();
            c.OrbitButton = (DragButton[])OrbitButton.Clone(); c.PanButton = (DragButton[])PanButton.Clone();
            c.TouchArea = new List<PointF>(TouchArea);
            c.Exclusions = new List<List<PointF>>(); foreach (var p in Exclusions) c.Exclusions.Add(new List<PointF>(p));
            c.GestureKeys = new Dictionary<GestureKind, string>(GestureKeys);
            return c;
        }

        public static List<PointF> ParsePoly(string s)
        {
            var r = new List<PointF>();
            if (string.IsNullOrEmpty(s)) return r;
            foreach (var pt in s.Split(';'))
            {
                var xy = pt.Split(','); float x, y;
                if (xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) r.Add(new PointF(x, y));
            }
            return r;
        }
        public static string FormatPoly(IList<PointF> p)
        {
            var parts = new List<string>();
            foreach (var q in p) parts.Add(q.X.ToString("0.#####", CultureInfo.InvariantCulture) + "," + q.Y.ToString("0.#####", CultureInfo.InvariantCulture));
            return string.Join(";", parts.ToArray());
        }
        static Rectangle ParseRect(string s)
        {
            var a = s.Split(','); int x, y, w, h;
            if (a.Length == 4 && int.TryParse(a[0], out x) && int.TryParse(a[1], out y) && int.TryParse(a[2], out w) && int.TryParse(a[3], out h)) return new Rectangle(x, y, w, h);
            return Rectangle.Empty;
        }
        static string FormatRect(Rectangle r) { return r.X + "," + r.Y + "," + r.Width + "," + r.Height; }
    }
}
