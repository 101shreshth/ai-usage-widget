using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiUsage;

public enum StepState { Pending, Current, Done }

public sealed record TaskStep(string Text, StepState State);

/// <summary>One chat that is being worked on, or has just finished.</summary>
public sealed record TaskView(string Path, int Slot, string App, string Title, bool IsWorking, bool NeedsYou, string Activity,
    DateTimeOffset Started, DateTimeOffset Last, IReadOnlyList<TaskStep> Steps)
{
    public int DoneCount => Steps.Count(s => s.State == StepState.Done);

    /// <summary>The step being worked on, counted from 1.</summary>
    public int Number
    {
        get
        {
            int i = Steps.ToList().FindIndex(s => s.State == StepState.Current);
            return i >= 0 ? i + 1 : Math.Min(Steps.Count, DoneCount + 1);
        }
    }

    public bool IsFinished => !IsWorking && DoneCount == Steps.Count;
}

/// <summary>
/// Follows the newest Claude Code and Codex logs to see which chat is working, on which step, and when it stops.
/// Chat titles and steps stay in memory and are never saved. They leave this PC only encrypted, for the user's own phone
/// and only if the user turned that on: see Phone.cs.
/// </summary>
public sealed class TaskWatch
{
    /// <summary>A long chat is joined this far back, which is enough to find the plan it is on.</summary>
    private const int LookBack = 64_000_000, Block = 8_000_000;
    private static readonly TimeSpan ListEvery = TimeSpan.FromSeconds(8), Quiet = TimeSpan.FromMinutes(20), ShowFinished = TimeSpan.FromMinutes(10);

    private sealed class Chat
    {
        public string Path = "", Id = "", Title = "", Folder = "", Activity = "";
        public bool IsCodex, IsIgnored, IsWorking, NeedsYou, StepsAreOld;
        public long Offset = -1;
        public DateTimeOffset Started, Last;
        public List<TaskStep> Steps = new();
        public Dictionary<string, string> Creating = new();
        public List<string> StepIds = new();
    }

    private readonly Dictionary<string, Chat> _chats = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _codexTitles = new();
    private DateTime _codexTitlesAt;
    private DateTimeOffset _listedAt;

    public IReadOnlyList<TaskView> Read(DateTimeOffset now)
    {
        if (now - _listedAt >= ListEvery) { List(now); _listedAt = now; }
        foreach (var c in _chats.Values) if (!c.IsIgnored) ReadNew(c);

        return _chats.Values.Where(c => !c.IsIgnored && c.Last > default(DateTimeOffset))
            .Select(c => View(c, now))
            .Where(t => t.IsWorking || now - t.Last < ShowFinished)
            .OrderByDescending(t => t.IsWorking).ThenByDescending(t => t.IsWorking && t.Steps.Count > 0)
            .ThenByDescending(t => t.IsWorking ? t.Started : t.Last).ToList();
    }

    private TaskView View(Chat c, DateTimeOffset now)
    {
        // A chat that was closed halfway never logs an end, so silence counts as one.
        bool isWorking = c.IsWorking && now - c.Last < Quiet;
        var steps = c.StepsAreOld ? new List<TaskStep>() : c.Steps.ToList();
        // Ending the reply ends its last step.
        if (!c.IsWorking && steps.Count > 0 && steps.All(s => s.State != StepState.Pending))
            steps = steps.Select(s => s with { State = StepState.Done }).ToList();
        string title = c.IsCodex && _codexTitles.TryGetValue(c.Id, out var known) ? known : c.Title;
        if (title.Length == 0) title = c.Folder.Length > 0 ? c.Folder : c.IsCodex ? "Codex chat" : "Claude chat";
        // A chat that began with a link is named after it; the front part says the least.
        title = Regex.Replace(title.Trim(), @"^https?://(www\.)?", "");
        return new TaskView(c.Path, c.IsCodex ? 2 : 1, c.IsCodex ? "Codex" : "Claude", title, isWorking, isWorking && c.NeedsYou, c.Activity, c.Started, c.Last, steps);
    }

    // ---- files ----

    private void List(DateTimeOffset now)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string dir, bool isCodex)
        {
            if (!Directory.Exists(dir)) return;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var path in Directory.EnumerateFiles(dir, "*.jsonl", options))
            {
                if (path.Contains(Path.DirectorySeparatorChar + "subagents" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (now.UtcDateTime - File.GetLastWriteTimeUtc(path) > Quiet + ShowFinished) continue;
                found.Add(path);
                if (!_chats.ContainsKey(path)) _chats[path] = new Chat { Path = path, IsCodex = isCodex };
            }
        }
        try
        {
            Add(Path.Combine(Paths.Claude, "projects"), false);
            Add(Path.Combine(Paths.Codex, "sessions"), true);
            foreach (var gone in _chats.Keys.Where(k => !found.Contains(k)).ToList()) _chats.Remove(gone);
            ReadCodexTitles();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ReadCodexTitles()
    {
        string path = Path.Combine(Paths.Codex, "session_index.jsonl");
        if (!File.Exists(path)) return;
        var at = File.GetLastWriteTimeUtc(path);
        if (at == _codexTitlesAt) return;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        while (r.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (Str(doc.RootElement, "id") is { } id && Str(doc.RootElement, "thread_name") is { Length: > 0 } name) _codexTitles[id] = name;
            }
            catch (JsonException) { }
        }
        _codexTitlesAt = at;
    }

    private static void ReadNew(Chat c)
    {
        try
        {
            using var fs = new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            if (c.Offset > fs.Length) c.Offset = -1;
            bool isFirst = c.Offset < 0;
            if (isFirst)
            {
                c.Offset = Math.Max(0, fs.Length - LookBack);
                if (c.IsCodex && c.Offset > 0) ReadFirstLine(fs, c);
                if (c.IsIgnored) return;
            }
            if (fs.Length == c.Offset) return;
            bool isInsideLine = isFirst && c.Offset > 0;
            var buf = new byte[Math.Min(fs.Length - c.Offset, Block)];
            while (c.Offset < fs.Length)
            {
                fs.Seek(c.Offset, SeekOrigin.Begin);
                int have = fs.ReadAtLeast(buf, buf.Length, false), start = 0;
                if (isInsideLine) start = buf.AsSpan(0, have).IndexOf((byte)'\n') + 1;
                isInsideLine = false;
                while (start < have)
                {
                    int i = buf.AsSpan(start, have - start).IndexOf((byte)'\n');
                    // A line longer than the whole block holds no step or state; go past it.
                    if (i < 0) { if (start == 0 && have == Block) start = have; break; }
                    OnLine(c, buf.AsSpan(start, i));
                    start += i + 1;
                }
                if (start == 0) break; // the last line is still being written
                c.Offset += start;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Codex describes the chat on the first line of its log.</summary>
    private static void ReadFirstLine(FileStream fs, Chat c)
    {
        var buf = new byte[1 << 20];
        int have = fs.ReadAtLeast(buf, buf.Length, false), end = buf.AsSpan(0, have).IndexOf((byte)'\n');
        if (end > 0) OnLine(c, buf.AsSpan(0, end));
    }

    private static void OnLine(Chat c, ReadOnlySpan<byte> line)
    {
        if (line.Length < 2) return;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return;
            var at = DateTimeOffset.TryParse(Str(o, "timestamp"), out var t) ? t : c.Last;
            if (c.IsCodex) OnCodex(c, o, at);
            else OnClaude(c, o, at);
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
    }

    private static void Begin(Chat c, DateTimeOffset at, bool isNewRequest)
    {
        if (!c.IsWorking)
        {
            if (isNewRequest || at - c.Last > TimeSpan.FromMinutes(2)) c.Started = at;
            if (isNewRequest) c.StepsAreOld = true; // until the reply touches its plan again
            c.IsWorking = true;
            c.Activity = "Thinking";
        }
        c.NeedsYou = false;
        c.Last = at;
    }

    private static void End(Chat c, DateTimeOffset at)
    {
        c.IsWorking = c.NeedsYou = false;
        c.Last = at;
    }

    // ---- Claude Code ----

    private static void OnClaude(Chat c, JsonElement o, DateTimeOffset at)
    {
        if (o.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) return;
        switch (Str(o, "type"))
        {
            case "custom-title": c.Title = Str(o, "customTitle") ?? c.Title; return;
            case "ai-title": if (c.Title.Length == 0) c.Title = Str(o, "aiTitle") ?? ""; return;
            case "system" when Str(o, "subtype") is "turn_duration" or "stop_hook_summary": End(c, at); return;
            case "user": OnClaudeUser(c, o, at); return;
            case "assistant": OnClaudeReply(c, o, at); return;
        }
    }

    private static void OnClaudeUser(Chat c, JsonElement o, DateTimeOffset at)
    {
        if (Str(o, "cwd") is { Length: > 0 } cwd) c.Folder = Path.GetFileName(cwd.TrimEnd('\\', '/'));
        if (o.TryGetProperty("isMeta", out var meta) && meta.ValueKind == JsonValueKind.True) return;
        if (!o.TryGetProperty("message", out var m) || !m.TryGetProperty("content", out var content)) return;

        string text = "";
        if (content.ValueKind == JsonValueKind.String) text = content.GetString() ?? "";
        else if (content.ValueKind == JsonValueKind.Array)
            foreach (var part in content.EnumerateArray())
            {
                if (Str(part, "type") == "tool_result")
                {
                    OnClaudeResult(c, part);
                    c.NeedsYou = false;
                    c.Last = at;
                    return;
                }
                if (text.Length == 0) text = Str(part, "text") ?? "";
            }

        if (text.StartsWith("[Request interrupted", StringComparison.Ordinal)) { End(c, at); return; }
        // Commands such as /model answer without starting any work.
        if (text.StartsWith("<local-command", StringComparison.Ordinal) || text.StartsWith("<command-", StringComparison.Ordinal)) return;
        bool isAutomatic = o.TryGetProperty("origin", out var origin) && origin.ValueKind == JsonValueKind.Object && Str(origin, "kind") is { } kind && kind != "human";
        bool isSummary = o.TryGetProperty("isCompactSummary", out var s) && s.ValueKind == JsonValueKind.True;
        Begin(c, at, !isAutomatic && !isSummary);
    }

    private static void OnClaudeReply(Chat c, JsonElement o, DateTimeOffset at)
    {
        if (!o.TryGetProperty("message", out var m)) return;
        Begin(c, at, false);
        if (m.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var part in content.EnumerateArray())
                switch (Str(part, "type"))
                {
                    case "thinking": c.Activity = "Thinking"; break;
                    case "text": c.Activity = "Writing"; break;
                    case "tool_use" when Str(part, "name") is { } name && part.TryGetProperty("input", out var input):
                        if (!ReadPlan(c, name, input, Str(part, "id") ?? "")) c.Activity = Doing(name) ?? c.Activity;
                        c.NeedsYou = name is "AskUserQuestion" or "ExitPlanMode";
                        break;
                }
        if (Str(m, "stop_reason") is { } stop && stop is not ("tool_use" or "pause_turn")) End(c, at);
    }

    private static string? Doing(string tool) => tool switch
    {
        "Bash" or "PowerShell" => "Running a command",
        "Read" or "Grep" or "Glob" => "Reading files",
        "Edit" or "Write" or "NotebookEdit" => "Editing files",
        "WebSearch" or "WebFetch" => "Searching the web",
        "Agent" or "Task" or "Workflow" => "Working with helpers",
        "AskUserQuestion" => "Waiting for your answer",
        "ExitPlanMode" => "Waiting for you to approve the plan",
        "ToolSearch" => null,
        _ when tool.Contains("browser", StringComparison.OrdinalIgnoreCase) || tool.Contains("chrome", StringComparison.OrdinalIgnoreCase) => "Using the browser",
        _ when tool.StartsWith("mcp__", StringComparison.Ordinal) => "Using a connected app",
        _ => null,
    };

    /// <summary>Claude Code has had several task lists; each has its own tool. Returns false for any other tool.</summary>
    private static bool ReadPlan(Chat c, string tool, JsonElement input, string callId)
    {
        switch (tool)
        {
            case "mcp__ccd_turn__update_plan":
                if (input.TryGetProperty("items", out var items)) SetSteps(c, items, "content");
                else
                {
                    if (input.TryGetProperty("advance", out var go) && go.ValueKind == JsonValueKind.True)
                    {
                        int i = c.Steps.FindIndex(s => s.State == StepState.Current);
                        if (i >= 0) c.Steps[i] = c.Steps[i] with { State = StepState.Done };
                        Start(c, c.Steps.FindIndex(s => s.State == StepState.Pending));
                    }
                    if (input.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.Array)
                        foreach (var n in done.EnumerateArray())
                            if (n.GetInt32() - 1 is var i && i >= 0 && i < c.Steps.Count) c.Steps[i] = c.Steps[i] with { State = StepState.Done };
                    if (input.TryGetProperty("start", out var start) && start.ValueKind == JsonValueKind.Number) Start(c, start.GetInt32() - 1);
                }
                break;
            case "TodoWrite":
                if (input.TryGetProperty("todos", out var todos)) SetSteps(c, todos, "content");
                break;
            case "TaskCreate":
                c.Creating[callId] = Str(input, "subject") ?? "Step";
                break;
            case "TaskUpdate":
                int at = c.StepIds.IndexOf(Str(input, "taskId") ?? "");
                if (at < 0 || at >= c.Steps.Count) break;
                if (Str(input, "status") == "deleted") { c.Steps.RemoveAt(at); c.StepIds.RemoveAt(at); }
                else c.Steps[at] = new TaskStep(Str(input, "subject") ?? c.Steps[at].Text, State(Str(input, "status")) ?? c.Steps[at].State);
                break;
            case "TaskList" or "TaskGet": return true;
            default: return false;
        }
        c.StepsAreOld = false;
        return true;
    }

    /// <summary>A new task's number is only known from the tool's answer.</summary>
    private static void OnClaudeResult(Chat c, JsonElement part)
    {
        if (c.Creating.Count == 0 || !c.Creating.Remove(Str(part, "tool_use_id") ?? "", out var subject)) return;
        var found = Regex.Match(part.TryGetProperty("content", out var content) ? content.ToString() : "", @"#(\d+)");
        if (!found.Success) return;
        if (c.StepIds.Count != c.Steps.Count || c.Steps.All(s => s.State == StepState.Done)) { c.Steps.Clear(); c.StepIds.Clear(); }
        c.Steps.Add(new TaskStep(subject, StepState.Pending));
        c.StepIds.Add(found.Groups[1].Value);
    }

    // ---- Codex ----

    private static void OnCodex(Chat c, JsonElement o, DateTimeOffset at)
    {
        if (!o.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;
        string? kind = Str(p, "type");
        switch (Str(o, "type"))
        {
            case "session_meta":
                c.Id = Str(p, "id") ?? "";
                if (Str(p, "cwd") is { Length: > 0 } cwd) c.Folder = Path.GetFileName(cwd.TrimEnd('\\', '/'));
                // Helpers that Codex starts by itself have a log of their own.
                c.IsIgnored = p.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object && source.TryGetProperty("subagent", out _);
                break;
            case "event_msg" when kind == "task_started": Begin(c, at, true); break;
            case "event_msg" when kind is "task_complete" or "turn_aborted": End(c, at); break;
            case "event_msg" when kind == "item_completed" && c.IsWorking && p.TryGetProperty("item", out var item):
                c.Last = at;
                c.Activity = Str(item, "type") switch
                {
                    "Reasoning" => "Thinking",
                    "CommandExecution" => "Running commands",
                    "FileChange" => "Editing files",
                    "AgentMessage" => "Writing",
                    "WebSearch" => "Searching the web",
                    "McpToolCall" => "Using a connected app",
                    _ => c.Activity,
                };
                break;
            case "response_item" when kind == "function_call" && Str(p, "name") == "update_plan" && Str(p, "arguments") is { } json:
                using (var doc = JsonDocument.Parse(json))
                    if (doc.RootElement.TryGetProperty("plan", out var plan)) { SetSteps(c, plan, "step"); c.StepsAreOld = false; }
                break;
        }
    }

    // ---- steps ----

    private static void SetSteps(Chat c, JsonElement list, string textKey)
    {
        if (list.ValueKind != JsonValueKind.Array) return;
        c.Steps = list.EnumerateArray().Select(s => new TaskStep(Str(s, textKey) ?? "", State(Str(s, "status")) ?? StepState.Pending)).Where(s => s.Text.Length > 0).ToList();
        c.StepIds.Clear();
    }

    private static void Start(Chat c, int i)
    {
        if (i >= 0 && i < c.Steps.Count) c.Steps[i] = c.Steps[i] with { State = StepState.Current };
    }

    private static StepState? State(string? s) => s switch
    {
        "completed" => StepState.Done, "in_progress" => StepState.Current, "pending" => StepState.Pending, _ => null,
    };

    private static string? Str(JsonElement o, string key) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
