using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace IXTouchDesk.UI
{
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(7, 11, 16), Card = Color.FromArgb(14, 22, 30), Bar = Color.FromArgb(9, 15, 21);
        public static readonly Color Cyan = Color.FromArgb(0, 210, 255), Magenta = Color.FromArgb(230, 60, 200), Muted = Color.FromArgb(135, 155, 170);
        public static readonly Color Field = Color.FromArgb(16, 29, 39), Active = Color.FromArgb(0, 100, 130), Warn = Color.FromArgb(255, 190, 80);
    }

    /// <summary>IX style button with cut corners. Active = highlighted (tabs, modes).</summary>
    public sealed class IxButton : Button
    {
        bool active;
        public bool Active { get { return active; } set { if (active != value) { active = value; Invalidate(); } } }
        public IxButton()
        {
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; BackColor = Theme.Field; ForeColor = Color.White;
            Cursor = Cursors.Hand; Font = new Font("Segoe UI", 8.5f, FontStyle.Bold); Margin = new Padding(3);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateRegion(); }
        Point[] Shape()
        {
            int c = Math.Min(10, Math.Max(4, Height / 4));
            return new[] { new Point(c, 0), new Point(Width - 1, 0), new Point(Width - 1, Height - c - 1), new Point(Width - c - 1, Height - 1), new Point(0, Height - 1), new Point(0, c) };
        }
        void UpdateRegion()
        {
            if (Width < 4 || Height < 4) return;
            using (var gp = new GraphicsPath())
            {
                gp.AddPolygon(Shape());
                var old = Region; Region = new Region(gp);
                if (old != null) old.Dispose(); // V4.0 leaked one Region per resize
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var pts = Shape();
            Color top = active ? Color.FromArgb(0, 120, 155) : Color.FromArgb(27, 49, 63), bottom = active ? Color.FromArgb(0, 70, 95) : Color.FromArgb(8, 19, 28);
            if (!Enabled) { top = Color.FromArgb(25, 30, 35); bottom = Color.FromArgb(15, 18, 22); }
            using (var br = new LinearGradientBrush(ClientRectangle, top, bottom, 90f)) e.Graphics.FillPolygon(br, pts);
            using (var hi = new Pen(active ? Color.FromArgb(120, 250, 255) : Color.FromArgb(70, 240, 255), 1)) e.Graphics.DrawLines(hi, new[] { pts[0], pts[1], pts[2] });
            using (var lo = new Pen(Color.FromArgb(0, 105, 145), 2)) e.Graphics.DrawPolygon(lo, pts);
            if (Focused) using (var glow = new Pen(Color.FromArgb(0, 225, 255), 2)) e.Graphics.DrawPolygon(glow, pts);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.WordBreak);
        }
    }

    /// <summary>Picture box with an image that is updated in place (no new Bitmap per frame).</summary>
    public sealed class LiveView : PictureBox
    {
        public LiveView() { SizeMode = PictureBoxSizeMode.Zoom; BackColor = Color.Black; DoubleBuffered = true; }
        public Rectangle ImageRect()
        {
            if (Image == null) return Rectangle.Empty;
            int iw = Image.Width, ih = Image.Height;
            float s = Math.Min(ClientSize.Width / (float)iw, ClientSize.Height / (float)ih);
            int w = (int)(iw * s), h = (int)(ih * s);
            return new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
        }
    }
}
