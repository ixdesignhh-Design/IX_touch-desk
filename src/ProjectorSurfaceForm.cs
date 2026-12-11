using System;
using System.Drawing;
using System.Windows.Forms;

namespace IXTouchDesk
{
    public sealed class ProjectorSurfaceForm : Form
    {
        public event EventHandler SurfaceChanged;
        bool locked=false,calibrating=false,calibrationOk=false;
        int calIndex=0;
        readonly Timer pulse=new Timer();
        float phase=0;

        public ProjectorSurfaceForm()
        {
            Text="IX AI Software — Spatial Calibration V4.0";
            BackColor=Color.FromArgb(7,12,18);ForeColor=Color.White;
            FormBorderStyle=FormBorderStyle.Sizable;StartPosition=FormStartPosition.Manual;
            Width=820;Height=620;DoubleBuffered=true;MinimumSize=new Size(480,360);
            pulse.Interval=35;pulse.Tick+=(s,e)=>{phase+=.12f;Invalidate();};
            Resize+=(s,e)=>{Invalidate();RaiseSurfaceChanged();};
            Move+=(s,e)=>RaiseSurfaceChanged();
            Shown+=(s,e)=>RaiseSurfaceChanged();
        }
        void RaiseSurfaceChanged()
        {
            var handler=SurfaceChanged;
            if(handler!=null)handler(this,EventArgs.Empty);
        }
        public bool Locked { get { return locked; } }
        public void SetLocked(bool value)
        {
            locked=value;
            FormBorderStyle=value?FormBorderStyle.FixedSingle:FormBorderStyle.Sizable;
            MaximizeBox=!value;Invalidate();RaiseSurfaceChanged();
        }
        public void BeginCalibration(){calibrating=true;calibrationOk=false;calIndex=0;pulse.Start();Invalidate();}
        public void SetCalibrationPoint(int index){calIndex=Math.Max(0,Math.Min(3,index));Invalidate();}
        public void EndCalibration(bool ok){calibrating=false;calibrationOk=ok;pulse.Stop();Invalidate();}

        PointF CalPoint(int i)
        {
            float mx=ClientSize.Width*.10f,my=ClientSize.Height*.12f;
            // Safety order keeps the active target away from the entering hand:
            // right-bottom -> right-top -> left-top -> left-bottom.
            if(i==0)return new PointF(ClientSize.Width-mx,ClientSize.Height-my);
            if(i==1)return new PointF(ClientSize.Width-mx,my);
            if(i==2)return new PointF(mx,my);
            return new PointF(mx,ClientSize.Height-my);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var border=new Pen(Color.FromArgb(0,210,245),3))g.DrawRectangle(border,2,2,ClientSize.Width-5,ClientSize.Height-5);
            using(var f=new Font("Segoe UI",11,FontStyle.Bold))
            using(var b=new SolidBrush(Color.FromArgb(0,210,245)))g.DrawString("IX AI SOFTWARE  /  SPATIAL WORKSPACE",f,b,22,18);

            if(calibrating)
            {
                using(var f=new Font("Segoe UI",15,FontStyle.Bold))
                using(var b=new SolidBrush(Color.White))
                    g.DrawString("PROJECTOR CALIBRATION  "+(calIndex+1)+"/4",f,b,22,55);
                using(var f2=new Font("Segoe UI",9))
                using(var b2=new SolidBrush(Color.FromArgb(155,180,190)))
                    g.DrawString("Umieść dłoń NAD świecącym punktem i przytrzymaj. Bez dotykania blatu.",f2,b2,24,88);

                for(int i=0;i<4;i++)
                {
                    PointF p=CalPoint(i);
                    if(i<calIndex)
                    {
                        using(var br=new SolidBrush(Color.FromArgb(35,180,110)))g.FillEllipse(br,p.X-11,p.Y-11,22,22);
                    }
                    else if(i==calIndex)
                    {
                        float r=24f+(float)Math.Sin(phase)*5f;
                        using(var pen=new Pen(Color.FromArgb(0,230,255),4))g.DrawEllipse(pen,p.X-r,p.Y-r,r*2,r*2);
                        using(var br=new SolidBrush(Color.White))g.FillEllipse(br,p.X-8,p.Y-8,16,16);
                    }
                    else
                    {
                        using(var pen=new Pen(Color.FromArgb(70,90,105),2))g.DrawEllipse(pen,p.X-9,p.Y-9,18,18);
                    }
                }
            }
            else if(calibrationOk)
            {
                using(var f=new Font("Segoe UI",13,FontStyle.Bold))
                using(var b=new SolidBrush(Color.FromArgb(60,220,135)))g.DrawString("PROJECTOR CALIBRATED  ✓",f,b,22,58);
                DrawHud(g);
            }
            else DrawHud(g);
        }
        void DrawHud(Graphics g)
        {
            string[] modes={"SPATIAL","1 HAND ORBIT","2 HAND ZOOM","2 HAND PAN","TWIST ROTATE","NO CLICK"};
            int gap=8,x=22,y=ClientSize.Height-64,h=38;
            int w=Math.Max(64,(ClientSize.Width-44-gap*(modes.Length-1))/modes.Length);
            using(var f=new Font("Segoe UI",8,FontStyle.Bold))
            for(int i=0;i<modes.Length;i++)
            {
                var r=new Rectangle(x+i*(w+gap),y,w,h);
                using(var br=new SolidBrush(Color.FromArgb(18,32,42)))g.FillRectangle(br,r);
                using(var pen=new Pen(Color.FromArgb(0,150,190),1))g.DrawRectangle(pen,r);
                var sf=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
                using(var b=new SolidBrush(Color.White))g.DrawString(modes[i],f,b,r,sf);
            }
        }
    }
}