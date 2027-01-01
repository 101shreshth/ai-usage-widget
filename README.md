# AI Usage Widget

A small Windows desktop widget for everything you use AI for: how much is left of your Claude and Codex limits, your credits on services like Higgsfield and ElevenLabs, what your API keys cost, and what your AI is working on right now.

<p align="center">
  <a href="https://github.com/101shreshth/ai-usage-widget/releases/latest/download/AiUsage-Setup.exe"><b>Download for Windows</b></a>
  &nbsp;·&nbsp; <a href="#let-your-ai-set-it-up">Let your AI set it up</a>
</p>

<p align="center">
  <img src="docs/images/widget-dark.png" alt="The Overview tab: a task on step 3 of 5, limits for Claude, Codex and Gemini, a line for each linked service, and a chart of tokens" width="270">
  <img src="docs/images/credits.png" alt="The Credits tab: credits left on Higgsfield and ElevenLabs, with a chart of the last 30 days, and words dictated with Wispr Flow" width="270">
  <img src="docs/images/api-costs.png" alt="The API costs tab: spending this month for two APIs, a chart of spending by day, and a list of models" width="270">
</p>

<p align="center"><sub>Pictures use made-up numbers.</sub></p>

## What it shows

**Overview**

- **The task in progress.** What Claude Code or Codex is working on, which step it has reached, what is still to come, and when it needs an answer from you.
- **Limits.** How much of each 5-hour and weekly limit is used, and when it resets.
- **Pace.** Whether you will run out before the reset. The notch on each bar marks how much of the time has passed, so a bar that is past its notch is being used up too fast.
- **Tokens.** Totals for today, 7 days or 30 days, by LLM and by model, with what the same use would cost at API list prices. That figure is for comparison, not a bill.

**Credits**

- What is left on Higgsfield, ElevenLabs, HeyGen and Runway, and what used it where the service says so.
- Words dictated with Wispr Flow this week.

**API costs**

- Money spent with your API keys this month, each day and by model, for Higgsfield, OpenAI, Claude and fal. Set a budget to see how close you are.
- Spending on OpenRouter, and what is left on DeepSeek and Deepgram.

Drag an edge to see more or less. It sits on the desktop behind your other windows, stays visible when you press Win+D, and follows the Windows light or dark setting.

<p align="center">
  <img src="docs/images/widget-light.png" alt="The Overview tab in light mode" width="300">
  <img src="docs/images/widget-small.png" alt="The small size, with only the current step and the limits" width="300">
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

It installs the widget, turns on Claude's limits and links the services you name. When a service needs a key, a window opens for you to paste it in, so it never goes through the chat.

### Turn on Claude's limits

Codex limits appear on their own. Claude's 5-hour and weekly percentages need a small Claude Code plugin that is included in this repository.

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

Send any message in Claude Code and the percentages appear within 30 seconds. Chats that were already open may need to be reopened.

## Link a service

Press **+** on the widget.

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
| fal | Spending by day and model, and balance left | A key that may read billing |
| OpenRouter | Spending this month, and what is left on the key | API key |
| DeepSeek, Deepgram | Balance left | API key |
| **Anything else** | | |
| Message counter | Messages used out of a limit you set. You tap **+** for each one. For apps that share no usage, such as Gemini, Perplexity or Grok | Nothing |
| Usage file or address | Limits, credits, spending or tokens from any script or tool | A JSON file or address in [this format](docs/usage-feed.md) |

<img src="docs/images/link.png" alt="The Link a service window, with a choice of API services" width="400">

You can link the same service more than once, for example for two Higgsfield accounts.

Your Higgsfield plan and the Higgsfield API have separate balances, so they are separate links. In the same way, you do not need the OpenAI or Claude API links to see Codex or your Claude plan.

> [!NOTE]
> The links were tested with the replies each service documents, and the API links with a wrong key at the real service. Apart from Wispr Flow, they have not been tested with a real account yet. If one shows something odd, please [open an issue](https://github.com/101shreshth/ai-usage-widget/issues).

## What is and isn't counted

| | Percent of limit | Token chart |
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
- **Task names stay in memory.** To show the task in progress it also reads chat titles or project folder names, the steps of the plan, and which kind of tool is running. These are never saved or sent. To turn this off, choose **⋯**, then **Show current tasks**.
- **It sends nothing about you.** There is no tracking. The widget goes online for two things: services you link yourself, and a check for a new version on GitHub once a day. To turn the check off, choose **⋯**, then **Update automatically**.
- **Keys and sign-ins are encrypted** with Windows data protection, so only your Windows account on this PC can read them. Each one is sent only to its own service.
- **Higgsfield's sign-in allows more than the widget uses.** Higgsfield offers apps one kind of access, which could also create things. The widget only asks for your balance and your list of transactions.
- **Wispr Flow's dictations are never opened.** Only the word counts and your plan are read, from its settings file.
- **The Claude plugin saves four things** to a file on your PC: the limit's name, percent used, reset time, and when it was read.

[How it works](docs/how-it-works.md) has the details.

## Everyday use

| To | Do this |
| --- | --- |
| Move it | Drag it anywhere, on any screen |
| See more or less | Drag an edge or a bottom corner. Small shows your limits and the current step. Larger adds every step, then the chart, then the models |
| Switch between small and full | Press the **^** button |
| Go back to the first size | **⋯**, then **Reset size** |
| Keep it above other windows | **⋯**, then **Keep on top of other windows** |
| Hide or show it | Use the icon in the notification area, by the clock |
| Get a new version now | **⋯**, then **Check for updates** |
| Close it | **⋯**, then **Exit** |

## If something looks wrong

**The widget is hidden.** It lives on the desktop, so open windows cover it. Press Win+D, or click its icon by the clock to bring it to the front. To keep it there, choose **⋯**, then **Keep on top of other windows**.

**A task shows no steps.** Steps appear when Claude or Codex writes a plan, which they skip for short tasks. Some Codex versions do not write the plan to their log. The widget then shows the chat and what it is doing.

**Claude shows no percentages.** Check that the usage-bridge plugin is on, then send a message in Claude Code. The limits are reported for Pro, Max and similar plans, not for API keys.

**The plugin install says "git not found".** Run `winget install Git.Git` in a terminal, restart Claude, and try again.

**Codex shows no percentages.** Send one message in Codex. The widget reads the limits from its log.

**A percentage looks old.** Each app reports its limits only when you use it. Rest the mouse on a bar to see when it was reported.

**A linked service shows a warning.** The card says what is wrong. A refused key usually means the wrong kind: OpenAI and Claude need an admin key, and fal needs one that may read billing. To replace a key, press **+**, remove the link and add it again.

**Spending looks a little behind.** Services report it with a delay, and count their days in UTC.

**A model says "no price".** Its price is not in the widget yet. It is left out of the dollar total, and its tokens still count.

**Start again from scratch.** Exit the widget and delete `history.bin` in the `.ai-usage` folder inside your user folder. It is rebuilt from the logs.

## Remove it

1. In Windows **Settings**, open **Apps**, then **Installed apps**, and uninstall **AI Usage**. It asks whether to delete your settings and links too.
2. Remove the plugin: `claude plugin uninstall usage-bridge`

If you ran it without installing, choose **⋯**, then **Exit**, and delete the file and the `.ai-usage` folder inside your user folder.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). There are no other dependencies.

```
dotnet run --project src/AiUsage -c Release
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the layout of the code and how to try it with sample data.

## License

[MIT](LICENSE). This is an independent project, not made or endorsed by Anthropic, OpenAI or any other company named here.
