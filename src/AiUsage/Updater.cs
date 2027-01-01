using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>Gets new versions from this project's releases on GitHub.</summary>
public static class Updater
{
    // The zip holds the same exe as the setup download, at less than half the size.
    private const string Asset = "AiUsage-win-x64.zip", Inside = "AiUsage.exe";
    private const long Largest = 400L << 20;

    public sealed record Release(string Version, string Url, string Sha256);

    /// <summary>The newest release when it is newer than this one, otherwise null. Throws when GitHub can't be reached.</summary>
    public static async Task<Release?> Find()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Links.At($"https://api.github.com/repos/{Setup.Repo}/releases/latest"));
        req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        using var res = await Links.Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (!Version.TryParse(Links.Text(doc.RootElement, "tag_name")?.TrimStart('v'), out var v) || v.Build < 0 || v <= Version.Parse(Setup.Version)) return null;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (Links.Text(a, "name") == Asset && Links.Text(a, "browser_download_url") is { } url && Links.Text(a, "digest") is { } digest
                && url.StartsWith($"https://github.com/{Setup.Repo}/releases/download/", StringComparison.Ordinal) && digest.StartsWith("sha256:", StringComparison.Ordinal))
                return new Release(v.ToString(3), url, digest["sha256:".Length..]);
        return null; // still being uploaded
    }

    /// <summary>Downloads it, checks it, tries it out, and only then puts it in place of this one.</summary>
    public static async Task Apply(Release r)
    {
        string exe = Environment.ProcessPath!, next = Setup.Beside(exe, "new"), zip = next + ".zip", report = Path.Combine(Paths.Data, "update-check.txt");
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            using (var req = new HttpRequestMessage(HttpMethod.Get, Links.At(r.Url)))
            {
                req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
                using var res = await Links.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                res.EnsureSuccessStatusCode();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var from = await res.Content.ReadAsStreamAsync(limit.Token))
                await using (var to = File.Create(zip))
                {
                    var part = new byte[1 << 17];
                    for (int n; (n = await from.ReadAsync(part, limit.Token)) > 0;)
                    {
                        hash.AppendData(part, 0, n);
                        await to.WriteAsync(part.AsMemory(0, n), limit.Token);
                        if (to.Length > Largest) throw new InvalidDataException("The update is too large.");
                    }
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download doesn't match what GitHub published.");
            }
            await Task.Run(() =>
            {
                using var pack = ZipFile.OpenRead(zip);
                (pack.GetEntry(Inside) ?? throw new InvalidDataException("The update is incomplete.")).ExtractToFile(next, true);
            }, limit.Token);

            Setup.Remove(report);
            using (var p = Process.Start(new ProcessStartInfo(next) { ArgumentList = { "--check", report }, UseShellExecute = false })!)
            {
                try { await p.WaitForExitAsync(limit.Token).WaitAsync(TimeSpan.FromSeconds(90), limit.Token); }
                catch (TimeoutException) { p.Kill(); throw new InvalidDataException("The new version didn't start on this PC."); }
            }
            if (!File.Exists(report) || File.ReadAllText(report).Trim() != r.Version) throw new InvalidDataException("The new version didn't start on this PC.");
            Setup.Swap(next, exe);
        }
        finally
        {
            Setup.Remove(report);
            Setup.Remove(zip);
            Setup.Remove(next);
        }
    }

    public static bool IsFailure(Exception e) =>
        e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or JsonException or Win32Exception
            or InvalidOperationException or System.Collections.Generic.KeyNotFoundException;
}
