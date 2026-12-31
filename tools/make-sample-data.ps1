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
ConvertTo-Json -Depth 4 -InputObject @(@{ Id = 'sample'; Kind = 'Counter'; Name = 'Gemini'; Limit = 50; Period = '5h'; Taps = $taps }) |
    ForEach-Object { [IO.File]::WriteAllText((Join-Path $data 'links.json'), $_) }

"Sample data is in $Out"
