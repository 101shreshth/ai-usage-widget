using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>
/// Credits of a Higgsfield plan. Higgsfield offers them to apps through its official connector (MCP), where the
/// person signs in on Higgsfield's own page. The widget never sees the password, and only ever calls two tools
/// that read: "balance" and "transactions".
/// </summary>
public static class Higgsfield
{
    private const string Server = "https://mcp.higgsfield.ai/mcp", Scope = "openid email offline_access";

    /// <summary>Called as soon as a sign-in was renewed. The old one is worthless by then, so the new one has to be saved at once.</summary>
    public static Action? Renewed { get; set; }

    private sealed class Session
    {
        public string ClientId { get; set; } = "";
        public string? ClientSecret { get; set; }
        public string TokenUrl { get; set; } = "";
        public string Access { get; set; } = "";
        public string? Refresh { get; set; }
        public DateTimeOffset Expires { get; set; }
    }

    // ---- signing in ----

    /// <summary>A sign-in that waits for the person. Only who began it can finish it, as the verifier never leaves this PC.</summary>
    /// <param name="Page">Higgsfield's own page, where the person signs in.</param>
    public sealed record Begun(string Page, string State, string Verifier, string Redirect, string ClientId, string? ClientSecret, string TokenUrl);

    /// <summary>Opens the browser and waits for the person to approve. Returns what the link stores, to be encrypted.</summary>
    public static async Task<string> SignIn(CancellationToken stop)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var b = await Begin(((IPEndPoint)listener.LocalEndpoint).Port, stop);
        if (Links.IsTest) _ = Links.Http.GetAsync(Links.At(b.Page), stop);
        else Process.Start(new ProcessStartInfo(b.Page) { UseShellExecute = true })?.Dispose();
        return await Finish(b, await WaitForCode(listener, b.State, stop), stop);
    }

    /// <param name="port">Where the browser brings the answer, on the device that it runs on: this PC, or the phone.</param>
    public static async Task<Begun> Begin(int port, CancellationToken stop)
    {
        var about = await GetJson("https://mcp.higgsfield.ai/.well-known/oauth-protected-resource/mcp", stop);
        string issuer = about.GetProperty("authorization_servers")[0].GetString() ?? "";
        var server = await GetJson(Own(issuer) + "/.well-known/oauth-authorization-server", stop);
        string authorize = Own(Links.Text(server, "authorization_endpoint")), token = Own(Links.Text(server, "token_endpoint")), register = Own(Links.Text(server, "registration_endpoint"));

        string redirect = $"http://127.0.0.1:{port}/callback";
        using var asked = await Links.Http.PostAsync(Links.At(register), Json(new
        {
            client_name = "AI Usage Widget", client_uri = "https://github.com/" + Setup.Repo, redirect_uris = new[] { redirect },
            grant_types = new[] { "authorization_code", "refresh_token" }, response_types = new[] { "code" }, token_endpoint_auth_method = "none", scope = Scope,
        }), stop);
        if (!asked.IsSuccessStatusCode) throw new LinkException("Higgsfield didn't accept a sign-in from this app. Try again later.");
        var client = await Parse(asked, stop);
        string id = Links.Text(client, "client_id") ?? throw new LinkException("Higgsfield didn't accept a sign-in from this app. Try again later.");

        string verifier = Random(48), state = Random(24);
        string challenge = Url64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string page = $"{authorize}?response_type=code&client_id={Uri.EscapeDataString(id)}&redirect_uri={Uri.EscapeDataString(redirect)}&scope={Uri.EscapeDataString(Scope)}"
            + $"&state={state}&code_challenge={challenge}&code_challenge_method=S256&resource={Uri.EscapeDataString(Server)}";
        return new Begun(page, state, verifier, redirect, id, Links.Text(client, "client_secret"), token);
    }

    public static async Task<string> Finish(Begun b, string code, CancellationToken stop)
    {
        var s = new Session { ClientId = b.ClientId, ClientSecret = b.ClientSecret, TokenUrl = b.TokenUrl };
        await Exchange(s, new()
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = b.Redirect, ["code_verifier"] = b.Verifier, ["resource"] = Server,
        }, stop);
        return JsonSerializer.Serialize(s);
    }

    /// <summary>Sign-in details only ever go to Higgsfield itself, whatever an answer says.</summary>
    private static string Own(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "higgsfield.ai" || u.Host.EndsWith(".higgsfield.ai", StringComparison.Ordinal))
            ? url!.TrimEnd('/') : throw new LinkException("Higgsfield's sign-in has changed. Check for an update of this app.");

    private static async Task<string> WaitForCode(TcpListener listener, string state, CancellationToken stop)
    {
        while (true)
        {
            using var browser = await listener.AcceptTcpClientAsync(stop);
            browser.ReceiveTimeout = browser.SendTimeout = 5000;
            using var stream = browser.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true);
            string? first;
            try { first = await reader.ReadLineAsync(stop).AsTask().WaitAsync(TimeSpan.FromSeconds(5), stop); }
            catch (Exception e) when (e is TimeoutException or IOException) { continue; }
            string path = first?.Split(' ') is { Length: >= 2 } parts ? parts[1] : "";
            var q = path.StartsWith("/callback?", StringComparison.Ordinal)
                ? path["/callback?".Length..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')))
                : new Dictionary<string, string>();
            // Another page on this PC could call this address, so only the answer to this very request counts.
            bool isOurs = q.TryGetValue("state", out var back) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(back), Encoding.ASCII.GetBytes(state));
            bool isDone = isOurs && q.ContainsKey("code");
            string say = isDone ? "You are signed in. You can close this page and go back to the widget." : "Sign-in was not finished. You can close this page.";
            string html = $"<!doctype html><meta charset=utf-8><title>AI Usage</title><body style=\"font:16px system-ui;margin:15vh auto;max-width:28em;padding:0 1em\"><h1 style=\"font-size:20px\">AI Usage</h1><p>{say}</p>";
            byte[] bytes = Encoding.UTF8.GetBytes($"HTTP/1.1 {(isOurs ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(html)}\r\nConnection: close\r\n\r\n{html}");
            await stream.WriteAsync(bytes, stop);
            if (isDone) return q["code"];
            if (isOurs) throw new LinkException("The sign-in was cancelled.");
        }
    }

    private static async Task Exchange(Session s, Dictionary<string, string> form, CancellationToken stop)
    {
        form["client_id"] = s.ClientId;
        if (s.ClientSecret is { Length: > 0 } secret) form["client_secret"] = secret;
        using var res = await Links.Http.PostAsync(Links.At(Own(s.TokenUrl)), new FormUrlEncodedContent(form), stop);
        if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            throw new LinkException("Your Higgsfield sign-in has ended. Sign in again to go on.") { IsRefused = true };
        if (!res.IsSuccessStatusCode) throw new LinkException($"Higgsfield answered with error {(int)res.StatusCode}.");
        var d = await Parse(res, stop);
        s.Access = Links.Text(d, "access_token") ?? throw new LinkException("Higgsfield's reply wasn't in the expected format.");
        s.Refresh = Links.Text(d, "refresh_token") ?? s.Refresh;
        s.Expires = DateTimeOffset.UtcNow.AddSeconds(Links.Number(d, "expires_in") ?? 600);
    }

    // ---- reading ----

    public static async Task Read(LinkConfig c, ProviderView v)
    {
        var s = JsonSerializer.Deserialize<Session>(c.Key ?? throw new LinkException("This sign-in can't be read any more. Sign in again to go on.") { IsRefused = true })!;
        if (s.Expires < DateTimeOffset.UtcNow.AddMinutes(1)) await Renew(c, s);
        try { await ReadWith(s, c, v); }
        catch (LinkException e) when (e.IsRefused)
        {
            await Renew(c, s);
            await ReadWith(s, c, v);
        }
    }

    private static async Task Renew(LinkConfig c, Session s)
    {
        // A renewed sign-in replaces the old one, so only the running widget may do it.
        if (Paths.ReadOnly) throw new LinkException("Open the widget to refresh this sign-in.");
        if (s.Refresh is null) throw new LinkException("Your Higgsfield sign-in has ended. Sign in again to go on.") { IsRefused = true };
        await Exchange(s, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = s.Refresh, ["resource"] = Server }, CancellationToken.None);
        c.Key = JsonSerializer.Serialize(s);
        c.IsChanged = true;
        Renewed?.Invoke();
    }

    private static async Task ReadWith(Session s, LinkConfig c, ProviderView v)
    {
        string? chat = null;
        (_, chat) = await Call(s, null, 1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "ai-usage-widget", version = Setup.Version } });
        await Call(s, chat, null, "notifications/initialized", new { });

        var balance = await Tool(s, chat, 2, "balance", new { }, "credits") ?? throw new LinkException("Higgsfield's reply wasn't in the expected format.");
        Links.CreditsLeft(c, v, Links.Number(balance, "credits") ?? throw new LinkException("Higgsfield's reply wasn't in the expected format."));
        string plan = Links.Text(balance, "subscription_plan_type") ?? "";
        if (plan.Length > 0) v.Plan = char.ToUpperInvariant(plan[0]) + plan[1..].Replace('_', ' ');

        var from = DateTimeOffset.UtcNow.AddDays(-30);
        double? cursor = null;
        for (int page = 0; page < 10; page++)
        {
            // The balance is what matters most, so it is still shown when the list can't be read.
            if (await Tool(s, chat, 3 + page, "transactions", cursor is null ? new { size = 100 } : new { size = 100, cursor = (long)cursor }, "items") is not { } d) break;
            var items = Links.Items(d, "items").ToList();
            foreach (var i in items)
                if (Links.Text(i, "action") is "spend" or "refund" && DateTimeOffset.TryParse(Links.Text(i, "created_at"), CultureInfo.InvariantCulture, out var at) && at >= from)
                    v.Uses.Add(new UseRec(at, Links.Text(i, "display_name") ?? "Other", -(Links.Number(i, "credits") ?? 0)));
            cursor = Links.Number(d, "next_cursor");
            if (cursor is null || items.Count == 0 || (DateTimeOffset.TryParse(Links.Text(items[^1], "created_at"), CultureInfo.InvariantCulture, out var last) && last < from)) break;
        }
    }

    /// <summary>
    /// A tool answers with an object apart from the text, with JSON as text, or with both. The text may also be a
    /// sentence, or have one after the JSON. Returns the object that has the field asked for, or null.
    /// </summary>
    private static async Task<JsonElement?> Tool(Session s, string? chat, int id, string name, object args, string field)
    {
        var (d, _) = await Call(s, chat, id, "tools/call", new { name, arguments = args });
        var result = d.GetProperty("result");
        if (result.TryGetProperty("isError", out var bad) && bad.ValueKind == JsonValueKind.True) throw new LinkException("Higgsfield couldn't read your credits just now. It will try again.");
        var found = new List<JsonElement?>();
        if (result.TryGetProperty("structuredContent", out var apart)) found.Add(apart);
        found.AddRange(Links.Items(result, "content").Select(p => FirstObject(Links.Text(p, "text"))));
        return found.FirstOrDefault(o => o is { ValueKind: JsonValueKind.Object } x && x.TryGetProperty(field, out _));
    }

    /// <summary>The first JSON object in a text, whatever stands before or after it.</summary>
    private static JsonElement? FirstObject(string? text)
    {
        int at = text?.IndexOf('{') ?? -1;
        if (at < 0) return null;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text![at..]));
            using var doc = JsonDocument.ParseValue(ref reader);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    private static async Task<(JsonElement Reply, string? Chat)> Call(Session s, string? chat, int? id, string method, object args)
    {
        var body = new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = args };
        if (id is not null) body["id"] = id.Value;
        using var req = new HttpRequestMessage(HttpMethod.Post, Links.At(Server)) { Content = Json(body) };
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + s.Access);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
        req.Headers.TryAddWithoutValidation("MCP-Protocol-Version", "2025-06-18");
        if (chat is not null) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", chat);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var res = await Links.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new LinkException("Your Higgsfield sign-in has ended. Sign in again to go on.") { IsRefused = true };
        if (!res.IsSuccessStatusCode) throw new LinkException($"Higgsfield answered with error {(int)res.StatusCode}.");
        chat = res.Headers.TryGetValues("Mcp-Session-Id", out var given) ? given.First() : chat;
        if (id is null) return (default, chat);
        if (res.Content.Headers.ContentType?.MediaType != "text/event-stream") return (Checked(await Parse(res, limit.Token)), chat);

        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(limit.Token), Encoding.UTF8);
        var data = new StringBuilder();
        while (true)
        {
            string? line = await reader.ReadLineAsync(limit.Token);
            if (line?.StartsWith("data:", StringComparison.Ordinal) == true) { data.Append(line.AsSpan(5).TrimStart()).Append('\n'); continue; }
            if (line?.Length > 0) continue;
            // An event ends with an empty line or with the reply. Some are empty, or are about something else.
            var d = FirstObject(data.ToString());
            data.Clear();
            if (d is { } reply && Links.Number(reply, "id") == id) return (Checked(reply), chat);
            if (line is null) break;
        }
        throw new LinkException("Higgsfield's reply wasn't in the expected format.");
    }

    private static JsonElement Checked(JsonElement d) =>
        d.TryGetProperty("result", out _) ? d : throw new LinkException("Higgsfield couldn't read your credits just now. It will try again.");

    // ---- small helpers ----

    private static StringContent Json(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> GetJson(string url, CancellationToken stop)
    {
        using var res = await Links.Http.GetAsync(Links.At(url), stop);
        if (!res.IsSuccessStatusCode) throw new LinkException($"Higgsfield answered with error {(int)res.StatusCode}.");
        return await Parse(res, stop);
    }

    private static async Task<JsonElement> Parse(HttpResponseMessage res, CancellationToken stop)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(stop));
        return doc.RootElement.Clone();
    }

    private static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Random(int bytes) => Url64(RandomNumberGenerator.GetBytes(bytes));
}
