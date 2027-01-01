using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace AiUsage;

/// <summary>Installs the app for this Windows user, and takes it away again. The download is the app itself.</summary>
public static class Setup
{
    public const string Repo = "101shreshth/ai-usage-widget", Page = "https://github.com/" + Repo;

    public static readonly string Version = typeof(Setup).Assembly.GetName().Version!.ToString(3);
    public static readonly string UserAgent = "AiUsageWidget/" + Version;

    /// <summary>True for the single exe people download, false for a build made on this PC.</summary>
#pragma warning disable IL3000 // an empty location is exactly what tells the single exe apart
    public static readonly bool IsPackaged = typeof(Setup).Assembly.Location.Length == 0;
#pragma warning restore IL3000

    // Tests point the app at another data folder. They must not touch the real desktop, Start menu or registry entries.
    private static readonly bool IsTest = Environment.GetEnvironmentVariable("AI_USAGE_DATA") is not null;
    internal static readonly string RegistryRoot = IsTest ? @"Software\AiUsageWidget.Test" : @"Software\Microsoft\Windows\CurrentVersion";
    private static readonly string UninstallKey = RegistryRoot + @"\Uninstall\AiUsageWidget";

    // In the user folder rather than AppData: apps such as Claude keep private copies of what their tools write to AppData.
    public static readonly string Folder = Path.Combine(Paths.Data, "app"), Exe = Path.Combine(Folder, "AiUsage.exe");
    private static string Desktop => IsTest ? Path.Combine(Paths.Home, "Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static string StartMenu => IsTest ? Path.Combine(Paths.Home, "Start menu") : Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    public static bool IsInstalled => IsPackaged && string.Equals(Environment.ProcessPath, Exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>The version in the install folder, or null.</summary>
    public static string? InstalledVersion =>
        File.Exists(Exe) && System.Version.TryParse(FileVersionInfo.GetVersionInfo(Exe).FileVersion, out var v) ? v.ToString(3) : null;

    public static string Beside(string exe, string what) => Path.ChangeExtension(exe, $".{what}.exe");

    /// <param name="autoStart">Null leaves the setting as it is.</param>
    public static void Install(bool? autoStart, bool desktopIcon)
    {
        Directory.CreateDirectory(Folder);
        string next = Beside(Exe, "new");
        using (var from = new FileStream(Environment.ProcessPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var to = File.Create(next))
            from.CopyTo(to);
        CloseRunning();
        Swap(next, Exe);
        var s = Settings.Load();
        (s.FinishSetup, s.WantsAutoStart, s.WantsDesktopIcon) = (true, autoStart, desktopIcon);
        s.Save();
    }

    /// <summary>Starts the installed app the way a double-click does, free of whatever ran the installer.</summary>
    public static void StartInstalled()
    {
        if (IsTest) Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false })?.Dispose();
        else Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{Exe}\"") { UseShellExecute = false })?.Dispose();
    }

    /// <summary>A running exe can be renamed but not overwritten. The old one is removed at the next start.</summary>
    public static void Swap(string next, string exe)
    {
        string old = Beside(exe, "old");
        File.Delete(old);
        bool had = File.Exists(exe);
        if (had) File.Move(exe, old);
        try { File.Move(next, exe); }
        catch when (had) { File.Move(old, exe); throw; }
    }

    /// <summary>
    /// Run by the installed copy when it starts. The shortcuts and registry entries are made here and not by the installer,
    /// because an installer started from inside another app may only be able to make them for that app.
    /// </summary>
    public static void Finish(Settings s)
    {
        if (!IsInstalled) return;
        try
        {
            if (s.FinishSetup)
            {
                Shortcut(StartMenu);
                if (s.WantsDesktopIcon) Shortcut(Desktop);
                if (s.WantsAutoStart is { } on) AutoStart.IsOn = on;
                (s.FinishSetup, s.WantsAutoStart, s.WantsDesktopIcon) = (false, null, false);
                s.Save();
            }
            if (AutoStart.IsOn) AutoStart.IsOn = true; // it may still name the folder of an older copy
            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            k.SetValue("DisplayName", "AI Usage");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("Publisher", Repo.Split('/')[0]);
            k.SetValue("InstallLocation", Folder);
            k.SetValue("URLInfoAbout", Page);
            k.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{Exe}\" --uninstall --quiet");
            k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        // The widget works without any of these.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private static void Shortcut(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
            dynamic link = shell.CreateShortcut(Path.Combine(folder, "AI Usage.lnk"));
            link.TargetPath = Exe;
            link.WorkingDirectory = Folder;
            link.Description = "AI limits, credits and API costs on your desktop";
            link.Save();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
    }

    public static void Uninstall(bool deleteData)
    {
        CloseRunning();
        AutoStart.IsOn = false;
        foreach (string folder in new[] { Desktop, StartMenu }) Remove(Path.Combine(folder, "AI Usage.lnk"));
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        if (deleteData)
            foreach (string file in new[] { Paths.Settings, Paths.Links, Paths.Cache, Paths.ClaudeLimits, Path.Combine(Paths.Data, "example-feed.json") }) Remove(file);
        if (!Directory.Exists(Folder)) return;

        // This exe is still running, so a small command waits for it to end. It removes only the files named here.
        string then = "(for /l %i in (1,1,20) do @if exist AiUsage.exe (ping -n 2 127.0.0.1 >nul & del /q AiUsage.exe 2>nul)) & del /q AiUsage.old.exe AiUsage.new.exe 2>nul & cd .. & rmdir app 2>nul";
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c " + then) { WorkingDirectory = Folder, CreateNoWindow = true, UseShellExecute = false })?.Dispose();
    }

    public static void Remove(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void CloseRunning()
    {
        using var me = Process.GetCurrentProcess();
        bool wasAsked = App.AskToExit();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id == me.Id || p.SessionId != me.SessionId || !p.ProcessName.StartsWith("AiUsage", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = p.MainModule?.FileName ?? "";
                    if (IsTest ? !string.Equals(path, Exe, StringComparison.OrdinalIgnoreCase) : FileVersionInfo.GetVersionInfo(path).ProductName != "AI Usage") continue;
                    // Versions before 1.2 can't be asked to close.
                    if (wasAsked && p.WaitForExit(6000)) continue;
                    p.Kill();
                    p.WaitForExit(4000);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException) { }
    }

    public static void WaitFor(string pid)
    {
        try { using var p = Process.GetProcessById(int.Parse(pid)); if (!p.WaitForExit(15000)) Thread.Sleep(1000); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or Win32Exception) { }
    }
}
