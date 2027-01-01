# How it works

The widget is one Windows app (C# and WPF, no third-party packages) plus one small Claude Code plugin. The app reads new usage every 30 seconds, and checks the task in progress every 2 seconds.

## Where each number comes from

| Number | Source |
| --- | --- |
| Claude limits | `.ai-usage/claude-limits.json`, written by the usage-bridge plugin |
| Claude tokens | `.claude/projects/**/*.jsonl`, written by Claude Code |
| Codex limits and tokens | `.codex/sessions/**/*.jsonl` and `.codex/archived_sessions`, written by Codex |
| The task in progress | The same Claude Code and Codex logs, and `.codex/session_index.jsonl` for Codex chat names |
| Linked services | Each service's own usage or balance address, every 10 minutes |
| Wispr Flow | Word counts and plan in `%APPDATA%\Wispr Flow\config.json`, every 30 seconds |

All these folders are inside your user folder. If you have moved them with `CLAUDE_CONFIG_DIR` or `CODEX_HOME`, the widget follows.

## Claude's limits

Claude Code does not write its limits to the logs. Many usage widgets get them by copying the sign-in token from Claude Code's credentials file, or by capturing a claude.ai login. Anthropic's [legal and compliance page](https://code.claude.com/docs/en/legal-and-compliance) says developers may not collect or store those credentials, so this widget does not.

Instead, the plugin uses the `session.measure` event that Claude Code gives to plugins. It carries the same percentages the status line has. The plugin copies them to a file, and the widget reads that file. No sign-in is involved, and the plugin sends nothing over the network.

The event comes after each reply, and whenever a limit moves by a whole percent. If you use Claude only on the website, the file is not updated until you next use Claude Code.

## Counting tokens

- **The total** is input, output, and tokens written to the cache.
- **Cached tokens** are earlier parts of a chat being read again. They are often a hundred times larger than the new ones and cost far less, so they are left out of the total. They have their own line, **Read again**, at the end of the Tokens tab, and their cost is part of the dollar figure.
- Claude Code logs one reply several times, once for each part of it, and again in resumed chats. The widget counts each message ID once.
- Codex logs a running total for each session. The widget adds up the increases. Codex also logs a second, slightly different tally, so totals can differ from other tools by a few percent.

The first start reads up to 35 days of logs. After that only new lines are read, and the counts are kept in `.ai-usage/history.bin`.

## The task in progress

The widget follows the logs of chats that were active in the last half hour.

- **Working or not.** A request starts a task. The end of the reply, or stopping it, ends it. A chat that is silent for 20 minutes counts as stopped, because a closed chat never logs an end.
- **Steps** come from the plan the AI keeps for itself: the task list in Claude Code, or the plan in Codex. A step is done when the AI says so, so treat it as a guide.
- **Needs you** appears when Claude asks a question or wants a plan approved. Permission prompts are not in the log, so they do not show.
- Finished tasks stay for 10 minutes.
- With [the phone](phone.md) turned on, these chats and their steps are sent there, encrypted. Otherwise they never leave the PC.

A chat without a name is shown under the name of its project folder. Names and steps are kept in memory only.

## Credits and API costs

Each service is asked only through the address it documents for this. None of them gets more than your key and the dates.

| Service | Address |
| --- | --- |
| Higgsfield plan | The `balance` and `transactions` tools of its official connector, `mcp.higgsfield.ai` |
| Higgsfield API | `api.higgsfield.ai/models/usage`. Higgsfield calls this an estimate, not a billing record |
| ElevenLabs | `api.elevenlabs.io/v1/user/subscription` |
| HeyGen | `api.heygen.com/v3/users/me` |
| Runway | `api.dev.runwayml.com/v1/organization` and `/usage` |
| OpenAI | `api.openai.com/v1/organization/costs` |
| Claude API | `api.anthropic.com/v1/organizations/cost_report` |
| fal | `api.fal.ai/v1/account/billing` and `/v1/models/usage` |
| OpenRouter | `openrouter.ai/api/v1/key` |
| DeepSeek | `api.deepseek.com/user/balance` |
| Deepgram | `api.deepgram.com/v1/projects/…/balances` |

- **Days are counted in UTC**, as the services do on their bills. Around midnight, today's spending can sit under yesterday or tomorrow.
- **Credits are not added up across services**, because each one counts them differently.
- **The bar for credits** needs to know how many your plan includes. ElevenLabs says so. For Higgsfield and Runway you can fill it in under **More options** when you add them.
- If a service can't be reached, its last figures stay, with a warning.

Signing in to Higgsfield opens your browser on Higgsfield's own page (OAuth with PKCE). The widget registers itself with Higgsfield at that moment, listens on your PC for the answer, and keeps the resulting tokens encrypted. You can also sign in [from the Android app](phone.md#change-things-from-your-phone). To end the access, remove Higgsfield from the widget, and remove "AI Usage Widget" in your Higgsfield account if it is listed there.

## Installing and updating

The download is the app itself. Opened from anywhere but its own folder, it offers to install.

- **Installing** copies it to `.ai-usage\app` in your user folder. The installed copy then makes the Start menu and desktop icons, and the entry in Windows' list of installed apps.
- **Updating.** Once a day it asks GitHub for the latest release. If that is newer, it downloads the zip, compares it with the SHA-256 fingerprint GitHub publishes, and runs it once in the background to see that it starts on this PC. Only then does it take the old version's place, and the widget restarts. If any step fails, the old version stays. The fingerprint shows that the file is the one on the release page. It can't show who put it there, as a code-signing certificate would.
- **Without the installer** it updates in place, in the folder you run it from.

## Commands

For scripts, and for [assistants that set it up](setup-with-an-llm.md):

| Command | What it does |
| --- | --- |
| `--install --quiet` | Installs without a window. Also takes `--autostart` and `--no-desktop-icon` |
| `--uninstall --quiet` | Removes it and keeps your settings and links |
| `--add <service>` | Adds a service, or opens the window for it when it needs a key. Takes `--name`, `--limit`, `--period` and `--source` for the counter and the usage feed |
| `--status [file]` | Prints what is set up and what needs attention, as JSON without keys |

## Size

The height decides what is shown. The smallest size has the answer at the top, anything that needs fixing, the limits and the current step. Then come a line for each of the other tabs, then every step, then other tasks and the pace. On the other tabs the order is figures first, then charts, then lists. Room that is left over makes the chart taller.

When parts are left out because of the height you chose, a line at the end says so. **Show all** there, or pulling the edge down as far as it goes, lets the widget grow with what there is to show. On a screen that is too short for everything, the last parts are left out.

## Pace

If 40% of the time has passed and 50% of the limit is used, the average speed leads to 125% by the reset, so the widget says when it runs out. It assumes you carry on at the average speed since the window opened. Nothing is predicted in the first 4% of a window, or before 40% of the limit is used, because there is too little to go on. Until then the widget only says that a limit is going fast.

## Messages before something runs out

The widget shows a Windows message when a limit, credits or a budget runs low, is likely to run out early, is almost used up, or is used up, and when you can go on after that. Each is shown once for each period. What was said is kept in `settings.json`, so a restart doesn't repeat it. They can be turned off in the settings.

## On your phone

Off until you turn it on. The figures are encrypted on this PC. On your Wi-Fi the PC connects straight to the Android app. Otherwise they wait on ntfy.sh until the phone fetches them. What you tap on the phone comes back the same way, and the PC does it. Notifications for an iPhone go through Apple, encrypted for that page. The key is only in the QR code. [On your phone](phone.md) says what is sent and how.

## Prices

The dollar figure uses API list prices stored in [`Model.cs`](../src/AiUsage/Model.cs). Claude's come from the [Claude pricing page](https://platform.claude.com/docs/en/about-claude/pricing), read on 31 December 2026. GPT-6.3 Astra's come from price-tracking sites on the same day, not from OpenAI directly. Prices change, so treat the figure as a guide.

## Files the widget keeps

All in the `.ai-usage` folder inside your user folder:

| File | Contents |
| --- | --- |
| `claude-limits.json` | The latest limits from the plugin |
| `history.bin` | Token counts, and how far each log has been read |
| `settings.json` | Position, size, your settings, which messages were shown, your phones' names, their addresses on your Wi-Fi and where to send their notifications, and the keys for them, encrypted for your Windows account |
| `links.json` | Services you added, with keys and sign-ins encrypted for your Windows account |
| `app` | The app, if you installed it |

"Start with Windows" adds one entry, `AiUsageWidget`, to the current user's Run key in the registry. You choose it in the setup window or the settings.
