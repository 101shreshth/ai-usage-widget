package aiusage.widget;

import android.app.NotificationManager;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;

/**
 * Keeps the line to the PC open for the widget and the notifications. Only while the screen is on, as nobody sees the
 * widget otherwise, and while a task is at work, to say when it needs the user. Where Android ends this, SyncJob still looks.
 */
public final class Live extends Service {
    private final BroadcastReceiver screen = new BroadcastReceiver() { @Override public void onReceive(Context c, Intent i) { update(); } };
    private final Handler main = new Handler(Looper.getMainLooper());
    private static volatile Live live;

    static boolean isWanted(Context c) {
        Figures f = Sync.last(c);
        return Sync.key(c) != null && (Widget.ids(c).length > 0 || Notes.isOn(c) || SignIn.isOn()) && (f == null || !f.off);
    }

    /** Android allows this while the app is open, after a tap on the widget, and after a restart. At other times nothing happens. */
    static void start(Context c) {
        if (!isWanted(c)) return;
        try { c.startForegroundService(new Intent(c, Live.class)); } catch (IllegalStateException | SecurityException e) { /* not now */ }
    }

    static void stop(Context c) { c.stopService(new Intent(c, Live.class)); }

    /** New figures came. */
    static void news() { Live l = live; if (l != null) l.main.post(() -> { if (live == l) l.take(); }); }

    @Override public IBinder onBind(Intent i) { return null; }

    @Override public void onCreate() {
        live = this;
        IntentFilter f = new IntentFilter(Intent.ACTION_SCREEN_ON);
        f.addAction(Intent.ACTION_SCREEN_OFF);
        registerReceiver(screen, f);
    }

    @Override public int onStartCommand(Intent i, int flags, int id) {
        try { startForeground(Notes.LIVE, Notes.live(this)); } catch (IllegalStateException | SecurityException e) { stopSelf(); return START_NOT_STICKY; }
        if (!isWanted(this)) { stopSelf(); return START_NOT_STICKY; }
        update();
        return START_STICKY;
    }

    @Override public void onDestroy() {
        live = null;
        main.removeCallbacksAndMessages(null);
        Line.use(this, "live", false);
        unregisterReceiver(screen);
    }

    private void take() {
        if (!isWanted(this)) { stopSelf(); return; } // turned off on the PC
        getSystemService(NotificationManager.class).notify(Notes.LIVE, Notes.live(this));
        update();
    }

    private void update() {
        boolean isSeen = getSystemService(PowerManager.class).isInteractive(), isWaiting = !isSeen && Notes.isOn(this) && Notes.isAtWork(this);
        Line.use(this, "live", isSeen || isWaiting);
        main.removeCallbacksAndMessages(null);
        if (isWaiting) main.postDelayed(this::update, 10 * 60000); // the PC may have been turned off in the middle
    }
}
