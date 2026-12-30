using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class DesktopBand : IDisposable
{
    private const uint RegisterBar = 0;
    private const uint RemoveBar = 1;
    private const uint QueryPosition = 2;
    private const uint SetPosition = 3;
    private const uint BottomEdge = 3;
    internal static readonly int Callback = RegisterWindowMessage("AnimationZones.AppBar");

    private IntPtr window;
    private string device;
    private Rectangle sourceWorkArea;
    private Rectangle reserved;
    private bool positionChanged;

    public Rectangle GetWorkAreaBeforeReservation(Screen screen)
    {
        Rectangle current = GetMonitorWorkArea(screen);
        if (window == IntPtr.Zero || !string.Equals(device, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            return current;
        var query = MakeData(window);
        query.Bounds = new NativeRect(screen.Bounds);
        SHAppBarMessage(QueryPosition, ref query);
        int bottom = query.Bounds.Bottom;
        if (bottom <= reserved.Top)
            bottom = Math.Max(current.Bottom, Math.Min(screen.Bounds.Bottom, sourceWorkArea.Bottom));
        return Rectangle.FromLTRB(current.Left, current.Top, current.Right, bottom);
    }

    public bool Reserve(IntPtr handle, ZoneSlot slot)
    {
        if (window != handle || !string.Equals(device, slot.Display.DeviceName, StringComparison.OrdinalIgnoreCase))
        {
            Release();
            var registration = MakeData(handle);
            registration.Message = (uint)Callback;
            if (SHAppBarMessage(RegisterBar, ref registration) == UIntPtr.Zero)
                return false;
            window = handle;
            device = slot.Display.DeviceName;
            positionChanged = true;
        }

        Rectangle request = Rectangle.FromLTRB(slot.WorkArea.Left, slot.Bounds.Top,
                                               slot.WorkArea.Right, slot.WorkArea.Bottom);
        if (positionChanged || request != reserved)
        {
            var data = MakeData(window);
            data.Bounds = new NativeRect(slot.Display.Bounds);
            SHAppBarMessage(QueryPosition, ref data);
            data.Bounds.Top = request.Top;
            if (data.Bounds.Bottom <= data.Bounds.Top)
            {
                Release();
                return false;
            }
            SHAppBarMessage(SetPosition, ref data);
            reserved = data.Bounds.Rectangle;
            sourceWorkArea = slot.WorkArea;
            positionChanged = false;
        }
        return true;
    }

    public void NotifyPositionChanged()
    {
        positionChanged = true;
    }

    public void Release()
    {
        if (window != IntPtr.Zero)
        {
            var data = MakeData(window);
            SHAppBarMessage(RemoveBar, ref data);
        }
        window = IntPtr.Zero;
        device = null;
        reserved = Rectangle.Empty;
    }

    public void Dispose()
    {
        Release();
    }

    public static Rectangle GetMonitorWorkArea(Screen screen)
    {
        Point center = new Point(screen.Bounds.Left + screen.Bounds.Width / 2,
                                 screen.Bounds.Top + screen.Bounds.Height / 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        IntPtr monitor = MonitorFromPoint(center, 0);
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)
            ? info.WorkArea.Rectangle
            : screen.WorkingArea;
    }

    public static void KeepWindowsAbove(ZoneSlot slot)
    {
        IntPtr target = MonitorFromPoint(new Point(slot.Bounds.Left + slot.Bounds.Width / 2, slot.Bounds.Top), 0);
        if (target == IntPtr.Zero) return;
        uint ownProcess = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr other, IntPtr unused)
        {
            if (!IsWindowVisible(other) || IsIconic(other) || IsZoomed(other) || MonitorFromWindow(other, 0) != target)
                return true;

            uint process;
            uint thread = GetWindowThreadProcessId(other, out process);
            if (process == ownProcess) return true;
            int style = GetWindowLong(other, -16);
            int extended = GetWindowLong(other, -20);
            const int WindowChrome = 0x00c00000 | 0x00040000;
            const int ToolWindow = 0x00000080;
            const int AppWindow = 0x00040000;
            if ((extended & ToolWindow) != 0 || ((style & WindowChrome) == 0 && (extended & AppWindow) == 0))
                return true;
            int cloaked;
            if (DwmGetWindowAttribute(other, 14, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            NativeRect outer;
            if (!GetWindowRect(other, out outer)) return true;
            NativeRect frame;
            if (DwmGetWindowAttribute(other, 9, out frame, Marshal.SizeOf(typeof(NativeRect))) != 0)
                frame = outer;
            if (frame.Bottom <= slot.Bounds.Top || frame.Top >= slot.WorkArea.Bottom)
                return true;

            var input = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (GetGUIThreadInfo(thread, ref input) && (input.Flags & 0x0002) != 0)
                return true; // Leave the window in the user's hands until the drag ends.

            int visibleHeight = Math.Min(frame.Bottom - frame.Top, slot.Bounds.Top - slot.WorkArea.Top);
            int y = slot.Bounds.Top - visibleHeight - (frame.Top - outer.Top);
            int height = visibleHeight + (outer.Bottom - outer.Top) - (frame.Bottom - frame.Top);
            const uint AsyncWithoutActivationOrZOrder = 0x4000 | 0x0010 | 0x0004;
            SetWindowPos(other, IntPtr.Zero, outer.Left, y, outer.Right - outer.Left, height, AsyncWithoutActivationOrZOrder);
            return true;
        }, IntPtr.Zero);
    }

    private static BarData MakeData(IntPtr handle)
    {
        return new BarData { Size = Marshal.SizeOf(typeof(BarData)), Window = handle, Edge = BottomEdge };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }

        public NativeRect(Rectangle rectangle)
        {
            Left = rectangle.Left; Top = rectangle.Top; Right = rectangle.Right; Bottom = rectangle.Bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BarData
    {
        public int Size;
        public IntPtr Window;
        public uint Message, Edge;
        public NativeRect Bounds;
        public IntPtr Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, WorkArea;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public NativeRect CaretRect;
    }

    private delegate bool WindowVisitor(IntPtr window, IntPtr parameter);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref BarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowVisitor callback, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);
    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect value, int size);
}
