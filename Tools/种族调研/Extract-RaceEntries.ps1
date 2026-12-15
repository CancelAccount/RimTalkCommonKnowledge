# Extract all knowledge entries tagged [race] from the knowledge base and archive.
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)

$roots = @(
    'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\KnowledgeBase',
    'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\常识库\_归档\分块导入包-1006-2340'
)

$rows = New-Object System.Collections.Generic.List[object]
$rx = [regex]'^\[(?<name>[^\]\|]+)\|(?<meta>[^\]]*)\]\s*[·\.]\s*\[(?<cat>[^\]]+)\]\s*(?<text>.*)$'

foreach ($root in $roots) {
    if (-not (Test-Path $root)) { continue }
    $files = Get-ChildItem $root -Recurse -File -Filter *.txt
    foreach ($f in $files) {
        $text = [System.IO.File]::ReadAllText($f.FullName, $utf8)
        $lines = $text -split "`r?`n"
        $block = $f.Directory.Name
        if ($f.Name -like '*及相关.txt') { $block = $f.BaseName }
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]
            if ($ln -notmatch '\[种族\]') { continue }
            $m = $rx.Match($ln)
            if (-not $m.Success) { continue }
            if ($m.Groups['cat'].Value -ne '种族') { continue }
            $rows.Add([pscustomobject]@{
                block = $block
                name  = $m.Groups['name'].Value.Trim()
                meta  = $m.Groups['meta'].Value.Trim()
                text  = $m.Groups['text'].Value.Trim()
                src   = $f.Name
            })
        }
    }
}

$out = 'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\种族调研\race-entries.tsv'
$rows | Export-Csv -Path $out -NoTypeInformation -Encoding UTF8 -Delimiter "`t"
"ROWS=$($rows.Count)"
"BLOCKS=$(($rows | Select-Object -ExpandProperty block -Unique).Count)"
"NAMES=$(($rows | Select-Object -ExpandProperty name -Unique).Count)"
"OUT=$out"
$rows | Group-Object block | Sort-Object Name | ForEach-Object { "$($_.Name)`t$($_.Count)" }
