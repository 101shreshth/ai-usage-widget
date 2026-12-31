# usage-bridge

A Claude Code plugin that saves your 5-hour and weekly usage percentages to a file, so the [AI Usage desktop widget](https://github.com/101shreshth/ai-usage-widget) can show them.

It writes `.ai-usage/claude-limits.json` in your user folder after each reply, and whenever a limit moves by a whole percent. The file holds the limit's name, percent used, reset time, and when it was read. The plugin does not read your messages or your sign-in, does not change what Claude does, and sends nothing over the network.

## Install

You need [Git](https://git-scm.com/download/win), which Claude Code uses to fetch plugins.

```
/plugin install usage-bridge --marketplace 101shreshth/ai-usage-widget
```

In the Claude desktop app, click **+** next to the prompt box, then **Plugins**, then **Add marketplace**, and enter `101shreshth/ai-usage-widget`.

There is nothing to set up. To stop it, run `claude plugin disable usage-bridge`.
