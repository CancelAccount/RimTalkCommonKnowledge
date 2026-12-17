$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$path = 'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\RimTalk自用20260613\记忆与常识\mod层导入包-1008-0543\绮罗及相关\Kiiro Race.txt'

$t = [System.IO.File]::ReadAllText($path, $utf8)
if ($t.EndsWith("`n")) { $t = $t.Substring(0, $t.Length - 1) }
$ls = New-Object System.Collections.Generic.List[string]
foreach ($l in ($t -split "`n")) { $ls.Add($l) }

# 1) 删除 2 条配方（用户裁定：过于常识性）
foreach ($prefix in @('[制作纸张 x400|', '[制作绮罗婴儿猫条x4|')) {
    $idx = @()
    for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith($prefix)) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "expected 1 for $prefix, got $($idx.Count)" }
    $ls.RemoveAt($idx[0])
}

# 2) 插入合并后的女仆帽（用户裁定：4 款合并为 1 条）
$hat = '[绮罗女仆帽|0.2|Any|False|True]·[服饰] 女仆服配套的帽子。'
$idx = @()
for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith('[绮罗影袭者战服|')) { $idx += $i } }
if ($idx.Count -ne 1) { throw "anchor for hat not found" }
$ls.Insert($idx[0] + 1, $hat)

$out = ($ls -join "`n") + "`n"
[System.IO.File]::WriteAllText($path, $out, $utf8)
Write-Output ("ENTRIES=" + (($ls | Where-Object { $_ -match '^\[' }).Count).ToString())
