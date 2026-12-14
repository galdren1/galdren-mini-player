using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal readonly record struct TaskbarLayout(nint Handle, Rectangle Bar, Rectangle Tray, double Scale)
{
    internal const string BatteryWindowTitle = "GALDREN STUDIO Bluetooth Battery indicator";

    internal static TaskbarLayout? Read()
    {
        nint taskbar = FindWindow("Shell_TrayWnd", null);
        nint tray = taskbar == 0 ? 0 : FindWindowEx(taskbar, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out var bar) ||
            !GetWindowRect(tray, out var trayBounds)) return null;

        Rectangle screen = Screen.FromHandle(taskbar).Bounds;
        Rectangle visible = Rectangle.Intersect(screen, bar.Bounds);
        double scale = Math.Max(96u, GetDpiForWindow(taskbar)) / 96d;
        if (visible.Width < screen.Width / 2 || visible.Height < Math.Ceiling(30 * scale) ||
            trayBounds.Left <= visible.Left || trayBounds.Left >= visible.Right ||
            Rectangle.Intersect(visible, trayBounds.Bounds).IsEmpty) return null;

        nint foreground = GetForegroundWindow();
        if (foreground != taskbar && GetWindowRect(foreground, out var front) &&
            front.Left <= screen.Left + 2 && front.Right >= screen.Right - 2 &&
            front.Top <= screen.Top + 2 && front.Bottom >= screen.Bottom - 2)
        {
            var name = new StringBuilder(80);
            GetClassName(foreground, name, name.Capacity);
            if (name.ToString() is not ("Progman" or "WorkerW")) return null;
        }

        return new(taskbar, visible, trayBounds.Bounds, scale);
    }

    internal int Pixels(double dips) => (int)Math.Ceiling(dips * Scale);

    internal Rectangle Player(IReadOnlyCollection<Rectangle> controls, int batteryStart)
    {
        int gap = Pixels(10);
        int height = Math.Min(Bar.Height - Pixels(2), Pixels(50));
        if (height < Pixels(26) || controls.Count == 0) return Rectangle.Empty;
        int maximum = Pixels(740);
        int minimum = Pixels(255);
        int left = Bar.Left + gap;
        int freeRight = Math.Min(Tray.Left, batteryStart) - gap;
        var best = Rectangle.Empty;
        foreach (var occupied in controls.OrderBy(r => r.Left))
        {
            if (!occupied.IntersectsWith(Bar)) continue;
            if (occupied.Left >= freeRight) break;
            int width = Math.Min(maximum, occupied.Left - gap - left);
            if (width >= minimum && width > best.Width) best = CenterVertically(left, width, height);
            left = Math.Max(left, occupied.Right + gap);
        }
        int lastWidth = Math.Min(maximum, freeRight - left);
        if (lastWidth >= minimum && lastWidth >= best.Width) best = CenterVertically(left, lastWidth, height);
        return best;
    }

    private Rectangle CenterVertically(int left, int width, int height) =>
        new(left, Bar.Top + (Bar.Height - height) / 2, width, height);

    internal static int BatteryStart(int fallback)
    {
        foreach (string title in new[] { BatteryWindowTitle, "GALDREN Battery status" })
        {
            nint window = FindWindow(null, title);
            if (window != 0 && IsWindowVisible(window) && GetWindowRect(window, out var bounds))
                fallback = Math.Min(fallback, bounds.Left);
        }
        return fallback;
    }

    internal static bool LegacyPlayerVisible()
    {
        nint legacy = FindWindow(null, "GALDREN Music");
        return legacy != 0 && IsWindowVisible(legacy);
    }

    internal static bool IsBehindTaskbar(nint window, nint taskbar)
    {
        for (int i = 0; i < 128 && (window = GetWindow(window, 3)) != 0; i++)
            if (window == taskbar) return true;
        return false;
    }

    internal static bool Dark =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 0) is not 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder className, int size);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
}
