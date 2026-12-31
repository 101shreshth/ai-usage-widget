# How it works

The widget is one Windows app (C# and WPF, no third-party packages) plus one small Claude Code plugin. Every 30 seconds the app reads what is new and redraws.

## Where each number comes from

| Number | Source |
| --- | --- |
| Claude limits | `.ai-usage/claude-limits.json`, written by the usage-bridge plugin |
| Claude tokens | `.claude/projects/**/*.jsonl`, written by Claude Code |
| Codex limits and tokens | `.codex/sessions/**/*.jsonl` and `.codex/archived_sessions`, written by Codex |
| Linked services | Each service's own usage or balance address, every 10 minutes |

All these folders are inside your user folder. If you have moved them with `CLAUDE_CONFIG_DIR` or `CODEX_HOME`, the widget follows.

## Claude's limits

Claude Code does not write its limits to the logs. Many usage widgets get them by copying the sign-in token from Claude Code's credentials file, or by capturing a claude.ai login. Anthropic's [legal and compliance page](https://code.claude.com/docs/en/legal-and-compliance) says developers may not collect or store those credentials, so this widget does not.

Instead, the plugin uses the `session.measure` event that Claude Code gives to plugins. It carries the same percentages the status line has. The plugin copies them to a file, and the widget reads that file. No sign-in is involved, and the plugin sends nothing over the network.

The event comes after each reply, and whenever a limit moves by a whole percent. If you use Claude only on the website, the file is not updated until you next use Claude Code.

## Counting tokens

- **New tokens** are input, output, and tokens written to the cache.
- **Cached tokens** are earlier parts of a chat being read again. They are often a hundred times larger than the new ones and cost far less, so they are shown separately.
- Claude Code logs one reply several times, once for each part of it, and again in resumed chats. The widget counts each message ID once.
- Codex logs a running total for each session. The widget adds up the increases. Codex also logs a second, slightly different tally, so totals can differ from other tools by a few percent.

The first start reads up to 35 days of logs. After that only new lines are read, and the counts are kept in `.ai-usage/history.bin`.

## Pace

If 40% of the time has passed and 50% of the limit is used, the average speed leads to 125% by the reset, so the widget says when it runs out. It assumes you carry on at the average speed since the window opened. Nothing is predicted in the first 4% of a window, because there is too little to go on.

## Prices

The dollar figure uses API list prices stored in [`Model.cs`](../src/AiUsage/Model.cs). Claude's come from the [Claude pricing page](https://platform.claude.com/docs/en/about-claude/pricing), read on 31 December 2026. GPT-6.3 Astra's come from price-tracking sites on the same day, not from OpenAI directly. Prices change, so treat the figure as a guide.

## Files the widget keeps

All in the `.ai-usage` folder inside your user folder:

| File | Contents |
| --- | --- |
| `claude-limits.json` | The latest limits from the plugin |
| `history.bin` | Token counts, and how far each log has been read |
| `settings.json` | Position, size and chosen period |
| `links.json` | LLMs you linked, with keys encrypted for your Windows account |

"Start with Windows" adds one entry, `AiUsageWidget`, to the current user's Run key in the registry. It is off unless you turn it on.
