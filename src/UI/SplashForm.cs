using System;
using System.Drawing;
using System.Windows.Forms;

namespace IXTouchDesk.UI
{
    public sealed class SplashForm : Form
    {
        readonly Timer timer=new Timer();
        readonly Label logo=new Label(), sub=new Label(), state=new Label(), pct=new Label();
        readonly Panel bar=new Panel(), fill=new Panel();
        int progress=0;

        public SplashForm()
        {
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.CenterScreen;
            Width=720;Height=390;BackColor=Color.FromArgb(7,13,19);TopMost=true;
            logo.Text="IX";logo.Font=new Font("Segoe UI",72,FontStyle.Bold);logo.ForeColor=Color.FromArgb(0,210,245);
            logo.TextAlign=ContentAlignment.MiddleCenter;logo.SetBounds(0,55,720,110);Controls.Add(logo);
            sub.Text="IX AI SOFTWARE";sub.Font=new Font("Segoe UI",18,FontStyle.Bold);sub.ForeColor=Color.White;
            sub.TextAlign=ContentAlignment.MiddleCenter;sub.SetBounds(0,165,720,38);Controls.Add(sub);
            var product=new Label{Text="TOUCHDESK  /  " + IXTouchDesk.Core.AppInfo.Version,Font=new Font("Segoe UI",10,FontStyle.Bold),
                ForeColor=Color.FromArgb(130,160,175),TextAlign=ContentAlignment.MiddleCenter};
            product.SetBounds(0,207,720,28);Controls.Add(product);
            state.Text="INITIALIZING CORE";state.Font=new Font("Consolas",9,FontStyle.Bold);state.ForeColor=Color.FromArgb(0,210,245);
            state.SetBounds(110,275,430,24);Controls.Add(state);
            pct.Text="0%";pct.Font=new Font("Consolas",9,FontStyle.Bold);pct.ForeColor=Color.White;
            pct.TextAlign=ContentAlignment.MiddleRight;pct.SetBounds(540,275,70,24);Controls.Add(pct);
            bar.BackColor=Color.FromArgb(25,40,50);bar.SetBounds(110,305,500,4);Controls.Add(bar);
            fill.BackColor=Color.FromArgb(0,210,245);fill.SetBounds(0,0,0,4);bar.Controls.Add(fill);
            var author=new Label{Text="Designed by Irek Halk  •  IX AI Software",Font=new Font("Segoe UI",8),
                ForeColor=Color.FromArgb(100,125,140),TextAlign=ContentAlignment.MiddleCenter};
            author.SetBounds(0,340,720,25);Controls.Add(author);
            timer.Interval=24;timer.Tick+=Tick;Shown+=(s,e)=>timer.Start();
        }
        void Tick(object sender,EventArgs e)
        {
            progress+=2;if(progress>100)progress=100;
            fill.Width=(int)(500*(progress/100.0));pct.Text=progress+"%";
            if(progress<28)state.Text="INITIALIZING CORE";
            else if(progress<55)state.Text="LOADING DEPTH / HAND ENGINE";
            else if(progress<78)state.Text="INITIALIZING SPATIAL WORKSPACE";
            else if(progress<96)state.Text="DEPTH ENGINE THREAD / 3D CALIBRATION";
            else state.Text="SYSTEM READY";
            if(progress>=100){timer.Stop();var close=new Timer{Interval=180};close.Tick+=(s2,e2)=>{close.Stop();close.Dispose();Close();};close.Start();}
        }
    }
}