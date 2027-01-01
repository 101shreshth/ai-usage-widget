package aiusage.widget;

import android.content.Context;
import android.icu.text.CompactDecimalFormat;
import android.text.format.DateFormat;
import java.text.NumberFormat;
import java.time.Instant;
import java.time.LocalDate;
import java.time.ZoneId;
import java.time.temporal.ChronoUnit;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** What the PC sent, as rows for the widget. docs/phone/phone.js reads the same figures for the page. */
final class Figures {
    /** One row: a limit with its bar, or only a number. */
    static final class Row {
        int slot, urgency;
        String name, detail, value, note, state; // state: null, low, fast, almost or out
        double used = -1; // below 0: no bar
        String counter; // the name of a counter, which has a + on the widget
    }

    /** A chat that Claude Code or Codex is working on, or has just finished. */
    static final class Task {
        String title, app, state; // state: works, asks, paused or done
        int slot, step, count, from; // step counts from 1. Without steps, count is 0. The steps before "from" weren't sent.
        long started, last;
        final List<Step> steps = new ArrayList<>();

        /** The step it is on. Null without a plan. */
        Step now() { int i = step - 1 - from; return i >= 0 && i < steps.size() ? steps.get(i) : null; }

        boolean isAtWork() { return "works".equals(state) || "asks".equals(state); }
    }

    static final class Step { String text, state; } // state: done, now or empty

    /** Something the PC said in a message of its own. */
    static final class Told { long at; String title, text; }

    private static final List<String> STATES = Arrays.asList("low", "fast", "almost", "out");

    final int version;
    final long at;
    final boolean off;
    private final JSONObject all;

    Figures(String json) throws JSONException {
        all = new JSONObject(json);
        version = all.optInt("version");
        at = time(all.getString("at"));
        off = all.optBoolean("off");
    }

    static long time(String iso) throws JSONException {
        try { return Instant.parse(iso).toEpochMilli(); } catch (RuntimeException e) { throw new JSONException("time"); }
    }

    /** The PC sends at least once an hour while it is on. */
    boolean isOld(long now) { return now - at > 75 * 60000; }

    /** While a chat is at work the PC sends at least every 20 minutes, or a little later on a very busy day. */
    boolean isTaskOld(long now) { return now - at > 35 * 60000; }

    /** The chats in the order of the PC's widget, those at work first. None once the PC has been silent for hours. */
    List<Task> tasks(long now) throws JSONException {
        List<Task> tasks = new ArrayList<>();
        if (now - at > 3 * 3600000L) return tasks;
        for (JSONObject o : list(all, "tasks")) {
            Task t = new Task();
            t.title = o.getString("title");
            t.app = o.optString("app");
            t.state = o.optString("state");
            t.slot = o.optInt("slot", -1);
            t.step = o.optInt("step");
            t.count = o.optInt("count");
            t.from = o.optInt("from");
            t.started = time(o.getString("started"));
            if (!t.isAtWork() && now - (t.last = time(o.getString("last"))) > 30 * 60000) continue;
            for (JSONObject s : list(o, "steps")) {
                Step step = new Step();
                step.text = s.getString("text");
                step.state = s.optString("state");
                t.steps.add(step);
            }
            tasks.add(t);
        }
        return tasks;
    }

    /** The parts of the page below the limits, named as there. */
    List<String> parts() throws JSONException {
        List<String> parts = new ArrayList<>();
        JSONObject tokens = all.optJSONObject("tokens");
        if (tokens != null && !list(tokens, "series").isEmpty()) parts.add("Tokens");
        for (String[] p : new String[][] { { "credits", "Credits" }, { "costs", "API costs" } })
            for (JSONObject v : list(all, "services")) if (p[0].equals(v.optString("kind")) && !parts.contains(p[1])) parts.add(p[1]);
        return parts;
    }

    List<Told> told() throws JSONException {
        List<Told> out = new ArrayList<>();
        for (JSONObject o : list(all, "told")) {
            Told t = new Told();
            t.at = time(o.getString("at"));
            t.title = o.getString("title");
            t.text = o.optString("text");
            out.add(t);
        }
        return out;
    }

    /** What is most likely to stop you, such as "Claude’s weekly limit is used up". Null when nothing is. */
    String head(long now) throws JSONException { JSONObject l = worst(now); return l == null ? null : l.getString("head"); }

    String state(long now) throws JSONException { JSONObject l = worst(now); return l == null ? null : l.getString("state"); }

    private JSONObject worst(long now) throws JSONException {
        JSONObject worst = null;
        int most = -1;
        for (String part : new String[] { "limits", "services" })
            for (JSONObject v : list(all, part))
                for (JSONObject l : list(v, "limits")) {
                    int s = isOver(l, now) ? -1 : STATES.indexOf(l.optString("state"));
                    if (s > most && l.has("head")) { most = s; worst = l; }
                }
        return worst;
    }

    /** Every row there is, in the order of the PC's widget. */
    List<Row> rows(Context c, long now) throws JSONException {
        List<Row> rows = new ArrayList<>();
        for (JSONObject v : list(all, "limits")) {
            for (JSONObject l : list(v, "limits")) rows.add(limit(c, v, l, now, !all.isNull("settings")));
            if (list(v, "limits").isEmpty() && v.has("value")) rows.add(number(v));
        }
        Row tokens = tokens(now);
        if (tokens != null) rows.add(tokens);
        for (JSONObject v : list(all, "services")) {
            List<JSONObject> limits = list(v, "limits");
            for (JSONObject l : limits) rows.add(limit(c, v, l, now, !all.isNull("settings")));
            if (limits.isEmpty() && v.has("value")) rows.add(number(v));
        }
        return rows;
    }

    private static Row number(JSONObject v) throws JSONException {
        Row r = new Row();
        r.slot = v.optInt("slot", -1);
        r.name = v.getString("name");
        r.value = v.getString("value");
        r.note = v.optString("unit");
        r.urgency = -2;
        return r;
    }

    /** The rows that fit: those closest to their end, still in the usual order so that none jumps around. */
    static List<Row> most(List<Row> rows, int count) {
        if (rows.size() <= count) return rows;
        List<Row> byNeed = new ArrayList<>(rows);
        byNeed.sort(Comparator.comparingInt((Row r) -> -r.urgency)); // keeps the order of equals
        Set<Row> keep = new HashSet<>(byNeed.subList(0, Math.max(0, count)));
        List<Row> out = new ArrayList<>();
        for (Row r : rows) if (keep.contains(r)) out.add(r);
        return out;
    }

    private static Row limit(Context c, JSONObject v, JSONObject l, long now, boolean canChange) throws JSONException {
        boolean isOver = isOver(l, now);
        Row r = new Row();
        r.slot = v.optInt("slot", -1);
        r.name = v.getString("name");
        r.detail = l.getString("name");
        r.used = isOver ? 0 : Math.max(0, Math.min(100, l.getDouble("used")));
        r.state = isOver || !STATES.contains(l.optString("state")) ? null : l.getString("state");
        r.value = Math.round(r.used) + "%";
        r.note = isOver ? "has reset" : l.has("resets") ? "until " + when(c, time(l.getString("resets")), now) : l.optString("detail");
        if (canChange && "counter".equals(v.optString("code"))) r.counter = v.optString("id", null);
        r.urgency = (STATES.indexOf(String.valueOf(r.state)) + 1) * 1000 + (int) r.used;
        return r;
    }

    private Row tokens(long now) throws JSONException {
        JSONObject t = all.optJSONObject("tokens");
        if (t == null || away(at, now) != 0) return null; // the PC's "today" is over
        long sum = 0;
        for (JSONObject s : list(t, "series")) { JSONArray hours = s.getJSONArray("hours"); for (int i = 0; i < hours.length(); i++) sum += hours.getLong(i); }
        if (sum == 0) return null;
        Row r = new Row();
        r.slot = -1;
        r.name = "Tokens today";
        r.value = CompactDecimalFormat.getInstance(Locale.getDefault(), CompactDecimalFormat.CompactStyle.SHORT).format(sum);
        r.note = "$" + money(t.getJSONObject("today").getDouble("usd")) + " at API prices";
        r.urgency = -1;
        return r;
    }

    private static String money(double usd) {
        NumberFormat f = NumberFormat.getInstance();
        int digits = usd >= 100 ? 0 : 2;
        f.setMinimumFractionDigits(digits);
        f.setMaximumFractionDigits(digits);
        return f.format(usd);
    }

    private static boolean isOver(JSONObject l, long now) throws JSONException { return l.has("resets") && time(l.getString("resets")) <= now; }

    private static long away(long t, long now) { return ChronoUnit.DAYS.between(day(now), day(t)); }

    private static LocalDate day(long t) { return Instant.ofEpochMilli(t).atZone(ZoneId.systemDefault()).toLocalDate(); }

    /** "16:24", "tomorrow", "Mon" or "7 Jan": the time only for today, as a widget has little room. */
    static String when(Context c, long t, long now) {
        long away = away(t, now);
        Date d = new Date(t);
        if (away == 0) return DateFormat.getTimeFormat(c).format(d);
        if (away == 1) return "tomorrow";
        if (away == -1) return "yesterday";
        return DateFormat.format(DateFormat.getBestDateTimePattern(Locale.getDefault(), away > 1 && away < 7 ? "EEE" : "dMMM"), d).toString();
    }

    private static List<JSONObject> list(JSONObject o, String name) throws JSONException {
        List<JSONObject> out = new ArrayList<>();
        JSONArray a = o.optJSONArray(name);
        for (int i = 0; a != null && i < a.length(); i++) out.add(a.getJSONObject(i));
        return out;
    }
}
