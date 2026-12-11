using System;
using System.Collections.Generic;
using System.Drawing;

namespace IXTouchDesk.Core
{
    public sealed class MapContext
    {
        public Plane Plane; public ProjectorMap Projector;
        public Rectangle SurfaceClient, ScreenFallback, RoiBox;
        public bool FlipX, FlipY;
    }

    /// <summary>
    /// Turns tracked hands into Windows input. Runs on the depth engine thread.
    /// Modes: Preview (no input), 3D Orbit (V4.0 behaviour), Air Mouse, Touch, Gestures.
    /// </summary>
    public sealed class ControlEngine
    {
        readonly IInputSink input;
        AppSettings cfg = new AppSettings();
        bool inputEnabled;

        // 3D orbit
        int orbitId = -1; PointF lastPalm; bool orbitPressed; DragButton pressedSpec; int lostFrames;
        bool zoomActive; double lastDist, zoomAcc;
        public const double ZOOM_DEADZONE_PX = 2.2, ZOOM_STEP_PX = 8.0, MOVE_DEADZONE_PX = 1.3;

        // pointer modes
        readonly OneEuro fx = new OneEuro(), fy = new OneEuro();
        readonly PointHistory history = new PointHistory();
        int pointerId = -1; bool touchDown; int touchOn, touchOff;
        public readonly GestureDetector Gestures = new GestureDetector();
        string lastGesture = ""; double gestureShownUntil;

        public string State = "";
        public bool HasCursor, Pressed; public PointF CursorUv; public Point CursorScreen;

        public ControlEngine(IInputSink input) { this.input = input; }

        public void Configure(AppSettings c)
        {
            bool changed = c.Mode != cfg.Mode || c.Profile != cfg.Profile || c.OneHandPan != cfg.OneHandPan
                           || c.OrbitButton[(int)c.Profile] != cfg.OrbitButton[(int)c.Profile] || c.PanButton[(int)c.Profile] != cfg.PanButton[(int)c.Profile];
            cfg = c;
            if (changed) Reset();
        }

        public void SetInputEnabled(bool on) { if (!on) Reset(); inputEnabled = on; }

        /// <summary>Releases everything this program pressed and forgets gesture state.</summary>
        public void Reset()
        {
            input.ReleaseAll();
            orbitPressed = false; orbitId = -1; lostFrames = 0;
            zoomActive = false; zoomAcc = 0;
            touchDown = false; touchOn = touchOff = 0; pointerId = -1;
            fx.Reset(); fy.Reset(); history.Clear();
            HasCursor = false; Pressed = false;
        }

        public string GestureText(double t) { return t < gestureShownUntil ? lastGesture : ""; }

        bool Live { get { return inputEnabled && cfg.Mode != ControlMode.Preview; } }

        public void Update(List<HandInfo> hands, double t, MapContext mc, bool tableReady)
        {
            if (!tableReady) { if (orbitPressed || touchDown || input.AnyPressed) Reset(); State = "WAITING FOR TABLE MAP"; return; }

            // gestures are always detected (shown in the HUD); they only send keys in Gestures mode
            HandInfo primary = hands.Count > 0 ? hands[0] : null;
            GestureKind g = GestureKind.None;
            if (primary != null)
            {
                double mmPerPx = DepthCamera.MmPerPixel(primary.PalmZ > 0 ? primary.PalmZ : 900);
                double dx = (mc.FlipX ? DepthEngine.DW - 1 - primary.Palm.X : primary.Palm.X) * mmPerPx;
                double dy = (mc.FlipY ? DepthEngine.DH - 1 - primary.Palm.Y : primary.Palm.Y) * mmPerPx;
                g = Gestures.Update(primary.Id, t, dx, dy, primary.PalmHeightMm);
                if (g != GestureKind.None) { lastGesture = GestureName(g); gestureShownUntil = t + 1.5; }
            }
            else Gestures.Reset();

            switch (cfg.Mode)
            {
                case ControlMode.Preview: State = "PREVIEW — no Windows input"; HasCursor = false; break;
                case ControlMode.Orbit3D: UpdateOrbit(hands, mc); HasCursor = false; break;
                case ControlMode.AirMouse: UpdateAirMouse(primary, t, mc, g); break;
                case ControlMode.Touch: UpdateTouch(primary, t, mc); break;
                case ControlMode.Gestures:
                    HasCursor = false;
                    State = primary == null ? "GESTURES — show one hand" : "GESTURES — tracking hand " + primary.Label;
                    if (g != GestureKind.None && Live)
                    {
                        string combo; if (cfg.GestureKeys.TryGetValue(g, out combo) && !string.IsNullOrEmpty(combo)) input.SendKeys(combo);
                    }
                    break;
            }
            if (!inputEnabled && cfg.Mode != ControlMode.Preview) State += "  [INPUT OFF]";
        }

        public static string GestureName(GestureKind g)
        {
            switch (g)
            {
                case GestureKind.Push: return "PUSH ↓";
                case GestureKind.Pull: return "PULL ↑";
                case GestureKind.SwipeLeft: return "SWIPE ←";
                case GestureKind.SwipeRight: return "SWIPE →";
                case GestureKind.SwipeUp: return "SWIPE ↑";
                case GestureKind.SwipeDown: return "SWIPE ↓";
                default: return "";
            }
        }

        // ------------------------------------------------------------ 3D orbit (V4.0 behaviour + fixes)
        DragButton OrbitSpec { get { int p = (int)cfg.Profile; return cfg.OneHandPan ? cfg.PanButton[p] : cfg.OrbitButton[p]; } }

        void PressDrag(DragButton spec)
        {
            if (orbitPressed || !Live) return;
            bool shift = spec == DragButton.ShiftMiddle || spec == DragButton.ShiftRight;
            if (shift) input.ModifierDown(true, false);
            input.ButtonDown(ButtonOf(spec));
            orbitPressed = true; pressedSpec = spec;
        }
        void ReleaseDrag()
        {
            if (!orbitPressed) return;
            input.ButtonUp(ButtonOf(pressedSpec));
            if (pressedSpec == DragButton.ShiftMiddle || pressedSpec == DragButton.ShiftRight) input.ModifierUp(true, false);
            orbitPressed = false;
        }
        static MouseBtn ButtonOf(DragButton b)
        {
            switch (b) { case DragButton.Left: return MouseBtn.Left; case DragButton.Right: case DragButton.ShiftRight: return MouseBtn.Right; default: return MouseBtn.Middle; }
        }

        void UpdateOrbit(List<HandInfo> hands, MapContext mc)
        {
            var active = new List<HandInfo>(2);
            foreach (var h in hands) if (h.PalmHeightMm >= cfg.ActiveMinMm && h.PalmHeightMm <= cfg.ActiveMaxMm) active.Add(h);

            if (active.Count >= 2)
            {
                // FIX (V4.0 bug): leaving one-hand orbit must release the drag button before zooming
                ReleaseDrag(); orbitId = -1; lostFrames = 0;
                HandInfo a = active[0], b = active[1];
                double dx = b.Palm.X - a.Palm.X, dy = b.Palm.Y - a.Palm.Y, dist = Math.Sqrt(dx * dx + dy * dy);
                if (zoomActive)
                {
                    double dd = dist - lastDist;
                    if (Math.Abs(dd) >= ZOOM_DEADZONE_PX) zoomAcc += dd;
                    while (Math.Abs(zoomAcc) >= ZOOM_STEP_PX)
                    {
                        if (Live) input.Wheel(zoomAcc > 0 ? 120 : -120);
                        zoomAcc += zoomAcc > 0 ? -ZOOM_STEP_PX : ZOOM_STEP_PX;
                    }
                }
                lastDist = dist; zoomActive = true;
                State = "3D ORBIT — 2 HANDS: ZOOM";
                return;
            }
            zoomActive = false; zoomAcc = 0;

            if (active.Count == 1)
            {
                var h = active[0]; lostFrames = 0;
                if (h.Id != orbitId)
                {
                    ReleaseDrag(); orbitId = h.Id; lastPalm = h.Palm;
                    State = "3D ORBIT — 1 HAND: READY"; return;
                }
                float dx = h.Palm.X - lastPalm.X, dy = h.Palm.Y - lastPalm.Y;
                if (mc.FlipX) dx = -dx; if (mc.FlipY) dy = -dy;
                if (Math.Abs(dx) > MOVE_DEADZONE_PX || Math.Abs(dy) > MOVE_DEADZONE_PX)
                {
                    // the button is pressed only when the hand really moves → no accidental clicks/context menus
                    PressDrag(OrbitSpec);
                    if (Live)
                    {
                        int mx = Math.Abs(dx) < 0.9f ? 0 : (int)Math.Round(dx * cfg.OrbitGain);
                        int my = Math.Abs(dy) < 0.9f ? 0 : (int)Math.Round(dy * cfg.OrbitGain);
                        if (mx != 0 || my != 0) input.MoveBy(mx, my);
                    }
                }
                lastPalm = h.Palm;
                State = "3D ORBIT — 1 HAND: " + (cfg.OneHandPan ? "PAN" : "ORBIT") + (orbitPressed ? " (DRAG)" : "");
                return;
            }
            // no active hand: release after a few frames (debounce against single-frame dropouts)
            if (++lostFrames >= 3) { ReleaseDrag(); orbitId = -1; }
            State = "3D ORBIT — no hand in " + cfg.ActiveMinMm + "–" + cfg.ActiveMaxMm + " mm";
        }

        // ------------------------------------------------------------ pointer modes
        bool MapToScreen(HandInfo h, bool contact, MapContext mc, double t, out Point p)
        {
            p = Point.Empty;
            Vec3 foot = contact ? h.ContactFoot : h.TipFoot; PointF raw = contact ? h.Contact : h.Tip;
            PointF uv; Rectangle r;
            if (mc.Projector != null && mc.Projector.IsValid && mc.Projector.Map(foot, raw, mc.Plane, out uv))
            {
                r = !mc.Projector.CalibratedClient.IsEmpty ? mc.Projector.CalibratedClient : (!mc.SurfaceClient.IsEmpty ? mc.SurfaceClient : mc.ScreenFallback);
            }
            else
            {
                // uncalibrated fallback: work area bounding box → surface, in display orientation
                Rectangle b = mc.RoiBox;
                float nx = (raw.X - b.Left) / Math.Max(1, b.Width), ny = (raw.Y - b.Top) / Math.Max(1, b.Height);
                if (mc.FlipX) nx = 1 - nx; if (mc.FlipY) ny = 1 - ny;
                uv = new PointF(nx, ny);
                r = !mc.SurfaceClient.IsEmpty ? mc.SurfaceClient : mc.ScreenFallback;
            }
            if (uv.X < -0.15f || uv.X > 1.15f || uv.Y < -0.15f || uv.Y > 1.15f) return false;
            uv = new PointF((float)LinAlg.Clamp(uv.X, 0, 1), (float)LinAlg.Clamp(uv.Y, 0, 1));
            double sx = fx.Filter(r.X + uv.X * (r.Width - 1), t), sy = fy.Filter(r.Y + uv.Y * (r.Height - 1), t);
            p = new Point((int)Math.Round(sx), (int)Math.Round(sy));
            CursorScreen = p;
            CursorUv = new PointF((float)((sx - r.X) / Math.Max(1, r.Width - 1)), (float)((sy - r.Y) / Math.Max(1, r.Height - 1)));
            HasCursor = true;
            return true;
        }

        void UpdateAirMouse(HandInfo h, double t, MapContext mc, GestureKind g)
        {
            Pressed = false;
            if (h == null || h.PalmHeightMm > cfg.ActiveMaxMm + 20)
            {
                HasCursor = false; fx.Reset(); fy.Reset(); history.Clear(); pointerId = -1;
                State = "AIR MOUSE — no hand"; return;
            }
            if (h.Id != pointerId) { fx.Reset(); fy.Reset(); history.Clear(); pointerId = h.Id; }
            Point p;
            if (!MapToScreen(h, false, mc, t, out p)) { HasCursor = false; State = "AIR MOUSE — hand outside the surface"; return; }
            history.Add(t, p);
            if (Live) input.MoveTo(p.X, p.Y);
            if (g == GestureKind.Push && Live)
            {
                // click where the pointer was before the push started (the push itself moves the hand)
                Point at; if (!history.At(t - 0.30, out at)) at = p;
                input.MoveTo(at.X, at.Y); input.ButtonDown(MouseBtn.Left); input.ButtonUp(MouseBtn.Left);
                Pressed = true;
            }
            State = "AIR MOUSE — move = cursor, PUSH = click" + (mc.Projector != null && mc.Projector.IsValid ? "" : "  [UNCALIBRATED]");
        }

        void UpdateTouch(HandInfo h, double t, MapContext mc)
        {
            if (h == null)
            {
                if (touchDown && ++touchOff >= 3) { input.ButtonUp(MouseBtn.Left); touchDown = false; }
                if (!touchDown) { HasCursor = false; fx.Reset(); fy.Reset(); pointerId = -1; }
                State = "TOUCH — no hand"; Pressed = touchDown; return;
            }
            if (h.Id != pointerId && !touchDown) { fx.Reset(); fy.Reset(); pointerId = h.Id; }
            if (h.Touching) { touchOn++; touchOff = 0; } else { touchOff++; touchOn = 0; }
            Point p;
            bool mapped = MapToScreen(h, h.Touching, mc, t, out p);
            if (mapped && Live) input.MoveTo(p.X, p.Y);
            if (!touchDown && touchOn >= 2 && mapped)
            {
                if (Live) input.ButtonDown(MouseBtn.Left);
                touchDown = true;
            }
            else if (touchDown && touchOff >= 3)
            {
                input.ButtonUp(MouseBtn.Left);
                touchDown = false;
            }
            Pressed = touchDown;
            State = "TOUCH — " + (touchDown ? "TOUCHING (drag)" : "hover") + "  contact px " + h.ContactPixels + (mc.Projector != null && mc.Projector.IsValid ? "" : "  [UNCALIBRATED]");
        }
    }
}
