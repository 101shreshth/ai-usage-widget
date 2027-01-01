# Contributing

Bug reports and pull requests are welcome. When you report a problem, please remove anything private from pictures and logs first.

## Layout

| Path | What it is |
| --- | --- |
| `src/AiUsage/UsageStore.cs` | Reads the Claude Code and Codex logs |
| `src/AiUsage/Tasks.cs` | Follows the logs to find the task in progress and its steps |
| `src/AiUsage/Links.cs` | Linked services, the counter and the usage feed |
| `src/AiUsage/Hub.cs` | Turns every source into the cards on the widget |
| `src/AiUsage/Model.cs` | Shared types, prices, number formats and the pace sentence |
| `src/AiUsage/MainWindow.cs`, `ColumnChart.cs` | The widget |
| `src/AiUsage/LinkWindow.cs` | The "Link an LLM" window |
| `src/AiUsage/Desktop.cs` | Staying on the desktop, coming to the front while it is dragged, colors, starting with Windows |
| `claude-plugin/usage-bridge` | The Claude Code plugin |

## Try it with sample data

```powershell
.\tools\make-sample-data.ps1 -Out C:\Temp\sample
$env:AI_USAGE_HOME = 'C:\Temp\sample'
$env:AI_USAGE_DATA = 'C:\Temp\sample\.ai-usage'
dotnet run --project src/AiUsage -c Release -- --snapshot C:\Temp\widget.png --dark --days 7
```

`--snapshot` draws the widget to a picture and exits. It also takes `--light`, `--compact`, `--width` and `--height` with a number, `--days 1`, `7` or `30`, `--link-snapshot <file>` for the link window, and `--dump <file>` for the totals as JSON.

One copy of the widget runs for each data folder. With `AI_USAGE_DATA` set as above, a test copy can run beside your own. Sample tasks count as active for 20 minutes, so make the data again if they are gone.

## Add a service

1. Add a value to `LinkKind` and a row to `KindInfo.All` in `Links.cs`.
2. Add a method that fills in `Limits` or `Headline`, and call it from `Links.Read`.

Use only addresses the service documents, and only keys the user pastes in. Please don't add anything that reads another app's sign-in.

## Add or change a price

Edit the table in `Model.cs`. Put longer model names above shorter ones that start the same way, and say where the price came from in your pull request.

## Make a release

Publish a release on GitHub with a tag such as `v1.0.1`. The build workflow makes `AiUsage-win-x64.zip` and attaches it.
