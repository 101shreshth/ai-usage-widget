using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>Adds the usage-bridge plugin to Claude Code, by running Claude Code's own command for it.</summary>
public static class ClaudePlugin
{
    private const string Install = "plugin install usage-bridge --marketplace " + Setup.Repo;

    /// <summary>The same step as a line to send in a Claude Code chat.</summary>
    public const string ChatCommand = "/" + Install;

    public enum Result { Done, NoClaude, NoGit, Failed }

    public static async Task<Result> Add()
    {
        if (Find("claude") is not { } claude) return Result.NoClaude;
        if (Find("git") is null && !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe"))) return Result.NoGit;
        bool isScript = !claude.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var about = new ProcessStartInfo(isScript ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : claude, isScript ? $"/d /s /c \"\"{claude}\" {Install}\"" : Install)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Paths.Home };
        try
        {
            using var p = Process.Start(about);
            if (p is null) return Result.Failed;
            p.StandardInput.Close(); // it must not wait for an answer nobody can give
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                var read = Task.WhenAll(p.StandardOutput.ReadToEndAsync(stop.Token), p.StandardError.ReadToEndAsync(stop.Token));
                await p.WaitForExitAsync(stop.Token);
                await read;
            }
            catch (OperationCanceledException) { p.Kill(true); return Result.Failed; }
            return p.ExitCode == 0 ? Result.Done : Result.Failed;
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { return Result.Failed; }
    }

    private static string? Find(string name)
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified)
            .Append(Path.Combine(Paths.Home, ".local", "bin")).Append(Path.Combine(Paths.Home, "AppData", "Roaming", "npm"));
        return folders.SelectMany(f => new[] { ".exe", ".cmd" }.Select(end => Path.Combine(f, name + end))).FirstOrDefault(File.Exists);
    }
}
