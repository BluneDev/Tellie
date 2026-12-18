using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tellie.App.Controls;

/// <summary>A black sheet over the whole of one screen, faded in and out to hide the window changing underneath it.</summary>
public sealed class ScreenCurtain : Window
{
    public ScreenCurtain(Window over)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Black;
        Opacity = 0;
        Topmost = true;
        ShowActivated = false; // the keys stay with Tellie
        ShowInTaskbar = false;
        IsHitTestVisible = false;
        (Width, Height) = (1, 1);

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(over).Handle, 2), ref info)) return;
        var area = info.Monitor;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        void Cover() => SetWindowPos(handle, new IntPtr(-1), area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0x0010); // topmost, no focus
        Cover();
        Show();
        Cover(); // again: arriving on a screen with another scaling, Windows resizes it
    }

    public void FadeTo(double to, int milliseconds) =>
        BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds)));

    [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
