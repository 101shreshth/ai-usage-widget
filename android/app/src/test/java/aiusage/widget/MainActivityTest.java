package aiusage.widget;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.app.AlertDialog;
import android.app.job.JobScheduler;
import android.appwidget.AppWidgetManager;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.view.ViewGroup;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import java.util.Collections;
import java.util.Map;
import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.shadows.ShadowAlertDialog;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = { 31, 33, 35 })
public final class MainActivityTest {
    private static final String ONE = "AAAAAAAAAAAAAAAAAAAAAA", TWO = "BBBBBBBBBBBBBBBBBBBBBA", HOME = "https://appassets.androidplatform.net/index.html";
    private final Context c = RuntimeEnvironment.getApplication();

    @Before public void start() { Sync.relay = "http://127.0.0.1:9/"; } // nothing answers there

    @After public void leave() { Line.use(c, "app", false); } // or the app would stay open for the next tests

    private static Intent link(String s) { return new Intent(Intent.ACTION_VIEW, Uri.parse(s)).addCategory(Intent.CATEGORY_BROWSABLE); }

    private ActivityController<MainActivity> open(Intent i) { return Robolectric.buildActivity(MainActivity.class, i).setup(); }

    private static WebView page(ActivityController<MainActivity> a) { return (WebView) ((ViewGroup) ((ViewGroup) a.get().findViewById(android.R.id.content)).getChildAt(0)).getChildAt(0); }

    @Test public void theLinkOnThePageOpensThisApp() {
        assertEquals(1, c.getPackageManager().queryIntentActivities(link("aiusage://connect/" + ONE), 0).size());
        assertEquals(0, c.getPackageManager().queryIntentActivities(link("aiusage://other/" + ONE), 0).size());
    }

    @Test public void takesTheFirstCodeAndShowsItsFigures() {
        WebView page = page(open(link("aiusage://connect/" + ONE)));
        assertEquals(ONE, Sync.key(c));
        assertEquals("the key stays out of the page", HOME, shadowOf(page).getLastLoadedUrl());
        assertNotNull(shadowOf(page).getJavascriptInterface("app"));
    }

    @Test public void asksBeforeItShowsAnotherPc() {
        Sync.connect(c, ONE);
        ActivityController<MainActivity> a = open(new Intent(c, MainActivity.class));
        a.newIntent(link("aiusage://connect/" + TWO));
        AlertDialog ask = (AlertDialog) ShadowAlertDialog.getLatestDialog();
        assertTrue(ask.isShowing());
        assertEquals("not before a yes", ONE, Sync.key(c));
        ask.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
        shadowOf(android.os.Looper.getMainLooper()).idle();
        assertEquals(TWO, Sync.key(c));
    }

    @Test public void asksOnceWhenTheLinkIsOpenedAgain() {
        Sync.connect(c, ONE);
        ActivityController<MainActivity> a = open(new Intent(c, MainActivity.class));
        a.newIntent(link("aiusage://connect/" + TWO));
        AlertDialog first = (AlertDialog) ShadowAlertDialog.getLatestDialog();
        a.newIntent(link("aiusage://connect/" + TWO));
        assertFalse(first.isShowing());
        assertTrue(ShadowAlertDialog.getLatestDialog().isShowing());
        a.newIntent(link("aiusage://connect/" + ONE));
        assertFalse("the PC it shows already", ShadowAlertDialog.getLatestDialog().isShowing());
        assertEquals(ONE, Sync.key(c));
    }

    @Test public void worksWithoutThePage() {
        ActivityController<MainActivity> a = open(new Intent(c, MainActivity.class));
        WebView page = page(a);
        shadowOf(page).getWebViewClient().onPageFinished(page, HOME);
        assertTrue(shadowOf(page).getLastEvaluatedJavascript().startsWith("!!window.news"));
        shadowOf(page).getLastEvaluatedJavascriptCallback().onReceiveValue("true");
        assertSame("a page that runs stays", page, page(a));
        shadowOf(page).getWebViewClient().onPageFinished(page, HOME);
        shadowOf(page).getLastEvaluatedJavascriptCallback().onReceiveValue("false");
        ViewGroup frame = (ViewGroup) ((ViewGroup) a.get().findViewById(android.R.id.content)).getChildAt(0);
        assertTrue("an old WebView gets a plain screen", frame.getChildAt(0) instanceof android.widget.ScrollView);
        assertTrue(words(frame).contains("point your phone’s camera"));
        a.newIntent(link("aiusage://connect/" + ONE));
        shadowOf(android.os.Looper.getMainLooper()).idle();
        assertEquals("the code works all the same", ONE, Sync.key(c));
        assertTrue(words(frame), words(frame).contains("Connected to your PC.") && words(frame).contains("Add the widget") && words(frame).contains("Show tasks on the lock screen"));
        a.pause().resume().stop().restart().start().resume().pause().stop().destroy();
    }

    /** Android ends an app that asks for this while it isn't on the screen, such as when the phone was locked meanwhile. */
    @Test public void offersTheWidgetOnlyWhileItIsOnTheScreen() {
        ActivityController<MainActivity> a = Robolectric.buildActivity(MainActivity.class, link("aiusage://connect/" + ONE)).create().start().visible();
        shadowOf(android.os.Looper.getMainLooper()).idle();
        assertEquals(ONE, Sync.key(c));
        assertNull("not behind the lock screen", ShadowAlertDialog.getLatestDialog());
        a.resume();
        shadowOf(android.os.Looper.getMainLooper()).idle();
        AlertDialog offer = (AlertDialog) ShadowAlertDialog.getLatestDialog();
        assertTrue("once it is back", offer != null && offer.isShowing());
        offer.dismiss();
        a.pause().resume();
        shadowOf(android.os.Looper.getMainLooper()).idle();
        assertSame("only once", offer, ShadowAlertDialog.getLatestDialog());
    }

    @Test public void showsWhatWasTappedOnTheWidget() {
        ActivityController<MainActivity> a = open(new Intent(c, MainActivity.class).setData(Uri.parse("aiusage://show/It's%20%22mine%22")));
        WebView page = page(a);
        shadowOf(page).getWebViewClient().onPageFinished(page, HOME);
        shadowOf(page).getLastEvaluatedJavascriptCallback().onReceiveValue("true");
        assertEquals("window.reveal && reveal(\"It's \\\"mine\\\"\")", shadowOf(page).getLastEvaluatedJavascript());
        assertNull("it is no code", Sync.key(c));
    }

    @Test public void survivesWhenAndroidTakesThePageAway() {
        ActivityController<MainActivity> a = open(new Intent(c, MainActivity.class));
        WebView first = page(a);
        assertTrue(shadowOf(first).getWebViewClient().onRenderProcessGone(first, null));
        WebView second = page(a);
        assertNotSame(first, second);
        assertEquals(HOME, shadowOf(second).getLastLoadedUrl());
    }

    private static String words(android.view.View v) {
        if (v instanceof android.widget.TextView) return ((android.widget.TextView) v).getText() + "\n";
        StringBuilder s = new StringBuilder();
        if (v instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) v).getChildCount(); i++) s.append(words(((ViewGroup) v).getChildAt(i)));
        return s.toString();
    }

    @Test public void passesOverLinksWithoutACode() {
        for (String s : new String[] { "aiusage://connect/", "aiusage://connect/short", "aiusage://connect/" + ONE + "%22" }) open(link(s));
        assertNull(Sync.key(c));
    }

    @Test public void showsItsOwnFilesAndNothingElse() throws Exception {
        WebView page = page(open(new Intent(c, MainActivity.class)));
        WebViewClient client = shadowOf(page).getWebViewClient();
        for (String s : new String[] { "index.html", "phone.css", "phone.js" }) {
            WebResourceResponse r = client.shouldInterceptRequest(page, ask("https://appassets.androidplatform.net/" + s));
            assertTrue(s, r.getData().available() > 500);
        }
        assertEquals("text/javascript", MainActivity.type("phone.js"));
        for (String s : new String[] { "https://example.com/phone.js", "https://ntfy.sh/aiu00/json?poll=1", "https://appassets.androidplatform.net/../secret", "https://appassets.androidplatform.net/none.js", "file:///etc/hosts" })
            assertEquals(s, 404, client.shouldInterceptRequest(page, ask(s)).getStatusCode());
        assertTrue("other pages don't open inside", client.shouldOverrideUrlLoading(page, ask("https://example.com/")));
    }

    @Test public void looksForFiguresOnlyWhileThereIsAWidget() {
        JobScheduler jobs = c.getSystemService(JobScheduler.class);
        new Widget().onUpdate(c, AppWidgetManager.getInstance(c), new int[0]);
        assertEquals(15 * 60000, jobs.getPendingJob(1).getIntervalMillis());
        assertNotNull("and once at the start", jobs.getPendingJob(2));
        new Widget().onDisabled(c);
        assertNull(jobs.getPendingJob(1));
    }

    private static WebResourceRequest ask(String url) {
        return new WebResourceRequest() {
            @Override public Uri getUrl() { return Uri.parse(url); }
            @Override public boolean isForMainFrame() { return false; }
            @Override public boolean isRedirect() { return false; }
            @Override public boolean hasGesture() { return false; }
            @Override public String getMethod() { return "GET"; }
            @Override public Map<String, String> getRequestHeaders() { return Collections.emptyMap(); }
        };
    }
}
