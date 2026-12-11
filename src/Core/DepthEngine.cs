using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IXTouchDesk.Core
{
    public sealed class HandInfo
    {
        public int Id; public string Label = "";
        public PointF Palm, Tip, Entry, Contact;          // raw depth pixels
        public float PalmHeightMm, TipHeightMm, PalmZ;    // height above the local table surface; depth
        public Vec3 Palm3D, PalmFoot, TipFoot, ContactFoot;
        public bool Touching, IsObject, TouchesEdge;
        public int Pixels, ContactPixels; public Rectangle Box;
    }

    public struct EngineStats
    {
        public double DepthFps, ColorFps, ProcMsAvg, ProcMsMax;
        public long DroppedFrames, DroppedSnapshots, Errors, Processed;
        public double RawValidPct, TableStablePct;
        public int MinMm, MaxMm;
        public string SourceStatus; public bool SourceRunning;
    }

    /// <summary>Immutable result of one processed depth frame, handed to the UI ("latest frame wins").</summary>
    public sealed class FrameSnapshot
    {
        public const int DW = 320, DH = 240, CW = 640, CH = 480;
        public readonly byte[] DepthBgra = new byte[DW * DH * 4];
        public readonly byte[] ViewBgra = new byte[DW * DH * 4];
        public readonly byte[] ColorBgra = new byte[CW * CH * 4];
        public bool HasColor, HasView; public ViewKind View;
        public readonly List<HandInfo> Hands = new List<HandInfo>();
        public EngineStats Stats;
        public string ControlState = "", GestureText = "", TableState = "", LegacyCalText = "";
        public bool TableReady; public Plane Plane;
        public bool HasCursor, CursorPressed; public PointF CursorUv; public Point CursorScreen;
        public int LegacyCalIndex = -1;
        public bool FlipX, FlipY;
        public long Seq;
    }

    public sealed class CalCapture
    {
        public byte[] Lum;            // averaged luminance, 640x480
        public float[] DepthMm;       // filtered depth, 320x240
        public PointF[] ColorOfDepth; // colour pixel for each depth pixel (null if mapping unavailable)
        public Plane Plane;
        public float[] HeightMm;      // height above the scanned table
    }

    public sealed class EngineEvent { public string Kind, Message; public object Payload; }

    /// <summary>
    /// Processing thread. The Kinect handler only copies data; everything here runs on a dedicated
    /// background thread and the UI only receives the newest snapshot. Settings arrive as commands.
    /// </summary>
    public sealed class DepthEngine : IDisposable
    {
        public const int DW = 320, DH = 240, N = DW * DH, CW = 640, CH = 480, SCAN_FRAMES = 90, BORDER = 8;

        readonly IFrameSource src;
        public readonly ControlEngine Control;
        readonly ConcurrentQueue<Action> commands = new ConcurrentQueue<Action>();
        public readonly ConcurrentQueue<EngineEvent> Events = new ConcurrentQueue<EngineEvent>();
        readonly ConcurrentBag<FrameSnapshot> pool = new ConcurrentBag<FrameSnapshot>();
        FrameSnapshot latest;
        Thread thread; volatile bool stopping;
        readonly string tablePath;

        // worker-owned state ------------------------------------------------------------
        AppSettings cfg = new AppSettings();
        bool flipX, flipY;
        ProjectorMap projector = new ProjectorMap();
        Rectangle surfaceClient = Rectangle.Empty, screenFallback = new Rectangle(0, 0, 1920, 1080);

        readonly short[] depthMm = new short[N];
        readonly float[] filt = new float[N];
        readonly byte[] persist = new byte[N];
        readonly ushort[] table = new ushort[N];
        // adaptive background for hand detection: objects that stay still ~5 s become background,
        // so a hand passing over a box is not merged with it. The scanned table stays untouched (Vector Trace).
        readonly ushort[] bg = new ushort[N];
        readonly float[] bgCand = new float[N];
        readonly ushort[] bgCount = new ushort[N];
        public const int ABSORB_FRAMES = 150;
        readonly float[] hgtBg = new float[N];
        readonly float[] kAbs = new float[N];
        readonly float[] hgt = new float[N];
        bool tableReady; Plane plane; string tableState = "NOT SCANNED";
        int validateLeft; // frames until a loaded table map is validated

        int scanLeft, scanAttempts; bool scanAuto;
        readonly uint[] scanSum = new uint[N]; readonly ulong[] scanSq = new ulong[N]; readonly ushort[] scanCnt = new ushort[N];

        readonly byte[] roi = new byte[N], edge = new byte[N];
        Rectangle roiBox = new Rectangle(BORDER, BORDER, DW - 2 * BORDER, DH - 2 * BORDER);
        readonly byte[] handMask = new byte[N];
        readonly int[] labels = new int[N];
        readonly int[] queue = new int[N];
        readonly byte[] pixClass = new byte[N]; // 0 none, 1 hand A, 2 hand B, 3 object
        readonly int[] rawToDisp = new int[N];
        readonly byte[] colorRaw = new byte[CW * CH * 4];
        long depthSeq, colorSeq; bool colorFresh;

        readonly List<HandInfo> prevHands = new List<HandInfo>();
        int nextHandId = 1;
        bool inputEnabled;

        // legacy 4-point hand calibration
        bool legacyActive; int legacyIndex, legacyStable, legacyRelease; bool legacyWaitRelease; PointF legacyCand; bool legacyCandValid;
        readonly PointF[] legacyPts = new PointF[4];
        static readonly PointF[] LegacyUv = { new PointF(0.90f, 0.88f), new PointF(0.90f, 0.12f), new PointF(0.10f, 0.12f), new PointF(0.10f, 0.88f) };
        static readonly string[] LegacyNames = { "RIGHT BOTTOM", "RIGHT TOP", "LEFT TOP", "LEFT BOTTOM" };
        string legacyText = "";

        // captures
        TaskCompletionSource<CalCapture> calTcs; int calFramesLeft, calFramesDone; int[] calLumSum;
        TaskCompletionSource<TraceResult> traceTcs; int traceLeft, traceTotal, traceHandFrames; float[] traceSumH, traceSumZ; byte[] traceCnt;

        // statistics
        readonly Stopwatch clock = Stopwatch.StartNew();
        double statT0; int statFrames; double statProcSum, statProcMax; long statDepthRecv0, statColorRecv0;
        EngineStats stats; long processed, droppedSnapshots, errors, snapSeq;
        int timeouts;
        volatile int uiConsumedFlag; double lastUiConsume; bool uiStallLogged;

        public DepthEngine(IFrameSource source, IInputSink input, string dataDir)
        {
            src = source;
            Control = new ControlEngine(input);
            tablePath = Path.Combine(dataDir ?? ".", "table_map.bin");
            for (int i = 0; i < 3; i++) pool.Add(new FrameSnapshot());
            for (int i = 0; i < N; i++) kAbs[i] = 1f;
            RebuildOrientation();
            RebuildMasks();
            stats.SourceStatus = "";
        }

        // ---------------------------------------------------------------- public API (any thread)
        public void Start()
        {
            TryLoadTable();
            thread = new Thread(Run) { IsBackground = true, Name = "IX depth engine", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }
        public void Dispose()
        {
            stopping = true;
            if (thread != null && !thread.Join(2000)) Log.Warn("Depth engine thread did not stop in 2 s");
            try { Control.Reset(); } catch (Exception ex) { Log.Error("Control.Reset on dispose", ex); }
        }
        public void Post(Action a) { commands.Enqueue(a); }

        public void ApplySettings(AppSettings s) { var c = s.Clone(); Post(() => SetConfig(c)); }
        public void SetInputEnabled(bool on) { Post(() => { inputEnabled = on; Control.SetInputEnabled(on); }); }
        public void SetProjector(ProjectorMap m) { Post(() => projector = m ?? new ProjectorMap()); }
        public void SetSurface(Rectangle client, Rectangle fallbackScreen) { Post(() => { surfaceClient = client; screenFallback = fallbackScreen; }); }
        public void StartTableScan() { Post(() => BeginScan(false)); }
        public void StartLegacyCalibration() { Post(() => { legacyActive = true; legacyIndex = 0; legacyStable = 0; legacyCandValid = false; legacyWaitRelease = false; legacyText = "HAND 4PT 1/4 — " + LegacyNames[0]; Control.Reset(); }); }
        public void CancelLegacyCalibration() { Post(() => { legacyActive = false; legacyText = ""; }); }

        public Task<CalCapture> CaptureForCalibration(int colorFrames)
        {
            var tcs = new TaskCompletionSource<CalCapture>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() =>
            {
                if (calTcs != null) calTcs.TrySetCanceled();
                calTcs = tcs; calFramesLeft = Math.Max(1, colorFrames); calFramesDone = 0;
                calLumSum = new int[CW * CH];
                long dummy = colorSeq; src.TryGetColor(ref dummy, colorRaw); colorSeq = dummy; // skip the frame already waiting
            });
            return tcs.Task;
        }

        public Task<TraceResult> CaptureTrace(int frames)
        {
            var tcs = new TaskCompletionSource<TraceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() =>
            {
                if (!tableReady) { tcs.TrySetException(new InvalidOperationException("Table map is not ready — run SCAN TABLE first.")); return; }
                if (traceTcs != null) traceTcs.TrySetCanceled();
                traceTcs = tcs; traceLeft = traceTotal = Math.Max(5, frames); traceHandFrames = 0;
                traceSumH = new float[N]; traceSumZ = new float[N]; traceCnt = new byte[N];
            });
            return tcs.Task;
        }

        /// <summary>Takes the newest snapshot (or null). Return it with <see cref="Recycle"/>.</summary>
        public FrameSnapshot TakeLatest()
        {
            uiConsumedFlag = 1;
            return Interlocked.Exchange(ref latest, null);
        }
        public void Recycle(FrameSnapshot s) { if (s != null) pool.Add(s); }

        // ---------------------------------------------------------------- worker
        void Run()
        {
            Log.Info("Depth engine thread started");
            while (!stopping)
            {
                bool signalled = false;
                try { signalled = src.DepthSignal.WaitOne(200); } catch (Exception ex) { Log.Error("WaitOne", ex); Thread.Sleep(50); }
                RunCommands();
                double t = clock.Elapsed.TotalSeconds;
                if (!signalled)
                {
                    timeouts++;
                    if (timeouts == 3) { Control.Reset(); Log.Warn("No depth frames for 0.6 s — input released. Source: " + src.StatusText); }
                    if (timeouts % 5 == 0) PublishIdle(t);
                    UpdateStats(t, 0);
                    continue;
                }
                if (!src.TryGetDepth(ref depthSeq, depthMm)) continue;
                timeouts = 0;
                double t0 = clock.Elapsed.TotalMilliseconds;
                try
                {
                    ProcessFrame(t);
                }
                catch (Exception ex)
                {
                    errors++;
                    Log.Error("ProcessFrame", ex);
                    try { Control.Reset(); } catch { }
                }
                double ms = clock.Elapsed.TotalMilliseconds - t0;
                UpdateStats(t, ms);
            }
            Log.Info("Depth engine thread stopped");
        }

        void RunCommands()
        {
            Action a; int n = 0;
            while (n++ < 50 && commands.TryDequeue(out a))
            {
                try { a(); } catch (Exception ex) { Log.Error("Engine command", ex); }
            }
        }

        void SetConfig(AppSettings c)
        {
            bool areas = !SameAreas(cfg, c);
            bool orient = cfg.Rot180 != c.Rot180 || cfg.MirrorX != c.MirrorX || cfg.MirrorY != c.MirrorY;
            cfg = c;
            if (orient) RebuildOrientation();
            if (areas) RebuildMasks();
            Control.Configure(c);
        }
        static bool SameAreas(AppSettings a, AppSettings b)
        {
            if (a.TouchArea.Count != b.TouchArea.Count || a.Exclusions.Count != b.Exclusions.Count) return false;
            for (int i = 0; i < a.TouchArea.Count; i++) if (a.TouchArea[i] != b.TouchArea[i]) return false;
            for (int k = 0; k < a.Exclusions.Count; k++)
            {
                if (a.Exclusions[k].Count != b.Exclusions[k].Count) return false;
                for (int i = 0; i < a.Exclusions[k].Count; i++) if (a.Exclusions[k][i] != b.Exclusions[k][i]) return false;
            }
            return true;
        }

        void RebuildOrientation()
        {
            flipX = cfg.MirrorX ^ cfg.Rot180; flipY = cfg.MirrorY ^ cfg.Rot180;
            for (int y = 0; y < DH; y++)
                for (int x = 0; x < DW; x++)
                {
                    int dx = flipX ? DW - 1 - x : x, dy = flipY ? DH - 1 - y : y;
                    rawToDisp[y * DW + x] = dy * DW + dx;
                }
        }

        /// <summary>ROI / exclusion / edge masks — computed once after a change, not per frame.</summary>
        void RebuildMasks()
        {
            int minX = DW, minY = DH, maxX = 0, maxY = 0;
            for (int y = 0; y < DH; y++)
                for (int x = 0; x < DW; x++)
                {
                    int i = y * DW + x;
                    bool inner = x > BORDER && x < DW - BORDER - 1 && y > BORDER && y < DH - BORDER - 1;
                    float nx = (x + 0.5f) / DW, ny = (y + 0.5f) / DH;
                    bool inRoi = cfg.TouchArea.Count < 3 || PolyUtil.PointInPolygon(cfg.TouchArea, nx, ny);
                    bool excl = false;
                    for (int z = 0; z < cfg.Exclusions.Count && !excl; z++) excl = PolyUtil.PointInPolygon(cfg.Exclusions[z], nx, ny);
                    roi[i] = (byte)(inner && inRoi && !excl ? 1 : 0);
                    if (roi[i] != 0) { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                }
            for (int y = 0; y < DH; y++)
                for (int x = 0; x < DW; x++)
                {
                    int i = y * DW + x; edge[i] = 0;
                    if (roi[i] == 0) continue;
                    for (int oy = -2; oy <= 2 && edge[i] == 0; oy++)
                        for (int ox = -2; ox <= 2; ox++)
                        {
                            int xx = x + ox, yy = y + oy;
                            if (xx < 0 || yy < 0 || xx >= DW || yy >= DH || roi[yy * DW + xx] == 0) { edge[i] = 1; break; }
                        }
                }
            roiBox = maxX > minX && maxY > minY ? Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1) : new Rectangle(BORDER, BORDER, DW - 2 * BORDER, DH - 2 * BORDER);
        }

        // ---------------------------------------------------------------- table map
        void BeginScan(bool auto)
        {
            Array.Clear(scanSum, 0, N); Array.Clear(scanSq, 0, N); Array.Clear(scanCnt, 0, N);
            scanLeft = SCAN_FRAMES; scanAuto = auto; if (!auto) scanAttempts = 0;
            tableReady = false; validateLeft = 0; tableState = "SCANNING — keep the table empty";
            Control.Reset();
            Log.Info("Table scan started (" + (auto ? "auto" : "manual") + ")");
        }

        void FinishScan()
        {
            int good = 0, moving = 0;
            for (int i = 0; i < N; i++)
            {
                int c = scanCnt[i];
                if (c >= SCAN_FRAMES * 2 / 3)
                {
                    double mean = (double)scanSum[i] / c;
                    double var = (double)scanSq[i] / c - mean * mean;
                    table[i] = (ushort)Math.Round(mean); good++;
                    if (var > 12.0 * 12.0 && roi[i] != 0) moving++;
                }
                else table[i] = 0;
            }
            scanAttempts++;
            if (good < N / 3)
            {
                tableState = "SCAN FAILED — only " + (100 * good / N) + "% valid pixels";
                Log.Warn(tableState);
                if (scanAuto && scanAttempts < 5) BeginScan(true);
                Events.Enqueue(new EngineEvent { Kind = "alert", Message = tableState });
                return;
            }
            if (moving > good / 50)
            {
                tableState = "SCAN REJECTED — movement over the table (" + moving + " px). Try again.";
                Log.Warn(tableState);
                if (scanAuto && scanAttempts < 5) { BeginScan(true); return; }
                Events.Enqueue(new EngineEvent { Kind = "alert", Message = tableState });
                return;
            }
            FitPlaneFromTable();
            tableReady = true;
            Array.Clear(filt, 0, N); Array.Clear(persist, 0, N);
            ResetBackground();
            tableState = "READY (scanned)";
            Log.Info("Table scan OK: valid " + (100 * good / N) + "%, " + PlaneText());
            SaveTable();
            Events.Enqueue(new EngineEvent { Kind = "table", Message = "Table scanned. " + PlaneText(), Payload = plane });
        }

        string PlaneText()
        {
            if (plane == null) return "plane: not fitted";
            return "Kinect tilt " + plane.TiltDeg.ToString("0.0") + "°, distance " + plane.CameraDistanceMm.ToString("0") + " mm, flatness RMS " + plane.RmsMm.ToString("0.0") + " mm";
        }

        void FitPlaneFromTable()
        {
            var pts = new List<Vec3>(10000);
            // ROI if defined, otherwise the central 75 % of the image (like Magic Sand)
            bool useRoi = cfg.TouchArea.Count >= 3;
            int x0 = DW / 8, x1 = DW - DW / 8, y0 = DH / 8, y1 = DH - DH / 8;
            for (int y = 0; y < DH; y += 2)
                for (int x = 0; x < DW; x += 2)
                {
                    int i = y * DW + x; if (table[i] == 0) continue;
                    if (useRoi ? roi[i] == 0 : (x < x0 || x > x1 || y < y0 || y > y1)) continue;
                    pts.Add(DepthCamera.Point(x, y, table[i]));
                }
            plane = Plane.Fit(pts);
            for (int y = 0; y < DH; y++)
                for (int x = 0; x < DW; x++)
                    kAbs[y * DW + x] = plane != null ? (float)Math.Abs(plane.RayDot(x, y)) : 1f;
        }

        void SaveTable()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(tablePath));
                using (var w = new BinaryWriter(File.Create(tablePath)))
                {
                    w.Write(0x31585854); w.Write(DW); w.Write(DH);
                    foreach (var v in table) w.Write(v);
                    w.Write(plane != null ? plane.Serialize() : "");
                }
            }
            catch (Exception ex) { Log.Error("SaveTable", ex); }
        }

        void TryLoadTable()
        {
            try
            {
                if (!File.Exists(tablePath)) { BeginScan(true); return; }
                using (var r = new BinaryReader(File.OpenRead(tablePath)))
                {
                    if (r.ReadInt32() != 0x31585854 || r.ReadInt32() != DW || r.ReadInt32() != DH) { BeginScan(true); return; }
                    for (int i = 0; i < N; i++) table[i] = r.ReadUInt16();
                    plane = Plane.Parse(r.ReadString());
                }
                for (int y = 0; y < DH; y++)
                    for (int x = 0; x < DW; x++)
                        kAbs[y * DW + x] = plane != null ? (float)Math.Abs(plane.RayDot(x, y)) : 1f;
                ResetBackground();
                tableReady = true; validateLeft = 25; tableState = "LOADED — validating…";
                Log.Info("Saved table map loaded, " + PlaneText());
            }
            catch (Exception ex) { Log.Error("LoadTable", ex); BeginScan(true); }
        }

        void ResetBackground()
        {
            Array.Copy(table, bg, N); Array.Clear(bgCount, 0, N);
            for (int i = 0; i < N; i++) bgCand[i] = 0;
        }

        /// <summary>
        /// Pixels that are not part of a hand and stay at the same depth for ABSORB_FRAMES frames become background
        /// (object placed) or return to it (object removed). Hands (blobs entering from the edge) are never absorbed.
        /// </summary>
        void UpdateBackground()
        {
            for (int i = 0; i < N; i++)
            {
                float f = filt[i];
                if (table[i] == 0 || persist[i] < 3 || f <= 0 || pixClass[i] == 1 || pixClass[i] == 2) { bgCount[i] = 0; continue; }
                if (Math.Abs(f - bgCand[i]) < 6) { if (bgCount[i] < ushort.MaxValue) bgCount[i]++; }
                else { bgCand[i] = f; bgCount[i] = 0; continue; }
                if (bgCount[i] < ABSORB_FRAMES) continue;
                if (Math.Abs(bg[i] - f) <= 8) continue;
                if (f > table[i] + 20) continue; // never below the scanned table (holes / noise)
                bg[i] = (ushort)Math.Round(f);
            }
        }

        // ---------------------------------------------------------------- per frame
        void ProcessFrame(double t)
        {
            processed++;
            RunColor();
            int valid = 0, min = 99999, max = 0, stable = 0, tableValid = 0;
            int handMin = cfg.HandMinMm, handMax = cfg.HandMaxMm;
            bool scanning = scanLeft > 0;
            for (int i = 0; i < N; i++)
            {
                int mm = depthMm[i];
                float f = filt[i];
                if (mm >= 400 && mm < 4000)
                {
                    valid++; if (mm < min) min = mm; if (mm > max) max = mm;
                    if (scanning) { scanSum[i] += (uint)mm; scanSq[i] += (ulong)(mm * mm); scanCnt[i]++; }
                    if (persist[i] < 10) persist[i]++;
                    // fast path for hands: big change resets the filter (no smearing), small change is smoothed
                    if (f <= 0 || Math.Abs(mm - f) > 35) f = mm; else f = f * 0.65f + mm * 0.35f;
                    filt[i] = f;
                }
                else if (persist[i] > 0) persist[i]--;

                float h = float.NaN, hb = float.NaN;
                if (tableReady && table[i] > 0 && persist[i] >= 3 && f > 0)
                {
                    h = kAbs[i] * (table[i] - f);
                    hb = kAbs[i] * (bg[i] - f);
                    tableValid++; if (h > -10 && h < 10) stable++;
                }
                hgt[i] = h; hgtBg[i] = hb;
                handMask[i] = (byte)(roi[i] != 0 && hb >= handMin && hb <= handMax ? 1 : 0);
            }
            if (scanning) { scanLeft--; tableState = "SCANNING " + (100 - scanLeft * 100 / SCAN_FRAMES) + "% — keep the table empty"; if (scanLeft == 0) FinishScan(); }
            if (validateLeft > 0 && --validateLeft == 0)
            {
                double pct = tableValid > 0 ? 100.0 * stable / tableValid : 0;
                if (pct < 80) { Log.Warn("Saved table map does not match (" + pct.ToString("0") + "% stable) — rescanning"); BeginScan(true); }
                else { tableState = "READY (loaded, " + pct.ToString("0") + "% match)"; Log.Info(tableState); }
            }

            stats.RawValidPct = 100.0 * valid / N;
            stats.TableStablePct = tableValid > 0 ? 100.0 * stable / N : 0;
            stats.MinMm = min == 99999 ? 0 : min; stats.MaxMm = max;

            var hands = new List<HandInfo>(2); var objects = new List<HandInfo>(4);
            Array.Clear(pixClass, 0, N);
            if (tableReady && scanLeft == 0) { DetectHands(hands, objects); UpdateBackground(); }
            TrackIds(hands);

            if (legacyActive) ProcessLegacyCalibration(hands);
            else
            {
                var mc = new MapContext { Plane = plane, Projector = projector, SurfaceClient = surfaceClient, ScreenFallback = screenFallback, RoiBox = roiBox, FlipX = flipX, FlipY = flipY };
                Control.Update(hands, t, mc, tableReady && scanLeft == 0);
            }
            if (calTcs != null) StepCalibrationCapture();
            if (traceTcs != null) StepTrace();
            Publish(t, hands, objects);
            CheckUiStall(t);
        }

        void RunColor()
        {
            // copy the 1.2 MB colour frame only when someone needs it (RGB preview or calibration)
            if (cfg.MainView == ViewKind.Rgb || calTcs != null)
                colorFresh = src.TryGetColor(ref colorSeq, colorRaw) || colorFresh;
        }

        void DetectHands(List<HandInfo> hands, List<HandInfo> objects)
        {
            Array.Clear(labels, 0, N);
            int label = 0, tail = 0;
            var blobs = new List<int[]>(); // start, end, label, edgeCount
            for (int s = 0; s < N; s++)
            {
                if (handMask[s] == 0 || labels[s] != 0) continue;
                label++;
                int head = tail, start = tail; queue[tail++] = s; labels[s] = label;
                int edgeCount = 0;
                while (head < tail)
                {
                    int idx = queue[head++]; int y = idx / DW, x = idx - y * DW;
                    if (edge[idx] != 0) edgeCount++;
                    if (x > 0) Visit(idx - 1, label, ref tail);
                    if (x < DW - 1) Visit(idx + 1, label, ref tail);
                    if (y > 0) Visit(idx - DW, label, ref tail);
                    if (y < DH - 1) Visit(idx + DW, label, ref tail);
                }
                if (tail - start >= cfg.HandMinPixels) blobs.Add(new[] { start, tail, label, edgeCount });
            }
            blobs.Sort((a, b) => (b[1] - b[0]).CompareTo(a[1] - a[0]));
            foreach (var b in blobs)
            {
                bool touchesEdge = b[3] > 0;
                bool isHand = touchesEdge || !cfg.RequireEdge;
                if (isHand && hands.Count >= 2) isHand = false;
                var h = Measure(b[0], b[1], touchesEdge);
                if (h == null) continue;
                h.IsObject = !isHand;
                if (isHand) hands.Add(h); else if (objects.Count < 6) objects.Add(h);
                byte cls = (byte)(isHand ? hands.Count : 3);
                for (int k = b[0]; k < b[1]; k++) pixClass[queue[k]] = cls;
            }
        }
        void Visit(int n, int label, ref int tail)
        {
            if (handMask[n] != 0 && labels[n] == 0) { labels[n] = label; queue[tail++] = n; }
        }

        HandInfo Measure(int start, int end, bool touchesEdge)
        {
            int count = end - start;
            long sx = 0, sy = 0; int minX = DW, maxX = 0, minY = DH, maxY = 0;
            long ex = 0, ey = 0; int ec = 0;
            for (int k = start; k < end; k++)
            {
                int idx = queue[k], y = idx / DW, x = idx - y * DW;
                sx += x; sy += y;
                if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (edge[idx] != 0) { ex += x; ey += y; ec++; }
            }
            if (maxX - minX < 4 || maxY - minY < 4) return null;
            var h = new HandInfo { Pixels = count, TouchesEdge = touchesEdge, Box = Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1) };
            float cx = (float)sx / count, cy = (float)sy / count;
            h.Entry = ec > 0 ? new PointF((float)ex / ec, (float)ey / ec) : new PointF(cx, cy);

            // fingertip = blob pixel farthest from where the arm enters
            int tipIdx = queue[start]; double best = -1;
            if (ec > 0)
            {
                for (int k = start; k < end; k++)
                {
                    int idx = queue[k], y = idx / DW, x = idx - y * DW;
                    double dx = x - h.Entry.X, dy = y - h.Entry.Y, d = dx * dx + dy * dy;
                    if (d > best) { best = d; tipIdx = idx; }
                }
            }
            else
            {
                // floating blob: use the pixel closest to the centroid
                best = double.MaxValue;
                for (int k = start; k < end; k++)
                {
                    int idx = queue[k], y = idx / DW, x = idx - y * DW;
                    double dx = x - cx, dy = y - cy, d = dx * dx + dy * dy;
                    if (d < best) { best = d; tipIdx = idx; }
                }
            }
            int ty = tipIdx / DW, tx = tipIdx - ty * DW;
            h.Tip = new PointF(tx, ty);
            float tz = filt[tipIdx] > 0 ? filt[tipIdx] : 900;

            // palm region: pixels within ~75 mm of the fingertip (excludes the forearm)
            double rPx = LinAlg.Clamp(75.0 * DepthCamera.F / tz, 8, 45); double r2 = rPx * rPx;
            double tip2 = LinAlg.Clamp(12.0 * DepthCamera.F / tz, 2, 6); tip2 *= tip2;
            var hist = new int[160]; int hc = 0; double px = 0, py = 0, pz = 0; double tipH = 0; int tipN = 0;
            for (int k = start; k < end; k++)
            {
                int idx = queue[k], y = idx / DW, x = idx - y * DW;
                double dx = x - tx, dy = y - ty, d = dx * dx + dy * dy;
                if (d > r2) continue;
                float hh = hgtBg[idx];
                px += x; py += y; pz += filt[idx]; hc++;
                int bin = (int)(hh / 2); if (bin < 0) bin = 0; if (bin > 159) bin = 159; hist[bin]++;
                if (d <= tip2) { tipH += hh; tipN++; }
            }
            if (hc == 0) return null;
            h.Palm = new PointF((float)(px / hc), (float)(py / hc));
            h.PalmZ = (float)(pz / hc);
            int acc = 0, half = hc / 2, med = 0;
            for (int bIdx = 0; bIdx < 160; bIdx++) { acc += hist[bIdx]; if (acc >= half) { med = bIdx; break; } }
            h.PalmHeightMm = med * 2 + 1;
            h.TipHeightMm = tipN > 0 ? (float)(tipH / tipN) : h.PalmHeightMm;
            h.Palm3D = DepthCamera.Point(h.Palm.X, h.Palm.Y, h.PalmZ);
            h.PalmFoot = plane != null ? plane.Foot(h.Palm3D) : h.Palm3D;
            Vec3 tip3 = DepthCamera.Point(tx, ty, tz);
            h.TipFoot = plane != null ? plane.Foot(tip3) : tip3;

            // contact: pixels just above the table (3..TouchMm) beyond the fingertip — only around this candidate
            double dirX = tx - h.Entry.X, dirY = ty - h.Entry.Y, dl = Math.Sqrt(dirX * dirX + dirY * dirY);
            if (dl > 1e-3) { dirX /= dl; dirY /= dl; }
            int rc = (int)LinAlg.Clamp(25.0 * DepthCamera.F / tz, 5, 14);
            int cN = 0; double cxs = 0, cys = 0;
            for (int oy = -rc; oy <= rc; oy++)
                for (int ox = -rc; ox <= rc; ox++)
                {
                    int x = tx + ox, y = ty + oy;
                    if (x < 0 || y < 0 || x >= DW || y >= DH) continue;
                    if (ox * dirX + oy * dirY < -2) continue; // behind the fingertip
                    int idx = y * DW + x;
                    if (roi[idx] == 0 || persist[idx] < 5) continue;
                    float hh = hgtBg[idx];
                    if (hh >= 3 && hh <= cfg.TouchMm) { cN++; cxs += x; cys += y; }
                }
            h.ContactPixels = cN;
            h.Touching = cN >= 6 && h.TipHeightMm <= cfg.TouchMm + 25;
            h.Contact = cN > 0 ? new PointF((float)(cxs / cN), (float)(cys / cN)) : h.Tip;
            if (cN > 0)
            {
                int ci = (int)h.Contact.Y * DW + (int)h.Contact.X;
                float cz = bg[ci] > 0 ? bg[ci] : tz;
                Vec3 c3 = DepthCamera.Point(h.Contact.X, h.Contact.Y, cz);
                h.ContactFoot = plane != null ? plane.Foot(c3) : c3;
            }
            else h.ContactFoot = h.TipFoot;
            return h;
        }

        void TrackIds(List<HandInfo> hands)
        {
            var used = new bool[prevHands.Count];
            foreach (var h in hands)
            {
                int bi = -1; double bd = 45 * 45;
                for (int k = 0; k < prevHands.Count; k++)
                {
                    if (used[k]) continue;
                    double dx = prevHands[k].Palm.X - h.Palm.X, dy = prevHands[k].Palm.Y - h.Palm.Y, d = dx * dx + dy * dy;
                    if (d < bd) { bd = d; bi = k; }
                }
                if (bi >= 0) { used[bi] = true; h.Id = prevHands[bi].Id; } else h.Id = nextHandId++;
            }
            hands.Sort((a, b) => a.Id.CompareTo(b.Id));
            if (hands.Count == 2)
            {
                float ax = flipX ? DW - 1 - hands[0].Palm.X : hands[0].Palm.X, bx = flipX ? DW - 1 - hands[1].Palm.X : hands[1].Palm.X;
                hands[0].Label = ax <= bx ? "L" : "R"; hands[1].Label = ax <= bx ? "R" : "L";
            }
            else if (hands.Count == 1) hands[0].Label = "H";
            prevHands.Clear(); prevHands.AddRange(hands);
        }

        // ---------------------------------------------------------------- legacy hand calibration
        void ProcessLegacyCalibration(List<HandInfo> hands)
        {
            HandInfo cand = null;
            foreach (var h in hands) if (h.PalmHeightMm >= 35 && h.PalmHeightMm <= 190) { cand = h; break; }
            if (legacyWaitRelease)
            {
                if (cand == null) { if (++legacyRelease >= 6) { legacyWaitRelease = false; legacyRelease = 0; } }
                else legacyRelease = 0;
                return;
            }
            if (cand == null) { legacyStable = 0; legacyCandValid = false; return; }
            PointF p = cand.Palm;
            if (!legacyCandValid) { legacyCand = p; legacyCandValid = true; legacyStable = 1; return; }
            float dx = p.X - legacyCand.X, dy = p.Y - legacyCand.Y;
            if (dx * dx + dy * dy <= 20f) { legacyCand = new PointF(legacyCand.X * .78f + p.X * .22f, legacyCand.Y * .78f + p.Y * .22f); legacyStable++; }
            else { legacyCand = p; legacyStable = 1; }
            if (legacyStable < 18) return;
            legacyPts[legacyIndex++] = legacyCand;
            legacyStable = 0; legacyCandValid = false; legacyWaitRelease = true; legacyRelease = 0;
            if (legacyIndex >= 4)
            {
                legacyActive = false;
                var hm = Homography2D.Fit(legacyPts, LegacyUv);
                bool ok = hm != null;
                if (ok) for (int i = 0; i < 4; i++) { var m = hm.Map(legacyPts[i]); if (float.IsNaN(m.X) || Math.Abs(m.X - LegacyUv[i].X) > .08f || Math.Abs(m.Y - LegacyUv[i].Y) > .08f) ok = false; }
                if (ok)
                {
                    var map = new ProjectorMap { Kind = ProjectorMapKind.LegacyHand4, LegacyH = hm, Points = 4, CalibratedClient = surfaceClient };
                    legacyText = "HAND 4PT CALIBRATED";
                    Events.Enqueue(new EngineEvent { Kind = "projector", Message = "Hand 4-point calibration done.", Payload = map });
                }
                else { legacyText = "HAND 4PT FAILED — retry"; Events.Enqueue(new EngineEvent { Kind = "legacyfail", Message = legacyText }); }
            }
            else legacyText = "HAND 4PT " + (legacyIndex + 1) + "/4 — " + LegacyNames[legacyIndex];
        }

        // ---------------------------------------------------------------- captures
        void StepCalibrationCapture()
        {
            if (!colorFresh) return;
            colorFresh = false;
            for (int i = 0, p = 0; i < CW * CH; i++, p += 4)
                calLumSum[i] += (colorRaw[p + 2] * 77 + colorRaw[p + 1] * 150 + colorRaw[p] * 29) >> 8;
            calFramesDone++;
            if (--calFramesLeft > 0) return;
            var cap = new CalCapture { Lum = new byte[CW * CH], DepthMm = (float[])filt.Clone(), Plane = plane, HeightMm = (float[])hgt.Clone() };
            for (int i = 0; i < CW * CH; i++) cap.Lum[i] = (byte)(calLumSum[i] / calFramesDone);
            var dm = new short[N];
            for (int i = 0; i < N; i++) dm[i] = (short)(filt[i] > 0 ? Math.Round(filt[i]) : 0);
            var pts = new PointF[N];
            try { if (src.MapDepthToColor(dm, pts)) cap.ColorOfDepth = pts; } catch (Exception ex) { Log.Error("MapDepthToColor", ex); }
            var t = calTcs; calTcs = null; t.TrySetResult(cap);
        }

        void StepTrace()
        {
            if (prevHands.Count > 0) traceHandFrames++;
            for (int i = 0; i < N; i++)
            {
                float h = hgt[i];
                if (roi[i] == 0 || float.IsNaN(h) || pixClass[i] == 1 || pixClass[i] == 2) continue;
                traceSumH[i] += h; traceSumZ[i] += filt[i]; if (traceCnt[i] < 255) traceCnt[i]++;
            }
            if (--traceLeft > 0) return;
            var t = traceTcs; traceTcs = null;
            try
            {
                var avgH = new float[N]; var avgZ = new float[N];
                int need = (int)(traceTotal * 0.7);
                for (int i = 0; i < N; i++)
                {
                    if (traceCnt[i] >= need) { avgH[i] = traceSumH[i] / traceCnt[i]; avgZ[i] = traceSumZ[i] / traceCnt[i]; }
                    else { avgH[i] = float.NaN; avgZ[i] = 0; }
                }
                var res = VectorTrace.Compute(avgH, avgZ, roi, edge, plane, cfg.RequireEdge, cfg.TraceScale);
                if (traceHandFrames > 0) { res.HandsInView = true; res.Message += " — WARNING: a hand was in view, outlines next to it may be cut. Capture again with hands away."; }
                t.TrySetResult(res);
            }
            catch (Exception ex) { Log.Error("VectorTrace", ex); t.TrySetException(ex); }
        }

        // ---------------------------------------------------------------- snapshot
        FrameSnapshot Rent()
        {
            FrameSnapshot s;
            if (!pool.TryTake(out s)) s = new FrameSnapshot();
            return s;
        }

        void Publish(double t, List<HandInfo> hands, List<HandInfo> objects)
        {
            var s = Rent();
            RenderDepth(s.DepthBgra, hands, objects);
            s.View = cfg.MainView; s.HasView = false; s.HasColor = false;
            if (cfg.MainView == ViewKind.Height) { RenderHeight(s.ViewBgra); s.HasView = true; }
            else if (cfg.MainView == ViewKind.Mask) { RenderMask(s.ViewBgra); s.HasView = true; }
            else if (cfg.MainView == ViewKind.Rgb && colorFresh) { RenderColor(s.ColorBgra); s.HasColor = true; colorFresh = false; }
            s.Hands.Clear(); s.Hands.AddRange(hands); s.Hands.AddRange(objects);
            FillCommon(s, t);
            Swap(s);
        }

        void PublishIdle(double t)
        {
            var s = Rent();
            Array.Clear(s.DepthBgra, 0, s.DepthBgra.Length);
            s.HasColor = false; s.HasView = false; s.Hands.Clear();
            FillCommon(s, t);
            Swap(s);
        }

        void FillCommon(FrameSnapshot s, double t)
        {
            s.Stats = stats; s.Stats.SourceStatus = src.StatusText; s.Stats.SourceRunning = src.IsRunning;
            s.ControlState = legacyActive ? "CALIBRATING (HAND 4PT)" : Control.State;
            s.GestureText = Control.GestureText(t);
            s.TableState = tableState; s.TableReady = tableReady && scanLeft == 0; s.Plane = plane;
            s.HasCursor = Control.HasCursor; s.CursorUv = Control.CursorUv; s.CursorScreen = Control.CursorScreen; s.CursorPressed = Control.Pressed;
            s.LegacyCalIndex = legacyActive ? legacyIndex : -1; s.LegacyCalText = legacyText;
            s.FlipX = flipX; s.FlipY = flipY; s.Seq = ++snapSeq;
        }

        void Swap(FrameSnapshot s)
        {
            var old = Interlocked.Exchange(ref latest, s);
            if (old != null) { droppedSnapshots++; pool.Add(old); }
        }

        void CheckUiStall(double t)
        {
            if (Interlocked.Exchange(ref uiConsumedFlag, 0) == 1)
            {
                if (uiStallLogged) Log.Info("UI is consuming frames again");
                lastUiConsume = t; uiStallLogged = false;
            }
            else if (lastUiConsume > 0 && t - lastUiConsume > 3 && !uiStallLogged)
            {
                uiStallLogged = true;
                Log.Warn("UI has not taken a frame for " + (t - lastUiConsume).ToString("0.0") + " s (UI thread busy or blocked)");
            }
        }

        void UpdateStats(double t, double ms)
        {
            if (ms > 0) { statFrames++; statProcSum += ms; if (ms > statProcMax) statProcMax = ms; }
            double dt = t - statT0;
            if (dt < 1.0) return;
            long dr = src.DepthReceived, cr = src.ColorReceived;
            stats.DepthFps = statFrames / dt;
            stats.ColorFps = (cr - statColorRecv0) / dt;
            long recv = dr - statDepthRecv0;
            stats.DroppedFrames += Math.Max(0, recv - statFrames);
            stats.ProcMsAvg = statFrames > 0 ? statProcSum / statFrames : 0; stats.ProcMsMax = statProcMax;
            stats.DroppedSnapshots = droppedSnapshots; stats.Errors = errors; stats.Processed = processed;
            statT0 = t; statFrames = 0; statProcSum = 0; statProcMax = 0; statDepthRecv0 = dr; statColorRecv0 = cr;
        }

        // ---------------------------------------------------------------- rendering (worker thread, into pooled buffers)
        void RenderDepth(byte[] dst, List<HandInfo> hands, List<HandInfo> objects)
        {
            for (int i = 0; i < N; i++)
            {
                float f = filt[i]; int v = 0;
                if (f > 0) { int g = (int)((f - 650) * 255 / 900); if (g < 0) g = 0; if (g > 255) g = 255; v = 255 - g; }
                if (roi[i] == 0) v /= 4;
                int b = v, gr = v, r = v;
                switch (pixClass[i])
                {
                    case 1: b = 255; gr = (v + 120) / 2; r = v / 3; break;          // hand A — blue
                    case 2: b = 255; gr = v / 3; r = 230; break;                    // hand B — magenta
                    case 3: b = v / 4; gr = 140; r = 255; break;                    // object — orange
                }
                int d = rawToDisp[i] * 4;
                dst[d] = (byte)b; dst[d + 1] = (byte)gr; dst[d + 2] = (byte)r; dst[d + 3] = 255;
            }
            foreach (var h in hands)
            {
                DrawCross(dst, h.Tip, 5, h.Touching ? Color.Lime : Color.Yellow);
                DrawCircle(dst, h.Palm, 6, Color.Cyan);
                DrawDot(dst, h.Entry, Color.Red);
            }
            foreach (var o in objects) DrawBox(dst, o.Box, Color.Orange);
        }

        static readonly int[] HeightLut = BuildHeightLut();
        static int[] BuildHeightLut()
        {
            // 0..200 mm → dark navy, blue, cyan, green, yellow, red
            var lut = new int[201];
            Color[] stops = { Color.FromArgb(10, 20, 45), Color.FromArgb(0, 70, 200), Color.FromArgb(0, 210, 255), Color.FromArgb(40, 220, 90), Color.FromArgb(255, 220, 0), Color.FromArgb(255, 40, 40) };
            for (int i = 0; i <= 200; i++)
            {
                double p = i / 200.0 * (stops.Length - 1); int a = (int)Math.Floor(p); if (a >= stops.Length - 1) a = stops.Length - 2; double f = p - a;
                Color c0 = stops[a], c1 = stops[a + 1];
                int r = (int)(c0.R + (c1.R - c0.R) * f), g = (int)(c0.G + (c1.G - c0.G) * f), b = (int)(c0.B + (c1.B - c0.B) * f);
                lut[i] = (r << 16) | (g << 8) | b;
            }
            return lut;
        }

        void RenderHeight(byte[] dst)
        {
            for (int i = 0; i < N; i++)
            {
                float h = hgt[i]; int c;
                if (float.IsNaN(h)) c = 0;
                else if (h < -8) c = (90 << 16) | (0 << 8) | 60;               // below the table map
                else c = HeightLut[(int)LinAlg.Clamp(h, 0, 200)];
                if (roi[i] == 0) c = (c >> 2) & 0x3F3F3F;
                int d = rawToDisp[i] * 4;
                dst[d] = (byte)(c & 255); dst[d + 1] = (byte)((c >> 8) & 255); dst[d + 2] = (byte)((c >> 16) & 255); dst[d + 3] = 255;
            }
        }

        void RenderMask(byte[] dst)
        {
            int tmm = cfg.TouchMm;
            for (int i = 0; i < N; i++)
            {
                int r = 0, g = 0, b = 0; float h = hgtBg[i];
                if (roi[i] != 0) { r = g = b = 38; }
                if (edge[i] != 0) { r = 0; g = 90; b = 110; }
                if (!float.IsNaN(h) && roi[i] != 0 && h >= 3 && h <= tmm) { r = 200; g = 200; b = 0; }
                if (handMask[i] != 0) { r = g = b = 235; }
                if (pixClass[i] == 3) { r = 255; g = 140; b = 0; }
                int d = rawToDisp[i] * 4;
                dst[d] = (byte)b; dst[d + 1] = (byte)g; dst[d + 2] = (byte)r; dst[d + 3] = 255;
            }
        }

        void RenderColor(byte[] dst)
        {
            for (int y = 0; y < CH; y++)
            {
                int sy = flipY ? CH - 1 - y : y;
                int srow = sy * CW * 4, drow = y * CW * 4;
                if (!flipX) { Buffer.BlockCopy(colorRaw, srow, dst, drow, CW * 4); continue; }
                for (int x = 0; x < CW; x++)
                {
                    int s = srow + (CW - 1 - x) * 4, d = drow + x * 4;
                    dst[d] = colorRaw[s]; dst[d + 1] = colorRaw[s + 1]; dst[d + 2] = colorRaw[s + 2]; dst[d + 3] = 255;
                }
            }
        }

        void Put(byte[] dst, int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= DW || y >= DH) return;
            int d = rawToDisp[y * DW + x] * 4; dst[d] = c.B; dst[d + 1] = c.G; dst[d + 2] = c.R;
        }
        void DrawCross(byte[] dst, PointF p, int r, Color c) { int x = (int)p.X, y = (int)p.Y; for (int k = -r; k <= r; k++) { Put(dst, x + k, y, c); Put(dst, x, y + k, c); } }
        void DrawDot(byte[] dst, PointF p, Color c) { int x = (int)p.X, y = (int)p.Y; for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) Put(dst, x + a, y + b, c); }
        void DrawCircle(byte[] dst, PointF p, int r, Color c) { for (int k = 0; k < 32; k++) { double a = k * Math.PI / 16; Put(dst, (int)(p.X + r * Math.Cos(a)), (int)(p.Y + r * Math.Sin(a)), c); } }
        void DrawBox(byte[] dst, Rectangle b, Color c)
        {
            for (int x = b.Left; x < b.Right; x++) { Put(dst, x, b.Top, c); Put(dst, x, b.Bottom - 1, c); }
            for (int y = b.Top; y < b.Bottom; y++) { Put(dst, b.Left, y, c); Put(dst, b.Right - 1, y, c); }
        }

        // ---------------------------------------------------------------- test hooks
        /// <summary>Processes one frame synchronously (tests only — do not call while the thread runs).</summary>
        public void ProcessForTest(short[] mm, double t)
        {
            RunCommands();
            Array.Copy(mm, depthMm, N);
            ProcessFrame(t);
        }
        public bool TableReadyForTest { get { return tableReady && scanLeft == 0; } }
        public Plane PlaneForTest { get { return plane; } }
        public void BeginScanForTest() { BeginScan(false); }
        public FrameSnapshot LatestForTest { get { return latest; } }
    }
}
