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
    private const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10, NoOwnerZOrder = 0x200;
    private static readonly IntPtr Front = IntPtr.Zero, Bottom = new(1), AboveAll = new(-1), NotAboveAll = new(-2);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos { public IntPtr Hwnd, After; public int X, Y, Cx, Cy; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Box { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowW(string? cls, string? name);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetLong(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetLong(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);

    private readonly Window _window;
    private readonly IntPtr _hwnd;
    private bool _pinned, _lifted;

    public DesktopPin(Window window)
    {
        _window = window;
        _hwnd = new WindowInteropHelper(window).Handle;
        SetLong(_hwnd, GwlExStyle, new IntPtr((GetLong(_hwnd, GwlExStyle).ToInt64() | ExToolWindow) & ~ExAppWindow));
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
    }

    /// <summary>Where the window is, in the coordinates Windows uses for this app across all screens.</summary>
    public Box Place { get { GetWindowRect(_hwnd, out var r); return r; } }

    public void MoveTo(int x, int y) => SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivate);

    /// <summary>Above everything while it is being dragged, even when another window opens on the way.</summary>
    public void Hold(bool isOn)
    {
        if (!_pinned) return;
        _lifted = true;
        SetWindowPos(_hwnd, isOn ? AboveAll : NotAboveAll, 0, 0, 0, 0, NoSize | NoMove | NoActivate | NoOwnerZOrder);
    }

    /// <summary>In front of other windows, like any window that was clicked.</summary>
    public void Lift()
    {
        if (!_pinned || _lifted) return;
        _lifted = true;
        SetWindowPos(_hwnd, Front, 0, 0, 0, 0, NoSize | NoMove | NoActivate | NoOwnerZOrder);
    }

    /// <summary>Back down to the desktop.</summary>
    public void Settle()
    {
        if (!_lifted) return;
        _lifted = false;
        SetWindowPos(_hwnd, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
    }

    /// <summary>True when other windows hide most of it.</summary>
    public bool IsCovered
    {
        get
        {
            var r = Place;
            int seen = 0;
            for (int i = 1; i < 4; i++)
                for (int j = 1; j < 4; j++)
                    if (GetAncestor(WindowFromPoint(new System.Drawing.Point(r.Left + r.Width * i / 4, r.Top + r.Height * j / 4)), 2) == _hwnd) seen++;
            return seen < 5;
        }
    }

    public void Set(bool onTop)
    {
        _pinned = !onTop;
        _lifted = false;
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
            if (_lifted) p.Flags |= NoOwnerZOrder; // or the desktop would come to the front with it
            else
            {
                p.After = Bottom;
                p.Flags &= ~NoZOrder;
            }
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
        ["Good"] = ("#FF008A17", "#FF0AAC23"), ["Warn"] = ("#FFFBB315", "#FFFBB315"), ["Crit"] = ("#FFDC3C3D", "#FFDC3C3D"),
        ["S0"] = ("#FF257DE0", "#FF338CED"), ["S1"] = ("#FFF47230", "#FFE76624"), ["S2"] = ("#FF00B894", "#FF00A888"),
        ["S3"] = ("#FFF2A600", "#FFD28E05"), ["S4"] = ("#FFEE7FAC", "#FFE24D8B"), ["S5"] = ("#FF008A17", "#FF0AAC23"),
        ["S6"] = ("#FF6A4CE2", "#FF9887EF"), ["S7"] = ("#FFEC4647", "#FFEB6263"), ["S-1"] = ("#FF8A8A8A", "#FF8A8A8A"),
    };

    public static bool SystemIsDark =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    /// <summary>What the user chose, or else what Windows uses.</summary>
    public static bool IsDark(Settings s) => s.Look switch { "dark" => true, "light" => false, _ => SystemIsDark };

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
    private const string Name = "AiUsageWidget";
    private static readonly string RunKey = Setup.RegistryRoot + @"\Run";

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
