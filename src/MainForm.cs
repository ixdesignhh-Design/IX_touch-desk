using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Kinect;

namespace IXTouchDesk
{
    public sealed class MainForm : Form
    {
        const int DW=320, DH=240, CW=640, CH=480, CAL_FRAMES=90;
        readonly Color Bg=Color.FromArgb(7,11,16), Card=Color.FromArgb(14,22,30);
        readonly Color Cyan=Color.FromArgb(0,210,255), Muted=Color.FromArgb(135,155,170);

        KinectSensor k;
        readonly short[] depthRaw=new short[DW*DH];
        readonly byte[] colorRaw=new byte[CW*CH*4];
        readonly byte[] colorDisplay=new byte[CW*CH*4];
        readonly byte[] depthDisplay=new byte[DW*DH*4];
        readonly ushort[] table=new ushort[DW*DH], calCount=new ushort[DW*DH];
        readonly uint[] calSum=new uint[DW*DH];
        readonly float[] depthFiltered=new float[DW*DH];
        readonly byte[] validPersistence=new byte[DW*DH];
        readonly byte[] handMask=new byte[DW*DH];
        readonly byte[] visited=new byte[DW*DH];
        readonly int[] queue=new int[DW*DH];
                const int HAND_MIN_MM=18, HAND_MAX_MM=220, HAND_MIN_PIXELS=55;
        const int TOUCH_CONFIRM_FRAMES=4, RELEASE_CONFIRM_FRAMES=4;

        readonly PictureBox rgb=new PictureBox(), dep=new PictureBox();
        Label status, systemState, surfaceInfo;
        Button calibrate, showSurface, lockSurface;
        Button editTouch, addExclusion, clearAreas;
        readonly CheckBox mirrorX=new CheckBox(), mirrorY=new CheckBox(), enableInput=new CheckBox();
        readonly ComboBox rotation=new ComboBox();
        readonly NumericUpDown threshold=new NumericUpDown();
        readonly ComboBox profile=new ComboBox();
        readonly Button modeSelect=new IxButton(), modeRotate=new IxButton(), modePan=new IxButton(), modeZoom=new IxButton();
        readonly Label gestureState=new Label();
        VectorTraceForm traceForm;
        readonly VectorTraceEngine traceEngine=new VectorTraceEngine(DW,DH);
        readonly System.Windows.Forms.Timer previewTimer=new System.Windows.Forms.Timer();
        readonly object previewLock=new object();
        byte[] pendingRgb, pendingDepth;
        bool pendingStatus; string pendingStatusText;

        ProjectorSurfaceForm surface;
        readonly List<PointF> touchArea=new List<PointF>();
        readonly List<List<PointF>> exclusions=new List<List<PointF>>();
        readonly List<PointF> drawing=new List<PointF>();
        EditMode editMode=EditMode.None;

        int calLeft, depthFrames, colorFrames, touchStable, releaseStable;
        double depthFps,colorFps;
        DateTime fpsTime=DateTime.Now;
        bool tableReady, surfaceLocked, mouseDown, haveSmooth;
        volatile int rotationMode=1;
        volatile bool mirrorXMode, mirrorYMode, inputEnabled;
        volatile int contactThresholdMm=22;
        volatile InteractionMode interactionMode=InteractionMode.Spatial;
        volatile AppProfile appProfile=AppProfile.Windows;
        bool gestureActive=false;
        double lastTwoHandDistance=0,lastTwoHandAngle=0;
        PointF lastTwoHandCenter;
        PointF lastSpatialHand;
        bool spatialHandActive=false;
        double zoomAccumulator=0;
        double rotateAccumulator=0;
        const int SPATIAL_MIN_HEIGHT_MM=28;
        const int SPATIAL_MAX_HEIGHT_MM=210;
        const double ZOOM_DEADZONE_PX=2.2;
        const double ZOOM_STEP_PX=8.0;
        const double ROTATE_DEADZONE_RAD=0.035;
        readonly object calibrationLock=new object();
        readonly PointF[] projectorCalDepth=new PointF[4];
        int calReleaseFrames=0; bool calWaitRelease=false;
        int projectorCalIndex=0;
        volatile bool projectorCalibrationActive=false;
        volatile bool projectorCalibrationReady=false;
        int calTouchStable=0;
        PointF calCandidate;
        bool calCandidateValid=false;
        double mapAx,mapBx,mapCx,mapAy,mapBy,mapCy;
        volatile int surfaceX, surfaceY, surfaceW, surfaceH;
        PointF smoothPoint;

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
        const uint LEFTDOWN=2, LEFTUP=4;

        public MainForm()
        {
            Text="IX TouchDesk V4.5 — IX AI SOFTWARE";
            Width=1480; Height=960; MinimumSize=new Size(920,660);
            BackColor=Bg; ForeColor=Color.White; StartPosition=FormStartPosition.CenterScreen;
            DoubleBuffered=true;
            BuildUi();
            previewTimer.Interval=66;
            previewTimer.Tick+=(s,e)=>FlushPreviews();
            previewTimer.Start();
            FormClosed+=(s,e)=>{previewTimer.Stop();Stop();};
            Shown+=(s,e)=>Start();
        }

        Label LabelAt(Control parent,string text,int x,int y,int w,int h,float size=9,FontStyle style=FontStyle.Regular,Color? color=null)
        {
            Label l=new Label();
            l.Text=text;l.SetBounds(x,y,w,h);l.Font=new Font("Segoe UI",size,style);
            l.ForeColor=color??Color.White;l.BackColor=Color.Transparent;parent.Controls.Add(l);return l;
        }
        Button ButtonAt(Control parent,string text,int x,int y,int w,int h,EventHandler click)
        {
            Button b=new IxButton();b.Text=text;b.SetBounds(x,y,w,h);b.FlatStyle=FlatStyle.Flat;
            b.BackColor=Color.FromArgb(16,29,39);b.ForeColor=Color.White;b.Font=new Font("Segoe UI",9,FontStyle.Bold);
            b.FlatAppearance.BorderColor=Color.FromArgb(20,135,175);b.FlatAppearance.MouseOverBackColor=Color.FromArgb(20,48,62);
            b.Click+=click;parent.Controls.Add(b);return b;
        }

        void BuildUi()
        {
            Panel top=new Panel();top.SetBounds(0,0,1465,76);top.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;top.BackColor=Color.FromArgb(9,15,21);Controls.Add(top);
            LabelAt(top,"IX",22,10,48,46,26,FontStyle.Bold,Cyan);
            LabelAt(top,"DESIGN",70,13,150,28,18,FontStyle.Bold);
            LabelAt(top,"TOUCHDESK / V4.5",72,42,180,20,8,FontStyle.Bold,Muted);
            systemState=LabelAt(top,"●  INITIALIZING",300,27,280,25,10,FontStyle.Bold,Color.Orange);
            LabelAt(top,"SPATIAL 3D CONTROL ENGINE",610,27,330,24,10,FontStyle.Bold,Cyan);
            LabelAt(top,"RGB PREVIEW / DEPTH XYZ GESTURES",1040,27,390,24,9,FontStyle.Bold,Muted);

            rgb.SetBounds(20,94,700,525);rgb.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Right;rgb.SizeMode=PictureBoxSizeMode.Zoom;rgb.BackColor=Color.Black;Controls.Add(rgb);
            dep.SetBounds(742,94,350,263);dep.Anchor=AnchorStyles.Right|AnchorStyles.Top;dep.SizeMode=PictureBoxSizeMode.Zoom;dep.BackColor=Color.Black;dep.MouseClick+=DepthMouseClick;Controls.Add(dep);
            LabelAt(this,"RGB / OPTICAL PREVIEW — NOT USED FOR TOUCH",28,625,500,22,8,FontStyle.Bold,Cyan);
            LabelAt(this,"DEPTH / TABLE + ROI + CONTACT",750,364,340,22,8,FontStyle.Bold,Cyan);

            Panel side=new Panel();side.SetBounds(1110,94,335,760);side.Anchor=AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom;side.AutoScroll=true;side.BackColor=Card;Controls.Add(side);
            LabelAt(side,"IX CONTROL MATRIX",18,16,280,28,12,FontStyle.Bold);
            ButtonAt(side,"VECTOR TRACE PRO",18,810,300,38,(s,e)=>OpenTrace());
            LabelAt(side,"CALIBRATION PIPELINE",18,52,250,20,8,FontStyle.Bold,Cyan);

            calibrate=ButtonAt(side,"01  CALIBRATE TABLE",18,80,145,42,(s,e)=>StartCalibration());
            showSurface=ButtonAt(side,"02  SHOW SURFACE",173,80,145,42,(s,e)=>ShowProjectorSurface());
            lockSurface=ButtonAt(side,"LOCK SURFACE",18,132,145,38,(s,e)=>ToggleSurfaceLock());
            editTouch=ButtonAt(side,"03  TOUCH AREA",173,132,145,38,(s,e)=>BeginArea(EditMode.TouchArea));
            addExclusion=ButtonAt(side,"+ EXCLUSION",18,180,145,38,(s,e)=>BeginArea(EditMode.Exclusion));
            clearAreas=ButtonAt(side,"CLEAR AREAS",173,180,145,38,(s,e)=>{touchArea.Clear();exclusions.Clear();drawing.Clear();editMode=EditMode.None;});

            LabelAt(side,"ORIENTATION",18,238,200,20,8,FontStyle.Bold,Cyan);
            rotation.SetBounds(18,264,92,28);rotation.DropDownStyle=ComboBoxStyle.DropDownList;rotation.Items.AddRange(new object[]{"0°","180°"});rotation.SelectedIndex=1;side.Controls.Add(rotation);
            rotation.SelectedIndexChanged+=(s,e)=>rotationMode=rotation.SelectedIndex;
            mirrorX.Text="MIRROR X";mirrorX.SetBounds(122,266,92,24);mirrorX.ForeColor=Color.White;side.Controls.Add(mirrorX);
            mirrorX.CheckedChanged+=(s,e)=>mirrorXMode=mirrorX.Checked;
            mirrorY.Text="MIRROR Y";mirrorY.SetBounds(222,266,92,24);mirrorY.ForeColor=Color.White;side.Controls.Add(mirrorY);
            mirrorY.CheckedChanged+=(s,e)=>mirrorYMode=mirrorY.Checked;

            LabelAt(side,"TOUCH FILTER",18,312,200,20,8,FontStyle.Bold,Cyan);
            LabelAt(side,"Min hand height [mm]",18,340,135,24,9,FontStyle.Regular,Muted);
            threshold.SetBounds(160,336,65,28);threshold.Minimum=8;threshold.Maximum=60;threshold.Value=22;side.Controls.Add(threshold);
            threshold.ValueChanged+=(s,e)=>contactThresholdMm=(int)threshold.Value;
            enableInput.Text="ENABLE WINDOWS INPUT";enableInput.SetBounds(18,372,220,26);enableInput.ForeColor=Color.White;side.Controls.Add(enableInput);
            enableInput.CheckedChanged+=(s,e)=>inputEnabled=enableInput.Checked;

            LabelAt(side,"INTERACTION MODE",18,410,220,20,8,FontStyle.Bold,Cyan);
            profile.SetBounds(18,434,300,28);profile.DropDownStyle=ComboBoxStyle.DropDownList;
            profile.Items.AddRange(new object[]{"WINDOWS","TINKERCAD","FUSION 360","ORCASLICER","BAMBU STUDIO"});profile.SelectedIndex=0;
            profile.SelectedIndexChanged+=(s,e)=>appProfile=(AppProfile)profile.SelectedIndex;side.Controls.Add(profile);
            ConfigureModeButton(modeSelect,"SELECT",18,470,70,34,InteractionMode.Spatial);
            ConfigureModeButton(modeRotate,"ROTATE",94,470,70,34,InteractionMode.Rotate);
            ConfigureModeButton(modePan,"PAN",170,470,70,34,InteractionMode.Pan);
            ConfigureModeButton(modeZoom,"ZOOM",246,470,70,34,InteractionMode.Zoom);
            side.Controls.AddRange(new Control[]{modeSelect,modeRotate,modePan,modeZoom});
            SetInteractionMode(InteractionMode.Spatial);
            gestureState.Text="MODE: SELECT";gestureState.SetBounds(18,510,300,24);gestureState.ForeColor=Cyan;gestureState.Font=new Font("Segoe UI",9,FontStyle.Bold);side.Controls.Add(gestureState);
            Button projectorCal=new IxButton();projectorCal.Text="03  PROJECTOR CAL 4PT";projectorCal.SetBounds(18,536,300,34);
            projectorCal.FlatStyle=FlatStyle.Flat;projectorCal.ForeColor=Color.White;projectorCal.BackColor=Color.FromArgb(16,29,39);
            projectorCal.FlatAppearance.BorderColor=Cyan;projectorCal.Click+=(ss,ee)=>StartProjectorCalibration();side.Controls.Add(projectorCal);
            Button about=new Button();about.Text="ABOUT / O AUTORZE";about.SetBounds(18,576,300,30);
            about.FlatStyle=FlatStyle.Flat;about.ForeColor=Color.White;about.BackColor=Color.FromArgb(16,29,39);
            about.FlatAppearance.BorderColor=Cyan;about.Click+=(ss,ee)=>new AboutForm().ShowDialog(this);side.Controls.Add(about);

            LabelAt(side,"PROJECTOR SURFACE",18,618,220,20,8,FontStyle.Bold,Cyan);
            surfaceInfo=LabelAt(side,"SURFACE: NOT SHOWN",18,642,300,58,9,FontStyle.Bold);
            LabelAt(side,"LIVE DIAGNOSTICS",18,704,220,20,8,FontStyle.Bold,Cyan);
            status=LabelAt(side,"KINECT: WAITING...",18,726,300,120,9,FontStyle.Regular,Color.Gainsboro);

            LabelAt(this,"TOUCH AREA EDITOR",742,414,350,24,11,FontStyle.Bold);
            LabelAt(this,"1. CALIBRATE TABLE\n2. SHOW + resize PROJECTOR SURFACE\n3. LOCK SURFACE\n4. TOUCH AREA: left-click vertices, right-click closes\n5. EXCLUSION: draw obstacle zones the same way",
                742,448,350,135,9,FontStyle.Regular,Muted);
            LabelAt(this,"PROJECTOR SHADOW / DOUBLE RGB IMAGE DOES NOT DRIVE TOUCH.\nThe interaction engine uses only Kinect depth geometry.",
                742,590,350,55,9,FontStyle.Bold,Color.FromArgb(255,190,80));
        }

        void ConfigureModeButton(Button b,string text,int x,int y,int w,int h,InteractionMode mode)
        {
            b.Text=text;b.SetBounds(x,y,w,h);b.FlatStyle=FlatStyle.Flat;b.BackColor=Color.FromArgb(16,29,39);
            b.ForeColor=Color.White;b.Font=new Font("Segoe UI",8,FontStyle.Bold);b.FlatAppearance.BorderColor=Color.FromArgb(20,135,175);
            b.Click+=(sender,e)=>SetInteractionMode(mode);
            // caller adds below because this helper has no panel reference
        }
        void SetInteractionMode(InteractionMode mode)
        {
            interactionMode=mode;
            modeSelect.BackColor=mode==InteractionMode.Spatial?Color.FromArgb(0,100,130):Color.FromArgb(16,29,39);
            modeRotate.BackColor=mode==InteractionMode.Rotate?Color.FromArgb(0,100,130):Color.FromArgb(16,29,39);
            modePan.BackColor=mode==InteractionMode.Pan?Color.FromArgb(0,100,130):Color.FromArgb(16,29,39);
            modeZoom.BackColor=mode==InteractionMode.Zoom?Color.FromArgb(0,100,130):Color.FromArgb(16,29,39);
            gestureState.Text="MODE: "+mode.ToString().ToUpper()+"  [LOCKED]";
            gestureActive=false;ReleaseMouse();
        }

        void StartProjectorCalibration()
        {
            if(!tableReady){MessageBox.Show("Najpierw wykonaj 01 CALIBRATE TABLE.","IX TouchDesk");return;}
            if(surface==null || surface.IsDisposed){MessageBox.Show("Najpierw wybierz 02 SHOW SURFACE i ustaw ramkę na projektorze.","IX TouchDesk");return;}
            if(!surface.Locked){MessageBox.Show("Najpierw LOCK SURFACE.","IX TouchDesk");return;}
            lock(calibrationLock)
            {
                projectorCalIndex=0;projectorCalibrationReady=false;projectorCalibrationActive=true;
                calTouchStable=0;calCandidateValid=false;calWaitRelease=false;calReleaseFrames=0;
            }
            surface.BeginCalibration();
            systemState.Text="PROJECTOR CAL 1/4 — RIGHT BOTTOM";
            inputEnabled=false;enableInput.Checked=false;ReleaseMouse();
        }

        void CancelProjectorCalibration()
        {
            projectorCalibrationActive=false;calTouchStable=0;calCandidateValid=false;
            if(surface!=null&&!surface.IsDisposed)surface.EndCalibration(false);
        }

        void ProcessCalibrationTouch(HandDetection[] hands)
        {
            if(!projectorCalibrationActive)return;
            // V4: calibration uses the hand centroid in free air, not a finger/table click.
            HandDetection candidate=new HandDetection(); bool have=false;
            for(int i=0;i<hands.Length;i++)
            {
                if(hands[i].HeightMm>=35 && hands[i].HeightMm<=190){candidate=hands[i];have=true;break;}
            }
            if(calWaitRelease)
            {
                if(!have){calReleaseFrames++; if(calReleaseFrames>=6){calWaitRelease=false;calReleaseFrames=0;}}
                else calReleaseFrames=0;
                return;
            }
            if(!have){calTouchStable=0;calCandidateValid=false;return;}
            PointF p=new PointF(candidate.CenterX,candidate.CenterY);
            if(!calCandidateValid){calCandidate=p;calCandidateValid=true;calTouchStable=1;return;}
            float dx=p.X-calCandidate.X,dy=p.Y-calCandidate.Y;
            if(dx*dx+dy*dy<=20f){calCandidate=new PointF(calCandidate.X*.78f+p.X*.22f,calCandidate.Y*.78f+p.Y*.22f);calTouchStable++;}
            else {calCandidate=p;calTouchStable=1;}
            if(calTouchStable<18)return; // ~0.6 s stable hold at 30 FPS
            lock(calibrationLock)
            {
                projectorCalDepth[projectorCalIndex]=calCandidate; projectorCalIndex++;
                calTouchStable=0;calCandidateValid=false;calWaitRelease=true;calReleaseFrames=0;
                if(projectorCalIndex>=4)
                {
                    if(SolveProjectorMap())
                    {
                        projectorCalibrationReady=true;projectorCalibrationActive=false;surface.EndCalibration(true);
                        systemState.Text="PROJECTOR CALIBRATED / READY"; touchArea.Clear();
                    }
                    else {projectorCalibrationActive=false;surface.EndCalibration(false);systemState.Text="CALIBRATION FAILED - RETRY";}
                }
                else
                {
                    surface.SetCalibrationPoint(projectorCalIndex);
                    string[] names={"RIGHT BOTTOM","RIGHT TOP","LEFT TOP","LEFT BOTTOM"};
                    systemState.Text="PROJECTOR CAL "+(projectorCalIndex+1)+"/4 — "+names[projectorCalIndex];
                }
            }
        }

        bool SolveProjectorMap()
        {
            // Four-corner projective homography: Depth(x,y) -> normalized Projector(u,v).
            // Capture order: right-bottom, right-top, left-top, left-bottom.
            double[,] a=new double[8,8]; double[] b=new double[8];
            double[,] uv={{1,1},{1,0},{0,0},{0,1}};
            for(int i=0;i<4;i++)
            {
                double x=projectorCalDepth[i].X,y=projectorCalDepth[i].Y,u=uv[i,0],v=uv[i,1];
                int r=i*2;
                a[r,0]=x;a[r,1]=y;a[r,2]=1;a[r,6]=-u*x;a[r,7]=-u*y;b[r]=u;
                a[r+1,3]=x;a[r+1,4]=y;a[r+1,5]=1;a[r+1,6]=-v*x;a[r+1,7]=-v*y;b[r+1]=v;
            }
            double[] h=SolveLinear(a,b,8); if(h==null)return false;
            homography=h;
            for(int i=0;i<4;i++){PointF m=MapDepthNormalized(projectorCalDepth[i]);if(float.IsNaN(m.X)||Math.Abs(m.X-(float)uv[i,0])>.08f||Math.Abs(m.Y-(float)uv[i,1])>.08f)return false;}
            return true;
        }

        double[] homography=null;
        double[] SolveLinear(double[,] A,double[] b,int n)
        {
            double[,] m=new double[n,n+1];
            for(int r=0;r<n;r++){for(int c=0;c<n;c++)m[r,c]=A[r,c];m[r,n]=b[r];}
            for(int k=0;k<n;k++)
            {
                int pivot=k;for(int r=k+1;r<n;r++)if(Math.Abs(m[r,k])>Math.Abs(m[pivot,k]))pivot=r;
                if(Math.Abs(m[pivot,k])<1e-10)return null;
                if(pivot!=k)for(int c=k;c<=n;c++){double t=m[k,c];m[k,c]=m[pivot,c];m[pivot,c]=t;}
                double d=m[k,k];for(int c=k;c<=n;c++)m[k,c]/=d;
                for(int r=0;r<n;r++)if(r!=k){double f=m[r,k];for(int c=k;c<=n;c++)m[r,c]-=f*m[k,c];}
            }
            double[] x=new double[n];for(int i=0;i<n;i++)x[i]=m[i,n];return x;
        }

        double[] Solve3(double[,] A,double[] b)
        {
            double[,] m=new double[3,4];
            for(int r=0;r<3;r++){for(int c=0;c<3;c++)m[r,c]=A[r,c];m[r,3]=b[r];}
            for(int k=0;k<3;k++)
            {
                int pivot=k;for(int r=k+1;r<3;r++)if(Math.Abs(m[r,k])>Math.Abs(m[pivot,k]))pivot=r;
                if(Math.Abs(m[pivot,k])<1e-9)return null;
                if(pivot!=k)for(int c=k;c<4;c++){double t=m[k,c];m[k,c]=m[pivot,c];m[pivot,c]=t;}
                double d=m[k,k];for(int c=k;c<4;c++)m[k,c]/=d;
                for(int r=0;r<3;r++)if(r!=k){double f=m[r,k];for(int c=k;c<4;c++)m[r,c]-=f*m[k,c];}
            }
            return new[]{m[0,3],m[1,3],m[2,3]};
        }

        PointF MapDepthNormalized(PointF p)
        {
            if(projectorCalibrationReady && homography!=null)
            {
                double d=homography[6]*p.X+homography[7]*p.Y+1.0;
                if(Math.Abs(d)>1e-9)return new PointF((float)((homography[0]*p.X+homography[1]*p.Y+homography[2])/d),(float)((homography[3]*p.X+homography[4]*p.Y+homography[5])/d));
            }
            return new PointF(p.X/(DW-1f),p.Y/(DH-1f));
        }

        void Start()
        {
            foreach(KinectSensor s in KinectSensor.KinectSensors) if(s.Status==KinectStatus.Connected){k=s;break;}
            if(k==null){systemState.Text="●  KINECT OFFLINE";systemState.ForeColor=Color.Red;status.Text="KINECT: NOT FOUND";return;}
            try
            {
                k.ColorStream.Enable(ColorImageFormat.RgbResolution640x480Fps30);
                k.DepthStream.Enable(DepthImageFormat.Resolution320x240Fps30);
                k.ColorFrameReady+=ColorReady;k.DepthFrameReady+=DepthReady;k.Start();
                systemState.Text="●  KINECT ONLINE / AUTO TABLE SCAN";systemState.ForeColor=Color.Lime; StartCalibration();
            }
            catch(Exception ex){systemState.Text="●  SENSOR ERROR";systemState.ForeColor=Color.Red;status.Text=ex.Message;}
        }
        void Stop()
        {
            ReleaseMouse();
            if(k!=null){k.ColorFrameReady-=ColorReady;k.DepthFrameReady-=DepthReady;if(k.IsRunning)k.Stop();}
            if(surface!=null&&!surface.IsDisposed)surface.Close();
        }

        Point TransformPoint(int x,int y,int w,int h)
        {
            int xx=x,yy=y;
            if(mirrorXMode)xx=w-1-xx;
            if(mirrorYMode)yy=h-1-yy;
            if(rotationMode==1){xx=w-1-xx;yy=h-1-yy;}
            return new Point(xx,yy);
        }

        void ColorReady(object sender,ColorImageFrameReadyEventArgs e)
        {
            using(ColorImageFrame f=e.OpenColorImageFrame())
            {
                if(f==null)return;f.CopyPixelDataTo(colorRaw);colorFrames++;
                for(int y=0;y<CH;y++)for(int x=0;x<CW;x++)
                {
                    Point q=TransformPoint(x,y,CW,CH);
                    int si=(q.Y*CW+q.X)*4;int di=(y*CW+x)*4;
                    colorDisplay[di]=colorRaw[si];colorDisplay[di+1]=colorRaw[si+1];colorDisplay[di+2]=colorRaw[si+2];colorDisplay[di+3]=255;
                }
                QueuePreview(true,colorDisplay);
            }
            TickFps();
        }

        void DepthReady(object sender,DepthImageFrameReadyEventArgs e)
        {
            using(DepthImageFrame f=e.OpenDepthImageFrame())
            {
                if(f==null)return;f.CopyPixelDataTo(depthRaw);depthFrames++;
                int valid=0,min=99999,max=0,stablePixels=0;
                int contactThreshold=contactThresholdMm;
                Array.Clear(handMask,0,handMask.Length);

                for(int y=0;y<DH;y++)for(int x=0;x<DW;x++)
                {
                    Point q=TransformPoint(x,y,DW,DH);
                    int i=y*DW+x;int si=q.Y*DW+q.X;
                    int mm=depthRaw[si]>>DepthImageFrame.PlayerIndexBitmaskWidth;

                    if(mm>0)
                    {
                        valid++;if(mm<min)min=mm;if(mm>max)max=mm;
                        if(calLeft>0){calSum[i]+=(uint)mm;calCount[i]++;}
                        if(validPersistence[i]<10)validPersistence[i]++;
                        if(depthFiltered[i]<=0)depthFiltered[i]=mm;else depthFiltered[i]=depthFiltered[i]*0.70f+mm*0.30f;
                    }
                    else
                    {
                        if(validPersistence[i]>0)validPersistence[i]--;
                    }

                    int filtered=(int)depthFiltered[i];
                    int delta=(tableReady&&table[i]>0&&validPersistence[i]>=3&&filtered>0)?table[i]-filtered:0;
                    if(tableReady&&Math.Abs(delta)<=10)stablePixels++;

                    bool roi=touchArea.Count<3||PointInPolygon(touchArea,x/(float)DW,y/(float)DH);
                    bool excluded=false;
                    for(int z=0;z<exclusions.Count;z++)if(PointInPolygon(exclusions[z],x/(float)DW,y/(float)DH)){excluded=true;break;}

                    // V2.3: create a real foreground/hand mask. Never select an isolated "best pixel".
                    // Invalid/noisy table pixels and borders cannot become a hand.
                    if(tableReady && table[i]>0 && validPersistence[i]>=3 && roi && !excluded &&
                       x>8 && x<DW-9 && y>8 && y<DH-9 &&
                       delta>=HAND_MIN_MM && delta<=HAND_MAX_MM)
                    {
                        handMask[i]=1;
                    }

                    byte v=0;
                    if(filtered>0){int g=(filtered-650)*255/900;g=Math.Max(0,Math.Min(255,g));v=(byte)(255-g);}
                    if(!roi||excluded)v=(byte)(v/5);
                    int p=i*4;depthDisplay[p]=v;depthDisplay[p+1]=v;depthDisplay[p+2]=v;depthDisplay[p+3]=255;
                }

                if(calLeft>0)
                {
                    calLeft--;
                    if(calLeft==0)
                    {
                        int good=0;
                        for(int i=0;i<table.Length;i++)
                        {
                            if(calCount[i]>=CAL_FRAMES*2/3){table[i]=(ushort)(calSum[i]/calCount[i]);good++;}
                            else table[i]=0;
                        }
                        tableReady=good>DW*DH/3;
                    }
                }

                HandDetection[] hands=FindHandsAndContacts(contactThreshold);
                for(int hi=0;hi<hands.Length;hi++)DrawHandMarker(hands[hi],hi);
                if(projectorCalibrationActive)ProcessCalibrationTouch(hands);
                else ProcessInteraction(hands,contactThreshold);
                DrawOverlay(touchArea,Cyan);
                for(int z=0;z<exclusions.Count;z++)DrawOverlay(exclusions[z],Color.Red);
                DrawOverlay(drawing,editMode==EditMode.Exclusion?Color.Red:Color.Yellow);
                QueuePreview(false,depthDisplay);
                if(traceForm!=null && !traceForm.IsDisposed)traceEngine.Update(depthFiltered,table,tableReady);

                double rawPct=100.0*valid/(DW*DH);
                double stablePct=100.0*stablePixels/(DW*DH);
                SetStatusText(
                    "KINECT          ONLINE\n"+
                    "RGB FPS         "+colorFps.ToString("0.0")+"\n"+
                    "DEPTH FPS       "+depthFps.ToString("0.0")+"\n"+
                    "RAW VALID       "+rawPct.ToString("0.0")+"%\n"+
                    "TABLE STABLE    "+stablePct.ToString("0.0")+"%\n"+
                    "MIN/MAX         "+(min==99999?0:min)+" / "+max+" mm\n"+
                    "TABLE MAP       "+(calLeft>0?("SCAN "+(100-calLeft*100/CAL_FRAMES)+"%"):(tableReady?"READY":"NOT READY"))+"\n"+
                    "SPATIAL AREA    "+(projectorCalibrationReady?"CALIBRATED":"NOT SET")+"\n"+
                    "CONTROL         NO-CLICK / XYZ GESTURES");
            }
            TickFps();
        }

        HandDetection[] FindHandsAndContacts(int touchThreshold)
        {
            Array.Clear(visited,0,visited.Length);
            List<HandDetection> found=new List<HandDetection>();
            for(int start=0;start<handMask.Length;start++)
            {
                if(handMask[start]==0||visited[start]!=0)continue;
                int head=0,tail=0;queue[tail++]=start;visited[start]=1;
                int count=0,minX=DW,maxX=0,minY=DH,maxY=0;long sx=0,sy=0,sumDelta=0;int maxDelta=0;
                int contactX=-1,contactY=-1,contactDelta=9999,contactSupport=0;
                while(head<tail)
                {
                    int idx=queue[head++],y=idx/DW,x=idx-y*DW;count++;sx+=x;sy+=y;
                    int hd=(table[idx]>0&&depthFiltered[idx]>0)?table[idx]-(int)depthFiltered[idx]:0;
                    if(hd>0){sumDelta+=hd;if(hd>maxDelta)maxDelta=hd;}
                    if(x<minX)minX=x;if(x>maxX)maxX=x;if(y<minY)minY=y;if(y>maxY)maxY=y;
                    for(int oy=-2;oy<=2;oy++)for(int ox=-2;ox<=2;ox++)
                    {
                        int xx=x+ox,yy=y+oy;if(xx<1||xx>=DW-1||yy<1||yy>=DH-1)continue;
                        int ni=yy*DW+xx;if(table[ni]==0||validPersistence[ni]<3||depthFiltered[ni]<=0)continue;
                        int d=table[ni]-(int)depthFiltered[ni];
                        if(d>=2&&d<=touchThreshold)
                        {
                            int support=ContactSupport(xx,yy,touchThreshold);
                            if(support>contactSupport||(support==contactSupport&&d<contactDelta))
                            {contactSupport=support;contactDelta=d;contactX=xx;contactY=yy;}
                        }
                    }
                    int n;
                    if(x>0){n=idx-1;if(handMask[n]!=0&&visited[n]==0){visited[n]=1;queue[tail++]=n;}}
                    if(x<DW-1){n=idx+1;if(handMask[n]!=0&&visited[n]==0){visited[n]=1;queue[tail++]=n;}}
                    if(y>0){n=idx-DW;if(handMask[n]!=0&&visited[n]==0){visited[n]=1;queue[tail++]=n;}}
                    if(y<DH-1){n=idx+DW;if(handMask[n]!=0&&visited[n]==0){visited[n]=1;queue[tail++]=n;}}
                }
                if(count<HAND_MIN_PIXELS)continue;
                int width=maxX-minX+1,height=maxY-minY+1;if(width<5||height<5)continue;
                HandDetection h=new HandDetection();
                h.Found=true;h.CenterX=(int)(sx/count);h.CenterY=(int)(sy/count);
                h.MinX=minX;h.MaxX=maxX;h.MinY=minY;h.MaxY=maxY;h.Pixels=count;
                h.ContactX=contactX>=0?contactX:h.CenterX;h.ContactY=contactY>=0?contactY:h.CenterY;
                h.ContactDelta=contactDelta==9999?999:contactDelta;h.ContactSupport=contactSupport;h.HeightMm=(int)(sumDelta/Math.Max(1,count));h.MaxHeightMm=maxDelta;
                h.Touching=contactX>=0&&contactSupport>=7;found.Add(h);
            }
            found.Sort((a,b)=>b.Pixels.CompareTo(a.Pixels));
            if(found.Count>2)found.RemoveRange(2,found.Count-2);
            return found.ToArray();
        }

        int ContactSupport(int x,int y,int thresholdMm)
        {
            int support=0;
            for(int oy=-2;oy<=2;oy++)for(int ox=-2;ox<=2;ox++)
            {
                int xx=x+ox,yy=y+oy;
                if(xx<0||xx>=DW||yy<0||yy>=DH)continue;
                int i=yy*DW+xx;
                if(table[i]==0||validPersistence[i]<3||depthFiltered[i]<=0)continue;
                int d=table[i]-(int)depthFiltered[i];
                if(d>=2&&d<=thresholdMm)support++;
            }
            return support;
        }

        void DrawHandMarker(HandDetection h,int handIndex)
        {
            // Hand 1 blue, Hand 2 magenta. Contact cross is handled by interaction state.
            Color hc=handIndex==0?Color.DodgerBlue:Color.Magenta;
            for(int x=h.MinX;x<=h.MaxX;x++){PutPixel(x,h.MinY,hc);PutPixel(x,h.MaxY,hc);}
            for(int y=h.MinY;y<=h.MaxY;y++){PutPixel(h.MinX,y,hc);PutPixel(h.MaxX,y,hc);}
        }

        void ProcessInteraction(HandDetection[] hands,int thresholdMm)
        {
            // V3.2: no click/touch semantics. Kinect is a spatial controller.
            // Calibration may still use the legacy contact detector, but normal application control never clicks.
            if(hands.Length==0)
            {
                EndSpatialGesture(); gestureActive=false; spatialHandActive=false; return;
            }

            // Ignore hands that are too close to the calibrated table or implausibly high.
            List<HandDetection> active=new List<HandDetection>();
            for(int i=0;i<hands.Length;i++)
                if(hands[i].HeightMm>=SPATIAL_MIN_HEIGHT_MM && hands[i].HeightMm<=SPATIAL_MAX_HEIGHT_MM)
                    active.Add(hands[i]);

            if(active.Count==0){EndSpatialGesture();gestureActive=false;spatialHandActive=false;return;}

            // TWO HANDS: distance = zoom, common translation = pan, twist = orbit/rotation.
            if(active.Count>=2)
            {
                HandDetection a=active[0],b=active[1];
                double dx=b.CenterX-a.CenterX,dy=b.CenterY-a.CenterY;
                double dist=Math.Sqrt(dx*dx+dy*dy);
                double angle=Math.Atan2(dy,dx);
                PointF center=new PointF((a.CenterX+b.CenterX)/2f,(a.CenterY+b.CenterY)/2f);

                if(gestureActive)
                {
                    double dd=dist-lastTwoHandDistance;
                    double da=NormalizeAngle(angle-lastTwoHandAngle);
                    double dcx=center.X-lastTwoHandCenter.X,dcy=center.Y-lastTwoHandCenter.Y;

                    // Pinch/spread has priority and is accumulated to suppress Kinect jitter.
                    if(Math.Abs(dd)>=ZOOM_DEADZONE_PX)zoomAccumulator+=dd;
                    while(Math.Abs(zoomAccumulator)>=ZOOM_STEP_PX)
                    {
                        InjectWheel(zoomAccumulator>0?120:-120);
                        zoomAccumulator+=zoomAccumulator>0?-ZOOM_STEP_PX:ZOOM_STEP_PX;
                    }

                    // V4: two hands are reserved for pinch/spread zoom only. Orbit is one-hand only.
                }
                lastTwoHandDistance=dist;lastTwoHandAngle=angle;lastTwoHandCenter=center;
                gestureActive=true;spatialHandActive=false;
                DrawCross(a.CenterX,a.CenterY,Color.DeepSkyBlue);
                DrawCross(b.CenterX,b.CenterY,Color.Magenta);
                return;
            }

            // ONE HAND: free-air orbit. No touch and no click.
            HandDetection h=active[0];
            PointF hp=new PointF(h.CenterX,h.CenterY);
            if(!spatialHandActive)
            {
                lastSpatialHand=hp;spatialHandActive=true;gestureActive=false;
                BeginSpatialDrag(hp,MouseAction.Rotate);
            }
            else
            {
                float dx=hp.X-lastSpatialHand.X,dy=hp.Y-lastSpatialHand.Y;
                if(Math.Abs(dx)>1.3f || Math.Abs(dy)>1.3f)
                    InjectSpatialDrag(hp,MouseAction.Rotate,dx,dy);
                lastSpatialHand=hp;
            }
            DrawCross(h.CenterX,h.CenterY,Color.DeepSkyBlue);
        }

        void EndSpatialGesture()
        {
            ReleaseMouse();zoomAccumulator=0;rotateAccumulator=0;
        }

        bool IsSlicerProfile()
        {
            return appProfile==AppProfile.OrcaSlicer || appProfile==AppProfile.BambuStudio;
        }

        uint DragDownFlag(MouseAction action)
        {
            if(action==MouseAction.Pan)
            {
                // Slicer pan: middle mouse. Tinkercad keeps right-drag behavior from the earlier profile.
                return appProfile==AppProfile.Tinkercad ? 0x0008u : 0x0020u;
            }
            // Orbit: Orca/Bambu/Tinkercad use right-button drag; Fusion/Windows keep middle drag.
            if(appProfile==AppProfile.Tinkercad || IsSlicerProfile())return 0x0008u;
            return 0x0020u;
        }

        void BeginSpatialDrag(PointF p,MouseAction action)
        {
            if(!inputEnabled)return;
            if(!mouseDown){mouse_event(DragDownFlag(action),0,0,0,UIntPtr.Zero);mouseDown=true;}
        }

        void InjectSpatialDrag(PointF p,MouseAction action,float dx,float dy)
        {
            if(!inputEnabled)return;
            if(!mouseDown)BeginSpatialDrag(p,action);
            // Relative control: the cursor never jumps to the projector calibration point.
            // Kinect pixels become mouse deltas, which feels like a conventional 3D orbit controller.
            Point cur; if(!GetCursorPos(out cur))return;
            const float gain=2.35f;
            int mx=Math.Abs(dx)<0.9f?0:(int)Math.Round(dx*gain);
            int my=Math.Abs(dy)<0.9f?0:(int)Math.Round(dy*gain);
            if(mx!=0||my!=0)SetCursorPos(cur.X+mx,cur.Y+my);
        }

        double NormalizeAngle(double a){while(a>Math.PI)a-=Math.PI*2;while(a<-Math.PI)a+=Math.PI*2;return a;}

        void InjectWheel(int delta)
        {
            if(!inputEnabled)return;
            mouse_event(0x0800u,0,0,unchecked((uint)delta),UIntPtr.Zero);
        }

        void InjectRelativeDrag(PointF p,MouseAction action)
        {
            if(!inputEnabled||!surfaceLocked)return;
            PointF mp=MapDepthNormalized(p);
            int sx=surfaceX+(int)(mp.X*surfaceW),sy=surfaceY+(int)(mp.Y*surfaceH);
            SetCursorPos(sx,sy);
            // Legacy helper retained for compatibility; V3.2 uses spatial drag helpers.
            uint down=0u;
            if(action==MouseAction.Rotate)
            {
                if(appProfile==AppProfile.Tinkercad){down=0x0008u;} // right mouse
                else {down=0x0004u;} // middle-ish fallback, released safely below
            }
            else {down=0x0008u;}
            if(!mouseDown){mouse_event(down,0,0,0,UIntPtr.Zero);mouseDown=true;}
        }

        void ProcessContact(int x,int y,int delta,int thresholdMm)
        {
            if(delta<=thresholdMm)touchStable++;else touchStable=0;
            releaseStable=0;
            PointF now=new PointF(x,y);
            if(!haveSmooth){smoothPoint=now;haveSmooth=true;}
            else{smoothPoint=new PointF(smoothPoint.X*0.72f+now.X*0.28f,smoothPoint.Y*0.72f+now.Y*0.28f);}
            DrawCross((int)smoothPoint.X,(int)smoothPoint.Y,touchStable>=TOUCH_CONFIRM_FRAMES?Color.Lime:Cyan);
            if(inputEnabled&&surfaceLocked&&projectorCalibrationReady)
            {
                int rx=surfaceX,ry=surfaceY,rw=surfaceW,rh=surfaceH;
                if(rw>0&&rh>0)
                {
                    int sx=rx+(int)(smoothPoint.X/(DW-1f)*rw);
                    int sy=ry+(int)(smoothPoint.Y/(DH-1f)*rh);
                    SetCursorPos(sx,sy);
                    if(touchStable>=TOUCH_CONFIRM_FRAMES&&!mouseDown)
                    {
                        uint down=LEFTDOWN;
                        if(interactionMode==InteractionMode.Rotate)down=(appProfile==AppProfile.Tinkercad?0x0008u:0x0004u);
                        else if(interactionMode==InteractionMode.Pan)down=0x0008u;
                        else if(interactionMode==InteractionMode.Zoom){InjectWheel(-120);return;}
                        mouse_event(down,0,0,0,UIntPtr.Zero);mouseDown=true;
                    }
                }
            }
        }
        void ProcessHover(int x,int y)
        {
            touchStable=0;releaseStable++;
            if(releaseStable>=RELEASE_CONFIRM_FRAMES)ReleaseMouse();
            PointF now=new PointF(x,y);
            if(!haveSmooth){smoothPoint=now;haveSmooth=true;}
            else smoothPoint=new PointF(smoothPoint.X*0.78f+now.X*0.22f,smoothPoint.Y*0.78f+now.Y*0.22f);
            DrawCross((int)smoothPoint.X,(int)smoothPoint.Y,Color.Orange);
        }

        void ProcessNoContact(){touchStable=0;releaseStable++;if(releaseStable>=RELEASE_CONFIRM_FRAMES){ReleaseMouse();haveSmooth=false;}}
        void ReleaseMouse()
        {
            if(mouseDown)
            {
                mouse_event(LEFTUP,0,0,0,UIntPtr.Zero);
                mouse_event(0x0010u,0,0,0,UIntPtr.Zero); // right up
                mouse_event(0x0040u,0,0,0,UIntPtr.Zero); // middle up
                mouseDown=false;
            }
        }

        void StartCalibration()
        {
            Array.Clear(calSum,0,calSum.Length);Array.Clear(calCount,0,calCount.Length);Array.Clear(table,0,table.Length);
            Array.Clear(depthFiltered,0,depthFiltered.Length);Array.Clear(validPersistence,0,validPersistence.Length);
            calLeft=CAL_FRAMES;tableReady=false;ReleaseMouse();
        }

        void ShowProjectorSurface()
        {
            if(surface==null||surface.IsDisposed)
            {
                surface=new ProjectorSurfaceForm();
                Screen[] screens=Screen.AllScreens;
                Rectangle b=screens.Length>1?screens[1].WorkingArea:screens[0].WorkingArea;
                int w=Math.Min(820,b.Width-40),h=Math.Min(620,b.Height-40);
                surface.Bounds=new Rectangle(b.Left+20,b.Top+20,w,h);
                surface.SurfaceChanged+=(sender,args)=>UpdateSurfaceInfo();
            }
            surface.Show();surface.BringToFront();UpdateSurfaceInfo();
        }
        void ToggleSurfaceLock()
        {
            ShowProjectorSurface();surfaceLocked=!surfaceLocked;surface.SetLocked(surfaceLocked);
            lockSurface.Text=surfaceLocked?"UNLOCK SURFACE":"LOCK SURFACE";UpdateSurfaceInfo();
        }
        void UpdateSurfaceInfo()
        {
            if(surface==null||surface.IsDisposed){surfaceInfo.Text="SURFACE: NOT SHOWN";return;}
            Rectangle r=surface.Bounds;
            surfaceX=r.X;surfaceY=r.Y;surfaceW=r.Width;surfaceH=r.Height;
            surfaceInfo.Text="X "+r.X+"   Y "+r.Y+"\nW "+r.Width+"   H "+r.Height+"\nSTATUS  "+(surfaceLocked?"LOCKED":"EDITABLE");
        }

        void BeginArea(EditMode mode){drawing.Clear();editMode=mode;}
        void DepthMouseClick(object sender,MouseEventArgs e)
        {
            if(editMode==EditMode.None)return;
            if(e.Button==MouseButtons.Right)
            {
                if(drawing.Count>=3)
                {
                    if(editMode==EditMode.TouchArea){touchArea.Clear();touchArea.AddRange(drawing);}
                    else exclusions.Add(new List<PointF>(drawing));
                }
                drawing.Clear();editMode=EditMode.None;return;
            }
            if(e.Button!=MouseButtons.Left)return;
            Rectangle imageRect=ZoomRect(dep,DW,DH);
            if(!imageRect.Contains(e.Location))return;
            float nx=(e.X-imageRect.Left)/(float)imageRect.Width;
            float ny=(e.Y-imageRect.Top)/(float)imageRect.Height;
            drawing.Add(new PointF(nx,ny));
        }
        Rectangle ZoomRect(PictureBox pb,int iw,int ih)
        {
            float scale=Math.Min(pb.ClientSize.Width/(float)iw,pb.ClientSize.Height/(float)ih);
            int w=(int)(iw*scale),h=(int)(ih*scale);
            return new Rectangle((pb.ClientSize.Width-w)/2,(pb.ClientSize.Height-h)/2,w,h);
        }
        bool PointInPolygon(List<PointF> poly,float x,float y)
        {
            if(poly.Count<3)return false;bool inside=false;
            for(int i=0,j=poly.Count-1;i<poly.Count;j=i++)
            {
                PointF a=poly[i],b=poly[j];
                if(((a.Y>y)!=(b.Y>y))&&(x<(b.X-a.X)*(y-a.Y)/(b.Y-a.Y)+a.X))inside=!inside;
            }
            return inside;
        }

        void DrawOverlay(List<PointF> poly,Color c)
        {
            if(poly.Count<2)return;
            for(int i=0;i<poly.Count-1;i++)DrawLine((int)(poly[i].X*DW),(int)(poly[i].Y*DH),(int)(poly[i+1].X*DW),(int)(poly[i+1].Y*DH),c);
            if(poly.Count>=3)DrawLine((int)(poly[poly.Count-1].X*DW),(int)(poly[poly.Count-1].Y*DH),(int)(poly[0].X*DW),(int)(poly[0].Y*DH),c);
        }
        void DrawCross(int x,int y,Color c){for(int d=-6;d<=6;d++){PutPixel(x+d,y,c);PutPixel(x,y+d,c);}}
        void DrawLine(int x0,int y0,int x1,int y1,Color c)
        {
            int dx=Math.Abs(x1-x0),sx=x0<x1?1:-1,dy=-Math.Abs(y1-y0),sy=y0<y1?1:-1,err=dx+dy;
            while(true){PutPixel(x0,y0,c);if(x0==x1&&y0==y1)break;int e2=2*err;if(e2>=dy){err+=dy;x0+=sx;}if(e2<=dx){err+=dx;y0+=sy;}}
        }
        void PutPixel(int x,int y,Color c)
        {
            if(x<0||x>=DW||y<0||y>=DH)return;int p=(y*DW+x)*4;
            depthDisplay[p]=c.B;depthDisplay[p+1]=c.G;depthDisplay[p+2]=c.R;depthDisplay[p+3]=255;
        }

        void OpenTrace()
        {
            if(traceForm==null||traceForm.IsDisposed)traceForm=new VectorTraceForm(traceEngine);
            traceForm.Show(this);traceForm.BringToFront();
        }
        void QueuePreview(bool isRgb,byte[] pixels)
        {
            // Latest-frame-only buffer: the Kinect callback never enqueues UI delegates.
            lock(previewLock)
            {
                if(isRgb)pendingRgb=(byte[])pixels.Clone();
                else pendingDepth=(byte[])pixels.Clone();
            }
        }
        void FlushPreviews()
        {
            byte[] c,d;string st;
            lock(previewLock)
            {
                c=pendingRgb;d=pendingDepth;st=pendingStatusText;
                pendingRgb=null;pendingDepth=null;pendingStatusText=null;
            }
            if(c!=null)SetImage(rgb,MakeBitmap(c,CW,CH));
            if(d!=null)SetImage(dep,MakeBitmap(d,DW,DH));
            if(st!=null&&!status.IsDisposed)status.Text=st;
        }
        void SetStatusText(string value)
        {
            lock(previewLock)pendingStatusText=value;
        }

        void TickFps()
        {
            double sec=(DateTime.Now-fpsTime).TotalSeconds;
            if(sec>=1){depthFps=depthFrames/sec;colorFps=colorFrames/sec;depthFrames=0;colorFrames=0;fpsTime=DateTime.Now;}
        }
        Bitmap MakeBitmap(byte[] pixels,int w,int h)
        {
            Bitmap b=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            BitmapData d=b.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels,0,d.Scan0,pixels.Length);b.UnlockBits(d);return b;
        }
        void SetImage(PictureBox box,Bitmap bitmap)
        {
            if(box.InvokeRequired){box.BeginInvoke((Action)(()=>SetImage(box,bitmap)));return;}
            Image old=box.Image;box.Image=bitmap;if(old!=null)old.Dispose();
        }
    }

    struct HandDetection
    {
        public bool Found,Touching;
        public int CenterX,CenterY,MinX,MaxX,MinY,MaxY;
        public int ContactX,ContactY,ContactDelta,Pixels,ContactSupport,HeightMm,MaxHeightMm;
    }

    enum InteractionMode { Spatial, Rotate, Pan, Zoom }
    enum AppProfile { Windows, Tinkercad, Fusion360, OrcaSlicer, BambuStudio }
    enum MouseAction { Rotate, Pan }
    enum EditMode { None, TouchArea, Exclusion }
    sealed class IxButton : Button
    {
        public IxButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;BackColor=Color.FromArgb(16,29,39);ForeColor=Color.White;Cursor=Cursors.Hand;}
        protected override void OnResize(EventArgs e){base.OnResize(e);UpdateRegion();}
        void UpdateRegion()
        {
            int c=Math.Min(10,Math.Max(4,Height/4));
            var gp=new System.Drawing.Drawing2D.GraphicsPath();
            gp.AddPolygon(new[]{new Point(c,0),new Point(Width-1,0),new Point(Width-1,Height-c-1),new Point(Width-c-1,Height-1),new Point(0,Height-1),new Point(0,c)});
            Region=new Region(gp);gp.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int c=Math.Min(10,Math.Max(4,Height/4));
            Point[] pts={new Point(c,0),new Point(Width-1,0),new Point(Width-1,Height-c-1),new Point(Width-c-1,Height-1),new Point(0,Height-1),new Point(0,c)};
            using(var br=new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,Color.FromArgb(27,49,63),Color.FromArgb(8,19,28),90f))e.Graphics.FillPolygon(br,pts);
            using(var hi=new Pen(Color.FromArgb(70,240,255),1))e.Graphics.DrawLines(hi,new[]{pts[0],pts[1],pts[2]});
            using(var lo=new Pen(Color.FromArgb(0,105,145),2))e.Graphics.DrawPolygon(lo,pts);
            if(Focused)using(var glow=new Pen(Color.FromArgb(0,225,255),2))e.Graphics.DrawPolygon(glow,pts);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }

}
