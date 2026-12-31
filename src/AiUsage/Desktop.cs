using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace AiUsage;

/// <summary>Keeps a window on the desktop: under other windows, still there after Win+D, absent from Alt+Tab.</summary>
public sealed class DesktopPin
{
    private const int GwlExStyle = -20, GwlOwner = -8, WmWindowPosChanging = 0x0046;
    private const long ExToolWindow = 0x80, ExAppWindow = 0x40000;
    private const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10;
    private static readonly IntPtr Bottom = new(1);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos { public IntPtr Hwnd, After; public int X, Y, Cx, Cy; public uint Flags; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowW(string? cls, string? name);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetLong(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetLong(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private readonly Window _window;
    private readonly IntPtr _hwnd;
    private bool _pinned;

    public DesktopPin(Window window)
    {
        _window = window;
        _hwnd = new WindowInteropHelper(window).Handle;
        SetLong(_hwnd, GwlExStyle, new IntPtr((GetLong(_hwnd, GwlExStyle).ToInt64() | ExToolWindow) & ~ExAppWindow));
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
    }

    public void Set(bool onTop)
    {
        _pinned = !onTop;
        // The desktop owns the widget, so "show desktop" does not hide it.
        SetLong(_hwnd, GwlOwner, onTop ? IntPtr.Zero : FindWindowW("Progman", null));
        _window.Topmost = onTop;
        if (_pinned) SetWindowPos(_hwnd, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WmWindowPosChanging && _pinned)
        {
            var p = Marshal.PtrToStructure<WindowPos>(l);
            p.After = Bottom;
            p.Flags &= ~NoZOrder;
            Marshal.StructureToPtr(p, l, false);
        }
        return IntPtr.Zero;
    }
}

public static class Theme
{
    // Series, status and ink colors: a palette checked for color-blind separation and contrast in both modes.
    private static readonly Dictionary<string, (string Light, string Dark)> Colors = new()
    {
        ["Surface"] = ("#FFFFFFFF", "#FF191919"), ["Raised"] = ("#FFFFFFFF", "#FF2C2C2C"), ["Track"] = ("#FFEFEFEF", "#FF303030"),
        ["Selected"] = ("#FFFFFFFF", "#FF4A4A4A"), ["Hover"] = ("#12000000", "#16FFFFFF"), ["Line"] = ("#FFE7E7E7", "#FF303030"), ["Axis"] = ("#FFC2C2C2", "#FF474747"),
        ["Ink"] = ("#FF191919", "#FFEFEFEF"), ["Ink2"] = ("#FF666666", "#FF9C9C9C"),
        ["Warn"] = ("#FFFBB315", "#FFFBB315"), ["Crit"] = ("#FFDC3C3D", "#FFDC3C3D"),
        ["S0"] = ("#FF257DE0", "#FF338CED"), ["S1"] = ("#FFF47230", "#FFE76624"), ["S2"] = ("#FF00B894", "#FF00A888"),
        ["S3"] = ("#FFF2A600", "#FFD28E05"), ["S4"] = ("#FFEE7FAC", "#FFE24D8B"), ["S5"] = ("#FF008A17", "#FF0AAC23"),
        ["S6"] = ("#FF6A4CE2", "#FF9887EF"), ["S7"] = ("#FFEC4647", "#FFEB6263"), ["S-1"] = ("#FF8A8A8A", "#FF8A8A8A"),
    };

    public static bool SystemIsDark =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    public static void Apply(bool dark)
    {
        foreach (var (key, c) in Colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? c.Dark : c.Light));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }
}

/// <summary>The "Start with Windows" switch, off until the user turns it on.</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "AiUsageWidget";

    public static bool IsOn
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(Name, false);
        }
    }
}
