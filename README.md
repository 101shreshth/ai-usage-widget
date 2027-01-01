# AI Usage Widget

A small Windows desktop widget for everything you use AI for: how much is left of your Claude and Codex limits, your credits on services like Higgsfield and ElevenLabs, what your API keys cost, and what your AI is working on right now.

<p align="center">
  <a href="https://github.com/101shreshth/ai-usage-widget/releases/latest/download/AiUsage-Setup.exe"><b>Download for Windows</b></a>
  &nbsp;·&nbsp; <a href="#let-your-ai-set-it-up">Let your AI set it up</a>
</p>

<p align="center">
  <img src="docs/images/widget-dark.png" alt="The Overview tab: a sentence on what runs low first, limits for Claude, Codex and Gemini, a task on step 3 of 5, and a line for tokens and each added service" width="270">
  <img src="docs/images/tokens.png" alt="The Tokens tab: tokens in the last 7 days, what they would cost at API prices, a chart by day, and lists by model and by kind" width="270">
  <img src="docs/images/credits.png" alt="The Credits tab: credits left on Higgsfield and ElevenLabs, with a chart of the last 30 days, and words dictated with Wispr Flow" width="270">
</p>

<p align="center"><sub>Pictures use made-up numbers.</sub></p>

## What it shows

**Overview**

- **The answer first.** One sentence at the top says whether you're on track, or what runs out first and when you can go on.
- **Limits.** How much of each 5-hour and weekly limit is used, and when it resets. The line on each bar shows how much of the time has passed. Color past the line means you're using it up early.
- **The task in progress.** What Claude Code or Codex is working on, which step it has reached, what is still to come, and when it needs an answer from you.
- **A line for everything else**: tokens today, credits and costs. A click opens the tab.

**Tokens**

- What Claude Code and Codex used today, in 7 days or in 30 days, as a chart and by model. Point at a column to see that hour or day.
- What the same use would cost at API prices, and which part of it was reading, writing or reading again. It is a comparison, not a bill.

**Credits**

- What is left on Higgsfield, ElevenLabs, HeyGen and Runway, and what used it where the service says so.
- Words dictated with Wispr Flow this week.

**API costs**

- Money spent with your API keys this month, each day and by model, for Higgsfield, OpenAI, Claude and fal. Set a budget to see how close you are.
- Spending on OpenRouter, and what is left on DeepSeek and Deepgram.

**Before you run out**, a Windows message tells you, and another one when you can go on. Each is shown once.

**On your phone**, if you turn it on: scan a code, and all of this is there too, live. Android gets a home screen widget, and the task on the lock screen. An iPhone gets a page that can notify you. [More](#see-it-on-your-phone)

Drag an edge to see more or less. It sits on the desktop behind your other windows, stays visible when you press Win+D, and follows the Windows light or dark setting.

<p align="center">
  <img src="docs/images/widget-light.png" alt="The Overview tab in light mode" width="270">
  <img src="docs/images/api-costs.png" alt="The API costs tab: spending this month for two APIs, a chart of spending by day, and a list of models" width="270">
  <img src="docs/images/widget-small.png" alt="The small size, with only the answer, the limits and the current step" width="270">
</p>

## Install

You need Windows 10 or 11 (64-bit).

1. Download [**AiUsage-Setup.exe**](https://github.com/101shreshth/ai-usage-widget/releases/latest/download/AiUsage-Setup.exe).
2. Open it and press **Install**.

It installs only for you and needs no administrator rights. From then on it updates itself.

<img src="docs/images/setup.png" alt="The setup window, with choices for a desktop icon and starting with Windows" width="400">

The app is not code-signed, so Windows may show "Windows protected your PC" the first time. If you are happy to run it, choose **More info**, then **Run anyway**. If you would rather not, [build it yourself](#build-it-yourself).

Prefer no installer? Choose **Run without installing** in the same window. The [release page](https://github.com/101shreshth/ai-usage-widget/releases/latest) also has a zip.

**Coming from version 1.1 or older?** Those can't update themselves. Run the setup once. Your settings and links stay. If you unzipped the old version somewhere, you can delete that folder.

### Let your AI set it up

If you use an assistant that can run commands on your PC, such as Claude Code or Codex, paste this:

```
Set up the AI Usage widget on this PC. Follow https://github.com/101shreshth/ai-usage-widget/blob/main/docs/setup-with-an-llm.md
```

It installs the widget, turns on Claude's limits and adds the services you name. When a service needs a key, a window opens for you to paste it in, so it never goes through the chat.

### Turn on Claude's limits

Codex limits appear on their own. For Claude's 5-hour and weekly percentages, press **Turn on limits** on the widget. It adds a small Claude Code plugin that is included in this repository. Then start a new chat in Claude Code and send a message. The percentages appear after the first reply.

If the button can't do it, the widget says what is missing. You can also add the plugin yourself.

Claude Code uses [Git](https://git-scm.com/download/win) to fetch plugins. If you don't have it, run `winget install Git.Git` in a terminal first, then restart Claude.

**In the Claude desktop app:** click **+** next to the prompt box, then **Plugins**, then **Add marketplace**. Enter `101shreshth/ai-usage-widget`, then add **usage-bridge**.

**In a Claude Code terminal session:**

```
/plugin install usage-bridge --marketplace 101shreshth/ai-usage-widget
```

**From a shell:**

```
claude plugin install usage-bridge --marketplace 101shreshth/ai-usage-widget
```

## See it on your phone

Right-click the widget, choose **Show on your phone…** and scan the code with your phone's camera. Everything in the widget is then on your phone too, with no account: the task in progress with its steps, limits, tokens, credits and costs. You can count messages, refresh and change services from there.

**On Android**, a small free app adds a real widget, shows the running task on your lock screen, and warns you before something runs out. On your Wi-Fi it is connected straight to your PC, so a step shows about two seconds after it happens. **On an iPhone** it is a page for your home screen, which can notify you when a task needs you, before something runs out and, if you like, at each step. A widget is possible through the free app Scriptable.

Your PC has to be on to send new figures. They are encrypted before they leave it, and only a phone that has scanned the code can read them. [How to set it up, and how it works](docs/phone.md)

<img src="docs/images/phone.png" alt="The page on a phone, connected live: a task on step 3 of 5 with its steps, other chats and Claude's limits in dark mode, and the tokens of the last 30 days as a chart in light mode" width="440">

## Add a service

Press **+ Add** on the widget, then pick a service or search for it. The window shows each step, opens the right page for the key, and checks the key before it is saved.

| Service | What you get | What you need |
| --- | --- | --- |
| **Credits** | | |
| Higgsfield | Credits left on your plan, and what used them | To sign in on Higgsfield's page |
| Wispr Flow | Words dictated today and this week, and your weekly limit on the free plan | Wispr Flow on this PC |
| ElevenLabs | Credits used and left, and when they start over | API key |
| HeyGen | Credits or balance left | API key |
| Runway API | Credits left, and which models used them | API key |
| **API costs** | | |
| Higgsfield API | Spending by day and model | Key ID and secret |
| OpenAI API | Spending by day and model | Admin key |
| Claude API | Spending by day and model | Admin key |
| fal | Spending by day and model, and balance left | A key with the **BILLING** preset |
| OpenRouter | Spending this month, and what is left on the key | API key |
| DeepSeek | Balance left | API key |
| Deepgram | Balance left | A key with the Admin or Owner role |
| **Anything else** | | |
| Any other app | Messages used out of a limit you set. You press **+** for each one. For apps that share no usage, such as Gemini, Perplexity or Grok | Nothing |
| Your own figures | Limits, credits, spending or tokens from any script or tool | A JSON file or address in [this format](docs/usage-feed.md) |

<img src="docs/images/link.png" alt="The Add a service window, with a search field and a list of services" width="400">

To rename a service, replace its key or remove it, press the pencil on its card. You can add the same service more than once, for example for two Higgsfield accounts.

Your Higgsfield plan and the Higgsfield API have separate balances, so you add them separately. In the same way, you do not need the OpenAI API or Claude API to see Codex or your Claude plan.

> [!NOTE]
> The services were tested with the replies each one documents, and the APIs with a wrong key at the real service. Wispr Flow and the Higgsfield plan were also tested with a real account, the others not yet. If one shows something odd, please [open an issue](https://github.com/101shreshth/ai-usage-widget/issues).

## What is and isn't counted

| | Percent of limit | Tokens tab |
| --- | --- | --- |
| Claude Code on this PC | Yes | Yes |
| Claude website and phone app | Included, and refreshed the next time you use Claude Code | No |
| Codex on this PC | Yes | Yes |
| ChatGPT website chats | No | No |
| Other PCs | Included in the percentages | No |

Tasks are shown for Claude Code (in the terminal or the desktop app) and Codex on this PC, not for website chats.

## Privacy

- **It never reads your sign-in.** The widget does not open Claude's or Codex's credential files, and does not ask you to log in.
- **It keeps counts, not conversations.** To count tokens it reads the log files that Claude Code and Codex already keep on your PC. It stores token counts, model names and times, never message text.
- **Task names stay in memory.** To show the task in progress it also reads chat titles or project folder names, the steps of the plan, and which kind of tool is running. These are never saved. They leave your PC only if you turn on **Show on your phone**, and then encrypted. To turn this off, press the gear and untick **Show what Claude and Codex are working on**.
- **It sends nothing about you unless you ask.** There is no tracking. The widget goes online for services you add yourself, and to check for a new version on GitHub once a day. To turn the check off, press the gear and untick **Update by itself**.
- **Your phone is off until you turn it on.** Then your figures are encrypted on this PC and sent straight to the app on your Wi-Fi, or through ntfy.sh, a free message service that can't read them. Whoever has scanned the code can also count messages and change services, unless you untick **Let the phone change things too**. [What is sent](docs/phone.md#who-can-see-the-figures)
- **Keys and sign-ins are encrypted** with Windows data protection, so only your Windows account on this PC can read them. Each one is sent only to its own service.
- **Higgsfield's sign-in allows more than the widget uses.** Higgsfield offers apps one kind of access, which could also create things. The widget only asks for your balance and your list of transactions.
- **Wispr Flow's dictations are never opened.** Only the word counts and your plan are read, from its settings file.
- **The Claude plugin saves four things** to a file on your PC: the limit's name, percent used, reset time, and when it was read.

[How it works](docs/how-it-works.md) has the details.

## Everyday use

| To | Do this |
| --- | --- |
| Move it | Drag it anywhere, on any screen |
| See more or less | Drag an edge or a bottom corner. Small shows the answer, your limits and the current step. Larger adds a line for each of the other tabs, then every step. If something doesn't fit, the widget says so, and **Show all** makes room |
| Make the text larger, or choose light or dark | The gear |
| Switch between small and full | Press the arrow next to the gear |
| Go back to the first size and place | The gear, then **Reset size and place** |
| Keep it above other windows | The gear, then **Keep on top of other windows** |
| Stop the messages about limits | The gear, then untick **Tell me before something runs out** |
| See it on your phone | Right-click it, then **Show on your phone…** |
| Hide it | Right-click it, then **Hide widget** |
| Show it again | Click its icon by the clock |
| Get a new version now | The gear, then **Check for updates** |
| Close it | Right-click it, then **Exit** |

## If something looks wrong

**The widget is hidden.** It lives on the desktop, so open windows cover it. Press Win+D, or click its icon by the clock to bring it to the front. To keep it there, press the gear and tick **Keep on top of other windows**.

**A task shows no steps.** Steps appear when Claude or Codex writes a plan, which they skip for short tasks. Some Codex versions do not write the plan to their log. The widget then shows the chat and what it is doing.

**Claude shows no percentages.** Check that the usage-bridge plugin is on, then send a message in Claude Code. The limits are reported for Pro, Max and similar plans, not for API keys.

**The plugin install says "git not found".** Run `winget install Git.Git` in a terminal, restart Claude, and try again.

**Codex shows no percentages.** Send one message in Codex. The widget reads the limits from its log.

**A percentage looks old.** Each app reports its limits only when you use it. Rest the mouse on a bar to see when it was reported.

**A service stopped updating.** Press **Fix this** and follow the steps. A refused key usually means the wrong kind: OpenAI and Claude need an admin key, and fal needs one with the BILLING preset.

**Spending looks a little behind.** Services report it with a delay, and count their days in UTC.

**A model says "no price".** Its price is not in the widget yet. It is left out of the dollar total, and its tokens still count.

**Start again from scratch.** Exit the widget and delete `history.bin` in the `.ai-usage` folder inside your user folder. It is rebuilt from the logs.

## Remove it

1. In Windows **Settings**, open **Apps**, then **Installed apps**, and uninstall **AI Usage**. It asks whether to delete your settings and links too.
2. Remove the plugin: `claude plugin uninstall usage-bridge`

If you ran it without installing, right-click the widget, choose **Exit**, and delete the file and the `.ai-usage` folder inside your user folder.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). There are no other dependencies.

```
dotnet run --project src/AiUsage -c Release
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the layout of the code and how to try it with sample data.

## License

[MIT](LICENSE). This is an independent project, not made or endorsed by Anthropic, OpenAI or any other company named here.
