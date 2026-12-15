# 扫描已激活 mod，抽取所有 HAR 种族 ThingDef（defName / label / description / 来源）
$ErrorActionPreference = 'Stop'
$OutputEncoding = [System.Text.Encoding]::UTF8

$cfg = Join-Path $env:USERPROFILE 'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml'
[xml]$mc = Get-Content $cfg -Raw -Encoding UTF8
$active = @($mc.ModsConfigData.activeMods.li | Where-Object { $_ })
$activeSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($a in $active) { [void]$activeSet.Add($a) }

$roots = @('E:\steam\steamapps\workshop\content\294100', 'E:\steam\steamapps\common\RimWorld\Mods')
$dirs = @()
foreach ($r in $roots) { if (Test-Path $r) { $dirs += Get-ChildItem $r -Directory } }

$pkgToDir = @{}
$dirName = @{}
foreach ($d in $dirs) {
    $about = Join-Path $d.FullName 'About\About.xml'
    if (-not (Test-Path $about)) { continue }
    try {
        [xml]$x = Get-Content $about -Raw -Encoding UTF8
        $pid2 = "$($x.ModMetaData.packageId)".Trim()
        if ($pid2) {
            $pkgToDir[$pid2.ToLower()] = $d.FullName
            $dirName[$d.FullName] = "$($x.ModMetaData.name)".Trim()
        }
    } catch { }
}

$raceRe = [regex]'(?s)<(?:AlienRace\.ThingDef_AlienRace|ThingDef[^>]*Class\s*=\s*"AlienRace\.ThingDef_AlienRace")[^>]*>(.*?)</(?:AlienRace\.ThingDef_AlienRace|ThingDef)>'

function Get-FirstTag {
    param([string]$text, [string]$tag)
    $m = [regex]::Match($text, "(?s)<$tag>(.*?)</$tag>")
    if ($m.Success) { return $m.Groups[1].Value }
    return $null
}

$rows = New-Object System.Collections.Generic.List[object]
$seen = @{}

foreach ($pid3 in $active) {
    $key = $pid3.ToLower()
    if (-not $pkgToDir.ContainsKey($key)) { continue }
    $dir = $pkgToDir[$key]
    $modName = $dirName[$dir]
    $xmlFiles = Get-ChildItem $dir -Recurse -File -Filter *.xml -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\Languages\\' }

    foreach ($f in $xmlFiles) {
        $text = $null
        try { $text = [System.IO.File]::ReadAllText($f.FullName, [System.Text.Encoding]::UTF8) } catch { continue }
        if ($text -notmatch 'AlienRace\.ThingDef_AlienRace') { continue }

        foreach ($m in $raceRe.Matches($text)) {
            $body = $m.Groups[1].Value
            # 只取头段（<alienRace>/<race> 之前），避免抓到身体部位/图标的 label
            $cut = $body.Length
            foreach ($mark in @('<alienRace', '<race>')) {
                $idx = $body.IndexOf($mark)
                if ($idx -ge 0 -and $idx -lt $cut) { $cut = $idx }
            }
            $head = $body.Substring(0, $cut)

            $defName = (Get-FirstTag $head 'defName')
            if (-not $defName) { continue }
            $defName = $defName.Trim()
            $label = (Get-FirstTag $head 'label')
            $desc = (Get-FirstTag $head 'description')
            if ($null -ne $label) { $label = ($label -replace '\s+', ' ').Trim() }
            if ($null -ne $desc) { $desc = ($desc -replace '<[^>]+>', '') }
            if ($null -ne $desc) { $desc = ($desc -replace '\s+', ' ').Trim() }

            $rel = $f.FullName.Substring($dir.Length).TrimStart('\')
            $ver = ''
            if ($rel -match '^(1\.\d)\\') { $ver = $Matches[1] }

            # 去重：同一 defName 保留版本更高的那条
            if ($seen.ContainsKey($defName)) {
                $old = $seen[$defName]
                if ($old.version -ge $ver) { continue }
                [void]$rows.Remove($old.row)
            }

            $descLen = 0
            $descHead = ''
            if ($desc) {
                $descLen = $desc.Length
                $descHead = $desc.Substring(0, [Math]::Min(90, $desc.Length))
            }

            $row = [pscustomobject]@{
                packageId = $pid3
                modName   = $modName
                version   = $ver
                defName   = $defName
                label     = $label
                descLen   = $descLen
                descHead  = $descHead
                file      = $rel
                folder    = $dir
            }
            $rows.Add($row)
            $seen[$defName] = @{ version = $ver; row = $row }
        }
    }
}

$rows = $rows | Sort-Object modName, defName
$out = 'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\种族调研\race-defs.tsv'
$rows | Select-Object packageId, modName, version, defName, label, descLen, descHead, file |
    Export-Csv -Path $out -NoTypeInformation -Encoding UTF8 -Delimiter "`t"
Write-Output ("RACES=" + $rows.Count)
Write-Output ("MODS=" + (($rows | Select-Object -ExpandProperty packageId -Unique).Count))
Write-Output ("OUT=" + $out)
