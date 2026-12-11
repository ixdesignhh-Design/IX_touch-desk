using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using IXTouchDesk.Core;
using IXTouchDesk.Kinect;
using IXTouchDesk.Win;

namespace IXTouchDesk.UI
{
    /// <summary>
    /// Main window. The UI thread never processes Kinect frames: a 40 ms timer takes the newest
    /// snapshot from the depth engine and copies it into three persistent bitmaps.
    /// </summary>
    public sealed class MainForm : Form
    {
        enum EditMode { None, TouchArea, Exclusion }
        const int TIMER_MS = 40, HOTKEY_ID = 0x4958;

        readonly AppSettings S;
        IFrameSource source; KinectSource kinect;
        readonly WinInput input = new WinInput();
        DepthEngine engine; Telemetry telemetry;
        ProjectorSurfaceForm surface;

        readonly Bitmap rgbBmp = new Bitmap(640, 480, PixelFormat.Format32bppRgb);
        readonly Bitmap viewBmp = new Bitmap(320, 240, PixelFormat.Format32bppRgb);
        readonly Bitmap depthBmp = new Bitmap(320, 240, PixelFormat.Format32bppRgb);
        readonly Timer uiTimer = new Timer();
        float dpi = 1f;

        // controls
        LiveView mainView, depthView; PictureBox tracePreview;
        Label stateLabel, modeLabel, diagLabel, footer, tableLabel, projLabel, areaLabel, traceLabel, validateLabel, modeHelp, sysLabel;
        CheckBox inputCheck, overlayCheck, projectTraceCheck, edgeCheck, mirrorX, mirrorY, oneHandPan, twoLevelCheck;
        ComboBox rotation, profileCombo, orbitBtnCombo, panBtnCombo;
        NumericUpDown activeMin, activeMax, touchMm, gainNum, knownL, knownW;
        IxButton lockBtn, autoCalBtn, legacyBtn, captureBtn;
        readonly List<IxButton> modeButtons = new List<IxButton>(), viewButtons = new List<IxButton>(), tabButtons = new List<IxButton>();
        readonly List<Control> pages = new List<Control>();
        readonly Dictionary<GestureKind, TextBox> gestureBoxes = new Dictionary<GestureKind, TextBox>();

        // state mirrored from the last snapshot
        EditMode edit; readonly List<PointF> drawing = new List<PointF>(); // display-normalised
        List<HandInfo> lastHands = new List<HandInfo>();
        bool tableReady, inputOn, calibrating, updatingUi;
        Plane plane; EngineStats lastStats; string lastControl = "", lastTableState = "", lastGesture = "";
        TraceResult lastTrace; double suggestedScale = 0;
        string message = ""; DateTime messageUntil = DateTime.MinValue;

        readonly bool simulate;

        public MainForm(bool simulate = false)
        {
            this.simulate = simulate;
            S = AppSettings.Load();
            Text = AppInfo.Title + " — IX AI SOFTWARE" + (simulate ? "   [SIMULATION — no Kinect]" : "");
            try { using (var g = CreateGraphics()) dpi = Math.Max(1f, g.DpiX / 96f); } catch { dpi = 1f; }
            Width = Px(1480); Height = Px(960); MinimumSize = new Size(Px(1024), Px(700));
            BackColor = Theme.Bg; ForeColor = Color.White; StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true; KeyPreview = true;
            BuildUi();
            LoadControlsFromSettings();
            uiTimer.Interval = TIMER_MS; uiTimer.Tick += UiTick;
            Shown += (s, e) => StartAll();
            FormClosing += (s, e) => Shutdown();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && edit != EditMode.None) { edit = EditMode.None; drawing.Clear(); UpdateAreaLabel(); } };
        }

        int Px(int v) { return (int)Math.Round(v * dpi); }
        int ContentW { get { return Px(332); } }

        // ================================================================== UI construction
        Label MakeLabel(string text, float size, FontStyle style, Color color)
        {
            return new Label { Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, BackColor = Color.Transparent, AutoSize = true };
        }

        void BuildUi()
        {
            SuspendLayout();
            // header
            var header = new Panel { Dock = DockStyle.Top, Height = Px(64), BackColor = Theme.Bar };
            var logo = MakeLabel("IX", 24, FontStyle.Bold, Theme.Cyan); logo.Location = new Point(Px(16), Px(6)); header.Controls.Add(logo);
            var brand = MakeLabel("DESIGN", 16, FontStyle.Bold, Color.White); brand.Location = new Point(Px(66), Px(8)); header.Controls.Add(brand);
            var ver = MakeLabel("TOUCHDESK / " + AppInfo.Version, 8, FontStyle.Bold, Theme.Muted); ver.Location = new Point(Px(68), Px(38)); header.Controls.Add(ver);
            stateLabel = MakeLabel("●  STARTING", 10, FontStyle.Bold, Color.Orange); stateLabel.Location = new Point(Px(270), Px(10)); header.Controls.Add(stateLabel);
            modeLabel = MakeLabel("", 9, FontStyle.Bold, Theme.Cyan); modeLabel.Location = new Point(Px(270), Px(36)); header.Controls.Add(modeLabel);

            footer = new Label { Dock = DockStyle.Bottom, Height = Px(24), Font = new Font("Consolas", 8.5f), ForeColor = Theme.Muted, BackColor = Theme.Bar, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Px(8), 0, 0, 0) };

            // side panel with tabs
            var side = new Panel { Dock = DockStyle.Right, Width = Px(372), BackColor = Theme.Card, Padding = new Padding(Px(6)) };
            var tabsBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(80), WrapContents = true, BackColor = Theme.Card };
            var pagesHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            string[] tabNames = { "CONTROL", "CALIBRATION", "AREAS", "VECTOR TRACE", "SYSTEM" };
            for (int i = 0; i < tabNames.Length; i++)
            {
                int idx = i;
                var b = new IxButton { Text = tabNames[i], Width = Px(i < 3 ? 110 : 166), Height = Px(32) };
                b.Click += (s, e) => ShowTab(idx);
                tabButtons.Add(b); tabsBar.Controls.Add(b);
                var page = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Card, Visible = false };
                pages.Add(page); pagesHost.Controls.Add(page);
            }
            BuildControlTab(pages[0]); BuildCalibrationTab(pages[1]); BuildAreasTab(pages[2]); BuildTraceTab(pages[3]); BuildSystemTab(pages[4]);
            side.Controls.Add(pagesHost); side.Controls.Add(tabsBar);

            // centre: main view (left) + depth editor & diagnostics (right)
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(Px(6)), BackColor = Theme.Bg };
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60)); center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var left = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            var viewBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), BackColor = Theme.Bg };
            string[] views = { "RGB", "DEPTH", "HEIGHT MAP", "HAND MASK" };
            for (int i = 0; i < views.Length; i++)
            {
                var v = (ViewKind)i; var b = new IxButton { Text = views[i], Width = Px(104), Height = Px(32) };
                b.Click += (s, e) => SetMainView(v); viewButtons.Add(b); viewBar.Controls.Add(b);
            }
            mainView = new LiveView { Dock = DockStyle.Fill };
            mainView.Paint += (s, e) => { if (S.MainView != ViewKind.Rgb) PaintOverlays(e.Graphics, mainView, false); };
            left.Controls.Add(mainView); left.Controls.Add(viewBar);

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Bg };
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(26)));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var depthTitle = new Label { Text = "DEPTH · HANDS · WORK AREA  (edit areas in the AREAS tab)", Dock = DockStyle.Fill, ForeColor = Theme.Cyan, Font = new Font("Segoe UI", 8, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft };
            depthView = new LiveView { Dock = DockStyle.Fill, Image = depthBmp };
            depthView.Paint += (s, e) => PaintOverlays(e.Graphics, depthView, true);
            depthView.MouseClick += DepthClick;
            diagLabel = new Label { Dock = DockStyle.Fill, Font = new Font("Consolas", 8.5f), ForeColor = Color.Gainsboro, BackColor = Theme.Card, Padding = new Padding(Px(8)) };
            right.Controls.Add(depthTitle, 0, 0); right.Controls.Add(depthView, 0, 1); right.Controls.Add(diagLabel, 0, 2);

            center.Controls.Add(left, 0, 0); center.Controls.Add(right, 1, 0);

            // docking order: header & footer full width, then side, then centre fills
            Controls.Add(center); Controls.Add(side); Controls.Add(footer); Controls.Add(header);
            ResumeLayout(true);
            ShowTab(0);
        }

        void ShowTab(int idx)
        {
            for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == idx; tabButtons[i].Active = i == idx; }
        }

        Label Section(Control p, string text)
        {
            var l = new Label { Text = text, ForeColor = Theme.Cyan, Font = new Font("Segoe UI", 8, FontStyle.Bold), AutoSize = false, Width = ContentW, Height = Px(26), TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(3, Px(8), 3, 2) };
            p.Controls.Add(l); return l;
        }
        Label Note(Control p, string text, Color? color = null)
        {
            var l = new Label { Text = text, ForeColor = color ?? Theme.Muted, Font = new Font("Segoe UI", 8.5f), AutoSize = true, MaximumSize = new Size(ContentW, 0), Margin = new Padding(3, 2, 3, 4) };
            p.Controls.Add(l); return l;
        }
        IxButton Btn(Control p, string text, EventHandler click, int width = 0)
        {
            var b = new IxButton { Text = text, Width = width > 0 ? width : ContentW, Height = Px(34) };
            b.Click += click; p.Controls.Add(b); return b;
        }
        FlowLayoutPanel Row(Control p)
        {
            var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = Theme.Card };
            p.Controls.Add(r); return r;
        }
        int Half { get { return (ContentW - Px(6)) / 2; } }
        CheckBox Check(Control p, string text, EventHandler changed)
        {
            var c = new CheckBox { Text = text, ForeColor = Color.White, AutoSize = true, Margin = new Padding(3, 4, 3, 4) };
            c.CheckedChanged += changed; p.Controls.Add(c); return c;
        }
        Label RowLabel(Control p, string text, int w)
        {
            var l = new Label { Text = text, ForeColor = Theme.Muted, AutoSize = false, Width = Px(w), Height = Px(26), TextAlign = ContentAlignment.MiddleLeft };
            p.Controls.Add(l); return l;
        }
        NumericUpDown Num(Control p, decimal min, decimal max, decimal val, int w, EventHandler changed, int decimals = 0, decimal inc = 1)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = inc, Width = Px(w), BackColor = Theme.Field, ForeColor = Color.White };
            n.Value = Math.Max(min, Math.Min(max, val)); n.ValueChanged += changed; p.Controls.Add(n); return n;
        }
        ComboBox Combo(Control p, object[] items, int w, EventHandler changed)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Px(w), BackColor = Theme.Field, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            c.Items.AddRange(items); c.SelectedIndexChanged += changed; p.Controls.Add(c); return c;
        }

        void BuildControlTab(Control p)
        {
            Section(p, "WINDOWS INPUT");
            inputCheck = Check(p, "ENABLE WINDOWS INPUT   (toggle: Ctrl+Alt+K)", (s, e) => SetInput(inputCheck.Checked));
            Section(p, "CONTROL MODE");
            string[] names = { "PREVIEW", "3D ORBIT", "AIR MOUSE", "TOUCH", "GESTURES" };
            var r1 = Row(p); var r2 = Row(p);
            for (int i = 0; i < names.Length; i++)
            {
                var m = (ControlMode)i;
                var b = new IxButton { Text = names[i], Width = (ContentW - Px(18)) / 3, Height = Px(34) };
                b.Click += (s, e) => { S.Mode = m; UpdateModeButtons(); ApplySettings(); };
                modeButtons.Add(b); (i < 3 ? r1 : r2).Controls.Add(b);
            }
            modeHelp = Note(p, "");

            Section(p, "APPLICATION PROFILE (3D ORBIT)");
            profileCombo = Combo(p, new object[] { "WINDOWS", "TINKERCAD", "FUSION 360", "ORCASLICER", "BAMBU STUDIO" }, 332, (s, e) =>
            {
                if (updatingUi) return; S.Profile = (AppProfile)profileCombo.SelectedIndex; LoadProfileButtons(); ApplySettings();
            });
            object[] btns = { "LEFT DRAG", "RIGHT DRAG", "MIDDLE DRAG", "SHIFT + MIDDLE", "SHIFT + RIGHT" };
            var ro = Row(p); RowLabel(ro, "Orbit =", 70);
            orbitBtnCombo = Combo(ro, btns, 250, (s, e) => { if (updatingUi) return; S.OrbitButton[(int)S.Profile] = (DragButton)orbitBtnCombo.SelectedIndex; ApplySettings(); });
            var rp = Row(p); RowLabel(rp, "Pan =", 70);
            panBtnCombo = Combo(rp, btns, 250, (s, e) => { if (updatingUi) return; S.PanButton[(int)S.Profile] = (DragButton)panBtnCombo.SelectedIndex; ApplySettings(); });
            oneHandPan = Check(p, "1 hand = PAN instead of ORBIT", (s, e) => { if (updatingUi) return; S.OneHandPan = oneHandPan.Checked; ApplySettings(); });
            var rg = Row(p); RowLabel(rg, "Orbit gain", 90);
            gainNum = Num(rg, 0.5m, 8m, (decimal)S.OrbitGain, 80, (s, e) => { if (updatingUi) return; S.OrbitGain = (double)gainNum.Value; ApplySettings(); }, 2, 0.05m);
            Note(p, "Fusion 360 default: orbit = SHIFT + MIDDLE, pan = MIDDLE. Defaults here keep the V4.0 behaviour — change if needed.");

            Section(p, "HEIGHTS ABOVE THE TABLE [mm]");
            var rh = Row(p); RowLabel(rh, "Active from", 90);
            activeMin = Num(rh, 8, 150, S.ActiveMinMm, 64, (s, e) => { if (updatingUi) return; S.ActiveMinMm = (int)activeMin.Value; ApplySettings(); });
            RowLabel(rh, "to", 26);
            activeMax = Num(rh, 60, 400, S.ActiveMaxMm, 64, (s, e) => { if (updatingUi) return; S.ActiveMaxMm = (int)activeMax.Value; ApplySettings(); });
            var rt = Row(p); RowLabel(rt, "Touch below", 90);
            touchMm = Num(rt, 8, 60, S.TouchMm, 64, (s, e) => { if (updatingUi) return; S.TouchMm = (int)touchMm.Value; ApplySettings(); });
            edgeCheck = Check(p, "Hands must enter from the edge (objects ignored)", (s, e) => { if (updatingUi) return; S.RequireEdge = edgeCheck.Checked; ApplySettings(); });

            Section(p, "GESTURE KEYS (GESTURES mode)");
            foreach (GestureKind g in new[] { GestureKind.Push, GestureKind.Pull, GestureKind.SwipeLeft, GestureKind.SwipeRight, GestureKind.SwipeUp, GestureKind.SwipeDown })
            {
                var r = Row(p); RowLabel(r, ControlEngine.GestureName(g), 110);
                var tb = new TextBox { Width = Px(210), BackColor = Theme.Field, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
                var gg = g;
                tb.Leave += (s, e) => { S.GestureKeys[gg] = tb.Text.Trim().ToUpperInvariant(); tb.Text = S.GestureKeys[gg]; ApplySettings(); };
                r.Controls.Add(tb); gestureBoxes[g] = tb;
            }
            Note(p, "Examples: ENTER, ESCAPE, LEFT, CTRL+Z, CTRL+SHIFT+Z, F6, SPACE.");
        }

        void BuildCalibrationTab(Control p)
        {
            Section(p, "1. TABLE (empty desk)");
            Btn(p, "SCAN EMPTY TABLE", (s, e) => { if (engine != null) engine.StartTableScan(); });
            tableLabel = Note(p, "");
            Section(p, "2. PROJECTOR SURFACE");
            var r = Row(p);
            Btn(r, "SHOW SURFACE", (s, e) => ShowSurface(), Half);
            lockBtn = Btn(r, "LOCK SURFACE", (s, e) => ToggleLock(), Half);
            overlayCheck = Check(p, "Overlay mode (transparent, click-through)", (s, e) => SetOverlay(overlayCheck.Checked));
            Note(p, "Drag/resize the surface window so that it covers the projected work area, then lock it.");
            Section(p, "3. PROJECTOR CALIBRATION");
            autoCalBtn = Btn(p, "AUTO CALIBRATION (projected dots)", (s, e) => RunAutoCalibration());
            twoLevelCheck = Check(p, "Also measure on a raised flat board (full 3D)", (s, e) => { });
            legacyBtn = Btn(p, "HAND 4-POINT (legacy V4.0)", (s, e) => StartLegacy());
            Btn(p, "CLEAR PROJECTOR CALIBRATION", (s, e) => { S.Projector = new ProjectorMap(); ApplySettings(); if (engine != null) engine.SetProjector(S.Projector); UpdateCalLabels(); });
            projLabel = Note(p, "");
            Section(p, "ORIENTATION (preview only)");
            var ro = Row(p);
            rotation = Combo(ro, new object[] { "0°", "180°" }, 70, (s, e) => { if (updatingUi) return; S.Rot180 = rotation.SelectedIndex == 1; ApplySettings(); });
            mirrorX = Check(ro, "MIRROR X", (s, e) => { if (updatingUi) return; S.MirrorX = mirrorX.Checked; ApplySettings(); });
            mirrorY = Check(ro, "MIRROR Y", (s, e) => { if (updatingUi) return; S.MirrorY = mirrorY.Checked; ApplySettings(); });
            Note(p, "Processing always uses raw sensor coordinates, so changing the orientation no longer breaks the table map.");
        }

        void BuildAreasTab(Control p)
        {
            Section(p, "WORK AREA / EXCLUSIONS");
            Btn(p, "DRAW TOUCH AREA", (s, e) => BeginArea(EditMode.TouchArea));
            Btn(p, "+ EXCLUSION ZONE", (s, e) => BeginArea(EditMode.Exclusion));
            Btn(p, "WORK AREA FROM PROJECTOR CALIBRATION", (s, e) => AreaFromProjector());
            Btn(p, "CLEAR AREAS", (s, e) => { S.TouchArea.Clear(); S.Exclusions.Clear(); drawing.Clear(); edit = EditMode.None; ApplySettings(); UpdateAreaLabel(); });
            Note(p, "Click the corners on the DEPTH view: left click = add point, right click = close the polygon, Esc = cancel.\nWithout a touch area the whole image (minus an 8 px border) is used.");
            areaLabel = Note(p, "", Color.White);
        }

        void BuildTraceTab(Control p)
        {
            Note(p, "Scan the EMPTY table first, then place objects inside the work area (not touching its edge).");
            captureBtn = Btn(p, "CAPTURE OUTLINE (≈0.7 s, keep hands away)", (s, e) => CaptureTrace());
            tracePreview = new PictureBox { Width = ContentW, Height = Px(220), BackColor = Color.Black, Margin = new Padding(3) };
            tracePreview.Paint += PaintTracePreview; p.Controls.Add(tracePreview);
            traceLabel = Note(p, "", Color.White);
            var r = Row(p);
            Btn(r, "EXPORT SVG", (s, e) => ExportTrace(false), Half);
            Btn(r, "EXPORT DXF", (s, e) => ExportTrace(true), Half);
            projectTraceCheck = Check(p, "Project the outline onto the desk", (s, e) => UpdateProjectedTrace());
            Section(p, "SCALE VALIDATION");
            Note(p, "Measure a box with a ruler/caliper, enter its size and capture it. The ratio corrects the Kinect scale.");
            var rk = Row(p); RowLabel(rk, "L", 16); knownL = Num(rk, 10, 1000, 150, 72, (s, e) => { }); RowLabel(rk, "W", 22); knownW = Num(rk, 10, 1000, 100, 72, (s, e) => { }); RowLabel(rk, "mm", 40);
            var rv = Row(p);
            Btn(rv, "CHECK LARGEST", (s, e) => CheckScale(), Half);
            Btn(rv, "APPLY SCALE", (s, e) => ApplyScale(), Half);
            Btn(p, "RESET SCALE TO 1.000", (s, e) => { S.TraceScale = 1.0; suggestedScale = 0; ApplySettings(); UpdateValidateLabel(""); });
            validateLabel = Note(p, "", Color.White);
        }

        void BuildSystemTab(Control p)
        {
            Section(p, "KINECT / FILES");
            Btn(p, "RESTART KINECT STREAMS", (s, e) => { if (kinect != null) kinect.RequestRestart(); });
            Btn(p, "OPEN LOG FOLDER", (s, e) => { try { Process.Start("explorer.exe", Log.LogDir); } catch (Exception ex) { Log.Error("Open log folder", ex); } });
            Btn(p, "SAVE SETTINGS NOW", (s, e) => { S.Save(); Flash("Settings saved."); });
            Btn(p, "ABOUT / O AUTORZE", (s, e) => { using (var a = new AboutForm()) a.ShowDialog(this); });
            sysLabel = Note(p, "");
        }

        void LoadControlsFromSettings()
        {
            updatingUi = true;
            try
            {
                profileCombo.SelectedIndex = (int)S.Profile; LoadProfileButtons();
                oneHandPan.Checked = S.OneHandPan; gainNum.Value = (decimal)LinAlg.Clamp(S.OrbitGain, 0.5, 8);
                activeMin.Value = LinAlg.Clamp(S.ActiveMinMm, 8, 150); activeMax.Value = LinAlg.Clamp(S.ActiveMaxMm, 60, 400); touchMm.Value = LinAlg.Clamp(S.TouchMm, 8, 60);
                edgeCheck.Checked = S.RequireEdge;
                rotation.SelectedIndex = S.Rot180 ? 1 : 0; mirrorX.Checked = S.MirrorX; mirrorY.Checked = S.MirrorY;
                foreach (var kv in gestureBoxes) { string v; kv.Value.Text = S.GestureKeys.TryGetValue(kv.Key, out v) ? v : ""; }
            }
            finally { updatingUi = false; }
            UpdateModeButtons(); UpdateViewButtons(); UpdateAreaLabel(); UpdateCalLabels(); UpdateValidateLabel("");
        }

        void LoadProfileButtons()
        {
            bool old = updatingUi; updatingUi = true;
            orbitBtnCombo.SelectedIndex = (int)S.OrbitButton[(int)S.Profile];
            panBtnCombo.SelectedIndex = (int)S.PanButton[(int)S.Profile];
            updatingUi = old;
        }

        void UpdateModeButtons()
        {
            for (int i = 0; i < modeButtons.Count; i++) modeButtons[i].Active = (int)S.Mode == i;
            string[] help =
            {
                "PREVIEW: hands are tracked and shown, nothing is sent to Windows.",
                "3D ORBIT (V4.0): 1 hand moves = orbit drag (button pressed only while moving), 2 hands apart/together = zoom wheel.",
                "AIR MOUSE: the cursor follows the fingertip over the table; a quick PUSH down = left click. Needs projector calibration for exact position.",
                "TOUCH (experimental): finger on the table = left button down, lift = up. Needs projector calibration.",
                "GESTURES: PUSH / PULL / SWIPE send the keys configured below.",
            };
            modeHelp.Text = help[(int)S.Mode];
        }

        void UpdateViewButtons() { for (int i = 0; i < viewButtons.Count; i++) viewButtons[i].Active = (int)S.MainView == i; }

        void SetMainView(ViewKind v)
        {
            S.MainView = v; UpdateViewButtons(); ApplySettings();
            mainView.Image = v == ViewKind.Rgb ? rgbBmp : v == ViewKind.Depth ? depthBmp : viewBmp;
        }

        // ================================================================== start / stop
        void StartAll()
        {
            Log.Info("UI started, DPI scale " + dpi.ToString("0.00", CultureInfo.InvariantCulture));
            if (simulate) { source = new SimulatedSource(); Log.Info("Simulation mode (--simulate)"); }
            else try { kinect = CreateKinect(); source = kinect; }
            catch (Exception ex)
            {
                Log.Error("Kinect source", ex);
                MessageBox.Show(this, "Kinect SDK 1.8 could not be loaded:\n" + ex.Message + "\n\nInstall Kinect for Windows SDK 1.8 / Runtime 1.8.", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                source = new NullSource();
            }
            engine = new DepthEngine(source, input, Log.DataDir);
            engine.ApplySettings(S);
            engine.SetProjector(S.Projector);
            engine.SetSurface(S.SurfaceClient, FallbackScreen());
            engine.Start();
            telemetry = new Telemetry();
            mainView.Image = S.MainView == ViewKind.Rgb ? rgbBmp : S.MainView == ViewKind.Depth ? depthBmp : viewBmp;
            try { NativeMethods.RegisterHotKey(Handle, HOTKEY_ID, 0x1 | 0x2 | 0x4000, (uint)Keys.K); } catch (Exception ex) { Log.Error("RegisterHotKey", ex); }
            uiTimer.Start();
            sysLabel.Text = "Version " + AppInfo.Version + "\nSettings: " + AppSettings.FilePath + "\nLogs: " + Log.LogDir + "\nTelemetry CSV: " + Path.GetFileName(telemetry.CsvPath ?? "-");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static KinectSource CreateKinect() { var k = new KinectSource(); k.Start(); return k; }

        Rectangle FallbackScreen()
        {
            var screens = Screen.AllScreens;
            return screens.Length > 1 ? screens[1].Bounds : Screen.PrimaryScreen.Bounds;
        }

        void Shutdown()
        {
            uiTimer.Stop();
            try { NativeMethods.UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
            try { if (engine != null) engine.Dispose(); } catch (Exception ex) { Log.Error("engine dispose", ex); }
            try { input.ReleaseAll(); } catch { }
            try { if (kinect != null) kinect.Dispose(); } catch (Exception ex) { Log.Error("kinect dispose", ex); }
            var sim = source as SimulatedSource; if (sim != null) sim.Dispose();
            if (telemetry != null) telemetry.Dispose();
            if (surface != null && !surface.IsDisposed) { if (surface.Locked) S.SurfaceClient = surface.ClientScreen; surface.Close(); }
            S.Save();
            Log.Info("UI closed");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HOTKEY_ID) { inputCheck.Checked = !inputCheck.Checked; return; }
            base.WndProc(ref m);
        }

        void SetInput(bool on)
        {
            inputOn = on;
            if (engine != null) engine.SetInputEnabled(on);
            Log.Info("Windows input " + (on ? "ENABLED" : "disabled"));
        }

        void ApplySettings()
        {
            if (updatingUi) return;
            S.Save();
            if (engine != null) engine.ApplySettings(S);
            depthView.Invalidate(); mainView.Invalidate();
        }

        void Flash(string text) { message = text; messageUntil = DateTime.Now.AddSeconds(8); }

        // ================================================================== frame loop (UI)
        void UiTick(object sender, EventArgs e)
        {
            try
            {
                var s = engine.TakeLatest();
                if (s != null) { try { Render(s); } finally { engine.Recycle(s); } }
                DrainEvents();
                if (telemetry.Tick(TIMER_MS))
                {
                    telemetry.Write(lastStats, lastHands.Count, S.Mode.ToString(), inputOn);
                    footer.Text = string.Format(CultureInfo.InvariantCulture,
                        "DEPTH {0:0.0} fps · RGB {1:0.0} fps · frame {2:0.0} ms (max {3:0.0}) · dropped {4} · UI {5:0} fps lag {6:0} ms · RAM {7:0} MB · GDI {8} USER {9} · errors {10}",
                        lastStats.DepthFps, lastStats.ColorFps, lastStats.ProcMsAvg, lastStats.ProcMsMax, lastStats.DroppedFrames, telemetry.UiFps, telemetry.UiLagMaxMs, telemetry.PrivateMb, telemetry.Gdi, telemetry.User, lastStats.Errors);
                }
            }
            catch (Exception ex) { Log.Error("UiTick", ex); }
        }

        static void CopyInto(Bitmap bmp, byte[] bgra)
        {
            var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                int row = bmp.Width * 4;
                if (d.Stride == row) Marshal.Copy(bgra, 0, d.Scan0, row * bmp.Height);
                else for (int y = 0; y < bmp.Height; y++) Marshal.Copy(bgra, y * row, d.Scan0 + y * d.Stride, row);
            }
            finally { bmp.UnlockBits(d); }
        }

        void Render(FrameSnapshot s)
        {
            CopyInto(depthBmp, s.DepthBgra); depthView.Invalidate();
            if (s.HasColor && S.MainView == ViewKind.Rgb) { CopyInto(rgbBmp, s.ColorBgra); mainView.Invalidate(); }
            else if (s.HasView && (S.MainView == ViewKind.Height || S.MainView == ViewKind.Mask) && s.View == S.MainView) { CopyInto(viewBmp, s.ViewBgra); mainView.Invalidate(); }
            else if (S.MainView == ViewKind.Depth) mainView.Invalidate();

            lastHands = new List<HandInfo>(s.Hands);
            lastStats = s.Stats; tableReady = s.TableReady; plane = s.Plane;
            lastControl = s.ControlState; lastTableState = s.TableState;
            if (!string.IsNullOrEmpty(s.GestureText)) lastGesture = s.GestureText;

            bool online = s.Stats.SourceRunning;
            string state = online ? (tableReady ? "●  KINECT ONLINE / " + s.TableState : "●  KINECT ONLINE / TABLE: " + s.TableState) : "●  KINECT: " + s.Stats.SourceStatus;
            if (DateTime.Now < messageUntil) state = "●  " + message;
            stateLabel.Text = state;
            stateLabel.ForeColor = !online ? Color.Red : (tableReady ? Color.Lime : Color.Orange);
            if (DateTime.Now < messageUntil) stateLabel.ForeColor = Theme.Warn;
            modeLabel.Text = s.ControlState + (string.IsNullOrEmpty(s.GestureText) ? "" : "   ·   " + s.GestureText);

            if (surface != null && !surface.IsDisposed && surface.Visible)
            {
                surface.SetCursor(s.HasCursor, s.CursorScreen, s.CursorPressed);
                surface.SetLegacy(s.LegacyCalIndex, s.LegacyCalText);
                surface.SetHud(s.ControlState + (inputOn ? "" : "   (Windows input OFF)"), string.IsNullOrEmpty(s.GestureText) ? "" : "GESTURE: " + s.GestureText);
            }
            diagLabel.Text = DiagText(s);
            tableLabel.Text = s.TableState + (plane != null ? "\n" + PlaneInfo(plane) : "");
        }

        static string PlaneInfo(Plane p)
        {
            string t = string.Format(CultureInfo.InvariantCulture, "Kinect tilt {0:0.0}°, distance {1:0} mm, table flatness RMS {2:0.0} mm", p.TiltDeg, p.CameraDistanceMm, p.RmsMm);
            double limit = p.CameraDistanceMm - 800;
            t += string.Format(CultureInfo.InvariantCulture, "\nKinect v1 sees nothing closer than 800 mm → hands are tracked up to ≈{0:0} mm above the table centre.", Math.Max(0, limit));
            return t;
        }

        string DiagText(FrameSnapshot s)
        {
            var st = s.Stats; var ci = CultureInfo.InvariantCulture;
            var lines = new List<string>
            {
                "KINECT        " + st.SourceStatus,
                string.Format(ci, "DEPTH / RGB   {0:0.0} / {1:0.0} fps", st.DepthFps, st.ColorFps),
                string.Format(ci, "FRAME TIME    {0:0.00} ms (max {1:0.0})", st.ProcMsAvg, st.ProcMsMax),
                string.Format(ci, "DROPPED       {0} frames ({1} previews skipped, normal)", st.DroppedFrames, st.DroppedSnapshots),
                string.Format(ci, "RAW VALID     {0:0.0} %", st.RawValidPct),
                string.Format(ci, "TABLE STABLE  {0:0.0} %", st.TableStablePct),
                string.Format(ci, "MIN/MAX       {0} / {1} mm", st.MinMm, st.MaxMm),
                "TABLE MAP     " + s.TableState,
                "PLANE         " + (s.Plane != null ? string.Format(ci, "tilt {0:0.0}°, {1:0} mm, RMS {2:0.0}", s.Plane.TiltDeg, s.Plane.CameraDistanceMm, s.Plane.RmsMm) : "-"),
                "PROJECTOR     " + S.Projector.Describe(),
                "INPUT         " + (inputOn ? "ON" : "OFF") + "  (Ctrl+Alt+K)",
            };
            foreach (var h in s.Hands)
            {
                if (h.IsObject) { lines.Add(string.Format(ci, "OBJECT        {0} px, h {1:0} mm (ignored)", h.Pixels, h.PalmHeightMm)); continue; }
                lines.Add(string.Format(ci, "HAND {0} #{1,-4} palm {2,3:0} mm  tip {3,3:0} mm  {4}", h.Label, h.Id, h.PalmHeightMm, h.TipHeightMm, h.Touching ? "TOUCH" : ""));
            }
            if (lastGesture.Length > 0) lines.Add("LAST GESTURE  " + lastGesture);
            if (telemetry != null) lines.Add(string.Format(ci, "UI            {0:0} fps, lag {1:0} ms, RAM {2:0} MB, GDI {3}", telemetry.UiFps, telemetry.UiLagMaxMs, telemetry.PrivateMb, telemetry.Gdi));
            return string.Join("\n", lines.ToArray());
        }

        void DrainEvents()
        {
            EngineEvent ev;
            while (engine.Events.TryDequeue(out ev))
            {
                switch (ev.Kind)
                {
                    case "projector":
                        var map = ev.Payload as ProjectorMap;
                        if (map != null)
                        {
                            if (map.CalibratedClient.IsEmpty && surface != null && !surface.IsDisposed) map.CalibratedClient = surface.ClientScreen;
                            S.Projector = map; ApplySettings(); engine.SetProjector(map); UpdateCalLabels();
                        }
                        Flash(ev.Message);
                        break;
                    default: Flash(ev.Message); break;
                }
            }
        }

        // ================================================================== overlays on the depth views
        bool FlipX { get { return S.MirrorX ^ S.Rot180; } }
        bool FlipY { get { return S.MirrorY ^ S.Rot180; } }
        PointF RawToDisp(PointF n) { return new PointF(FlipX ? 1 - n.X : n.X, FlipY ? 1 - n.Y : n.Y); }
        PointF DispToRaw(PointF n) { return RawToDisp(n); } // flips are their own inverse

        void PaintOverlays(Graphics g, LiveView view, bool editing)
        {
            var r = view.ImageRect(); if (r.Width <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Func<PointF, PointF> fromRawNorm = n => { var d = RawToDisp(n); return new PointF(r.X + d.X * r.Width, r.Y + d.Y * r.Height); };
            Func<PointF, PointF> fromRawPx = p => fromRawNorm(new PointF((p.X + 0.5f) / 320f, (p.Y + 0.5f) / 240f));
            using (var pen = new Pen(Theme.Cyan, 2)) DrawPoly(g, pen, S.TouchArea.ConvertAll(q => fromRawNorm(q)), true);
            using (var pen = new Pen(Color.Red, 2)) foreach (var ex in S.Exclusions) DrawPoly(g, pen, ex.ConvertAll(q => fromRawNorm(q)), true);
            if (editing && drawing.Count > 0)
                using (var pen = new Pen(edit == EditMode.Exclusion ? Color.OrangeRed : Color.Yellow, 2) { DashStyle = DashStyle.Dash })
                    DrawPoly(g, pen, drawing.ConvertAll(q => new PointF(r.X + q.X * r.Width, r.Y + q.Y * r.Height)), false);
            if (lastTrace != null)
                using (var pen = new Pen(Color.Gold, 2))
                    foreach (var o in lastTrace.Objects) DrawPoly(g, pen, o.OutlinePx.ConvertAll(q => fromRawPx(q)), true);
            using (var f = new Font("Segoe UI", 8, FontStyle.Bold))
                foreach (var h in lastHands)
                {
                    if (h.IsObject) continue;
                    var p = fromRawPx(h.Palm);
                    string t = h.Label + " " + h.PalmHeightMm.ToString("0") + " mm" + (h.Touching ? " TOUCH" : "");
                    using (var b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, p.X + 8, p.Y - 8, g.MeasureString(t, f).Width, 16);
                    using (var b = new SolidBrush(h.Touching ? Color.Lime : Color.White)) g.DrawString(t, f, b, p.X + 8, p.Y - 8);
                }
            if (editing && edit != EditMode.None)
                using (var f = new Font("Segoe UI", 9, FontStyle.Bold)) using (var b = new SolidBrush(Color.Yellow))
                    g.DrawString(edit == EditMode.TouchArea ? "TOUCH AREA: left click = point, right click = close" : "EXCLUSION: left click = point, right click = close", f, b, r.X + 6, r.Y + 6);
        }

        static void DrawPoly(Graphics g, Pen pen, List<PointF> pts, bool closed)
        {
            if (pts.Count < 2) { if (pts.Count == 1) g.DrawEllipse(pen, pts[0].X - 3, pts[0].Y - 3, 6, 6); return; }
            if (closed && pts.Count >= 3) g.DrawPolygon(pen, pts.ToArray()); else g.DrawLines(pen, pts.ToArray());
        }

        // ================================================================== areas
        void BeginArea(EditMode m) { drawing.Clear(); edit = m; ShowTab(2); UpdateAreaLabel(); depthView.Invalidate(); }

        void DepthClick(object sender, MouseEventArgs e)
        {
            if (edit == EditMode.None) return;
            if (e.Button == MouseButtons.Right)
            {
                if (drawing.Count >= 3)
                {
                    var raw = drawing.ConvertAll(q => DispToRaw(q));
                    if (edit == EditMode.TouchArea) S.TouchArea = raw; else S.Exclusions.Add(raw);
                    ApplySettings();
                }
                drawing.Clear(); edit = EditMode.None; UpdateAreaLabel(); depthView.Invalidate(); return;
            }
            if (e.Button != MouseButtons.Left) return;
            var r = depthView.ImageRect(); if (!r.Contains(e.Location)) return;
            drawing.Add(new PointF((e.X - r.Left) / (float)r.Width, (e.Y - r.Top) / (float)r.Height));
            depthView.Invalidate();
        }

        void UpdateAreaLabel()
        {
            string m = edit == EditMode.None ? "" : (edit == EditMode.TouchArea ? "Drawing TOUCH AREA — " : "Drawing EXCLUSION — ") + drawing.Count + " points\n";
            areaLabel.Text = m + "Touch area: " + (S.TouchArea.Count >= 3 ? S.TouchArea.Count + " points" : "whole image") + "\nExclusion zones: " + S.Exclusions.Count;
        }

        void AreaFromProjector()
        {
            if (!S.Projector.IsValid || S.Projector.Kind == ProjectorMapKind.LegacyHand4 || plane == null)
            { Flash("Needs AUTO projector calibration and a scanned table."); return; }
            var poly = new List<PointF>();
            foreach (var uv in new[] { new PointF(0.01f, 0.01f), new PointF(0.99f, 0.01f), new PointF(0.99f, 0.99f), new PointF(0.01f, 0.99f) })
            {
                Vec3 p3; if (!S.Projector.InverseOnPlane(uv, plane, out p3)) { Flash("Could not invert the projector calibration."); return; }
                var px = DepthCamera.Project(p3);
                poly.Add(new PointF((float)LinAlg.Clamp(px.X / 320.0, 0, 1), (float)LinAlg.Clamp(px.Y / 240.0, 0, 1)));
            }
            S.TouchArea = poly; ApplySettings(); UpdateAreaLabel(); Flash("Work area set from the projector calibration.");
        }

        // ================================================================== projector surface
        void ShowSurface()
        {
            if (surface == null || surface.IsDisposed)
            {
                surface = new ProjectorSurfaceForm();
                Rectangle b = FallbackScreen();
                if (!S.SurfaceClient.IsEmpty) { surface.Bounds = new Rectangle(S.SurfaceClient.Location, S.SurfaceClient.Size); }
                else surface.Bounds = new Rectangle(b.Left + 20, b.Top + 20, Math.Min(820, b.Width - 40), Math.Min(620, b.Height - 40));
                surface.SurfaceChanged += (s, e) => SurfaceMoved();
                surface.FormClosed += (s, e) => { overlayCheck.Checked = false; lockBtn.Text = "LOCK SURFACE"; };
                surface.Show(this);
                if (!S.SurfaceClient.IsEmpty)
                {
                    if (S.SurfaceLocked) surface.SetLocked(true);
                    surface.PlaceClient(S.SurfaceClient);
                }
                lockBtn.Text = surface.Locked ? "UNLOCK SURFACE" : "LOCK SURFACE";
            }
            surface.Show(); surface.BringToFront();
        }

        void SurfaceMoved()
        {
            if (surface == null || surface.IsDisposed) return;
            S.SurfaceClient = surface.ClientScreen;
            if (engine != null) engine.SetSurface(S.SurfaceClient, FallbackScreen());
            UpdateCalLabels();
        }

        void ToggleLock()
        {
            ShowSurface();
            surface.SetLocked(!surface.Locked);
            S.SurfaceLocked = surface.Locked; S.SurfaceClient = surface.ClientScreen; ApplySettings();
            lockBtn.Text = surface.Locked ? "UNLOCK SURFACE" : "LOCK SURFACE";
            UpdateCalLabels();
        }

        void SetOverlay(bool on)
        {
            if (updatingUi) return;
            if (on) ShowSurface();
            if (surface != null && !surface.IsDisposed) surface.SetOverlay(on);
        }

        void UpdateCalLabels()
        {
            string t = "Calibration: " + S.Projector.Describe();
            if (S.Projector.IsValid && !S.Projector.CalibratedClient.IsEmpty && !S.SurfaceClient.IsEmpty && S.Projector.CalibratedClient != S.SurfaceClient)
                t += "\nNote: the surface window moved after calibration. Mapping still uses the calibrated screen area.";
            if (!S.Projector.IsValid) t += "\nWithout calibration AIR MOUSE / TOUCH map the work area box onto the surface window (approximate).";
            projLabel.Text = t;
        }

        // ================================================================== automatic projector calibration
        sealed class DotResult { public bool Ok; public PointF C; public string Why; }

        async void RunAutoCalibration()
        {
            if (calibrating || engine == null) return;
            if (!tableReady || plane == null) { Flash("Scan the empty table first (CALIBRATION → 1)."); return; }
            ShowSurface();
            if (surface.Overlay) { overlayCheck.Checked = false; surface.SetOverlay(false); }
            if (!surface.Locked) ToggleLock();
            calibrating = true; autoCalBtn.Enabled = legacyBtn.Enabled = false;
            inputCheck.Checked = false;
            var pairs = new List<CalPair>(); int fails = 0;
            float[] us = { 0.12f, 0.37f, 0.63f, 0.88f }, vs = { 0.15f, 0.50f, 0.85f };
            Rectangle clientScreen = surface.ClientScreen; Size client = surface.ClientSize;
            Log.Info("Auto projector calibration started, surface client " + clientScreen);
            try
            {
                surface.BeginDots();
                for (int level = 0; level < 2; level++)
                {
                    if (level == 1)
                    {
                        if (!twoLevelCheck.Checked) break;
                        surface.EndDots();
                        var ans = MessageBox.Show(this, "Place a flat, light board (60–150 mm high) so that it covers as much of the projected area as possible, then press OK.\nCancel = finish with the table level only.", AppInfo.Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                        if (ans != DialogResult.OK) break;
                        surface.BeginDots();
                        await Task.Delay(800);
                    }
                    int k = 0;
                    foreach (float v in vs) foreach (float u in us)
                        {
                            k++;
                            var uv = new PointF(u, v);
                            Flash("PROJECTOR CALIBRATION " + (level == 0 ? "table" : "board") + " — dot " + k + "/" + (us.Length * vs.Length));
                            surface.ShowDot(null); await Task.Delay(350);
                            var off = await WithTimeout(engine.CaptureForCalibration(3), 3000);
                            surface.ShowDot(uv); await Task.Delay(350);
                            var on = await WithTimeout(engine.CaptureForCalibration(3), 3000);
                            if (on == null || off == null) { fails++; Log.Warn("Calibration capture timed out (no colour frames?)"); continue; }
                            var dr = await Task.Run(() => { var r = new DotResult(); r.Ok = ProjectorCalibration.DetectDot(on.Lum, off.Lum, 640, 480, out r.C, out r.Why); return r; });
                            if (!dr.Ok) { fails++; Log.Warn("Dot " + k + ": " + dr.Why); continue; }
                            Vec3 p3; string why;
                            if (!ProjectorCalibration.Locate3D(on, dr.C, out p3, out why)) { fails++; Log.Warn("Dot " + k + ": " + why); continue; }
                            double h = plane.Height(p3);
                            if (level == 1 && h < 30) { Log.Warn("Dot " + k + " not on the board (h " + h.ToString("0") + " mm)"); continue; }
                            pairs.Add(new CalPair { P = p3, Uv = uv, ColorPx = dr.C, Elevated = level == 1 });
                            Log.Info(string.Format(CultureInfo.InvariantCulture, "Dot {0} level {1}: uv ({2:0.00},{3:0.00}) rgb ({4:0.0},{5:0.0}) 3D {6} h {7:0} mm", k, level, u, v, dr.C.X, dr.C.Y, p3, h));
                        }
                }
            }
            catch (Exception ex) { Log.Error("Auto calibration", ex); }
            finally
            {
                if (surface != null && !surface.IsDisposed) surface.EndDots();
                calibrating = false; autoCalBtn.Enabled = legacyBtn.Enabled = true;
            }

            string report;
            var map = ProjectorCalibration.Solve(pairs, plane, client, out report);
            double limit = Math.Max(8, 0.012 * client.Width);
            Log.Info("Auto calibration: " + pairs.Count + " pairs, " + fails + " failed dots, " + report + ", RMS " + map.RmsPx.ToString("0.00", CultureInfo.InvariantCulture) + " px");
            if (!map.IsValid || map.RmsPx > limit)
            {
                string why = !map.IsValid ? report : "reprojection error " + map.RmsPx.ToString("0.0") + " px is above " + limit.ToString("0") + " px";
                MessageBox.Show(this, "Projector calibration rejected: " + why + ".\nFound " + pairs.Count + " dots, " + fails + " failed.\n\nTips: darken the room a little, make sure the Kinect RGB camera sees the whole surface, check that the surface window is on the projector.\nDetails are in the log.", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            map.CalibratedClient = clientScreen;
            S.Projector = map; engine.SetProjector(map);
            if (S.TouchArea.Count < 3) AreaFromProjector();
            ApplySettings(); UpdateCalLabels();
            MessageBox.Show(this, "Projector calibrated: " + map.Describe() + "\n(" + report + ", " + fails + " dots failed)", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        static async Task<T> WithTimeout<T>(Task<T> t, int ms) where T : class
        {
            var done = await Task.WhenAny(t, Task.Delay(ms));
            if (done != t) return null;
            return t.IsFaulted || t.IsCanceled ? null : t.Result;
        }

        void StartLegacy()
        {
            if (!tableReady) { Flash("Scan the empty table first."); return; }
            ShowSurface();
            if (surface.Overlay) { overlayCheck.Checked = false; surface.SetOverlay(false); }
            if (!surface.Locked) ToggleLock();
            inputCheck.Checked = false;
            engine.StartLegacyCalibration();
        }

        // ================================================================== Vector Trace
        async void CaptureTrace()
        {
            if (engine == null) return;
            captureBtn.Enabled = false;
            try
            {
                var task = engine.CaptureTrace(20);
                var done = await Task.WhenAny(task, Task.Delay(6000));
                if (done != task) { Flash("Trace timed out (no depth frames?)"); return; }
                if (task.IsFaulted) { Flash(task.Exception.GetBaseException().Message); return; }
                lastTrace = task.Result;
                var ci = CultureInfo.InvariantCulture; var lines = new List<string> { lastTrace.Message + (S.TraceScale != 1.0 ? "  (scale " + S.TraceScale.ToString("0.000", ci) + ")" : "") };
                int k = 0;
                foreach (var o in lastTrace.Objects)
                    lines.Add(string.Format(ci, "#{0}: {1:0.0} × {2:0.0} mm, height {3:0} mm, area {4:0.0} cm², {5} pts", ++k, o.Rect.Length, o.Rect.Width, o.HeightMaxMm, o.AreaMm2 / 100, o.OutlineMm.Count));
                lines.Add("Kinect v1: ≈" + (plane != null ? DepthCamera.MmPerPixel(plane.CameraDistanceMm).ToString("0.0", ci) : "3") + " mm per depth pixel — not caliper accuracy.");
                traceLabel.Text = string.Join("\n", lines.ToArray());
                tracePreview.Invalidate(); depthView.Invalidate(); mainView.Invalidate();
                UpdateProjectedTrace();
                Log.Info("Vector Trace: " + lines[0] + (lines.Count > 2 ? " / " + lines[1] : ""));
            }
            catch (Exception ex) { Log.Error("CaptureTrace", ex); Flash("Trace failed: " + ex.Message); }
            finally { captureBtn.Enabled = true; }
        }

        void PaintTracePreview(object sender, PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Black);
            if (lastTrace == null || lastTrace.Objects.Count == 0)
            {
                using (var b = new SolidBrush(Theme.Muted)) g.DrawString(lastTrace == null ? "No capture yet" : lastTrace.Message, Font, b, new RectangleF(8, 8, tracePreview.Width - 16, tracePreview.Height - 16));
                return;
            }
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var o in lastTrace.Objects) foreach (var p in o.OutlineMm) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, -p.Y); maxY = Math.Max(maxY, -p.Y); }
            float sc = Math.Min((tracePreview.Width - 30) / Math.Max(1, maxX - minX), (tracePreview.Height - 30) / Math.Max(1, maxY - minY));
            Func<PointF, PointF> map = p => new PointF(15 + (p.X - minX) * sc, 15 + (-p.Y - minY) * sc);
            // 10 mm grid
            using (var grid = new Pen(Color.FromArgb(25, 40, 50)))
                for (float gx = (float)Math.Ceiling(minX / 10) * 10; gx <= maxX; gx += 10) g.DrawLine(grid, map(new PointF(gx, -minY)), map(new PointF(gx, -maxY)));
            int k = 0;
            using (var pen = new Pen(Color.Gold, 2)) using (var rp = new Pen(Color.FromArgb(0, 160, 200), 1) { DashStyle = DashStyle.Dash })
            using (var f = new Font("Segoe UI", 8, FontStyle.Bold)) using (var b = new SolidBrush(Color.White))
                foreach (var o in lastTrace.Objects)
                {
                    g.DrawPolygon(pen, o.OutlineMm.ConvertAll(q => map(q)).ToArray());
                    if (o.Rect.Corners != null) g.DrawPolygon(rp, Array.ConvertAll(o.Rect.Corners, q => map(q)));
                    var c = map(o.Rect.Center);
                    g.DrawString("#" + (++k) + "  " + o.Rect.Length.ToString("0") + "×" + o.Rect.Width.ToString("0"), f, b, c.X - 30, c.Y - 7);
                }
        }

        void ExportTrace(bool dxf)
        {
            if (lastTrace == null || lastTrace.Objects.Count == 0) { Flash("Capture an outline first."); return; }
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "IXTouchDesk");
            try { Directory.CreateDirectory(dir); } catch { }
            using (var dlg = new SaveFileDialog())
            {
                dlg.InitialDirectory = dir;
                dlg.FileName = "trace_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + (dxf ? ".dxf" : ".svg");
                dlg.Filter = dxf ? "DXF (*.dxf)|*.dxf" : "SVG (*.svg)|*.svg";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    VectorTrace.Save(dlg.FileName, dxf ? VectorTrace.ToDxf(lastTrace) : VectorTrace.ToSvg(lastTrace, true));
                    Flash("Saved " + Path.GetFileName(dlg.FileName)); Log.Info("Trace exported: " + dlg.FileName);
                }
                catch (Exception ex) { Log.Error("Export", ex); MessageBox.Show(this, ex.Message, AppInfo.Title); }
            }
        }

        void UpdateProjectedTrace()
        {
            if (surface == null || surface.IsDisposed) { if (projectTraceCheck.Checked) ShowSurface(); else return; }
            if (!projectTraceCheck.Checked || lastTrace == null) { surface.SetTrace(null, null); return; }
            if (!S.Projector.IsValid || plane == null) { Flash("Projecting the outline needs projector calibration."); surface.SetTrace(null, null); return; }
            Rectangle cal = S.Projector.CalibratedClient.IsEmpty ? surface.ClientScreen : S.Projector.CalibratedClient;
            Rectangle cur = surface.ClientScreen;
            var polys = new List<PointF[]>(); var labels = new List<string>();
            foreach (var o in lastTrace.Objects)
            {
                var pts = new List<PointF>();
                for (int i = 0; i < o.Outline3D.Count; i++)
                {
                    PointF uv; if (!S.Projector.Map(o.Outline3D[i], o.OutlinePx[i], plane, out uv)) continue;
                    float sx = cal.X + uv.X * cal.Width, sy = cal.Y + uv.Y * cal.Height;
                    pts.Add(new PointF((sx - cur.X) / Math.Max(1, cur.Width), (sy - cur.Y) / Math.Max(1, cur.Height)));
                }
                polys.Add(pts.ToArray());
                labels.Add(o.Rect.Length.ToString("0") + " × " + o.Rect.Width.ToString("0") + " mm, h " + o.HeightMaxMm.ToString("0"));
            }
            surface.SetTrace(polys, labels);
        }

        void CheckScale()
        {
            if (lastTrace == null || lastTrace.Objects.Count == 0) { UpdateValidateLabel("Capture the reference box first."); return; }
            var o = lastTrace.Objects[0];
            double L = (double)Math.Max(knownL.Value, knownW.Value), W = (double)Math.Min(knownL.Value, knownW.Value);
            double el = o.Rect.Length - L, ew = o.Rect.Width - W;
            double raw = S.TraceScale;
            suggestedScale = raw * (L + W) / Math.Max(1, o.Rect.Length + o.Rect.Width);
            UpdateValidateLabel(string.Format(CultureInfo.InvariantCulture, "Measured {0:0.0} × {1:0.0} mm vs {2:0} × {3:0} mm\nError L {4:+0.0;-0.0} mm ({5:+0.0;-0.0} %), W {6:+0.0;-0.0} mm ({7:+0.0;-0.0} %)\nSuggested scale {8:0.000} (now {9:0.000})",
                o.Rect.Length, o.Rect.Width, L, W, el, 100 * el / L, ew, 100 * ew / W, suggestedScale, raw));
        }

        void ApplyScale()
        {
            if (suggestedScale <= 0) { UpdateValidateLabel("Press CHECK LARGEST first."); return; }
            if (suggestedScale < 0.8 || suggestedScale > 1.2) { UpdateValidateLabel("Suggested scale " + suggestedScale.ToString("0.000") + " is outside 0.8–1.2 — check the reference size / capture."); return; }
            S.TraceScale = suggestedScale; suggestedScale = 0; ApplySettings();
            UpdateValidateLabel("Scale set to " + S.TraceScale.ToString("0.000", CultureInfo.InvariantCulture) + ". Capture again to verify.");
        }

        void UpdateValidateLabel(string extra)
        {
            validateLabel.Text = "Current scale: " + S.TraceScale.ToString("0.000", CultureInfo.InvariantCulture) + (extra.Length > 0 ? "\n" + extra : "");
        }

        /// <summary>Used when the Kinect SDK cannot be loaded: no frames, the UI still works.</summary>
        sealed class NullSource : IFrameSource
        {
            readonly System.Threading.ManualResetEvent never = new System.Threading.ManualResetEvent(false);
            public System.Threading.WaitHandle DepthSignal { get { return never; } }
            public bool TryGetDepth(ref long seq, short[] dst) { return false; }
            public bool TryGetColor(ref long seq, byte[] dst) { return false; }
            public long DepthReceived { get { return 0; } }
            public long ColorReceived { get { return 0; } }
            public bool IsRunning { get { return false; } }
            public string StatusText { get { return "SDK NOT LOADED"; } }
            public bool MapDepthToColor(short[] d, PointF[] c) { return false; }
        }
    }
}
