package aiusage.widget;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.net.ConnectivityManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.DisplayMetrics;
import android.util.SizeF;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.RemoteViews;
import android.widget.Toast;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import org.json.JSONException;
import org.json.JSONObject;

/** The widget on the home screen. It shows as many rows as its size has room for. */
public final class Widget extends AppWidgetProvider {
    private static final String LOOK = "aiusage.widget.LOOK", COUNT = "aiusage.widget.COUNT";
    private static final int PLUS = 40; // the + of a counter, in dp
    private static final int TOP = 36, BAR = 12, LINE = 9, TABS = 32; // the line with the task or the answer, the bar of steps, the line below them, and what opens a part of the page, in dp
    private static final int MOST_STEPS = 8; // as on the PC
    private static final int[] BARS = { R.drawable.bar_s0, R.drawable.bar_s1, R.drawable.bar_s2, R.drawable.bar_s3, R.drawable.bar_s4, R.drawable.bar_s5, R.drawable.bar_s6, R.drawable.bar_s7 };
    private static final int[] DOTS = { R.drawable.dot_s0, R.drawable.dot_s1, R.drawable.dot_s2, R.drawable.dot_s3, R.drawable.dot_s4, R.drawable.dot_s5, R.drawable.dot_s6, R.drawable.dot_s7 };

    @Override public void onUpdate(Context c, AppWidgetManager m, int[] ids) {
        SyncJob.start(c);
        for (int id : ids) draw(c, m, id, false);
        SyncJob.now(c);
        Live.start(c);
    }

    @Override public void onAppWidgetOptionsChanged(Context c, AppWidgetManager m, int id, Bundle options) { draw(c, m, id, false); }

    @Override public void onDisabled(Context c) { if (!Notes.isOn(c)) { SyncJob.stop(c); Live.stop(c); } }

    @Override public void onReceive(Context c, Intent i) {
        if (Intent.ACTION_BOOT_COMPLETED.equals(i.getAction()) || Intent.ACTION_MY_PACKAGE_REPLACED.equals(i.getAction())) { if (Live.isWanted(c)) SyncJob.start(c); Live.start(c); return; }
        if (COUNT.equals(i.getAction())) { count(c, i.getData() == null ? null : i.getData().getLastPathSegment()); return; }
        if (!LOOK.equals(i.getAction())) { super.onReceive(c, i); return; }
        Live.start(c);
        boolean isOnline = c.getSystemService(ConnectivityManager.class).getActiveNetwork() != null;
        drawAll(c, isOnline);
        if (!isOnline) return;
        SyncJob.now(c);
        later(() -> { try { Line.ask(c, new JSONObject().put("do", "refresh")); } catch (IOException | JSONException e) { /* the last figures stay */ } });
    }

    /** One more message on a counter, as with the + on the PC. */
    private void count(Context c, String counter) {
        if (counter == null) return;
        Live.start(c); // so that the new count shows at once
        later(() -> {
            try { Line.ask(c, new JSONObject().put("do", "tap").put("service", counter).put("by", 1)); }
            catch (IOException | JSONException e) { new Handler(Looper.getMainLooper()).post(() -> Toast.makeText(c, "Not counted: this phone is offline.", Toast.LENGTH_SHORT).show()); }
        });
    }

    private void later(Runnable what) {
        PendingResult r = goAsync();
        new Thread(() -> { try { what.run(); } finally { if (r != null) r.finish(); } }).start();
    }

    static int[] ids(Context c) { return AppWidgetManager.getInstance(c).getAppWidgetIds(new ComponentName(c, Widget.class)); }

    static void drawAll(Context c, boolean isLooking) {
        for (int id : ids(c)) draw(c, AppWidgetManager.getInstance(c), id, isLooking);
    }

    private static void draw(Context c, AppWidgetManager m, int id, boolean isLooking) {
        Bundle o = m.getAppWidgetOptions(id);
        RemoteViews all = null;
        long now = System.currentTimeMillis();
        if (Build.VERSION.SDK_INT >= 31) {
            List<SizeF> sizes = o.getParcelableArrayList(AppWidgetManager.OPTION_APPWIDGET_SIZES);
            if (sizes != null && !sizes.isEmpty()) {
                Map<SizeF, RemoteViews> each = new HashMap<>();
                for (SizeF s : sizes.subList(0, Math.min(sizes.size(), 16))) each.put(s, view(c, (int) s.getWidth(), (int) s.getHeight(), isLooking, now));
                all = new RemoteViews(each);
            }
        }
        if (all == null) {
            int low = o.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT, 0), high = o.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT, 0);
            int slim = o.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH, 0), broad = o.getInt(AppWidgetManager.OPTION_APPWIDGET_MAX_WIDTH, 0);
            if (slim <= 0 || high <= 0) { slim = broad = 250; low = high = 110; } // some launchers say nothing at first
            all = new RemoteViews(view(c, broad, low, isLooking, now), view(c, slim, high, isLooking, now)); // on its side, upright
        }
        m.updateAppWidget(id, all);
    }

    /** The widget for one size, in dp. */
    static RemoteViews view(Context c, int width, int height, boolean isLooking, long now) {
        Figures f = Sync.last(c);
        if (Sync.key(c) == null) return message(c, height, "Connect it to your PC", "Tap to see how.");
        if (f == null) return message(c, height, "Waiting for your PC", "The figures come when the widget there sends them.");
        if (f.off) return message(c, height, "Turned off on your PC", "Turn on Phone in the widget’s settings there.");
        try { return figures(c, f, width, height, now, isLooking); }
        catch (JSONException e) { return message(c, height, "This app is out of date", "Your PC sends figures that it can’t read."); }
    }

    /** The task at work comes first, with as many of its steps as fit, then the limits closest to their end. */
    private static RemoteViews figures(Context c, Figures f, int width, int height, long now, boolean isLooking) throws JSONException {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.widget);
        boolean isSlim = width < 220;
        int line = (int) Math.ceil(sp(c, 14) * 1.25f) + 18, step = tall(c, 13), other = tall(c, 14); // a limit: its text, and its bar and padding
        int room = height - 16, inside = width - (isSlim ? 24 : 32);
        List<Figures.Task> tasks = f.tasks(now);
        Figures.Task task = !tasks.isEmpty() && tasks.get(0).isAtWork() ? tasks.get(0) : null;
        boolean hasTop = room >= TOP + (task == null ? line : (isSlim ? step : 0) + (task.count > 0 ? BAR + step : isSlim ? 0 : step));
        String state = f.state(now), at = Figures.when(c, f.at, now), old = (task == null ? f.isOld(now) : f.isTaskOld(now)) ? "as of " + at : null;
        String doing = task == null ? null : old != null ? old : status(c, task, now, false);

        v.setViewVisibility(R.id.top, hasTop ? View.VISIBLE : View.GONE);
        v.setViewVisibility(R.id.doing, task != null ? View.VISIBLE : View.GONE);
        if (task != null) {
            v.setImageViewResource(R.id.doing, mark(task));
            v.setContentDescription(R.id.head, task.app + ": " + task.title + ", " + doing);
        }
        v.setTextViewText(R.id.head, task != null ? task.title : state == null ? "You’re on track" : isSlim ? word(state) : f.head(now));
        v.setTextViewText(R.id.age, isLooking ? "Looking…" : task != null ? doing : old != null ? old : at);
        v.setViewVisibility(R.id.age, isSlim ? View.GONE : View.VISIBLE);
        v.setContentDescription(R.id.look, "Look for new figures. These are from " + at);
        v.setOnClickPendingIntent(R.id.look, PendingIntent.getBroadcast(c, 1, new Intent(c, Widget.class).setAction(LOOK), PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE));
        v.setOnClickPendingIntent(R.id.all, open(c));
        if (isSlim) { int side = Math.round(12 * c.getResources().getDisplayMetrics().density), end = side * 2 / 3; v.setViewPadding(R.id.all, side, end, side, end); }

        v.removeAllViews(R.id.rows);
        v.setInt(R.id.rows, "setGravity", hasTop ? Gravity.TOP : Gravity.CENTER_VERTICAL);
        int left = room - (hasTop ? TOP : 0), shown = 0;
        // Only where it costs little: a task keeps its steps and a limit, and without one there is room for four
        boolean hasTabs = hasTop && !isSlim && left - TABS >= (task == null ? 4 * line : (task.count > 0 ? BAR + LINE + (Math.min(task.steps.size(), MOST_STEPS) + 1) * step : 0) + line) && addTabs(c, v, f, inside);
        v.setViewVisibility(R.id.tabs, hasTabs ? View.VISIBLE : View.GONE);
        if (hasTabs) left -= TABS;
        if (task != null) {
            if (!hasTop) { v.addView(R.id.rows, task(c, task, old != null ? old : status(c, task, now, isSlim), inside)); left -= other; }
            else if (isSlim) { v.addView(R.id.rows, step(c, 0, doing, false, 1)); left -= step; }
            if (task.count > 0 && left >= BAR) { v.addView(R.id.rows, bar(c, task, inside)); left -= BAR; }
            left -= addSteps(c, v, task, left >= step + line ? left - line : left, step, inside - 17); // one limit stays in view
            shown = 1;
        }
        for (; shown < tasks.size() && left >= other + line * (task == null ? 3 : 1); shown++) { v.addView(R.id.rows, task(c, tasks.get(shown), status(c, tasks.get(shown), now, isSlim), inside)); left -= other; }

        List<Figures.Row> rows = Figures.most(f.rows(c, now), task == null ? Math.max(1, left / line) : left / line);
        if (shown > 0 && !rows.isEmpty() && left - rows.size() * line >= LINE) v.addView(R.id.rows, new RemoteViews(c.getPackageName(), R.layout.line));
        for (Figures.Row r : rows) v.addView(R.id.rows, row(c, r, inside, !isSlim, rows.stream().filter(x -> x.name.equals(r.name)).count() > 1));
        return v;
    }

    /** Tokens, credits, API costs and the settings, each one tap away. False when they don't fit side by side. */
    private static boolean addTabs(Context c, RemoteViews v, Figures f, int width) throws JSONException {
        List<String> parts = f.parts();
        v.removeAllViews(R.id.tabs);
        if (parts.isEmpty()) return false;
        parts.add("Settings");
        float wide = 0;
        for (String p : parts) wide += wide(c, p, 13, false) + 12;
        if (wide > width) return false;
        for (String p : parts) {
            RemoteViews tab = new RemoteViews(c.getPackageName(), R.layout.tab);
            tab.setTextViewText(R.id.tab, p);
            tab.setOnClickPendingIntent(R.id.tab, open(c, p));
            v.addView(R.id.tabs, tab);
        }
        return true;
    }

    /** "Step 3 of 5", "Needs you", "since 14:11" or "finished 14:25". */
    private static String status(Context c, Figures.Task t, long now, boolean isShort) {
        if ("asks".equals(t.state)) return "Needs you";
        if (t.isAtWork()) return t.count == 0 ? "since " + Figures.when(c, t.started, now) : (isShort ? "" : "Step ") + t.step + " of " + t.count;
        return ("paused".equals(t.state) ? "paused " : "finished ") + Figures.when(c, t.last, now);
    }

    private static int mark(Figures.Task t) { return "asks".equals(t.state) ? R.drawable.mark_asks : t.slot >= 0 && t.slot < DOTS.length ? DOTS[t.slot] : R.drawable.dot_s; }

    /** A chat on one line. */
    private static RemoteViews task(Context c, Figures.Task t, String status, int width) {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.task);
        v.setImageViewResource(R.id.dot, mark(t));
        v.setTextViewText(R.id.title, t.title);
        v.setTextViewText(R.id.status, status);
        v.setViewVisibility(R.id.status, width - 25 - wide(c, status, 13, false) >= 40 ? View.VISIBLE : View.GONE); // the name matters more
        v.setContentDescription(R.id.task, t.app + ": " + t.title + ", " + status);
        return v;
    }

    /** One part for each step, or one bar when they would get too small. */
    private static RemoteViews bar(Context c, Figures.Task t, int width) {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.steps);
        int color = t.slot >= 0 && t.slot < BARS.length ? BARS[t.slot] : R.drawable.bar_s;
        boolean isOne = width / t.count < 8;
        for (int i = 0; i < (isOne ? 1 : t.count); i++) {
            RemoteViews part = new RemoteViews(c.getPackageName(), R.layout.part);
            int at = i - t.from;
            String state = isOne ? "done" : at < 0 ? "done" : at < t.steps.size() ? t.steps.get(at).state : "";
            if (!state.isEmpty()) {
                part.setImageViewResource(R.id.part, color);
                part.setInt(R.id.part, "setImageLevel", isOne ? 10000 * (t.step - 1) / t.count : 10000);
                if (state.equals("now")) part.setInt(R.id.part, "setImageAlpha", 128);
            }
            v.addView(R.id.steps, part);
        }
        return v;
    }

    /** The step it is on, and those around it. Gives back the height they take. */
    private static int addSteps(Context c, RemoteViews v, Figures.Task t, int room, int height, int width) {
        int all = t.steps.size(), fit = Math.min(room / height, MOST_STEPS + 1), at = Math.max(0, Math.min(all - 1, t.step - 1 - t.from));
        if (all == 0 || fit < 1) return 0;
        int lines = fit > 1 && wide(c, t.steps.get(at).text, 13, true) > width ? 2 : 1, count = Math.min(all, Math.min(MOST_STEPS, fit - lines + 1));
        int from = Math.max(0, Math.min(all - count, count > 2 ? at - 1 : at));
        for (int i = from; i < from + count; i++) {
            Figures.Step s = t.steps.get(i);
            boolean isNow = i == at;
            v.addView(R.id.rows, step(c, isNow ? mark(t) : "done".equals(s.state) ? R.drawable.mark_done : R.drawable.mark_next, s.text, isNow, lines));
        }
        return (count - 1) * height + height + (lines - 1) * (height - 2);
    }

    private static RemoteViews step(Context c, int mark, String text, boolean isNow, int lines) {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.step);
        if (mark != 0) v.setImageViewResource(R.id.mark, mark);
        v.setViewVisibility(R.id.mark, mark != 0 ? View.VISIBLE : View.GONE);
        v.setViewVisibility(R.id.now, isNow ? View.VISIBLE : View.GONE);
        v.setViewVisibility(R.id.soft, isNow ? View.GONE : View.VISIBLE);
        v.setTextViewText(isNow ? R.id.now : R.id.soft, text);
        if (isNow) v.setInt(R.id.now, "setMaxLines", lines);
        if (mark != 0) v.setContentDescription(R.id.step, text + (isNow ? ", now" : mark == R.drawable.mark_done ? ", done" : ", still to come"));
        return v;
    }

    /** The height of one line of text with its padding, in dp. */
    private static int tall(Context c, int size) { return (int) Math.ceil(sp(c, size) * 1.36f) + 2; }

    /** One row. What doesn't fit next to the name and the number is left out, the least important first. */
    private static RemoteViews row(Context c, Figures.Row r, int width, boolean hasDot, boolean isOneOfSeveral) {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.row);
        boolean hasPlus = r.counter != null && width >= 190; // otherwise nothing is left for the name
        v.setViewVisibility(R.id.plus, hasPlus ? View.VISIBLE : View.GONE);
        if (hasPlus) {
            width -= PLUS;
            v.setContentDescription(R.id.plus, "Count one message for " + r.name);
            v.setOnClickPendingIntent(R.id.plus, PendingIntent.getBroadcast(c, 3, new Intent(c, Widget.class).setAction(COUNT).setData(Uri.parse("aiusage://count/" + r.counter)), PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE));
        }
        boolean hasSlot = r.slot >= 0 && r.slot < BARS.length, hasBar = r.used >= 0, isBad = "almost".equals(r.state) || "out".equals(r.state);
        float room = width - (hasDot ? 17 : 0) - wide(c, r.value, 14, true) - 8, name = wide(c, r.name, 14, true);
        String detail = r.detail, note = r.note == null ? "" : r.note, slim = detail == null ? null : detail.replace(" limit", "");
        float more = note.isEmpty() ? 0 : 8 + wide(c, note, 13, false);
        if (detail != null && name + 6 + wide(c, detail, 14, false) + more > room) detail = slim;
        float used = name + (detail == null ? 0 : 6 + wide(c, detail, 14, false));
        boolean hasNote = more > 0 && used + more <= room;
        float left = room - used + name; // for the name, when the detail has to stay to tell two limits of one service apart
        if (used > room && isOneOfSeveral && left >= 30) v.setInt(R.id.name, "setMaxWidth", Math.round(left * c.getResources().getDisplayMetrics().density));
        else if (used > room) detail = null;

        v.setImageViewResource(R.id.dot, hasSlot ? DOTS[r.slot] : R.drawable.dot_s);
        v.setViewVisibility(R.id.dot, hasDot ? View.VISIBLE : View.GONE);
        v.setTextViewText(R.id.name, r.name);
        v.setTextViewText(R.id.detail, detail);
        v.setViewVisibility(R.id.detail, detail != null ? View.VISIBLE : View.GONE);
        v.setTextViewText(R.id.note, note);
        v.setViewVisibility(R.id.note, hasNote ? View.VISIBLE : View.GONE);
        v.setTextViewText(R.id.value, r.value);
        v.setViewVisibility(R.id.track, hasBar ? View.VISIBLE : View.GONE);
        if (hasBar) {
            v.setImageViewResource(R.id.bar, isBad ? R.drawable.bar_crit : r.state != null ? R.drawable.bar_warn : hasSlot ? BARS[r.slot] : R.drawable.bar_s);
            v.setInt(R.id.bar, "setImageLevel", (int) Math.round(r.used * 100));
        }
        List<String> said = new ArrayList<>(Collections.singletonList(r.name));
        if (r.detail != null) said.add(r.detail);
        said.add(hasBar ? r.value + " used" : r.value);
        if (r.state != null) said.add(word(r.state));
        if (!note.isEmpty()) said.add(note);
        v.setContentDescription(R.id.row, String.join(", ", said));
        v.setOnClickPendingIntent(R.id.row, open(c, r.name.startsWith("Tokens") ? "Tokens" : r.name));
        return v;
    }

    /** The same words as on the phone page. */
    private static String word(String state) {
        switch (state) { case "low": return "Running low"; case "fast": return "Runs out early"; case "almost": return "Almost used up"; default: return "Used up"; }
    }

    /** A text size in dp, with the text size chosen in Android's settings. */
    private static float sp(Context c, int size) {
        DisplayMetrics d = c.getResources().getDisplayMetrics();
        return TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, size, d) / d.density;
    }

    /** The width of a text in dp, and a little more: some phones use a wider font. */
    private static float wide(Context c, String s, int size, boolean isMedium) {
        Paint p = new Paint();
        p.setTextSize(sp(c, size) * 10);
        p.setTypeface(Typeface.create(isMedium ? "sans-serif-medium" : "sans-serif", Typeface.NORMAL));
        return p.measureText(s) / 10 * 1.04f + 1;
    }

    private static RemoteViews message(Context c, int height, String title, String text) {
        RemoteViews v = new RemoteViews(c.getPackageName(), R.layout.message);
        v.setTextViewText(R.id.title, title);
        v.setTextViewText(R.id.text, text);
        v.setViewVisibility(R.id.text, height >= 80 ? View.VISIBLE : View.GONE);
        v.setOnClickPendingIntent(R.id.all, open(c));
        return v;
    }

    static PendingIntent open(Context c) { return open(c, ""); }

    /** Opens the page at a service, or at the top, where the task is. */
    private static PendingIntent open(Context c, String name) {
        return PendingIntent.getActivity(c, 0, new Intent(c, MainActivity.class).setAction(Intent.ACTION_VIEW).setData(new Uri.Builder().scheme("aiusage").authority("show").appendPath(name).build()), PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
    }
}
