$ErrorActionPreference = 'Stop'
$p = 'Tools\种族调研\绮罗\绮罗-常识库改造草案.md'
$lines = [System.IO.File]::ReadAllLines($p, [System.Text.Encoding]::UTF8)
$src = 'Tools\RimTalk自用20260613\记忆与常识\mod层导入包-1008-0543\绮罗及相关'
$race = Get-Content (Join-Path $src 'Kiiro Race.txt') -Encoding UTF8
$story = Get-Content (Join-Path $src 'Kiiro Story Events Expanded.txt') -Encoding UTF8

$tokens = @()
foreach ($n in @(195, 199)) { $tokens += ($lines[$n - 1] -split [char]0x3001) }
$expanded = @()
foreach ($t in $tokens) {
    if ($t -match [char]0x5973 + [char]0x4EC6 + [char]0x5E3D) {
        $base = $t -replace [char]0xFF08 + '.*$', ''
        foreach ($k in 1..4) { $expanded += ($base + [char]0xFF08 + [char]0x6B3E + [char]0x5F0F + $k + [char]0xFF09) }
    } else { $expanded += $t }
}
$storyTokens = $lines[202] -split [char]0x3001
$miss = @()
foreach ($n in $expanded) {
    $hit = $race | Where-Object { $_ -match ('^\[' + [regex]::Escape($n) + '\|') }
    if (-not $hit) { $miss += ('RACE:' + $n) }
}
foreach ($n in $storyTokens) {
    $hit = $story | Where-Object { $_ -match ('^\[' + [regex]::Escape($n) + '\|') }
    if (-not $hit) { $miss += ('STORY:' + $n) }
}
"race=$($expanded.Count) story=$($storyTokens.Count) total=$($expanded.Count + $storyTokens.Count) missing=$($miss.Count)"
$miss
