package aiusage.widget;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;

/** Looks for new figures about every 15 minutes while a widget is on the home screen, in case Live isn't running. */
public final class SyncJob extends JobService {
    private static final int ID = 1, NOW = 2;

    static void start(Context c) {
        JobScheduler jobs = c.getSystemService(JobScheduler.class);
        if (jobs.getPendingJob(ID) == null)
            jobs.schedule(new JobInfo.Builder(ID, new ComponentName(c, SyncJob.class)).setPeriodic(15 * 60 * 1000).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPersisted(true).build());
    }

    /** Once, as soon as there is a connection. */
    static void now(Context c) {
        c.getSystemService(JobScheduler.class).schedule(new JobInfo.Builder(NOW, new ComponentName(c, SyncJob.class)).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).build());
    }

    static void stop(Context c) { c.getSystemService(JobScheduler.class).cancel(ID); }

    @Override public boolean onStartJob(JobParameters p) {
        new Thread(() -> { Sync.fetch(this); Sync.tell(this); Live.start(this); Updates.look(this); jobFinished(p, false); }).start();
        return true;
    }

    @Override public boolean onStopJob(JobParameters p) { return false; }
}
