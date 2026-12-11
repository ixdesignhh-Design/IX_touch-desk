using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using IXTouchDesk.Core;
using IXTouchDesk.Win;

namespace IXTouchDesk.UI
{
    /// <summary>
    /// Window shown on the projector. Its client area is the reference for projector calibration.
    /// Modes: HUD (normal), hand 4-point targets (legacy), calibration dots, click-through overlay.
    /// </summary>
    public sealed class ProjectorSurfaceForm : Form
    {
        public event EventHandler SurfaceChanged;
        static readonly Color Key = Color.FromArgb(10, 0, 10);
        static readonly Color Cyan = Color.FromArgb(0, 210, 245);
        readonly Timer pulse = new Timer();
        float phase;

        bool locked, overlay;
        int legacyIndex = -1; string legacyText = "";
        bool dotMode; PointF? dot;
        string hudMode = "", hudMessage = "";
        bool hasCursor, cursorPressed; Point cursorClient;
        List<PointF[]> traceUv = new List<PointF[]>(); List<string> traceLabels = new List<string>();
        Rectangle savedBounds; FormBorderStyle savedStyle;

        public ProjectorSurfaceForm()
        {
            Text = "IX AI Software — Projector Surface " + AppInfo.Version;
            BackColor = Color.FromArgb(7, 12, 18); ForeColor = Color.White;
            FormBorderStyle = FormBorderStyle.Sizable; StartPosition = FormStartPosition.Manual;
            Width = 820; Height = 620; DoubleBuffered = true; MinimumSize = new Size(320, 240);
            ShowInTaskbar = true;
            pulse.Interval = 40; pulse.Tick += (s, e) => { phase += .14f; Invalidate(); };
            Resize += (s, e) => { Invalidate(); Raise(); };
            Move += (s, e) => Raise();
            Shown += (s, e) => Raise();
            FormClosed += (s, e) => pulse.Dispose();
        }

        void Raise() { var h = SurfaceChanged; if (h != null) h(this, EventArgs.Empty); }

        public Rectangle ClientScreen { get { return RectangleToScreen(ClientRectangle); } }
        public bool Locked { get { return locked; } }
        public bool Overlay { get { return overlay; } }

        /// <summary>Places the window so that its client area matches a saved screen rectangle.</summary>
        public void PlaceClient(Rectangle client)
        {
            ClientSize = client.Size;
            Rectangle now = ClientScreen;
            Location = new Point(Location.X + client.X - now.X, Location.Y + client.Y - now.Y);
        }

        public void SetLocked(bool value)
        {
            if (overlay) return;
            Rectangle client = ClientScreen;
            locked = value;
            FormBorderStyle = value ? FormBorderStyle.FixedSingle : FormBorderStyle.Sizable;
            MaximizeBox = !value;
            PlaceClient(client); // keep the calibrated client area where it was
            Invalidate(); Raise();
        }

        /// <summary>Transparent, click-through, always on top: only the cursor ring and traced outlines are drawn.</summary>
        public void SetOverlay(bool on)
        {
            if (on == overlay || dotMode) return;
            Rectangle client = ClientScreen;
            if (on)
            {
                savedBounds = Bounds; savedStyle = FormBorderStyle;
                FormBorderStyle = FormBorderStyle.None; Bounds = client;
                BackColor = Key; TransparencyKey = Key; TopMost = true;
                int ex = NativeMethods.GetWindowLong(Handle, -20);
                NativeMethods.SetWindowLong(Handle, -20, ex | 0x80000 | 0x20); // WS_EX_LAYERED | WS_EX_TRANSPARENT
            }
            else
            {
                int ex = NativeMethods.GetWindowLong(Handle, -20);
                NativeMethods.SetWindowLong(Handle, -20, ex & ~0x20);
                TopMost = false; TransparencyKey = Color.Empty; BackColor = Color.FromArgb(7, 12, 18);
                FormBorderStyle = savedStyle; PlaceClient(client);
            }
            overlay = on; Invalidate(); Raise();
        }

        // -------------------------------------------------------------- calibration displays
        public void BeginDots() { if (overlay) SetOverlay(false); dotMode = true; dot = null; TopMost = true; Activate(); Invalidate(); }
        public void ShowDot(PointF? uv) { dot = uv; Invalidate(); Update(); }
        public void EndDots() { dotMode = false; dot = null; TopMost = false; Invalidate(); }

        public void SetLegacy(int index, string text)
        {
            if (index == legacyIndex && text == legacyText) return;
            legacyIndex = index; legacyText = text ?? "";
            if (index >= 0 && !pulse.Enabled) pulse.Start();
            if (index < 0 && pulse.Enabled) pulse.Stop();
            Invalidate();
        }

        public void SetHud(string mode, string message)
        {
            if (mode == hudMode && message == hudMessage) return;
            hudMode = mode ?? ""; hudMessage = message ?? ""; Invalidate();
        }

        public void SetCursor(bool has, Point screen, bool pressed)
        {
            Point c = has ? PointToClient(screen) : Point.Empty;
            if (has == hasCursor && c == cursorClient && pressed == cursorPressed) return;
            hasCursor = has; cursorClient = c; cursorPressed = pressed; Invalidate();
        }

        public void SetTrace(List<PointF[]> uvPolys, List<string> labels)
        {
            traceUv = uvPolys ?? new List<PointF[]>(); traceLabels = labels ?? new List<string>(); Invalidate();
        }

        static PointF LegacyPoint(int i, Size s)
        {
            float[] u = { 0.90f, 0.90f, 0.10f, 0.10f }, v = { 0.88f, 0.12f, 0.12f, 0.88f };
            return new PointF(s.Width * u[i], s.Height * v[i]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Size cs = ClientSize;
            if (dotMode)
            {
                g.Clear(Color.Black);
                if (dot.HasValue)
                {
                    float r = Math.Max(10f, Math.Min(cs.Width, cs.Height) * 0.03f);
                    float x = dot.Value.X * cs.Width, y = dot.Value.Y * cs.Height;
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
                }
                return;
            }
            if (!overlay)
            {
                using (var border = new Pen(Cyan, 3)) g.DrawRectangle(border, 2, 2, cs.Width - 5, cs.Height - 5);
                using (var f = new Font("Segoe UI", 11, FontStyle.Bold)) using (var b = new SolidBrush(Cyan))
                    g.DrawString("IX AI SOFTWARE  /  SPATIAL WORKSPACE", f, b, 22, 18);
                if (legacyIndex >= 0) { DrawLegacy(g, cs); return; }
                using (var f = new Font("Segoe UI", 10, FontStyle.Bold)) using (var b = new SolidBrush(Color.White))
                    g.DrawString(hudMode, f, b, 22, 48);
                if (hudMessage.Length > 0)
                    using (var f = new Font("Segoe UI", 9)) using (var b = new SolidBrush(Color.FromArgb(155, 185, 200)))
                        g.DrawString(hudMessage, f, b, new RectangleF(22, 74, cs.Width - 44, 60));
                DrawHud(g, cs);
            }
            DrawTrace(g, cs);
            if (hasCursor)
            {
                Color c = cursorPressed ? Color.Lime : Cyan;
                using (var p = new Pen(c, 3)) g.DrawEllipse(p, cursorClient.X - 16, cursorClient.Y - 16, 32, 32);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, cursorClient.X - 3, cursorClient.Y - 3, 6, 6);
            }
        }

        void DrawLegacy(Graphics g, Size cs)
        {
            using (var f = new Font("Segoe UI", 15, FontStyle.Bold)) using (var b = new SolidBrush(Color.White))
                g.DrawString(legacyText, f, b, 22, 55);
            using (var f2 = new Font("Segoe UI", 9)) using (var b2 = new SolidBrush(Color.FromArgb(155, 180, 190)))
                g.DrawString("Hold your hand ABOVE the glowing target (35–190 mm) until it turns green. Do not touch the table.", f2, b2, 24, 90);
            for (int i = 0; i < 4; i++)
            {
                PointF p = LegacyPoint(i, cs);
                if (i < legacyIndex) using (var br = new SolidBrush(Color.FromArgb(35, 180, 110))) g.FillEllipse(br, p.X - 11, p.Y - 11, 22, 22);
                else if (i == legacyIndex)
                {
                    float r = 24f + (float)Math.Sin(phase) * 5f;
                    using (var pen = new Pen(Color.FromArgb(0, 230, 255), 4)) g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);
                    using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, p.X - 8, p.Y - 8, 16, 16);
                }
                else using (var pen = new Pen(Color.FromArgb(70, 90, 105), 2)) g.DrawEllipse(pen, p.X - 9, p.Y - 9, 18, 18);
            }
        }

        void DrawHud(Graphics g, Size cs)
        {
            string[] modes = { "1 HAND = ORBIT / PAN", "2 HANDS = ZOOM", "AIR MOUSE: PUSH = CLICK", "TOUCH: FINGER ON TABLE", "CTRL+ALT+K = INPUT ON/OFF" };
            int gap = 8, x = 22, y = cs.Height - 60, h = 36;
            int w = Math.Max(60, (cs.Width - 44 - gap * (modes.Length - 1)) / modes.Length);
            using (var f = new Font("Segoe UI", 7.5f, FontStyle.Bold))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                for (int i = 0; i < modes.Length; i++)
                {
                    var r = new Rectangle(x + i * (w + gap), y, w, h);
                    using (var br = new SolidBrush(Color.FromArgb(18, 32, 42))) g.FillRectangle(br, r);
                    using (var pen = new Pen(Color.FromArgb(0, 150, 190), 1)) g.DrawRectangle(pen, r);
                    using (var b = new SolidBrush(Color.White)) g.DrawString(modes[i], f, b, r, sf);
                }
        }

        void DrawTrace(Graphics g, Size cs)
        {
            using (var pen = new Pen(Color.FromArgb(255, 200, 0), 3))
            using (var f = new Font("Segoe UI", 10, FontStyle.Bold))
            using (var b = new SolidBrush(Color.FromArgb(255, 220, 60)))
                for (int k = 0; k < traceUv.Count; k++)
                {
                    var poly = traceUv[k]; if (poly.Length < 3) continue;
                    var pts = new PointF[poly.Length];
                    float sx = 0, sy = 0;
                    for (int i = 0; i < poly.Length; i++) { pts[i] = new PointF(poly[i].X * cs.Width, poly[i].Y * cs.Height); sx += pts[i].X; sy += pts[i].Y; }
                    g.DrawPolygon(pen, pts);
                    if (k < traceLabels.Count) g.DrawString(traceLabels[k], f, b, sx / poly.Length + 6, sy / poly.Length + 6);
                }
        }
    }
}
