using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace IXTouchDesk
{
    // Segment objects above the calibrated empty table; do not use the hand mask.
    sealed class VectorTraceEngine
    {
        readonly int w,h;
        readonly object gate=new object();
        readonly byte[] foreground;
        bool ready;
        public VectorTraceEngine(int width,int height){w=width;h=height;foreground=new byte[w*h];}
        public void Update(float[] depth,ushort[] table,bool calibrated)
        {
            lock(gate)
            {
                ready=calibrated;
                if(!ready)return;
                for(int i=0;i<foreground.Length;i++)
                {
                    int delta=table[i]-(int)depth[i];
                    foreground[i]=(byte)(table[i]>0 && depth[i]>0 && delta>=20 && delta<=350?1:0);
                }
            }
        }
        public PointF[] GetLargestOutline()
        {
            lock(gate)
            {
                if(!ready)return new PointF[0];
                byte[] seen=new byte[w*h];int[] queue=new int[w*h];
                List<PointF> best=new List<PointF>();int bestCount=0;
                for(int i=0;i<foreground.Length;i++)
                {
                    if(foreground[i]==0||seen[i]!=0)continue;
                    int head=0,tail=1;queue[0]=i;seen[i]=1;
                    List<PointF> boundary=new List<PointF>();
                    while(head<tail)
                    {
                        int at=queue[head++],x=at%w,y=at/w;
                        bool edge=x==0||x==w-1||y==0||y==h-1;
                        int[] ns={at-1,at+1,at-w,at+w};
                        for(int j=0;j<4;j++)
                        {
                            int xx=x+(j==0?-1:j==1?1:0),yy=y+(j==2?-1:j==3?1:0);
                            if(xx<0||xx>=w||yy<0||yy>=h){edge=true;continue;}
                            int n=ns[j];
                            if(foreground[n]==0){edge=true;continue;}
                            if(seen[n]==0){seen[n]=1;queue[tail++]=n;}
                        }
                        if(edge)boundary.Add(new PointF(x,y));
                    }
                    if(tail>bestCount && tail>=80 && boundary.Count>5){bestCount=tail;best=boundary;}
                }
                // Convex hull is intentionally conservative: it does not invent small holes.
                if(best.Count<3)return new PointF[0];
                best.Sort((a,b)=>a.X==b.X?a.Y.CompareTo(b.Y):a.X.CompareTo(b.X));
                List<PointF> hull=new List<PointF>();
                foreach(PointF p in best){while(hull.Count>=2 && Cross(hull[hull.Count-2],hull[hull.Count-1],p)<=0)hull.RemoveAt(hull.Count-1);hull.Add(p);}
                int lower=hull.Count;
                for(int j=best.Count-2;j>=0;j--){PointF p=best[j];while(hull.Count>lower && Cross(hull[hull.Count-2],hull[hull.Count-1],p)<=0)hull.RemoveAt(hull.Count-1);hull.Add(p);}
                if(hull.Count>1)hull.RemoveAt(hull.Count-1);
                return hull.ToArray();
            }
        }
        static float Cross(PointF a,PointF b,PointF c){return (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);}
    }
    sealed class VectorTraceForm:Form
    {
        readonly VectorTraceEngine engine;
        readonly Panel preview=new Panel();
        readonly Label result=new Label();
        readonly NumericUpDown mmPerPixel=new NumericUpDown();
        readonly Timer refresh=new Timer();
        PointF[] outline=new PointF[0];
        public VectorTraceForm(VectorTraceEngine engine)
        {
            this.engine=engine;
            Text="IX VECTOR TRACE PRO / V4.5";Size=new Size(860,720);MinimumSize=new Size(600,520);
            BackColor=Color.FromArgb(7,13,23);ForeColor=Color.FromArgb(105,230,244);
            Font=new Font("Segoe UI",10);
            Label title=new Label{Text="IX / VECTOR TRACE PRO",Font=new Font("Segoe UI",18,FontStyle.Bold),Dock=DockStyle.Top,Height=55};Controls.Add(title);
            FlowLayoutPanel controls=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=115,AutoScroll=true};Controls.Add(controls);
            controls.Controls.Add(new Label{Text="Scale (mm / depth pixel):",AutoSize=true,Margin=new Padding(8,12,4,4)});
            mmPerPixel.DecimalPlaces=3;mmPerPixel.Minimum=.001m;mmPerPixel.Maximum=100;mmPerPixel.Increment=.025m;mmPerPixel.Value=2;mmPerPixel.Width=85;
            controls.Controls.Add(mmPerPixel);
            Button capture=new Button{Text="CAPTURE CONTOUR",Width=165,Height=36};capture.Click+=(s,e)=>Capture();controls.Controls.Add(capture);
            Button save=new Button{Text="EXPORT SVG",Width=130,Height=36};save.Click+=(s,e)=>Export();controls.Controls.Add(save);
            result.Text="Calibrate empty tabletop first. Set mm/pixel using a known-size reference.";
            result.AutoSize=false;result.Width=780;result.Height=55;controls.Controls.Add(result);
            preview.Dock=DockStyle.Fill;preview.BackColor=Color.FromArgb(12,28,40);preview.Paint+=PaintPreview;Controls.Add(preview);preview.BringToFront();
            refresh.Interval=250;refresh.Tick+=(s,e)=>preview.Invalidate();refresh.Start();FormClosed+=(s,e)=>refresh.Stop();
        }
        void Capture()
        {
            outline=engine.GetLargestOutline();
            if(outline.Length<3){result.Text="No valid object detected. Calibrate empty tabletop, then place an object.";return;}
            float minX=float.MaxValue,maxX=0,minY=float.MaxValue,maxY=0;
            foreach(PointF p in outline){minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);maxY=Math.Max(maxY,p.Y);}
            decimal scale=mmPerPixel.Value;
            result.Text="Bounding dimensions: "+((decimal)(maxX-minX)*scale).ToString("0.0")+" × "+((decimal)(maxY-minY)*scale).ToString("0.0")+" mm (approximate, calibrated scale required)";
            preview.Invalidate();
        }
        void PaintPreview(object sender,PaintEventArgs e)
        {
            PointF[] points=outline.Length>=3?outline:engine.GetLargestOutline();
            if(points.Length<3)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=Math.Min(preview.Width/320f,preview.Height/240f);
            PointF[] transformed=new PointF[points.Length];
            for(int i=0;i<points.Length;i++)transformed[i]=new PointF(points[i].X*scale,points[i].Y*scale);
            using(Pen pen=new Pen(Color.Cyan,2))e.Graphics.DrawPolygon(pen,transformed);
        }
        void Export()
        {
            if(outline.Length<3){result.Text="Capture a contour before exporting.";return;}
            using(SaveFileDialog dialog=new SaveFileDialog{Filter="SVG vector (*.svg)|*.svg",FileName="IX_Vector_Trace.svg"})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                float minX=float.MaxValue,minY=float.MaxValue;
                foreach(PointF p in outline){minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);}
                double scale=(double)mmPerPixel.Value;
                StringBuilder path=new StringBuilder();
                for(int i=0;i<outline.Length;i++)
                {
                    PointF p=outline[i];
                    path.Append(i==0?"M ":" L ");
                    path.Append(((p.X-minX)*scale).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture));
                    path.Append(' ');
                    path.Append(((p.Y-minY)*scale).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture));
                }
                float maxX=0,maxY=0;foreach(PointF p in outline){maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);}
                string width=((maxX-minX)*scale).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
                string height=((maxY-minY)*scale).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllText(dialog.FileName,"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\""+width+"mm\" height=\""+height+"mm\" viewBox=\"0 0 "+width+" "+height+"\"><path d=\""+path+" Z\" fill=\"none\" stroke=\"black\" stroke-width=\"0.3\"/></svg>");
                result.Text="Saved: "+dialog.FileName;
            }
        }
    }
}
