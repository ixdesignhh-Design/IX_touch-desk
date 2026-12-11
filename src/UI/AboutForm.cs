using System.Drawing;
using System.Windows.Forms;
namespace IXTouchDesk.UI
{
    public sealed class AboutForm:Form
    {
        public AboutForm()
        {
            Text="About IX TouchDesk";StartPosition=FormStartPosition.CenterParent;Width=520;Height=450;
            BackColor=Color.FromArgb(8,16,23);ForeColor=Color.White;FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;
            var title=new Label{Text="IX AI SOFTWARE",Font=new Font("Segoe UI",22,FontStyle.Bold),ForeColor=Color.FromArgb(0,210,245),AutoSize=true,Left=35,Top=32};Controls.Add(title);
            var body=new Label{Text=IXTouchDesk.Core.AppInfo.Title+"\n\nInteractive depth-based projected workspace\nKinect v1 • 3D table calibration • Projector Surface\nDual Hand Engine • Vector Trace\n\nAuthor / Autor\nIrek Halk\nIX AI Software\n\n© 2026 IX AI Software\nPrototype & software development",Font=new Font("Segoe UI",11),AutoSize=true,Left=38,Top=95};Controls.Add(body);
            var ok=new Button{Text="CLOSE",Width=130,Height=34,Left=330,Top=360,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(16,29,39)};
            ok.FlatAppearance.BorderColor=Color.FromArgb(0,210,245);ok.Click+=(s,e)=>Close();Controls.Add(ok);
        }
    }
}