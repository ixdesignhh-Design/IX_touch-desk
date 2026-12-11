using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using IXTouchDesk.Core;
using IXTouchDesk.Win;

namespace IXTouchDesk.UI
{
    /// <summary>Once per second: FPS, frame time, dropped frames, RAM, GDI/USER objects → screen + CSV.</summary>
    public sealed class Telemetry : IDisposable
    {
        readonly Process proc = Process.GetCurrentProcess();
        readonly Stopwatch clock = Stopwatch.StartNew();
        StreamWriter csv;
        public string CsvPath { get; private set; }
        double lastSample, lastTick; int uiFrames; double lagMax; bool gdiAvailable = true;
        public double UiFps, UiLagMaxMs, PrivateMb, ManagedMb; public int Gdi, User, Handles;

        public Telemetry()
        {
            try
            {
                CsvPath = Path.Combine(Log.LogDir, "telemetry_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv");
                csv = new StreamWriter(CsvPath, false, new UTF8Encoding(false)) { AutoFlush = true };
                csv.WriteLine("time,depth_fps,color_fps,ui_fps,proc_ms_avg,proc_ms_max,dropped_frames_total,dropped_previews_total,errors_total,private_mb,managed_mb,gdi_objects,user_objects,handles,ui_lag_max_ms,hands,mode,input,kinect");
            }
            catch (Exception ex) { Log.Error("Telemetry CSV", ex); }
        }

        /// <summary>Call from every UI timer tick. Returns true once per second (new sample).</summary>
        public bool Tick(int timerIntervalMs)
        {
            double t = clock.Elapsed.TotalMilliseconds;
            if (lastTick > 0) { double lag = t - lastTick - timerIntervalMs; if (lag > lagMax) lagMax = lag; }
            lastTick = t; uiFrames++;
            if (t - lastSample < 1000) return false;
            double dt = (t - lastSample) / 1000.0; lastSample = t;
            UiFps = uiFrames / dt; uiFrames = 0; UiLagMaxMs = Math.Max(0, lagMax); lagMax = 0;
            try
            {
                proc.Refresh();
                PrivateMb = proc.PrivateMemorySize64 / 1048576.0; Handles = proc.HandleCount;
                ManagedMb = GC.GetTotalMemory(false) / 1048576.0;
            }
            catch (Exception ex) { Log.Error("Telemetry sample", ex); }
            if (gdiAvailable)
            {
                try
                {
                    IntPtr h = NativeMethods.GetCurrentProcess();
                    Gdi = (int)NativeMethods.GetGuiResources(h, 0); User = (int)NativeMethods.GetGuiResources(h, 1);
                }
                catch (Exception ex) { gdiAvailable = false; Log.Warn("GDI/USER counters unavailable: " + ex.Message); }
            }
            return true;
        }

        public void Write(EngineStats s, int hands, string mode, bool input)
        {
            if (csv == null) return;
            try
            {
                var ci = CultureInfo.InvariantCulture;
                csv.WriteLine(string.Join(",", new[]
                {
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", ci), s.DepthFps.ToString("0.0", ci), s.ColorFps.ToString("0.0", ci), UiFps.ToString("0.0", ci),
                    s.ProcMsAvg.ToString("0.00", ci), s.ProcMsMax.ToString("0.00", ci), s.DroppedFrames.ToString(ci), s.DroppedSnapshots.ToString(ci), s.Errors.ToString(ci),
                    PrivateMb.ToString("0.0", ci), ManagedMb.ToString("0.0", ci), Gdi.ToString(ci), User.ToString(ci), Handles.ToString(ci), UiLagMaxMs.ToString("0", ci),
                    hands.ToString(ci), mode, input ? "1" : "0", "\"" + (s.SourceStatus ?? "").Replace("\"", "'") + "\""
                }));
            }
            catch (Exception ex) { Log.Error("Telemetry write", ex); }
        }

        public void Dispose() { try { if (csv != null) csv.Dispose(); } catch { } csv = null; }
    }
}
