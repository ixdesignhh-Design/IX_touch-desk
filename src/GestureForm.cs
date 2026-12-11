using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace IXTouchDesk
{
    // Depth-space telemetry: height is relative to the calibrated tabletop.
    sealed class GestureEngine
    {
        readonly object gate=new object();
        readonly Queue<float> history=new Queue<float>();
        readonly Queue<float> learn=new Queue<float>();
        float prevZ, prevX, prevY, smoothZ, baseline;
        DateTime prev=DateTime.MinValue, lastGesture=DateTime.MinValue;
        string last="NONE", learning="";
        int learned=0;
        public bool ActionsEnabled=false;
        public float PushThreshold=55, PullThreshold=55, SwipeThreshold=32;
        public void Learn(string gesture)
        {
            lock(gate){learning=gesture;learn.Clear();learned=0;last="LEARN "+gesture;}
        }
        public void Update(HandDetection[] hands,bool tableReady)
        {
            lock(gate)
            {
                if(!tableReady || hands.Length==0){prev=DateTime.MinValue;return;}
                HandDetection h=hands[0];
                float z=h.HeightMm, x=h.CenterX, y=h.CenterY;
                DateTime now=DateTime.UtcNow;
                if(prev==DateTime.MinValue){smoothZ=z;baseline=z;prevZ=z;prevX=x;prevY=y;prev=now;return;}
                double dt=Math.Max(.015,Math.Min(.3,(now-prev).TotalSeconds));
                smoothZ=.72f*smoothZ+.28f*z;
                float vz=(smoothZ-prevZ)/(float)dt;
                float vx=(x-prevX)/(float)dt;
                float vy=(y-prevY)/(float)dt;
                if((now-lastGesture).TotalMilliseconds>700)
                {
                    string detected="NONE";
                    if(vz < -210 && baseline-smoothZ > PushThreshold) detected="PUSH";
                    else if(vz > 210 && smoothZ-baseline > PullThreshold) detected="PULL";
                    else if(Math.Abs(vx)>160 && Math.Abs(x-prevX)>2.5f) detected=vx>0?"SWIPE RIGHT":"SWIPE LEFT";
                    if(detected!="NONE")
                    {
                        last=detected;lastGesture=now;baseline=smoothZ;
                        if(learning.Length>0 && (learning=="SWIPE" ? detected.StartsWith("SWIPE") : detected==learning))
                        {
                            learn.Enqueue(Math.Abs(smoothZ-prevZ));learned++;
                            if(learned>=5){learning="";last="LEARN COMPLETE: "+detected;}
                        }
                        // Actions are intentionally not injected during calibration/training.
                    }
                }
                if(Math.Abs(vz)<30)baseline=.97f*baseline+.03f*smoothZ;
                prevZ=smoothZ;prevX=x;prevY=y;prev=now;
                history.Enqueue(smoothZ);while(history.Count>150)history.Dequeue();
                Snapshot=new GestureSnapshot {Hand1Z=smoothZ,Hand1X=x,Hand1Y=y,Hand2Z=hands.Length>1?hands[1].HeightMm:-1,
                    VelocityZ=vz,Last=last,Learning=learning,Learned=learned,History=history.ToArray()};
            }
        }
        public GestureSnapshot Snapshot=new GestureSnapshot();
        public GestureSnapshot Read(){lock(gate){return Snapshot;}}
    }
    sealed class GestureSnapshot
    {
        public float Hand1Z=-1,Hand2Z=-1,Hand1X,Hand1Y,VelocityZ;
        public string Last="NONE",Learning="";
        public int Learned;
        public float[] History=new float[0];
    }
    sealed class GestureForm:Form
    {
        readonly GestureEngine engine;
        readonly Label info=new Label(), events=new Label();
        readonly Panel graph=new Panel();
        readonly Timer timer=new Timer();
        public GestureForm(GestureEngine e)
        {
            engine=e;Text="IX AI SOFTWARE / GESTURES / V4.2";Size=new Size(700,640);
            BackColor=Color.FromArgb(7,13,22);ForeColor=Color.FromArgb(85,230,245);
            Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
            Label title=new Label{Text="IX / HAND HEIGHT METER",Font=new Font("Segoe UI",18,FontStyle.Bold),Bounds=new Rectangle(24,18,620,42)};
            Controls.Add(title);
            info.SetBounds(26,78,600,160);info.Font=new Font("Consolas",13);Controls.Add(info);
            events.SetBounds(26,248,620,55);Controls.Add(events);
            graph.SetBounds(26,320,625,160);graph.BackColor=Color.FromArgb(12,31,43);
            graph.Paint+=(s,a)=>PaintGraph(a.Graphics,graph.ClientRectangle,engine.Read().History);
            Controls.Add(graph);
            string[] names={"LEARN PUSH","LEARN PULL","LEARN SWIPE"};
            for(int i=0;i<names.Length;i++)
            {
                string action=i==0?"PUSH":i==1?"PULL":"SWIPE";
                Button b=new Button{Text=names[i],Bounds=new Rectangle(26+i*211,500,195,42),FlatStyle=FlatStyle.Flat,
                    BackColor=Color.FromArgb(18,49,63),ForeColor=Color.White};
                b.Click+=(s,a)=>engine.Learn(action);Controls.Add(b);
            }
            Label note=new Label{Text="DETECT ONLY: gesty nie wysyłają klawiszy do Windows. Pomiar Z jest orientacyjny.",
                Bounds=new Rectangle(26,559,640,32),ForeColor=Color.Silver};
            Controls.Add(note);
            timer.Interval=100;timer.Tick+=(s,a)=>RefreshData();timer.Start();
            FormClosed+=(s,a)=>timer.Stop();
        }
        void RefreshData()
        {
            GestureSnapshot d=engine.Read();
            info.Text="HAND 01    "+(d.Hand1Z<0?"NO TRACKING":d.Hand1Z.ToString("0")+" mm / "+(d.Hand1Z/10).ToString("0.0")+" cm")+
                "\nHAND 02    "+(d.Hand2Z<0?"NO TRACKING":d.Hand2Z.ToString("0")+" mm / "+(d.Hand2Z/10).ToString("0.0")+" cm")+
                "\nX / Y      "+d.Hand1X.ToString("0")+" / "+d.Hand1Y.ToString("0")+
                "\nZ SPEED    "+d.VelocityZ.ToString("+0;-0;0")+" mm/s";
            events.Text="LAST GESTURE: "+d.Last+"\nTRAINING: "+(d.Learning.Length==0?"IDLE":d.Learning+" "+d.Learned+"/5");
            graph.Invalidate();
        }
        void PaintGraph(Graphics g,Rectangle r,float[] samples)
        {
            using(Pen grid=new Pen(Color.FromArgb(38,82,96)))
                for(int i=1;i<4;i++)g.DrawLine(grid,0,i*r.Height/4,r.Width,i*r.Height/4);
            if(samples.Length<2)return;
            using(Pen pen=new Pen(Color.Cyan,2))
                for(int i=1;i<samples.Length;i++)
                {
                    float x1=(i-1)*r.Width/149f,x2=i*r.Width/149f;
                    float y1=r.Height-Math.Min(300,Math.Max(0,samples[i-1]))*r.Height/300f;
                    float y2=r.Height-Math.Min(300,Math.Max(0,samples[i]))*r.Height/300f;
                    g.DrawLine(pen,x1,y1,x2,y2);
                }
        }
    }
}