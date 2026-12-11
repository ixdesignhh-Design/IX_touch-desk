using System.Drawing;
using System.Threading;

namespace IXTouchDesk.Core
{
    /// <summary>Source of Kinect frames. Implemented by KinectSource (Windows) and by synthetic sources in tests.</summary>
    public interface IFrameSource
    {
        /// <summary>Signalled when a new depth frame is available.</summary>
        WaitHandle DepthSignal { get; }
        /// <summary>Copies the newest depth frame (mm, 0 = invalid, 320x240 raw sensor order) if newer than seq.</summary>
        bool TryGetDepth(ref long seq, short[] dstMm);
        /// <summary>Copies the newest colour frame (BGRX 640x480) if newer than seq.</summary>
        bool TryGetColor(ref long seq, byte[] dstBgra);
        long DepthReceived { get; }
        long ColorReceived { get; }
        bool IsRunning { get; }
        string StatusText { get; }
        /// <summary>For every depth pixel, the colour pixel it maps to (SDK CoordinateMapper). False if unavailable.</summary>
        bool MapDepthToColor(short[] depthMm, PointF[] colorPts);
    }

    public enum MouseBtn { Left, Right, Middle }

    /// <summary>Windows input. Implemented with SendInput in WinInput; a recording fake is used in tests.</summary>
    public interface IInputSink
    {
        void MoveTo(int x, int y);
        void MoveBy(int dx, int dy);
        bool GetCursor(out int x, out int y);
        void ButtonDown(MouseBtn b);
        void ButtonUp(MouseBtn b);
        void Wheel(int delta);
        void ModifierDown(bool shift, bool ctrl);
        void ModifierUp(bool shift, bool ctrl);
        /// <summary>Sends a key combination such as "CTRL+Z", "ENTER", "LEFT". Returns false if not understood.</summary>
        bool SendKeys(string combo);
        /// <summary>Releases only the buttons/modifiers that this program pressed.</summary>
        void ReleaseAll();
        bool AnyPressed { get; }
    }
}
