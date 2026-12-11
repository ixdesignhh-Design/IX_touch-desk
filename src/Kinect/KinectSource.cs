using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using IXTouchDesk.Core;
using Microsoft.Kinect;

namespace IXTouchDesk.Kinect
{
    /// <summary>
    /// Kinect v1 (SDK 1.8) frame source.
    ///
    /// Why the frames no longer land on the UI thread: the SDK remembers SynchronizationContext.Current
    /// when an event handler is attached and Posts every frame to it (V4.0 attached in Form.Shown → all
    /// processing ran on the UI thread). Here every attach/detach happens on a thread-pool thread, which has
    /// no SynchronizationContext, so the SDK calls the handlers directly on its own thread. The handlers
    /// only copy pixels and signal the engine; the engine always takes only the newest frame.
    ///
    /// Reconnects automatically: KinectSensors.StatusChanged and a watchdog (no depth for 3 s) restart the streams.
    /// </summary>
    public sealed class KinectSource : IFrameSource, IDisposable
    {
        const int DW = 320, DH = 240, CW = 640, CH = 480, N = DW * DH;
        readonly object depthLock = new object(), colorLock = new object(), lifeLock = new object();
        readonly short[] depthBack = new short[N];
        readonly DepthImagePixel[] depthPixels = new DepthImagePixel[N];
        readonly byte[] colorBack = new byte[CW * CH * 4];
        long depthSeqW, colorSeqW, depthRecv, colorRecv;
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly Stopwatch clock = Stopwatch.StartNew();
        long lastDepthMs = -1, lastAttemptMs = -10000;
        volatile KinectSensor sensor;
        volatile string status = "STARTING";
        volatile bool restartRequested, disposed;
        Timer watchdog;
        int starts;

        public WaitHandle DepthSignal { get { return signal; } }
        public long DepthReceived { get { return Interlocked.Read(ref depthRecv); } }
        public long ColorReceived { get { return Interlocked.Read(ref colorRecv); } }
        public bool IsRunning { get { var s = sensor; return s != null && s.IsRunning; } }
        public string StatusText { get { return status; } }

        public void Start()
        {
            // attach the status handler from a thread without SynchronizationContext (see class comment)
            Task.Run(() =>
            {
                try { KinectSensor.KinectSensors.StatusChanged += OnStatusChanged; }
                catch (Exception ex) { Log.Error("KinectSensors.StatusChanged", ex); }
            });
            watchdog = new Timer(Watchdog, null, 0, 1000);
        }

        /// <summary>Stops and restarts the streams on the watchdog thread.</summary>
        public void RequestRestart() { restartRequested = true; }

        public void Dispose()
        {
            disposed = true;
            if (watchdog != null) watchdog.Dispose();
            // detach on a thread-pool thread: the SDK matches handlers by SynchronizationContext
            var t = Task.Run(() =>
            {
                lock (lifeLock) StopSensor("application exit");
                try { KinectSensor.KinectSensors.StatusChanged -= OnStatusChanged; } catch { }
            });
            if (!t.Wait(3000)) Log.Warn("Kinect stop timed out");
        }

        void OnStatusChanged(object sender, StatusChangedEventArgs e)
        {
            try
            {
                Log.Info("Kinect status changed: " + e.Status + " (" + (e.Sensor != null ? e.Sensor.DeviceConnectionId : "?") + ")");
                var s = sensor;
                if (s != null && e.Sensor == s && e.Status != KinectStatus.Connected) { status = "LOST: " + e.Status; restartRequested = true; }
                if (s == null && e.Status == KinectStatus.Connected) restartRequested = true;
            }
            catch (Exception ex) { Log.Error("OnStatusChanged", ex); }
        }

        void Watchdog(object state)
        {
            if (disposed || !Monitor.TryEnter(lifeLock)) return;
            try
            {
                long now = clock.ElapsedMilliseconds;
                var s = sensor;
                if (s == null)
                {
                    if (restartRequested || now - lastAttemptMs >= 3000) { restartRequested = false; TryStartSensor(); }
                    return;
                }
                long last = Interlocked.Read(ref lastDepthMs);
                bool stalled = s.IsRunning && last >= 0 && now - last > 3000 && now - lastAttemptMs > 5000;
                if (restartRequested || stalled)
                {
                    Log.Warn(stalled ? "No depth frames for " + (now - last) + " ms — restarting Kinect streams" : "Restarting Kinect after status change");
                    restartRequested = false;
                    StopSensor("restart");
                    TryStartSensor();
                }
            }
            catch (Exception ex) { Log.Error("Kinect watchdog", ex); }
            finally { Monitor.Exit(lifeLock); }
        }

        void TryStartSensor()
        {
            lastAttemptMs = clock.ElapsedMilliseconds;
            KinectSensor found = null; string seen = "";
            foreach (KinectSensor s in KinectSensor.KinectSensors)
            {
                seen += (seen.Length > 0 ? ", " : "") + s.Status;
                if (s.Status == KinectStatus.Connected) { found = s; break; }
            }
            if (found == null)
            {
                status = seen.Length == 0 ? "NOT FOUND (USB / driver?)" : "NOT READY: " + seen + Hint(seen);
                return;
            }
            try
            {
                found.ColorStream.Enable(ColorImageFormat.RgbResolution640x480Fps30);
                found.DepthStream.Enable(DepthImageFormat.Resolution320x240Fps30);
                found.DepthFrameReady += OnDepth;
                found.ColorFrameReady += OnColor;
                found.Start();
                sensor = found;
                Interlocked.Exchange(ref lastDepthMs, clock.ElapsedMilliseconds);
                starts++;
                status = "ONLINE" + (starts > 1 ? " (reconnected " + (starts - 1) + "x)" : "");
                Log.Info("Kinect started: " + found.DeviceConnectionId + ", start #" + starts);
            }
            catch (Exception ex)
            {
                status = "START ERROR: " + ex.Message;
                Log.Error("Kinect start", ex);
                try { found.DepthFrameReady -= OnDepth; found.ColorFrameReady -= OnColor; if (found.IsRunning) found.Stop(); } catch { }
            }
        }

        static string Hint(string seen)
        {
            if (seen.Contains("NotPowered")) return " — check the Kinect power adapter";
            if (seen.Contains("Initializing")) return " — initialising";
            if (seen.Contains("InsufficientBandwidth")) return " — USB bandwidth: use another USB port / controller";
            return "";
        }

        void StopSensor(string why)
        {
            var s = sensor; sensor = null;
            if (s == null) return;
            try
            {
                s.DepthFrameReady -= OnDepth; s.ColorFrameReady -= OnColor;
                if (s.IsRunning) s.Stop();
                Log.Info("Kinect stopped (" + why + ")");
            }
            catch (Exception ex) { Log.Error("Kinect stop", ex); }
            if (!disposed) status = "RESTARTING";
        }

        void OnDepth(object sender, DepthImageFrameReadyEventArgs e)
        {
            try
            {
                using (DepthImageFrame f = e.OpenDepthImageFrame())
                {
                    if (f == null || f.PixelDataLength != N) return;
                    f.CopyDepthImagePixelDataTo(depthPixels);
                    lock (depthLock)
                    {
                        for (int i = 0; i < N; i++) depthBack[i] = depthPixels[i].Depth;
                        depthSeqW++;
                    }
                }
                Interlocked.Increment(ref depthRecv);
                Interlocked.Exchange(ref lastDepthMs, clock.ElapsedMilliseconds);
                signal.Set();
            }
            catch (Exception ex) { Log.Error("OnDepth", ex); }
        }

        void OnColor(object sender, ColorImageFrameReadyEventArgs e)
        {
            try
            {
                using (ColorImageFrame f = e.OpenColorImageFrame())
                {
                    if (f == null || f.PixelDataLength != colorBack.Length) return;
                    lock (colorLock) { f.CopyPixelDataTo(colorBack); colorSeqW++; }
                }
                Interlocked.Increment(ref colorRecv);
            }
            catch (Exception ex) { Log.Error("OnColor", ex); }
        }

        public bool TryGetDepth(ref long seq, short[] dst)
        {
            lock (depthLock)
            {
                if (seq == depthSeqW) return false;
                Array.Copy(depthBack, dst, N); seq = depthSeqW; return true;
            }
        }

        public bool TryGetColor(ref long seq, byte[] dst)
        {
            lock (colorLock)
            {
                if (seq == colorSeqW) return false;
                Buffer.BlockCopy(colorBack, 0, dst, 0, colorBack.Length); seq = colorSeqW; return true;
            }
        }

        public bool MapDepthToColor(short[] depthMm, PointF[] colorPts)
        {
            var s = sensor; if (s == null) return false;
            var px = new DepthImagePixel[N];
            for (int i = 0; i < N; i++) px[i].Depth = depthMm[i];
            var cp = new ColorImagePoint[N];
            s.CoordinateMapper.MapDepthFrameToColorFrame(DepthImageFormat.Resolution320x240Fps30, px, ColorImageFormat.RgbResolution640x480Fps30, cp);
            for (int i = 0; i < N; i++) colorPts[i] = new PointF(cp[i].X, cp[i].Y);
            return true;
        }
    }
}
