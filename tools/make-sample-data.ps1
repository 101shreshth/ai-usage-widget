# Fills a folder with made-up logs, to try the widget or take pictures without real usage.
#
#   .\tools\make-sample-data.ps1 -Out C:\Temp\sample
#   $env:AI_USAGE_HOME = 'C:\Temp\sample'; $env:AI_USAGE_DATA = 'C:\Temp\sample\.ai-usage'
#   .\AiUsage.exe --snapshot C:\Temp\widget.png --dark --days 7
param([Parameter(Mandatory)][string]$Out)

$ErrorActionPreference = 'Stop'
$random = New-Object Random 7
$now = [DateTime]::UtcNow
$claude = New-Item -ItemType Directory -Force (Join-Path $Out '.claude\projects\sample')
$codex = New-Item -ItemType Directory -Force (Join-Path $Out '.codex\sessions\sample')
$data = New-Item -ItemType Directory -Force (Join-Path $Out '.ai-usage')

$replies = foreach ($day in 0..29) {
    foreach ($i in 1..($random.Next(4, 26))) {
        $at = $now.AddDays(-$day).AddMinutes(-$random.Next(0, 660))
        $model = if ($random.Next(5) -eq 0) { 'claude-haiku-5-5' } else { 'claude-opus-5-6' }
        @{
            type = 'assistant'; timestamp = $at.ToString('o'); requestId = "r$day-$i"
            message = @{
                stop_reason = 'end_turn'
                id = "m$day-$i"; model = $model
                usage = @{
                    input_tokens = $random.Next(5, 900); output_tokens = $random.Next(400, 9000)
                    cache_read_input_tokens = $random.Next(20000, 160000); cache_creation_input_tokens = $random.Next(2000, 40000)
                }
            }
        } | ConvertTo-Json -Depth 5 -Compress
    }
}
[IO.File]::WriteAllLines((Join-Path $claude 'sample.jsonl'), [string[]]$replies)

$total = @{ input_tokens = 0; cached_input_tokens = 0; output_tokens = 0; total_tokens = 0 }
$lines = @((@{ type = 'turn_context'; payload = @{ model = 'gpt-6.3-astra' } } | ConvertTo-Json -Compress))
foreach ($hour in 700..0) {
    if ($random.Next(3) -ne 0) { continue }
    $last = @{ input_tokens = $random.Next(20000, 90000); output_tokens = $random.Next(500, 7000) }
    $last.cached_input_tokens = [int]($last.input_tokens * 0.6)
    $last.total_tokens = $last.input_tokens + $last.output_tokens
    foreach ($key in @($total.Keys)) { $total[$key] += $last[$key] }
    $lines += @{
        type = 'event_msg'; timestamp = $now.AddHours(-$hour).AddMinutes(-3).ToString('o')
        payload = @{
            type = 'token_count'; info = @{ total_token_usage = $total; last_token_usage = $last }
            rate_limits = @{
                plan_type = 'plus'
                primary = @{ used_percent = 46; window_minutes = 300; resets_at = ([DateTimeOffset]$now.AddHours(1.8)).ToUnixTimeSeconds() }
                secondary = @{ used_percent = 31; window_minutes = 10080; resets_at = ([DateTimeOffset]$now.AddDays(3.4)).ToUnixTimeSeconds() }
            }
        }
    } | ConvertTo-Json -Depth 6 -Compress
}
[IO.File]::WriteAllLines((Join-Path $codex 'sample.jsonl'), [string[]]$lines)

@{
    measuredAt = $now.AddMinutes(-4).ToString('o')
    limits = @(
        @{ kind = 'five_hour'; percentUsed = 38; resetsAt = $now.AddHours(2.6).ToString('o') }
        @{ kind = 'seven_day'; percentUsed = 82; resetsAt = $now.AddDays(1.2).ToString('o') }
    )
} | ConvertTo-Json -Depth 4 | ForEach-Object { [IO.File]::WriteAllText((Join-Path $data 'claude-limits.json'), $_) }

$taps = @(1..18 | ForEach-Object { ([DateTimeOffset]$now.AddMinutes(-4 * (19 - $_))).ToUnixTimeSeconds() })

# Credits and spending, as usage files, because real links would need real keys.
function Save-Feed($name, $content) {
    $path = Join-Path $data "$name.json"
    [IO.File]::WriteAllText($path, ($content | ConvertTo-Json -Depth 5))
    $path
}
function New-Uses($names, $most) {
    @(foreach ($day in 0..29) { if ($random.Next(3) -ne 0) { foreach ($i in 1..$random.Next(2, 5)) {
        @{ time = $now.AddDays(-$day).ToString('o'); name = $names[$random.Next($names.Count)]; credits = [Math]::Round($random.NextDouble() * $most, 1) }
    } } })
}
function New-Spend($models, $most) {
    @(foreach ($day in 0..29) { if ($random.Next(5) -ne 0 -or $day -eq 0) { foreach ($model in $models) {
        @{ time = $now.AddDays(-$day).ToString('yyyy-MM-dd'); model = $model; usd = [Math]::Round($random.NextDouble() * $most, 2) }
    } } })
}
$higgsfield = Save-Feed 'higgsfield' @{ plan = 'Plus'; credits = @{ left = 412.5 }; limits = @(@{ label = 'Used'; used = 587.5; limit = 1000 }); uses = New-Uses @('Cinema Studio', 'Soul 2', 'Lipsync') 22 }
$elevenlabs = Save-Feed 'elevenlabs' @{ plan = 'Creator'; credits = @{ left = 17480 }; limits = @(@{ label = 'Used'; used = 82520; limit = 100000; resetsAt = $now.AddDays(6).ToString('o') }) }
$higgsfieldApi = Save-Feed 'higgsfield-api' @{ spend = New-Spend @('higgsfield-ai/soul/v2/standard', 'higgsfield-ai/dop/turbo') 0.9 }
$openaiApi = Save-Feed 'openai-api' @{ spend = New-Spend @('gpt-6.3-astra') 2.4 }
$flow = New-Item -ItemType Directory -Force (Join-Path $Out 'AppData\Roaming\Wispr Flow')
@{ prefs = @{
    cache = @{ statistics = @{ wordsThisWeek = 6480; wordsToday = 1135 }; weeklyWordLimits = @{ soft = 2000; hard = 5000 } }
    user = @{ subscription = @{ plan = 'FLOW_PRO_MONTHLY'; isSubscribed = $true } }
} } | ConvertTo-Json -Depth 6 | ForEach-Object { [IO.File]::WriteAllText((Join-Path $flow 'config.json'), $_) }

ConvertTo-Json -Depth 4 -InputObject @(
    @{ Id = 'sample'; Kind = 'Counter'; Name = 'Gemini'; Limit = 50; Period = '5h'; Taps = $taps }
    @{ Id = 'sample2'; Kind = 'Feed'; Name = 'Higgsfield'; Source = $higgsfield }
    @{ Id = 'sample3'; Kind = 'Feed'; Name = 'ElevenLabs'; Source = $elevenlabs }
    @{ Id = 'sample4'; Kind = 'WisprFlow'; Name = 'Wispr Flow' }
    @{ Id = 'sample5'; Kind = 'Feed'; Name = 'Higgsfield API'; Source = $higgsfieldApi; Limit = 50 }
    @{ Id = 'sample6'; Kind = 'Feed'; Name = 'OpenAI API'; Source = $openaiApi }
) | ForEach-Object { [IO.File]::WriteAllText((Join-Path $data 'links.json'), $_) }

# Two chats at work and one that has just finished, for the task section.
function Save-Log($path, $rows) { [IO.File]::WriteAllLines($path, [string[]]@($rows | ForEach-Object { $_ | ConvertTo-Json -Depth 8 -Compress })) }
function New-Reply($minutesAgo, $stop, $parts) {
    @{ type = 'assistant'; timestamp = $now.AddMinutes(-$minutesAgo).ToString('o'); message = @{ role = 'assistant'; stop_reason = $stop; content = @($parts) } }
}
function New-Request($minutesAgo) { @{ type = 'user'; timestamp = $now.AddMinutes(-$minutesAgo).ToString('o'); message = @{ role = 'user'; content = 'Sample request' } } }

$todos = @('Read the booking code', 'Add the calendar view', 'Connect it to the booking form', 'Test on a phone', 'Update the help page')
$states = @('completed', 'completed', 'in_progress', 'pending', 'pending')
$plan = @(0..4 | ForEach-Object { @{ content = $todos[$_]; status = $states[$_]; activeForm = $todos[$_] } })
Save-Log (Join-Path $claude 'working.jsonl') @(
    @{ type = 'custom-title'; customTitle = 'Add a booking calendar' }
    (New-Request 14)
    (New-Reply 13 'tool_use' @{ type = 'tool_use'; id = 't1'; name = 'TodoWrite'; input = @{ todos = $plan } })
    (New-Reply 0.1 'tool_use' @{ type = 'tool_use'; id = 't2'; name = 'Edit'; input = @{ } })
)
Save-Log (Join-Path $claude 'finished.jsonl') @(
    @{ type = 'custom-title'; customTitle = 'Fix the login page' }
    (New-Request 9)
    (New-Reply 3 'end_turn' @{ type = 'text'; text = 'Done' })
)
Save-Log (Join-Path $codex 'working.jsonl') @(
    @{ type = 'session_meta'; timestamp = $now.AddMinutes(-6).ToString('o'); payload = @{ id = 'sample-1'; cwd = 'C:\sample'; source = 'vscode' } }
    @{ type = 'event_msg'; timestamp = $now.AddMinutes(-6).ToString('o'); payload = @{ type = 'task_started' } }
    @{ type = 'event_msg'; timestamp = $now.AddMinutes(-0.2).ToString('o'); payload = @{ type = 'item_completed'; item = @{ type = 'CommandExecution' } } }
)
[IO.File]::WriteAllText((Join-Path $Out '.codex\session_index.jsonl'), '{"id":"sample-1","thread_name":"Speed up the search"}' + "`n")

"Sample data is in $Out"
