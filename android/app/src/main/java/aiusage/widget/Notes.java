package aiusage.widget;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.Context;
import android.content.SharedPreferences;
import android.os.Bundle;
import java.util.List;
import org.json.JSONException;

/** The notifications: the task in progress, when it needs an answer, and what is about to run out. Off until the user turns them on. */
final class Notes {
    static final int LIVE = 1, ASKS = 2, TOLD = 100;
    private static final String TASK = "task", IDLE = "live", NEEDS = "needs", LIMITS = "limits";

    private Notes() { }

    static boolean isOn(Context c) { return Sync.kept(c).getBoolean("notes", false) && c.getSystemService(NotificationManager.class).areNotificationsEnabled(); }

    static void turn(Context c, boolean isOn) { Sync.kept(c).edit().putBoolean("notes", isOn).commit(); }

    private static NotificationManager open(Context c) {
        NotificationManager m = c.getSystemService(NotificationManager.class);
        channel(m, TASK, "Task in progress", "What Claude or Codex is working on, and its steps", NotificationManager.IMPORTANCE_DEFAULT); // Android keeps lower ones off the lock screen
        channel(m, NEEDS, "Needs your answer", "When Claude or Codex waits for you", NotificationManager.IMPORTANCE_HIGH);
        channel(m, LIMITS, "Limits and credits", "Before something runs out, and when you can go on", NotificationManager.IMPORTANCE_DEFAULT);
        channel(m, IDLE, "Live updates", "Shown while the widget is connected and nothing is at work", NotificationManager.IMPORTANCE_MIN);
        return m;
    }

    private static void channel(NotificationManager m, String id, String name, String about, int level) {
        NotificationChannel n = new NotificationChannel(id, name, level);
        n.setDescription(about);
        boolean isCalm = TASK.equals(id) || IDLE.equals(id); // it changes with every step, so it never makes a sound
        n.setShowBadge(!isCalm);
        if (isCalm) n.setSound(null, null);
        m.createNotificationChannel(n);
    }

    private static Figures.Task first(Context c) {
        Figures f = Sync.last(c);
        long now = System.currentTimeMillis();
        try {
            List<Figures.Task> all = f == null || f.off || f.isTaskOld(now) ? null : f.tasks(now);
            return all != null && !all.isEmpty() && all.get(0).isAtWork() ? all.get(0) : null;
        } catch (JSONException e) { return null; }
    }

    static boolean isAtWork(Context c) { return first(c) != null; }

    /** What Android shows as long as the line is open: the task and its steps, also on the lock screen. */
    static Notification live(Context c) {
        open(c);
        Figures.Task t = isOn(c) ? first(c) : null;
        Notification.Builder b = new Notification.Builder(c, t == null ? IDLE : TASK).setSmallIcon(R.drawable.note).setContentIntent(Widget.open(c)).setOngoing(true).setOnlyAlertOnce(true).setShowWhen(false);
        if (t == null) return b.setContentTitle("The widget is live").setContentText("Steps and limits change as your PC sends them.").build();
        boolean asks = "asks".equals(t.state);
        String where = t.count > 0 ? "Step " + t.step + " of " + t.count : t.app + " is working", state = asks ? "Needs you" : where;
        Figures.Step now = t.now();
        Bundle live = new Bundle();
        live.putBoolean("android.requestPromotedOngoing", true);
        b.setContentTitle(t.title).setContentText(state + (now == null ? "" : ": " + now.text)).setCategory(Notification.CATEGORY_PROGRESS);
        // No setProgress: folded up, its bar would take the place of the step
        if (t.count > 0) b.setStyle(new Notification.BigTextStyle().bigText(steps(t, state)));
        // A phone set to hide what is private on its lock screen shows only how far it is.
        b.addExtras(live); // Android 16 and later: also in the status bar
        return b.setVisibility(Notification.VISIBILITY_PRIVATE)
            .setPublicVersion(new Notification.Builder(c, TASK).setSmallIcon(R.drawable.note).setContentTitle(asks ? t.app + " needs you" : t.app + " is working").setContentText(t.count > 0 ? where : "").build()).build();
    }

    private static String steps(Figures.Task t, String state) {
        StringBuilder s = new StringBuilder(state);
        int at = Math.max(0, t.step - 1 - t.from), from = Math.max(0, Math.min(at - 2, t.steps.size() - 6));
        for (int i = from; i < Math.min(t.steps.size(), from + 6); i++) s.append('\n').append(i == at ? "● " : "done".equals(t.steps.get(i).state) ? "✓ " : "○ ").append(t.steps.get(i).text);
        return s.toString();
    }

    /** Says what is new in the figures, once. */
    static void news(Context c, Figures old, Figures fresh) {
        long now = System.currentTimeMillis();
        SharedPreferences kept = Sync.kept(c);
        try {
            long told = kept.getLong("toldAt", now), last = told;
            NotificationManager m = isOn(c) ? open(c) : null;
            for (Figures.Told t : fresh.told()) {
                last = Math.max(last, t.at);
                if (m == null || t.at <= told || now - t.at > 6 * 3600000L) continue;
                m.notify(TOLD + (int) (t.at / 1000 % 1000), new Notification.Builder(c, LIMITS).setSmallIcon(R.drawable.note).setContentTitle(t.title).setContentText(t.text).setStyle(new Notification.BigTextStyle().bigText(t.text)).setContentIntent(Widget.open(c)).setAutoCancel(true).setWhen(t.at).setShowWhen(true).build());
            }
            if (last != told || !kept.contains("toldAt")) kept.edit().putLong("toldAt", last).apply();
            if (m == null) return;

            Figures.Task asks = null;
            for (Figures.Task t : fresh.isTaskOld(now) ? List.<Figures.Task>of() : fresh.tasks(now)) if ("asks".equals(t.state)) { asks = t; break; }
            if (asks == null) { m.cancel(ASKS); return; }
            if (old != null) for (Figures.Task t : old.tasks(now)) if ("asks".equals(t.state) && t.started == asks.started && t.title.equals(asks.title)) return; // said already
            m.notify(ASKS, new Notification.Builder(c, NEEDS).setSmallIcon(R.drawable.note).setContentTitle(asks.app + " needs you").setContentText(asks.title).setContentIntent(Widget.open(c)).setAutoCancel(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE).setPublicVersion(new Notification.Builder(c, NEEDS).setSmallIcon(R.drawable.note).setContentTitle(asks.app + " needs you").build()).build());
        } catch (JSONException e) { /* the widget says that the app is out of date */ }
    }
}
