using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace AiUsage;

/// <summary>
/// Reads token counts from the logs that Claude Code and Codex already keep on this PC.
/// Only counts, model names and times are kept; message text is never stored.
/// Each file is read once, then only what was added since.
/// </summary>
public sealed class UsageStore
{
    private const int CacheVersion = 4;
    private const int KeepDays = 35;

    private sealed class FileState
    {
        public long Offset;
        public string Model = "";
        public bool HasTotal;
        public long In, Cached, Write, Out, Total;
    }

    public sealed class CodexLimits
    {
        public long Unix;
        public string Plan = "";
        public List<(double Percent, int Minutes, long ResetsAt)> Windows = new();
    }

    private readonly Dictionary<string, FileState> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong, UsageRec> _recs = new();
    private readonly Dictionary<string, string> _names = new();
    private readonly object _gate = new();

    public CodexLimits? Codex { get; private set; }
    public bool HasClaudeLogs { get; private set; }
    public bool HasCodexLogs { get; private set; }

    public List<UsageRec> Since(DateTimeOffset from)
    {
        long unix = from.ToUnixTimeSeconds();
        lock (_gate) return _recs.Values.Where(r => r.Unix >= unix).ToList();
    }

    /// <summary>Reads everything new. Returns true when something changed.</summary>
    public bool Scan()
    {
        var oldest = DateTime.UtcNow.AddDays(-KeepDays);
        bool changed = false;

        var claude = Logs(Path.Combine(Paths.Claude, "projects"), oldest);
        var codex = Logs(Path.Combine(Paths.Codex, "sessions"), oldest)
            .Concat(Logs(Path.Combine(Paths.Codex, "archived_sessions"), oldest)).ToList();
        HasClaudeLogs = claude.Count > 0;
        HasCodexLogs = codex.Count > 0;

        foreach (var f in claude) changed |= ReadNew(f, OnClaudeLine);
        foreach (var f in codex) changed |= ReadNew(f, OnCodexLine);

        if (changed)
        {
            long cut = new DateTimeOffset(oldest).ToUnixTimeSeconds();
            lock (_gate)
                foreach (var id in _recs.Where(r => r.Value.Unix < cut).Select(r => r.Key).ToList()) _recs.Remove(id);
            Save();
        }
        return changed;
    }

    private static List<FileInfo> Logs(string dir, DateTime oldestUtc)
    {
        if (!Directory.Exists(dir)) return new();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*.jsonl", options)
                .Where(f => f.LastWriteTimeUtc >= oldestUtc).OrderBy(f => f.LastWriteTimeUtc).ToList();
        }
        catch (IOException) { return new(); }
        catch (UnauthorizedAccessException) { return new(); }
    }

    private delegate void LineHandler(ReadOnlySpan<byte> line, FileState state);

    private bool ReadNew(FileInfo file, LineHandler onLine)
    {
        if (!_files.TryGetValue(file.FullName, out var st)) _files[file.FullName] = st = new FileState();
        try
        {
            if (file.Length == st.Offset) return false;
            using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (fs.Length < st.Offset) _files[file.FullName] = st = new FileState();
            fs.Seek(st.Offset, SeekOrigin.Begin);

            long before = st.Offset;
            var buf = new byte[1 << 20];
            int have = 0;
            while (true)
            {
                if (have == buf.Length) Array.Resize(ref buf, buf.Length * 2);
                int n = fs.Read(buf, have, buf.Length - have);
                if (n == 0) break;
                int from = have, start = 0;
                have += n;
                while (true)
                {
                    int i = buf.AsSpan(from, have - from).IndexOf((byte)'\n');
                    if (i < 0) break;
                    int end = from + i;
                    try { onLine(buf.AsSpan(start, end - start), st); }
                    catch (JsonException) { }
                    catch (InvalidOperationException) { }
                    st.Offset += end - start + 1;
                    start = from = end + 1;
                }
                if (start > 0)
                {
                    Buffer.BlockCopy(buf, start, buf, 0, have - start);
                    have -= start;
                }
            }
            return st.Offset != before;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private void OnClaudeLine(ReadOnlySpan<byte> line, FileState st)
    {
        if (line.Length > 8_000_000 || line.IndexOf("\"usage\""u8) < 0 || line.IndexOf("\"type\":\"assistant\""u8) < 0) return;
        var reader = new Utf8JsonReader(line);
        using var doc = JsonDocument.ParseValue(ref reader);
        var o = doc.RootElement;
        if (Str(o, "type") != "assistant" || !o.TryGetProperty("message", out var m) || !m.TryGetProperty("usage", out var u)
            || u.ValueKind != JsonValueKind.Object) return;
        string model = Str(m, "model") ?? "";
        if (model.Length == 0 || model[0] == '<') return;
        if (!DateTimeOffset.TryParse(Str(o, "timestamp"), out var at)) return;

        long w5 = 0, w1 = 0, written = Num(u, "cache_creation_input_tokens");
        if (u.TryGetProperty("cache_creation", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            w5 = Num(c, "ephemeral_5m_input_tokens");
            w1 = Num(c, "ephemeral_1h_input_tokens");
        }
        if (w5 + w1 != written) w5 = Math.Max(0, written - w1);

        // One reply is logged once per content block, and again in resumed sessions: same id, one record.
        ulong id = Hash("c|" + Str(m, "id") + "|" + Str(o, "requestId"));
        Add(new UsageRec(id, at.ToUnixTimeSeconds(), "claude", Name(model), Num(u, "input_tokens"), Num(u, "output_tokens"),
            Num(u, "cache_read_input_tokens"), w5, w1, Str(u, "speed") == "fast"));
    }

    private void OnCodexLine(ReadOnlySpan<byte> line, FileState st)
    {
        if (line.Length > 8_000_000) return;
        bool isCount = line.IndexOf("\"token_count\""u8) >= 0;
        if (!isCount && line.IndexOf("\"turn_context\""u8) < 0) return;
        var reader = new Utf8JsonReader(line);
        using var doc = JsonDocument.ParseValue(ref reader);
        var o = doc.RootElement;
        if (!o.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;

        if (Str(o, "type") == "turn_context")
        {
            if (Str(p, "model") is { Length: > 0 } model) st.Model = model;
            return;
        }
        if (Str(p, "type") != "token_count" || !DateTimeOffset.TryParse(Str(o, "timestamp"), out var at)) return;
        ReadCodexLimits(p, at.ToUnixTimeSeconds());

        if (!p.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object
            || !info.TryGetProperty("total_token_usage", out var t)) return;
        long tin = Num(t, "input_tokens"), tca = Num(t, "cached_input_tokens"), twr = Num(t, "cache_write_input_tokens"),
             tout = Num(t, "output_tokens"), tot = Num(t, "total_tokens");
        if (st.HasTotal && tot == st.Total) return;

        long din, dca, dwr, dout;
        if (st.HasTotal && tot > st.Total)
            (din, dca, dwr, dout) = (tin - st.In, tca - st.Cached, twr - st.Write, tout - st.Out);
        else if (info.TryGetProperty("last_token_usage", out var last))
            (din, dca, dwr, dout) = (Num(last, "input_tokens"), Num(last, "cached_input_tokens"),
                Num(last, "cache_write_input_tokens"), Num(last, "output_tokens"));
        else return;
        (st.HasTotal, st.In, st.Cached, st.Write, st.Out, st.Total) = (true, tin, tca, twr, tout, tot);

        // Codex counts cached tokens inside input; split them so both providers mean the same thing.
        Add(new UsageRec(Hash($"x|{at.ToUnixTimeMilliseconds()}|{tot}"), at.ToUnixTimeSeconds(), "codex",
            Name(st.Model.Length > 0 ? st.Model : "unknown"), Math.Max(0, din - dca - dwr), Math.Max(0, dout),
            Math.Max(0, dca), Math.Max(0, dwr), 0, false));
    }

    private void ReadCodexLimits(JsonElement p, long unix)
    {
        if (!p.TryGetProperty("rate_limits", out var r) || r.ValueKind != JsonValueKind.Object) return;
        if (Codex is not null && unix < Codex.Unix) return;
        var found = new CodexLimits { Unix = unix, Plan = Str(r, "plan_type") ?? "" };
        foreach (var key in new[] { "primary", "secondary" })
            if (r.TryGetProperty(key, out var w) && w.ValueKind == JsonValueKind.Object && w.TryGetProperty("used_percent", out var used))
                found.Windows.Add((used.GetDouble(), (int)Num(w, "window_minutes"), Num(w, "resets_at")));
        if (found.Windows.Count > 0) Codex = found;
    }

    private void Add(UsageRec r)
    {
        if (r.Fresh + r.CacheRead == 0) return;
        lock (_gate)
            if (!_recs.TryGetValue(r.Id, out var old) || r.Output > old.Output) _recs[r.Id] = r;
    }

    private string Name(string s) => _names.TryGetValue(s, out var n) ? n : _names[s] = s;

    private static string? Str(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Num(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;

    private static ulong Hash(string s)
    {
        ulong h = 14695981039346656037;
        foreach (byte b in Encoding.UTF8.GetBytes(s)) h = (h ^ b) * 1099511628211;
        return h;
    }

    // ---- cache, so a restart does not read gigabytes again ----

    public void Load()
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(Paths.Cache), Encoding.UTF8);
            if (r.ReadInt32() != CacheVersion) return;
            for (int n = r.ReadInt32(); n > 0; n--)
                _files[r.ReadString()] = new FileState
                {
                    Offset = r.ReadInt64(), Model = r.ReadString(), HasTotal = r.ReadBoolean(), In = r.ReadInt64(),
                    Cached = r.ReadInt64(), Write = r.ReadInt64(), Out = r.ReadInt64(), Total = r.ReadInt64(),
                };
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var rec = new UsageRec(r.ReadUInt64(), r.ReadInt64(), Name(r.ReadString()), Name(r.ReadString()), r.ReadInt64(),
                    r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadInt64(), r.ReadBoolean());
                _recs[rec.Id] = rec;
            }
            if (r.ReadBoolean())
            {
                var c = new CodexLimits { Unix = r.ReadInt64(), Plan = r.ReadString() };
                for (int n = r.ReadInt32(); n > 0; n--) c.Windows.Add((r.ReadDouble(), r.ReadInt32(), r.ReadInt64()));
                Codex = c;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            _files.Clear();
            _recs.Clear();
            Codex = null;
        }
    }

    private void Save()
    {
        if (Paths.ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Paths.Data);
            string tmp = Paths.Cache + ".tmp";
            using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8))
            {
                w.Write(CacheVersion);
                w.Write(_files.Count);
                foreach (var (path, f) in _files)
                {
                    w.Write(path); w.Write(f.Offset); w.Write(f.Model); w.Write(f.HasTotal); w.Write(f.In);
                    w.Write(f.Cached); w.Write(f.Write); w.Write(f.Out); w.Write(f.Total);
                }
                lock (_gate)
                {
                    w.Write(_recs.Count);
                    foreach (var r in _recs.Values)
                    {
                        w.Write(r.Id); w.Write(r.Unix); w.Write(r.Provider); w.Write(r.Model); w.Write(r.Input);
                        w.Write(r.Output); w.Write(r.CacheRead); w.Write(r.Write5m); w.Write(r.Write1h); w.Write(r.Fast);
                    }
                }
                w.Write(Codex is not null);
                if (Codex is { } c)
                {
                    w.Write(c.Unix); w.Write(c.Plan); w.Write(c.Windows.Count);
                    foreach (var (pct, min, reset) in c.Windows) { w.Write(pct); w.Write(min); w.Write(reset); }
                }
            }
            File.Move(tmp, Paths.Cache, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
