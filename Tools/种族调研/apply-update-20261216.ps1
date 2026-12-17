param([string]$SrcRoot = 'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\RimTalk自用20260613\记忆与常识\mod层导入包-1008-0543')
$ErrorActionPreference = 'Stop'
$src = $SrcRoot
$racePath   = Join-Path $src '绮罗及相关\Kiiro Race.txt'
$genePath   = Join-Path $src '绮罗及相关\Kiiro Race Gene Patch.txt'
$storyPath  = Join-Path $src '绮罗及相关\Kiiro Story Events Expanded.txt'
$mRacePath  = Join-Path $src '米莉拉及相关\Milira Race.txt'
$mGenePath  = Join-Path $src '米莉拉及相关\Milira Race Gene Patch.txt'
$draftPath  = 'E:\steam\steamapps\common\RimWorld\Mods\RimTalkCommonKnowledge\Tools\种族调研\绮罗\绮罗-常识库改造草案.md'

$utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-Lines([string]$p) {
    $t = [System.IO.File]::ReadAllText($p, $utf8)
    if ($t.EndsWith("`n")) { $t = $t.Substring(0, $t.Length - 1) }
    return ,($t -split "`n")
}
function Write-Lines([string]$p, $lines) {
    $t = ($lines -join "`n") + "`n"
    [System.IO.File]::WriteAllText($p, $t, $utf8)
}
function Get-Tag([string]$line) {
    if ($line -match '^\[([^\]|]+)\|') { return $Matches[1] }
    return $null
}
function Get-Cat([string]$line) {
    if ($line -match '·\[([^\]]+)\]') { return $Matches[1] }
    return $null
}

# ---- 绮罗删除清单：从草案 4.1/4.2/4.3 行读取并展开女仆帽简写 ----
$draft = [System.IO.File]::ReadAllLines($draftPath, $utf8)
$line41 = $draft | Where-Object { $_ -match '^绮罗短裙' } | Select-Object -First 1
$line42 = $draft | Where-Object { $_ -match '^绮罗锅铲' } | Select-Object -First 1
$line43 = $draft | Where-Object { $_ -match '^堆叠板条小木盒' } | Select-Object -First 1

$specs = New-Object System.Collections.Generic.List[object]
foreach ($t in ($line41 -split '、')) {
    if ($t -eq '绮罗女仆帽（款式1/2/3/4）') {
        foreach ($k in 1..4) { $specs.Add([pscustomobject]@{ tag = "绮罗女仆帽（款式$k）"; cat = '服饰' }) }
    } else {
        $specs.Add([pscustomobject]@{ tag = $t; cat = '服饰' })
    }
}
foreach ($t in ($line42 -split '、')) {
    if ($t -match '^(.+)（状态）$') { $specs.Add([pscustomobject]@{ tag = $Matches[1]; cat = '状态' }) }
    elseif ($t -match '^(.+)（研究）$') { $specs.Add([pscustomobject]@{ tag = $Matches[1]; cat = '研究' }) }
    else { $specs.Add([pscustomobject]@{ tag = $t; cat = $null }) }
}
$storySpecs = @()
foreach ($t in ($line43 -split '、')) { $storySpecs += $t }

function Remove-Specs([string]$path, $specs, [string]$label) {
    $lines = Read-Lines $path
    $removed = 0
    foreach ($s in $specs) {
        $idx = New-Object System.Collections.Generic.List[int]
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $tag = Get-Tag $lines[$i]
            if ($null -eq $tag -or $tag -ne $s.tag) { continue }
            if ($s.cat -and (Get-Cat $lines[$i]) -ne $s.cat) { continue }
            $idx.Add($i)
        }
        if ($idx.Count -ne 1) {
            throw "[$label] expected 1 line for tag=$($s.tag) cat=$($s.cat), got $($idx.Count)"
        }
        $lines[$idx[0]] = $null
        $removed++
    }
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($l in $lines) { if ($l -and $l.Trim() -ne '') { $out.Add($l) } }
    Write-Lines $path $out
    return $removed
}

# ---- 绮罗 ----
$lines = Read-Lines $racePath
foreach ($prefix in @('[绮罗族|0.9|', '[绮罗新家园|0.8|', '[绮罗传统文化|0.4|')) {
    $idx = @()
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].StartsWith($prefix)) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "KiiroRace expected 1 for $prefix, got $($idx.Count)" }
    $lines[$idx[0]] = $null
}
$lines = @($lines | Where-Object { $_ -and $_.Trim() -ne '' })
Write-Lines $racePath $lines
$n = Remove-Specs $racePath ($specs | Where-Object { $_.tag -ne '堆叠板条小木盒' -and $_.tag -notin $storySpecs }) 'KiiroRace'
Write-Output "KiiroRace removed D2 = $n"
$lines = Read-Lines $racePath

# 改写勇者、游击队员；补影袭套
$n1 = '[绮罗|0.95|Any|True|True]·[文化预设] 几乎全是女性，预期寿命约100年；体质偏弱、怕痛、心脆，却手巧、瞄得准。折纸是招牌手艺——学会「折纸生花」后，闲聊时会随手折一些小玩意送给朋友；绮罗们会每年放天灯祈平安，也是战乱时给流散族人指路的暗号。绮罗们爱甜食、荆芥和晒太阳。外来者们带来的机器正裹挟着她们进入工业革命的浪潮：工厂抢走了铁匠的客人，纸艺人感叹传统凋零，镇上的孩子痴迷新玩意，老一辈嘴上说「没什么了不起」却也在悄悄学着用。族群弱小又分散，不喜争斗的绮罗们在面临劫掠时也组成了游击队守护家园；实在打不过时，就把村子藏起来——谈起这事会放轻声音。说话慢而软、多用短句，情绪写在耳朵和尾巴上；打比方只从手边取材：纸、线、木纹、火候、羊毛、汤等等；对疼痛诚实，疼就说疼。初识用「您」，熟了直呼名字，同族互称「姐妹」「姑娘」；放松、逗小孩时偶尔带一声「喵」，正式场合不用。不说关乎整个族群的大话，多谈身边小事和轶闻。'
$hero = '[猫咪勇者，绮罗 勇者|0.58|Any|False|True]·[角色背景] 其人是绮罗族中天赋异禀的战士。为了挽救族群于危难之中，其人踏上了寻找传说之剑的旅程。这份身份是责任还是愿望，她自己也分不太清；族人的期待一直指引着她，她也始终走在勇者的道路上。勇者的故事最终会变成歌谣与童话，在绮罗们口中代代相传。'
$guerrilla = '[绮罗 游击队员，绮罗 特战队员|0.80|Any|False|True]·[角色背景] 绮罗游击队员——战乱夺走了她们各自的本业：木工、铁匠、折纸师、矿匠、诗人、花店老板、珠宝匠、钟表匠，还有猎户、旅商、农夫、裁缝、教师与弓手。这些手艺人与耕作者放下了各自的家伙什，拿起了枪；队里编有斥候、狙击手、掷弹手、随队军医和队长，也负责守备定居点，是普通袭击的主力。特战队人数更少、战力更强，专挑夜间突袭，以精准和致命为战斗风格，背景多录为「履历不祥」。'

function Replace-Prefix([string]$path, [string]$prefix, [string]$newLine, [string]$label) {
    $ls = Read-Lines $path
    $idx = @()
    for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith($prefix)) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "[$label] expected 1 for $prefix, got $($idx.Count)" }
    $ls[$idx[0]] = $newLine
    Write-Lines $path $ls
}
Replace-Prefix $racePath '[绮罗 勇者|0.5|' $hero 'KiiroHero'
Replace-Prefix $racePath '[绮罗 游击队员|0.8|' $guerrilla 'KiiroGuerrilla'

# M5：影袭套补制作说明
function Append-Text([string]$path, [string]$prefix, [string]$suffix, [string]$label) {
    $ls = Read-Lines $path
    $idx = @()
    for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith($prefix)) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "[$label] expected 1 for $prefix, got $($idx.Count)" }
    $ls[$idx[0]] = $ls[$idx[0]] + $suffix
    Write-Lines $path $ls
}
Append-Text $racePath '[绮罗影袭者战服|0.4|' ' 可在绮罗裁缝台制作，前置研究「绮罗作战服装」。' 'KiiroStealthII'
Append-Text $racePath '[绮罗影袭者围巾|0.3|' ' 可在绮罗裁缝台制作，前置研究「绮罗作战服装」。' 'KiiroCounterScarf'

# 插入 N1 到 Kiiro Race 顶部
$ls = Read-Lines $racePath
$out = New-Object System.Collections.Generic.List[string]
$out.Add($n1)
foreach ($l in $ls) { $out.Add($l) }
Write-Lines $racePath $out

# Kiiro Gene Patch: 删除 绮罗种
$ls = Read-Lines $genePath
$idx = @()
for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith('[绮罗种|0.8|')) { $idx += $i } }
if ($idx.Count -ne 1) { throw "KiiroGene expected 1 for 绮罗种, got $($idx.Count)" }
$ls[$idx[0]] = $null
Write-Lines $genePath @($ls | Where-Object { $_ -and $_.Trim() -ne '' })

# Kiiro Story: 删除 8 条商铺家具；插入 N8
$n8 = '[牧羊人，服装商，家政团，绮罗商队|0.60|Any|False|True]·[经济] 绮罗的商队和商铺五花八门：牧羊人赶着羊群卖羊毛、干草和牧羊犬，服装商卖衣物、布匹和折纸吊坠，家政团是有编制的家政组织、只与结盟势力往来，带来绮罗女仆与纸艺、日常衣物、猫薄荷制品、手笼、护具和伤药，女仆多是后勤好手。隐居乡的镇上还有成排的商铺，货架上摆着手工艺品、食物、工具和书；如果绮罗认为你是她们的朋友，还有机会招募商家入驻。'
$removedStory = 0
$ls = Read-Lines $storyPath
foreach ($t in $storySpecs) {
    $idx = @()
    for ($i = 0; $i -lt $ls.Count; $i++) { if ((Get-Tag $ls[$i]) -eq $t) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "KiiroStory expected 1 for $t, got $($idx.Count)" }
    $ls[$idx[0]] = $null
    $removedStory++
}
$ls = @($ls | Where-Object { $_ -and $_.Trim() -ne '' })
$out = New-Object System.Collections.Generic.List[string]
$out.Add($n8)
foreach ($l in $ls) { $out.Add($l) }
Write-Lines $storyPath $out
Write-Output "KiiroStory removed = $removedStory"

# ---- 米莉拉 ----
$mM1 = '[米莉拉|0.95|Any|True|True]·[种族] 天空的精灵。全为女性，八十岁成年，寿命可逾七百年。亘古时强悍好战，把强敌扫空后失去战斗的意义，转而在漫长岁月里追逐知识：卡利多的藏书室与学院、太阳熔炉、羽毛与香料的手艺，家务多由机械仆从米莉安代劳。她们曾长期与人类友好、偶尔引导其科技，后遭人类一方背刺而决裂——真相如何，她们自己也众说纷纭；自此闭锁天空，与外来势力几乎全都敌对，唯与绮罗相安；若有人把受伤的折翼天使交还，她们会解除永久敌意，但好感上限仍压在 -60。常住卡利多的米莉拉终年不下地面，对地面与人类的了解全来自藏书与族群旧事，对人类抱有从书本引来的成见，爱用书本纠正亲历者；行走过大地的旅者与赏金猎人则亲历过人类的贪婪，对人类的警惕出自亲历，语气冷峻而不引书。说话慢而完整、用词书面，爱用「首先」「其次」「据我所知」这类条理词；情绪写在翅膀和光环上，收翼、抖羽、光环变暗；对短暂生命保持礼貌的距离，对「几十年」这类尺度反应平淡；谈米莉安时是家人、老伙计的口吻，棋类词（执子、职阶、调谐、同调）随口就用；对议长、教宗用正式头衔，对同族称「姐妹」，对人类用「您」；不自称神或天使，不轻易大段讲历史；烹饪相当差劲，是族内族外都爱打趣的笑谈，也不擅饲养动物。'
$mN4 = '[米莉安|0.54|Any|True|True]·[兵种] 米莉安是米莉拉培育的人形机械体：培育舱产出，需要机械师与带宽，靠职阶芯片与调谐晋升。分士兵、骑士、战车、主教、国王五系，也有禁卫军、征战骑士、执政官、枢机主教等高位型号。家务、园艺和地面作战都由它们承担；米莉拉会给它们配武器装甲，甚至复活它们。'

$ls = Read-Lines $mRacePath
# 删 M2/M4/M5/M6
foreach ($prefix in @('[天空精灵|0.8|', '[米莉拉地面考察站|0.8|', '[米莉拉文化|0.4|', '[天羽教会|0.4|All|')) {
    $idx = @()
    for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith($prefix)) { $idx += $i } }
    if ($idx.Count -ne 1) { throw "MiliraRace expected 1 for $prefix, got $($idx.Count)" }
    $ls[$idx[0]] = $null
}
$ls = @($ls | Where-Object { $_ -and $_.Trim() -ne '' })
# M1 重写（原首行）
$idx = @()
for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith('[米莉拉|0.9|')) { $idx += $i } }
if ($idx.Count -ne 1) { throw "MiliraRace expected 1 for M1, got $($idx.Count)" }
$ls[$idx[0]] = $mM1
# 顶部插入 N4（M1 之后）
$out = New-Object System.Collections.Generic.List[string]
$out.Add($ls[0]); $out.Add($mN4)
for ($i = 1; $i -lt $ls.Count; $i++) { $out.Add($ls[$i]) }
Write-Lines $mRacePath $out

# 米莉拉 Gene Patch: 删除 天空精灵种
$ls = Read-Lines $mGenePath
$idx = @()
for ($i = 0; $i -lt $ls.Count; $i++) { if ($ls[$i].StartsWith('[天空精灵种|0.8|')) { $idx += $i } }
if ($idx.Count -ne 1) { throw "MiliraGene expected 1 for 天空精灵种, got $($idx.Count)" }
$ls[$idx[0]] = $null
Write-Lines $mGenePath @($ls | Where-Object { $_ -and $_.Trim() -ne '' })

Write-Output 'APPLY_OK'
