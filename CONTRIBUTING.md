# Contributing

Bug reports and pull requests are welcome. When you report a problem, please remove anything private from pictures and logs first.

## Layout

| Path | What it is |
| --- | --- |
| `src/AiUsage/UsageStore.cs` | Reads the Claude Code and Codex logs |
| `src/AiUsage/Tasks.cs` | Follows the logs to find the task in progress and its steps |
| `src/AiUsage/Links.cs` | The list of services that can be linked, the counter and the usage feed |
| `src/AiUsage/Services.cs`, `Higgsfield.cs` | How each service is asked, and the Higgsfield sign-in |
| `src/AiUsage/Hub.cs` | Turns every source into the cards on the widget |
| `src/AiUsage/Model.cs` | Shared types, prices, number formats and the pace sentence |
| `src/AiUsage/MainWindow.cs`, `MainWindow.Tabs.cs`, `ColumnChart.cs` | The widget and its tabs |
| `src/AiUsage/MainWindow.Answer.cs` | The sentence at the top, and the help for what is missing or broken |
| `src/AiUsage/Alerts.cs` | When to show a Windows message |
| `src/AiUsage/ClaudePlugin.cs` | The "Turn on limits" button |
| `src/AiUsage/LinkWindow.cs` | The "Add a service" window |
| `src/AiUsage/SettingsWindow.cs` | Settings and help |
| `src/AiUsage/Setup.cs`, `SetupWindow.cs`, `Updater.cs` | Installing, removing and updating |
| `src/AiUsage/App.xaml.cs` | Startup, commands, the tray icon and the menu |
| `src/AiUsage/Desktop.cs` | Staying on the desktop, coming to the front while it is dragged, colors, starting with Windows |
| `claude-plugin/usage-bridge` | The Claude Code plugin |

## Try it with sample data

```powershell
.\tools\make-sample-data.ps1 -Out C:\Temp\sample
$env:AI_USAGE_HOME = 'C:\Temp\sample'
$env:AI_USAGE_DATA = 'C:\Temp\sample\.ai-usage'
dotnet run --project src/AiUsage -c Release -- --snapshot C:\Temp\widget.png --dark --days 7
```

`--snapshot` draws the widget to a picture and exits. It also takes `--light`, `--compact`, `--width` and `--height` with a number, `--days 1`, `7` or `30`, `--tab Overview`, `Tokens`, `Credits` or `Api`, `--zoom` with a text size such as `1.3`, `--link-snapshot <file>`, `--options-snapshot <file>` and `--setup-snapshot <file>` for the other windows, and `--dump <file>` for the totals as JSON.

With `AI_USAGE_DATA` set, installing and "Start with Windows" use that folder and a test key in the registry, so they never touch your own icons or settings. `AI_USAGE_TEST_SERVER`, set to an address on your own PC, receives every request instead of the real services. The path then starts with the name of the real server.

One copy of the widget runs for each data folder. With `AI_USAGE_DATA` set as above, a test copy can run beside your own. Sample tasks count as active for 20 minutes, so make the data again if they are gone.

## Add a service

1. Add a value to `LinkKind` and a row to `KindInfo.All` in `Links.cs`. The row says which tab it is on, what the user fills in and where the key comes from.
2. Add a method to `Services.cs` and call it from `Links.Read`. Fill in `Big` for the main figure, `Limits` for bars, `Spend` for daily spending and `Uses` for credits used.
3. Add it to the tables in `README.md`, `docs/how-it-works.md` and `docs/setup-with-an-llm.md`.

Use only addresses the service documents, and only keys the user pastes in. Please don't add anything that reads another app's sign-in.

## Add or change a price

Edit the table in `Model.cs`. Put longer model names above shorter ones that start the same way, and say where the price came from in your pull request.

## Make a release

1. Raise `<Version>` in `AiUsage.csproj` and describe the changes in `CHANGELOG.md`.
2. Push, and wait for the build. It makes `AiUsage-Setup.exe` and a zip with the same app.
3. Publish a release with the matching tag, such as `v1.3.1`, and attach both files from that build. If they are missing, the workflow builds and attaches them.

Installed copies update themselves from `AiUsage-win-x64.zip` in the latest release. It must hold `AiUsage.exe`, and both file names must stay as they are. Try the files before you publish them.

The exe is not compressed on purpose: that would make the download smaller, but cost about 130 MB of memory while the widget runs.
