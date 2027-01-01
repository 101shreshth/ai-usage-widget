# AI Usage Widget

A small Windows desktop widget that shows how much of your AI limits you have used, and what your AI is working on right now: Claude, Codex, and any other LLM you link.

<p align="center">
  <img src="docs/images/widget-dark.png" alt="The widget in dark mode: a task on step 3 of 5, then limits for Claude, Codex and Gemini, then a chart of tokens for the last 7 days" width="380">
  <img src="docs/images/widget-light.png" alt="The same widget in light mode" width="380">
</p>

<p align="center"><sub>Pictures use made-up numbers.</sub></p>

## What it shows

- **The task in progress.** What Claude Code or Codex is working on, which step it has reached, what is still to come, and when it needs an answer from you.
- **Limits.** How much of each 5-hour and weekly limit is used, and when it resets.
- **Pace.** Whether you will run out before the reset. The notch on each bar marks how much of the time has passed, so a bar that is past its notch is being used up too fast.
- **Tokens.** Totals for today, 7 days or 30 days, by LLM and by model. Point at the chart to see one hour or day.
- **Cost for comparison.** What the same use would cost at API list prices. This is not a bill.

Drag an edge to see more or less. It sits on the desktop behind your other windows, stays visible when you press Win+D, and follows the Windows light or dark setting.

<p align="center">
  <img src="docs/images/widget-small.png" alt="The small size, with only the current step and the limits" width="380">
</p>

## Install

You need Windows 10 or 11 (64-bit).

1. Download `AiUsage-win-x64.zip` from the [latest release](https://github.com/101shreshth/ai-usage-widget/releases/latest).
2. Unzip it to a folder you will keep, such as `C:\Users\you\AiUsage`.
3. Run `AiUsage.exe`.

The app is not code-signed, so Windows may show "Windows protected your PC" the first time. If you are happy to run it, choose **More info**, then **Run anyway**. If you would rather not, [build it yourself](#build-it-yourself).

To open it every time you sign in, choose **⋯**, then **Start with Windows**.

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

## Link another LLM

Press **+** on the widget.

| Type | What you get | What you need |
| --- | --- | --- |
| Message counter | Messages used out of a limit you set. You tap **+** for each one. For apps that share no usage, such as Gemini, Perplexity or Grok | Nothing |
| OpenRouter | Spending this month, and what is left on the key | API key |
| OpenAI API | Spending this month, against an optional budget | Admin key |
| Claude API | Spending this month, against an optional budget | Admin key |
| DeepSeek | Balance left | API key |
| Usage file or address | Anything you want to show | A JSON file or address in [this format](docs/usage-feed.md) |

<img src="docs/images/link.png" alt="The Link an LLM window, with a choice of six kinds of link" width="400">

You do not need the OpenAI or Claude API links to see Codex or your Claude plan. They are for separate, pay-as-you-go API accounts.

> [!NOTE]
> The four API links have been checked against each service with a wrong key, but not yet with a real one. If one shows something odd, please [open an issue](https://github.com/101shreshth/ai-usage-widget/issues).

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
- **It sends nothing about you.** There is no tracking. The widget goes online only for services you link yourself, and sends each key only to its own service.
- **Keys are encrypted** with Windows data protection, so only your Windows account on this PC can read them.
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
| Close it | **⋯**, then **Exit** |

## If something looks wrong

**The widget is hidden.** It lives on the desktop, so open windows cover it. Press Win+D, or click its icon by the clock to bring it to the front. To keep it there, choose **⋯**, then **Keep on top of other windows**.

**A task shows no steps.** Steps appear when Claude or Codex writes a plan, which they skip for short tasks. Some Codex versions do not write the plan to their log. The widget then shows the chat and what it is doing.

**Claude shows no percentages.** Check that the usage-bridge plugin is on, then send a message in Claude Code. The limits are reported for Pro, Max and similar plans, not for API keys.

**The plugin install says "git not found".** Run `winget install Git.Git` in a terminal, restart Claude, and try again.

**Codex shows no percentages.** Send one message in Codex. The widget reads the limits from its log.

**A percentage looks old.** Each app reports its limits only when you use it. Rest the mouse on a bar to see when it was reported.

**A model says "no price".** Its price is not in the widget yet. It is left out of the dollar total, and its tokens still count.

**Start again from scratch.** Exit the widget and delete `history.bin` in the `.ai-usage` folder inside your user folder. It is rebuilt from the logs.

## Remove it

1. Choose **⋯** and turn off **Start with Windows**, then choose **Exit**.
2. Delete the folder you unzipped, and the `.ai-usage` folder inside your user folder.
3. Remove the plugin: `claude plugin uninstall usage-bridge`

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). There are no other dependencies.

```
dotnet run --project src/AiUsage -c Release
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the layout of the code and how to try it with sample data.

## License

[MIT](LICENSE). This is an independent project, not made or endorsed by Anthropic, OpenAI or any other company named here.
