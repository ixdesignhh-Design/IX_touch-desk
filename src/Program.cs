using System;
using System.Threading;
using System.Windows.Forms;
using IXTouchDesk.Core;
using IXTouchDesk.UI;
using IXTouchDesk.Win;

namespace IXTouchDesk
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // physical pixels everywhere (SetCursorPos, window bounds) — fixes offsets at 125/150 % scaling
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            Log.Init();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { Log.Error("UI thread exception", e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { var ex = e.ExceptionObject as Exception; if (ex != null) Log.Error("Unhandled exception (terminating: " + e.IsTerminating + ")", ex); };

            bool created;
            using (var mutex = new Mutex(true, "IXTouchDesk.SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("IX TouchDesk is already running (only one program can use the Kinect).", AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var splash = new SplashForm()) Application.Run(splash);
                bool simulate = Array.Exists(args ?? new string[0], a => a.Equals("--simulate", StringComparison.OrdinalIgnoreCase));
                Application.Run(new MainForm(simulate));
            }
        }
    }
}
