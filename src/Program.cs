using System; using System.Windows.Forms;
namespace IXTouchDesk { static class Program { [STAThread] static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);using (var splash = new SplashForm()) Application.Run(splash);
            Application.Run(new MainForm());}}}
