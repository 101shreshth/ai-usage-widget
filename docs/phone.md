# On your phone

Everything the widget on your PC shows, live, on your phone: the task in progress with its steps, limits, tokens, credits and costs. You can also count messages, refresh, and add, change or remove services from there. It needs no account.

| | Android | iPhone |
|---|---|---|
| All figures, charts and steps | Yes | Yes |
| Count messages, refresh, change settings and services | Yes | Yes, but a service that needs a key is added on the PC |
| Home screen | A widget you can resize, live | An icon that opens the page. A widget through the free app Scriptable, which can be a while behind |
| Task on the lock screen | Yes, step by step | As notifications, if you choose each step |
| When a task needs you, and before something runs out | Yes | Yes, as notifications |
| How it connects | Straight to your PC on the same Wi-Fi, otherwise through ntfy.sh | Through ntfy.sh |

A live widget and a task that stays on the lock screen would need an app in Apple's App Store, which this project doesn't have. [What an iPhone can do](#iphone)

## Turn it on

1. In the widget on your PC, press **Show me how** next to "See this live on your phone too". Or right-click the widget and choose **Show on your phone…**. Then press **Show on my phone**.
2. Point your phone's camera at the code and open the link. Your figures are there.
3. **Android:** tap **Get the app** and install it, then go back to the page and tap **Open it**. The app connects by itself and offers to add the widget.
   **iPhone:** tap **Share**, then **Add to Home Screen**. Open it there and tap **Turn on** to be notified.

Android asks once whether your browser may install apps, because this one isn't from Google Play. From 2027, Android also asks for an extra step for apps whose maker isn't registered with Google. [What Google says about it](https://developer.android.com/developer-verification)

You can scan the code with more than one phone. Android 8 or iOS 16.4 is the oldest that works. On Android it is tested with 12 and newer.

## How live it is

Your PC has to be on.

- **On the same Wi-Fi, in the Android app,** your phone and PC are connected directly. The page says **Live**. A step shows about two seconds after Claude Code or Codex reaches it, and what you tap is done on the PC at once.
- **Anywhere else, and on iPhone,** it goes through ntfy.sh. Steps take a few seconds, or up to about 15 when they follow each other quickly. When a task needs you, that is sent at once. Other figures come about every 10 minutes while they change. ntfy.sh takes 250 messages a day from one internet address. The widget stays below that, so on a very busy day some steps arrive up to about 12 minutes late.

If the PC has been off, you see the last figures and how old they are.

Some networks, such as guest Wi-Fi, keep devices apart. Windows or a VPN can also block it. Then everything still works through ntfy.sh.

## Android widget

<img src="images/android-widget.png" alt="The widget on Android in three sizes: a task on step 3 of 5 with its steps, other chats, the limits closest to running out, and what opens tokens, credits, API costs and settings" width="620">

The task in progress is at the top: its name, which step it is on, and the steps around it. A yellow sign means that it needs an answer from you. Below it are the limits closest to running out. Make the widget larger to see every step, other chats and more limits. A message counter has a **+** to count one.

Tap the task or a limit to open it in the app. When the widget is tall enough, **Tokens**, **Credits**, **API costs** and **Settings** are at the bottom, each one tap away. Touch and hold the app's icon for the same four. You can drag each of them to your home screen.

To add it later, touch and hold your home screen, tap **Widgets** and choose **AI Usage**.

**On the lock screen.** Tap **Turn on** when the app offers it, or open the settings in the app and turn on **Notifications**. While a task runs, its step is on your lock screen. You also get a message when a task needs you, and the same warnings as on your PC before something runs out. If your phone hides private notifications, the task's name is hidden too.

**Updates.** The app looks for a new version on GitHub once a day and offers it. The first time, Android asks whether the app may install updates. After that, on Android 12 or later, it usually updates by itself while it is closed. It only installs a file whose checksum matches the one on GitHub, and Android refuses one that isn't signed with the same key.

**Battery.** The widget keeps a connection open while the screen is on. With the screen off it rests, unless a task is running and notifications are on. On Android 12 and older, a quiet notification shows while it is connected.

**If the steps stop moving by themselves,** tap the widget once. Some phones also stop apps in the background: in Android's settings, open **Apps**, **AI Usage**, **Battery**, and choose **Unrestricted**. Without the open connection the widget still looks about every 15 minutes, and when you tap the round arrow.

## iPhone

**Notifications.** Apple allows them only for a page on the home screen, so add it first and open it there. Then tap **Turn on**, or open the settings at the top of the page and choose under **Notify me**:

- **What matters:** when Claude Code or Codex waits for you, and the same warnings as on your PC before something runs out.
- **Each step:** also when the task moves on, and when it is finished. When steps follow each other quickly, you get the last one.

If the page on the home screen asks for the code, open the link in Safari, tap the settings button, then **Copy the link**. Go back and tap **Paste the link**.

**A widget.** The free app [Scriptable](https://apps.apple.com/app/scriptable/id1405459188) can show one on the home screen and the lock screen. In the page's settings, under **Home screen widget**, tap **Copy the widget**, paste it into a new script in Scriptable, and choose that script in a Scriptable widget. It shows the task, the steps around it and the limits closest to running out. iOS decides when a widget may look for new figures, so it says from when they are. Tapping it opens the page.

The copied widget holds your key, like the QR code. Don't pass it on.

## Change things from your phone

The settings button at the top of the page turns alerts and tasks on or off, and adds, changes or removes your services. What only concerns the PC, such as starting with Windows, stays there. Each change is made on the PC, which then sends the result back.

A key for a service is only sent from the Android app, and only over the direct connection on your Wi-Fi. It goes to your PC, which keeps it encrypted, and is not kept on the phone. It never goes through ntfy.sh.

**Higgsfield** works the same way. The Android app opens Higgsfield's own page in your phone's browser. You sign in there, and the answer goes straight to your PC, which keeps the sign-in. The app never sees your password. On an iPhone, sign in on the PC.

To let phones only look, untick **Let the phone change things too** on the Phone page of the settings on your PC. Refreshing still works.

## Turn it off

Press **Turn off** on the same page. This clears a connected phone at once, and any other that looks within the next 12 hours. One that looks later keeps the last figures it had, but gets no new ones. Turning it on again makes a new code, and the old one no longer works.

## Who can see the figures

Only someone who has scanned the code, or has a picture of it. They can also change things, unless you turned that off. Don't share it.

- **Everything is encrypted** with AES-256-GCM before it leaves your PC or your phone, also on your own Wi-Fi. The random key is made on your PC. It is in the QR code, in the part of the address after `#`, which browsers don't send to any website.
- **The direct connection** is only made to a device on your own network that has the key. Each side proves it before anything is shown, and a recorded message can't be played again. The app opens a port on your Wi-Fi for it. Your PC opens none.
- **[ntfy.sh](https://ntfy.sh)** is a free and open-source message service. It keeps the messages for 12 hours and can't read them. It can see that something was sent, when, how large it was, and the internet address it came from, as any website can. The Android app also tells your PC its address on your Wi-Fi this way, encrypted.
- **Notifications for the page** go through the maker of your browser: for an iPhone that is Apple. Your PC encrypts each one with a key that only that page has. Apple can see that one was sent, when, and your PC's internet address, but not what it says. They are all the same length. The Android app doesn't use this.
- **What is sent:** the names of the chats that Claude Code or Codex works on or has just finished (up to three through ntfy.sh, all of them directly), the steps of their plans, when they started, and whether one needs you. Also the names of your services and plans, how much of each limit is used and when it resets, tokens by hour and day, tokens and cost by model, the credits or costs of the services you added by day, what they were used for, and the warnings shown on your PC.
- **To leave the tasks out,** turn off **Show tasks** on the phone, or untick **Show what Claude and Codex are working on** on your PC. They are then not shown on either.
- **What is not sent:** keys and sign-ins kept on your PC, what is said in your chats, files, and your name or email address. A chat without a title goes by the name of its project folder, as on the PC.
- **The page comes from this project's website** on GitHub, and is loaded from there when you open it. Its code is in [`docs/phone`](phone).
- **The Android app holds a copy of the page.** It connects only to your PC, to ntfy.sh, and to GitHub for updates. It has no ads and no tracking. Its code is in [`android`](../android).

The phone keeps the key and the last figures in the browser's storage for this page, and the app keeps them in its own. They are left out of Android's backups. Your PC keeps the key encrypted for your Windows account.

## For developers

**Figures, through ntfy.sh.** A message is base64 of 12 bytes of nonce, the gzipped JSON in AES-256-GCM, and 16 bytes of tag. It is at most 4,096 characters, the limit for one ntfy.sh message. If it would be longer, fewer steps, models, charts and services are sent. The encryption key and the topic are both derived from the key in the QR code with HKDF-SHA256, with the info `figures` (32 bytes) and `topic` (16 bytes, as hex after `aiu`).

**What the phone asks for** has the same form, with the info `asks` and `asks-topic`. Each has an `id`, `at` and `do`: `hello`, `refresh`, `tap`, `set`, `add`, `change`, `remove`, `push` or `sign-in`. The PC does each `id` once, ignores old ones, and sends the `id` back in `heard`, with the reason if it couldn't.

**The direct connection.** The app opens a port on its Wi-Fi address and says where with `hello`. The PC calls it. Both send `AIU1` and 16 random bytes. The key for each direction comes from HKDF-SHA256 with the info `pc to phone ` or `phone to pc `, followed by the phone's and the PC's random bytes. After that, each message is its length in 4 bytes, big-endian, and the gzipped JSON in AES-256-GCM, with a counter as the nonce. The phone speaks first, and shows nothing until the PC's first message opens.

**Notifications for the page** are standard web push. The page sends its address and public key with `push`. The PC encrypts each message for it (RFC 8291) and signs it with a key of its own (RFC 8292). It only sends to the push services of Apple, Google, Mozilla and Microsoft, and forgets a phone when the service says that it is gone.

**Signing in to Higgsfield from the phone.** The app opens a port that only the phone itself can reach, and asks the PC for the address of the page with `sign-in`. The browser brings the answer to that port, and the app hands it to the PC over the direct connection. The PC keeps the other half (PKCE), without which the answer is of no use.

**To try it:** `AiUsage.exe --phone-figures <file>` writes the JSON that would be sent, without sending it. With `--direct` it writes the longer one for the direct connection. Opened from `localhost`, the page asks `/ntfy.sh/` on the same address, so both ends can be tried without the real service.

| File | What it does |
|---|---|
| `src/AiUsage/Phone.cs`, `QrCode.cs` | Writes and sends the figures, draws the code |
| `src/AiUsage/PhoneLine.cs` | Listens for what phones ask, and calls them on the Wi-Fi |
| `src/AiUsage/PhonePush.cs` | Notifications for the page |
| `docs/phone/phone.js`, `push.js` | The page, and what shows its notifications |
| `docs/phone/iphone-widget.js` | The iPhone widget for Scriptable |
| `android/.../Seal.java`, `Figures.java`, `Sync.java` | Opens, reads and keeps the figures |
| `android/.../Direct.java`, `Line.java` | The direct connection, and what the phone asks for |
| `android/.../Live.java`, `Widget.java`, `Notes.java` | Keeps the connection, draws the widget, shows notifications |
| `android/.../SignIn.java` | Signs in to Higgsfield |
| `android/.../Updates.java` | Updates the app |
