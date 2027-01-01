# Set up AI Usage for someone

This page is for an AI assistant that can run commands on the user's Windows PC, such as Claude Code or Codex. It installs the AI Usage desktop widget, turns on Claude's limits, and adds the services the user wants.

If you are a person, paste this to your assistant:

> Set up the AI Usage widget on this PC. Follow https://github.com/101shreshth/ai-usage-widget/blob/main/docs/setup-with-an-llm.md

## Rules

- **Ask before you install.** Tell the user what will be installed and from where, unless they have already asked for exactly this.
- **Never ask for a key or password in the chat**, and never put one in a command. Step 4 opens a window where the user types it.
- **Sign-ins are the user's.** Open the window, then wait for them.
- **Use only the addresses on this page.** Stop if the fingerprint check in step 2 fails.
- Administrator rights are not needed. If something asks for them, stop and tell the user.

The commands are for PowerShell. They work in Windows PowerShell 5.1 and later.

## 1. Look first

The widget needs Windows 10 or 11, 64-bit. See whether it is already there:

```powershell
$app = "$env:USERPROFILE\.ai-usage\app\AiUsage.exe"
if (Test-Path $app) { & $app --status | Out-String } else { 'Not installed' }
```

If it is installed, go to step 3. It updates itself.

## 2. Install

This downloads the latest release, compares it with the fingerprint GitHub publishes for it, and installs it for the current user.

```powershell
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$release = Invoke-RestMethod 'https://api.github.com/repos/101shreshth/ai-usage-widget/releases/latest'
$asset = $release.assets | Where-Object { $_.name -eq 'AiUsage-Setup.exe' }
$file = Join-Path $env:TEMP 'AiUsage-Setup.exe'
Invoke-WebRequest $asset.browser_download_url -OutFile $file -UseBasicParsing
if ("sha256:$((Get-FileHash $file).Hash.ToLower())" -ne $asset.digest) { Remove-Item $file; throw 'The download does not match. Stop here.' }
$p = Start-Process $file -ArgumentList '--install', '--quiet' -PassThru -Wait
"Exit code $($p.ExitCode)"
```

Exit code 0 means it worked. The widget opens by itself a few seconds later.

- To open it whenever the user signs in to Windows, add `'--autostart'` to the list. Ask them first.
- To leave out the desktop icon, add `'--no-desktop-icon'`.

The app goes to `%USERPROFILE%\.ai-usage\app`. It has no code-signing certificate, so Windows may warn about it if the user downloads and opens it by hand.

## 3. Turn on Claude's limits

Skip this if the user doesn't use Claude Code. Codex needs nothing.

Claude's 5-hour and weekly percentages come from a small Claude Code plugin. Claude Code uses Git to fetch it.

```powershell
git --version
claude plugin install usage-bridge --marketplace 101shreshth/ai-usage-widget
```

- **No Git:** ask the user, then run `winget install --id Git.Git -e --source winget`. Git is found only in terminals opened after that.
- **No `claude` command:** the user has only the desktop app. Ask them to click **+** next to the prompt box, then **Plugins**, then **Add marketplace**, enter `101shreshth/ai-usage-widget`, and add **usage-bridge**.

The percentages appear after the next message in a new Claude Code chat.

## 4. Add other services

Ask the user which of these they use. Don't add any they didn't mention.

| Service | Code | What the user does |
| --- | --- | --- |
| Higgsfield plan credits | `higgsfield` | Signs in on Higgsfield's page |
| Wispr Flow words | `wispr-flow` | Nothing |
| ElevenLabs credits | `elevenlabs` | Pastes an API key |
| HeyGen credits or balance | `heygen` | Pastes an API key |
| Runway API credits | `runway` | Pastes an API key |
| Higgsfield API spending | `higgsfield-api` | Pastes a key ID and secret |
| OpenAI API spending | `openai-api` | Pastes an **admin** key |
| Claude API spending | `claude-api` | Pastes an **admin** key |
| fal spending and balance | `fal` | Pastes a key with the **BILLING** preset |
| OpenRouter spending | `openrouter` | Pastes an API key |
| DeepSeek balance | `deepseek` | Pastes an API key |
| Deepgram balance | `deepgram` | Pastes a key with the Admin or Owner role |

Codex and a Claude plan are found on their own. They don't need `openai-api` or `claude-api`, which are for separate pay-as-you-go accounts.

```powershell
$app = "$env:USERPROFILE\.ai-usage\app\AiUsage.exe"
Start-Process $app -ArgumentList '--add', 'higgsfield-api'
```

For a service that needs a key or a sign-in, this opens a window on the user's screen. Tell them it is open. It lists the steps, and the first one has a button that opens the right page. When it works, the window shows the first figures and closes by itself. One service at a time is easiest.

Wispr Flow is added straight away. So are these two:

```powershell
# A counter for an app that shares no usage. The user presses + for each message. Periods: 5h, day, week, month.
Start-Process $app -ArgumentList '--add', 'counter', '--name', 'Gemini', '--limit', '100', '--period', 'day' -Wait

# Anything else that can write a JSON file. The format is in usage-feed.md.
Start-Process $app -ArgumentList '--add', 'feed', '--name', '"My service"', '--source', '"C:\path\to\usage.json"' -Wait
```

The widget shows a new service within a few seconds. If a service isn't in the table, see [the usage feed format](usage-feed.md): a short script that writes one file is enough.

## 5. Check

```powershell
& "$env:USERPROFILE\.ai-usage\app\AiUsage.exe" --status | Out-String
```

This prints a report without any keys in it.

| Field | Should be |
| --- | --- |
| `isRunning` | `true` |
| `claudeLimitsWork` | `true` once the user has sent a message in Claude Code after step 3 |
| `services[].problem` | `null`. If not, it says what is wrong in plain words |

## 6. Tell the user

- The widget sits on the desktop, behind open windows. **Win+D** shows it, and so does its icon by the clock.
- Drag it anywhere. Drag an edge to see more or less.
- **+ Add** adds another service. The gear has the settings and a help page, including **Keep on top of other windows** and **Start with Windows**.
- A Windows message tells them before a limit runs out. The gear turns that off.
- **Show on your phone…**, in the menu when they right-click the widget, shows a code to scan. Everything in the widget is then on their phone too, and they can change services from there. Android also has an app with a [home screen widget](phone.md#android-widget). An iPhone gets a page that can [notify them](phone.md#iphone). Leave it to them to turn on: it sends their figures and the names and steps of their current tasks, encrypted, straight to the phone on their Wi-Fi or through ntfy.sh, and notifications for an iPhone through Apple. Whoever scans the code can see and change these things, so don't take a picture of it.
- It looks for a new version once a day and updates itself. **Update by itself**, under the gear, turns that off.

## Remove it

Ask first. This keeps the user's settings and services:

```powershell
Start-Process "$env:USERPROFILE\.ai-usage\app\AiUsage.exe" -ArgumentList '--uninstall', '--quiet' -Wait
```

The plugin is separate: `claude plugin uninstall usage-bridge`
