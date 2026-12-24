using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 注入时机与内容校正的挂载点。
    /// 靠 <c>GameComponent</c> 子类被引擎自动发现，**不需要 Def、不需要 Harmony**。
    /// 构造签名必须是 <c>(Game game)</c>：引擎用 <c>Activator.CreateInstance(type, game)</c> 反射实例化。
    /// </summary>
    public class FactionKnowledgeComponent : GameComponent
    {
        /// <summary>
        /// 上次实际写入的好感度（<c>faction.loadID</c> → 数值）。
        /// 仅用于「只有好感度小幅波动」的判定，**不持久化**：
        /// 读档后为空，会保守地重写一次，从而顺带校正存档期间产生的陈旧内容。
        /// </summary>
        private readonly Dictionary<int, int> lastWrittenGoodwill = new Dictionary<int, int>();

        /// <summary>
        /// 上次写入内容时的游戏 tick（<c>faction.loadID</c> → <c>TicksGame</c>），用于非质变覆写的冷却判定。
        /// **不持久化**：读档后为空则视为冷却已结束，允许立即校正一次陈旧内容。
        /// </summary>
        private readonly Dictionary<int, int> lastWriteTick = new Dictionary<int, int>();

        /// <summary>
        /// 上次写入时该派系的**质变指纹**（<c>faction.loadID</c> → 指纹）。
        /// 普通派系的指纹是关系种类（敌对 / 中立 / 盟友）；
        /// 我方派系的指纹是「派系名 + 据点集合 + 飞船集合 + 殖民者数 + 奴隶数」。
        /// 指纹变化即「质变」，不受覆写冷却限制。**不持久化**。
        /// </summary>
        private readonly Dictionary<int, string> lastQualitativeKey = new Dictionary<int, string>();

        /// <summary>
        /// 被玩家锁定的条目 id 集合（FR-21 / D55 / D56）。
        /// 锁定后派系同步对命中条目的派系整体跳过，读档校正与定时轮询都不删不建，
        /// 防止玩家手改的内容被自动刷新覆盖。
        /// 与前三个仅内存字典不同，本集合**持久化**（<see cref="ExposeData"/>）：
        /// 锁定是玩家的长期决定，读档后必须仍然生效。
        /// </summary>
        private HashSet<string> lockedEntryIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 玩家自建的自定义子页（FR-16 / D49 / D66）：每个子页是一个有名字的条目 id 集合。
        /// </summary>
        private List<KnowledgeSubPage> customKnowledgePages = new List<KnowledgeSubPage>();

        /// <summary>
        /// 引擎反射实例化所需的构造：
        /// <c>Game.FillComponents()</c> 用 <c>Activator.CreateInstance(type, this)</c> 传 Game，
        /// 因此子类**必须**有 <c>(Game game)</c> 构造；
        /// 但 <c>GameComponent</c> 自身**没有** <c>(Game)</c> 构造（只有一个隐式无参构造），
        /// 故此处**不能**写 <c>: base(game)</c>（会报 CS1729）。引擎自带的
        /// <c>GameComponent_PsychicRitualManager(Game game)</c> 即为此写法。
        /// </summary>
        public FactionKnowledgeComponent(Game game)
        {
        }

        /// <summary>
        /// 存档读写：持久化锁定条目 id 集合（D56）。
        /// <see cref="Scribe_Collections.Look{T}"/> 需要可重新赋值的 <see cref="List{T}"/>，
        /// 故保存时把 <see cref="HashSet{T}"/> 转成列表，读入后再转回集合。
        /// 旧档无此节点：载入时列表为 <c>null</c>，集合保持构造的空集合，不破坏旧档。
        /// </summary>
        public override void ExposeData()
        {
            base.ExposeData();

            List<string> lockedList = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                lockedList = new List<string>(lockedEntryIds);
            }

            Scribe_Collections.Look(ref lockedList, "lockedEntryIds", LookMode.Value);

            if (Scribe.mode == LoadSaveMode.LoadingVars && lockedList != null)
            {
                lockedEntryIds = new HashSet<string>(lockedList, StringComparer.Ordinal);
            }

            // 自定义子页（D66）：与锁定集合同处存档。旧档无此节点时列表为 null，补空集合。
            Scribe_Collections.Look(ref customKnowledgePages, "customKnowledgePages", LookMode.Deep);
            if (customKnowledgePages == null)
            {
                customKnowledgePages = new List<KnowledgeSubPage>();
            }
            else if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                // 清理脏数据：空项、成员表为空的项、名称为空的项（老存档 / 手改文件都可能出现）。
                customKnowledgePages.RemoveAll(page =>
                    page == null || string.IsNullOrEmpty(page.name) || page.entryIds == null);
            }
        }

        /// <summary>
        /// 当前存档的自定义子页列表（UI 唯一访问口，D66）。
        /// 无存档或组件缺失时返回 <c>null</c>，调用方须判空；返回活列表，可直接增删。
        /// </summary>
        public static List<KnowledgeSubPage> CurrentPages
        {
            get
            {
                if (Current.Game == null)
                {
                    return null;
                }
                FactionKnowledgeComponent component = Current.Game.GetComponent<FactionKnowledgeComponent>();
                return component == null ? null : component.customKnowledgePages;
            }
        }

        /// <summary>新开档：地图生成完毕、玩家派系与初始关系均已就绪后调用。</summary>
        public override void StartedNewGame()
        {
            RunInitialSync();
        }

        /// <summary>
        /// 读档：每次进入存档都调用；内容一致则完全不写，陈旧则自动校正。
        /// 受设置项 <c>enableBackfillOnLoad</c> 控制（D4）：关闭后读档不做任何写入，
        /// 此时仍可靠新开档与运行中定时校正在下次变化时补齐。
        /// </summary>
        public override void LoadedGame()
        {
            if (!FactionInfoSettings.EnableBackfillOnLoad)
            {
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    FactionKnowledgeConfig.LOG_BACKFILL_ON_LOAD_DISABLED);
                return;
            }
            RunInitialSync();
        }

        /// <summary>
        /// 设置页「立即对当前存档重新注入」按钮的入口：对当前存档重跑一次注入与校正。
        /// 供玩家改完设置后立即看效果、无需重开档；与读档校正开关无关，但**仍受总开关约束**。
        /// 无存档或找不到本组件时静默返回（按钮在无存档时已置灰）。
        /// </summary>
        public static void ReinjectCurrentGame()
        {
            Game game = Current.Game;
            if (game == null)
            {
                return;
            }

            FactionKnowledgeComponent component = game.GetComponent<FactionKnowledgeComponent>();
            if (component != null)
            {
                component.RunInitialSync();
            }
        }

        /// <summary>
        /// 新开档与读档共用的首次同步：先导入随包预设库（FR-6 / D44），再派系、后异种人，最后补一条合计。
        /// 各路各自已有计数汇总，此处再给一行「总计」，便于一眼确认本次注入了多少条。
        /// 总开关关闭时整体短路：只回报一句结论，不产生任何写入。
        /// </summary>
        private void RunInitialSync()
        {
            if (!FactionInfoSettings.EnableInjection)
            {
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    FactionKnowledgeConfig.LOG_INJECTION_DISABLED);
                return;
            }

            // 玩家常识库（FR-23 / D72~D79）先于内置库：同键用户条目优先，
            // 内置库随后跳过的 retired 键也能看到用户库的淘汰记录。
            UserKnowledgeImporter.Run();

            // 预设库导入（FR-6 / D44）走在前：D43 的「定义原文让位」查重依赖社区条目已入库，
            // 否则本 mod 会先写全、随后社区条目才到，导致让位口径首次不生效。
            HashSet<string> retiredKeys = FactionInfoSettings.EnableUserKnowledge
                ? UserKnowledgeStore.RetiredKeysSnapshot
                : null;
            KnowledgeBaseImporter.Run(retiredKeys);

            int factionWritten = SyncFactionKnowledge(isPeriodic: false);
            int xenotypeWritten = SyncXenotypeKnowledge();
            KnowledgeLog.Summary(
                KnowledgeLogConfig.MODULE_INJECTION,
                string.Format(
                    FactionKnowledgeConfig.LOG_INJECTION_TOTAL, factionWritten, xenotypeWritten));
        }

        /// <summary>
        /// 每 tick 由引擎调用（<c>GameComponentUtility.GameComponentTick</c>），
        /// 此处自行节流到每 <see cref="FactionInfoSettings.RefreshIntervalTicks"/>
        /// （默认 1 游戏小时，可由设置页调整）执行一次内容校正。
        /// 关系质变、好感度累积变化、领袖更替、据点增减后，派系常识不会长期停留在开档快照。
        /// 总开关或「运行中定时校正」任一关闭时整体短路；
        /// 异种人条目**不参与**定时刷新：其内容几乎不变，读档补齐即可。
        /// </summary>
        public override void GameComponentTick()
        {
            if (!FactionInfoSettings.EnableInjection || !FactionInfoSettings.EnablePeriodicRefresh)
            {
                return;
            }
            if (!RimTalkMemoryBridge.IsLibraryAvailable || Find.TickManager == null)
            {
                return;
            }

            int interval = FactionInfoSettings.RefreshIntervalTicks;
            if (interval <= 0 || Find.TickManager.TicksGame % interval != 0)
            {
                return;
            }
            SyncFactionKnowledge(isPeriodic: true);
        }

        /// <summary>
        /// 同步全部有效派系常识（含我方派系）。
        /// 对每个派系：库内无条目 → 写入；内容一致 → 只校准基准；内容不同 → 判断下述三种情形。
        /// **质变**（指纹变化：普通派系看关系种类，我方派系看名 / 据点 / 飞船 / 殖民者数 / 奴隶数）立即重写；
        /// **仅好感度小幅波动**（差值未达阈值）直接不写；其余**非质变**改动要等到覆写冷却结束才重写。
        /// 新档、读档、定时轮询**共用这一套逻辑**，因此天然幂等，也不存在「新档必须先删后写」的特殊路径。
        /// 单个派系失败不中断整体（逐个 try/catch）。
        /// </summary>
        /// <param name="isPeriodic">为真表示这是定时轮询：无变化时保持静默，避免日志刷屏。</param>
        /// <returns>本次实际写入（含刷新）的条数，供调用方汇总合计。</returns>
        private int SyncFactionKnowledge(bool isPeriodic)
        {
            int written = 0;
            int skippedConsistent = 0;
            int skippedMinorGoodwill = 0;
            int skippedCooldown = 0;
            int skippedEmpty = 0;
            int skippedLocked = 0;

            List<Faction> targets = FactionKnowledgeBuilder.CollectTargets();

            // D21：同名派系（tag 主键相同）不消歧、只告警一次；键 = tag 主键，值 = 先登记的 defName。
            Dictionary<string, string> tagOwnerDefNames = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < targets.Count; i++)
            {
                Faction faction = targets[i];
                try
                {
                    // 定义原文让位（当前关闭）：仅在开关开启时查重——
                    // 键取 def 名（LabelCap），与社区条目首段标签同口径；我方派系固定不参与。
                    bool suppressDescription =
                        FactionKnowledgeConfig.ENABLE_DEF_DESCRIPTION_DEFERRAL
                        && !faction.IsPlayer
                        && RimTalkMemoryBridge.HasExternalEntryForTag(faction.def.LabelCap);

                    FactionKnowledgeEntry entry;
                    if (!FactionKnowledgeBuilder.TryBuild(faction, suppressDescription, out entry))
                    {
                        skippedEmpty++;
                        KnowledgeLog.Detail(
                            KnowledgeLogConfig.MODULE_INJECTION,
                            "忽略（无派系名）：" + faction.def.defName);
                        continue;
                    }

                    string content = entry.Content;
                    string qualitativeKey = entry.QualitativeKey;

                    // D21：同名派系只告警、不消歧（不阻塞写入）。
                    WarnDuplicateFactionTag(tagOwnerDefNames, faction, entry.PrimaryKey);

                    // 查库口径按派系种类分流：
                    // · 普通派系：主键 = 稳定的派系名（tag 第一段，已净化分隔符），与整串标签无关（尾段会随特征异种人变化）；
                    // · 我方派系：主键会变（派系改名 / 飞船改名都会重拼标签），改用内容里的固定句识别——
                    //   否则改名后按新名查不到旧条目，旧条目会残留成重复项、且提到旧名仍命中陈旧内容。
                    // 固定句与前缀都传**全语言变体**：切换游戏语言后，库内旧语言条目仍须被找回，否则会重复注入。
                    string existingContent;
                    List<string> managedIds = faction.IsPlayer
                        ? RimTalkMemoryBridge.FindManagedIdsByContent(
                            FactionKnowledgeConfig.PLAYER_IDENTITY_SUFFIX_VARIANTS,
                            FactionKnowledgeConfig.FACTION_CONTENT_PREFIX_VARIANTS,
                            out existingContent)
                        : RimTalkMemoryBridge.FindManagedIds(
                            entry.PrimaryKey, FactionKnowledgeConfig.FACTION_CONTENT_PREFIX_VARIANTS, out existingContent);

                    // ⚠ 玩家派系不能问「与自己的关系」：PlayerGoodwill → RelationWith(自己) 会先 Log.Error，
                    //   接着 GoodwillSituationManager.GetMaxGoodwill 对空关系 NRE。玩家派系本就不写好感度段，取 0 即可。
                    int currentGoodwill =
                        (!faction.IsPlayer && faction.HasGoodwill) ? faction.PlayerGoodwill : 0;
                    bool hasEntry = managedIds.Count > 0;

                    if (hasEntry && HasLockedEntry(managedIds))
                    {
                        // 命中锁定条目即对该派系整体跳过——不删不建、也不更新模板基准，
                        // 避免被读档校正 / 定时刷新覆盖；解锁后下次同步自然恢复自动校正。
                        skippedLocked++;
                        if (!isPeriodic)
                        {
                            KnowledgeLog.Detail(
                                KnowledgeLogConfig.MODULE_INJECTION,
                                "跳过（条目已锁定）：" + entry.Tag);
                        }
                        continue;
                    }

                    if (hasEntry &&
                        string.Equals(existingContent, content, StringComparison.Ordinal))
                    {
                        // 内容逐字一致：无需任何写入，只校准各项基准
                        lastWrittenGoodwill[faction.loadID] = currentGoodwill;
                        lastWriteTick[faction.loadID] = CurrentTick;
                        lastQualitativeKey[faction.loadID] = qualitativeKey;
                        skippedConsistent++;
                        continue;
                    }

                    if (hasEntry)
                    {
                        // 质变（指纹变化）不受冷却限制，立即重写；其余非质变改动才受冷却约束
                        bool qualitativeChanged = IsQualitativeChanged(faction, qualitativeKey);

                        // 差异仅来自好感度且未达阈值 → 直接不写（此判定独立于冷却）；
                        // 我方派系模板里没有好感度句，该判定不适用，直接跳过
                        if (!qualitativeChanged && !faction.IsPlayer &&
                            ShouldSkipMinorGoodwillChange(faction, existingContent, content, currentGoodwill))
                        {
                            skippedMinorGoodwill++;
                            continue;
                        }

                        if (!qualitativeChanged && !IsRewriteCooldownElapsed(faction))
                        {
                            skippedCooldown++;
                            // 我方派系的内容每小时都在变（财富、时长），若定时轮询也逐条输出，
                            // 这一行会每小时刷一次屏；故轮询期静默，只在首次同步（新档 / 读档）时说明原因。
                            if (!isPeriodic)
                            {
                                KnowledgeLog.Detail(
                                    KnowledgeLogConfig.MODULE_INJECTION,
                                    "跳过（非质变改动，覆写冷却中）：" + entry.Tag);
                            }
                            continue;
                        }
                    }

                    // 多条时整体清除，避免异常情况下残留（正常幂等只会有 1 条）
                    for (int j = 0; j < managedIds.Count; j++)
                    {
                        RimTalkMemoryBridge.Remove(managedIds[j]);
                    }

                    // 重要度分档（D43）：我方派系对标社区顶级档，其它派系对齐社区「派系本体」档
                    float importance = faction.IsPlayer
                        ? FactionInfoSettings.KnowledgeImportancePlayer
                        : FactionInfoSettings.KnowledgeImportanceOther;
                    // D70：自动注入条目关闭「允许提取」（内容较长，避免链式提取向上下文注入大段文本）
                    string id = RimTalkMemoryBridge.AddLore(
                        entry.Tag, content, importance,
                        canBeExtracted: FactionKnowledgeConfig.INJECTED_ENTRY_CAN_BE_EXTRACTED);
                    if (string.IsNullOrEmpty(id))
                    {
                        KnowledgeLog.Error(
                            KnowledgeLogConfig.MODULE_INJECTION,
                            "写入失败（上游未返回条目 id）：" + entry.Tag);
                        continue;
                    }

                    lastWrittenGoodwill[faction.loadID] = currentGoodwill;
                    lastWriteTick[faction.loadID] = CurrentTick;
                    lastQualitativeKey[faction.loadID] = qualitativeKey;
                    written++;
                    KnowledgeLog.Detail(
                        KnowledgeLogConfig.MODULE_INJECTION,
                        (hasEntry ? "已刷新：" : "已写入：") + content);
                }
                catch (Exception exception)
                {
                    KnowledgeLog.Error(
                        KnowledgeLogConfig.MODULE_INJECTION,
                        "处理派系失败：" + (faction != null ? faction.Name : "null"), exception);
                }
            }

            if (isPeriodic)
            {
                // 轮询常态就是「什么都没变」，只在真的重写时才说话
                if (written > 0)
                {
                    KnowledgeLog.Summary(
                        KnowledgeLogConfig.MODULE_INJECTION,
                        "派系常识已刷新 " + written + " 条（关系 / 好感度 / 领袖 / 据点 / 我方飞船等有变）。");
                }
                return written;
            }

            KnowledgeLog.Summary(
                KnowledgeLogConfig.MODULE_INJECTION,
                "派系常识：候选 " + targets.Count + " 个，" +
                "写入 " + written + " 条，" +
                "跳过 " + skippedConsistent + " 条（内容一致），" +
                "略过 " + skippedMinorGoodwill + " 条（仅好感度小幅波动），" +
                "略过 " + skippedCooldown + " 条（非质变改动，覆写冷却中），" +
                "跳过 " + skippedLocked + " 条（条目已锁定），" +
                "忽略 " + skippedEmpty + " 个（无派系名）。");
            return written;
        }

        /// <summary>
        /// id 列表中是否有任一条目被锁定。
        /// 派系同步可能查到多条 managed id（异常残留），任一锁定即整体跳过。
        /// </summary>
        /// <param name="ids">该派系在库内的 managed id 列表。</param>
        private bool HasLockedEntry(List<string> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (lockedEntryIds.Contains(ids[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>单条 id 当前是否被锁定（供 <see cref="RimTalkMemoryBridge.IsLocked"/> 查询）。</summary>
        /// <param name="id">条目 id。</param>
        public bool IsEntryLocked(string id)
        {
            return !string.IsNullOrEmpty(id) && lockedEntryIds.Contains(id);
        }

        /// <summary>
        /// 对**当前存档**设置条目的锁定状态（FR-21）：编辑对话框保存 / 解锁时调用。
        /// 无存档或找不到本组件时静默返回。
        /// </summary>
        /// <param name="id">条目 id。</param>
        /// <param name="locked">为真加入锁定集合；为假移除。</param>
        public static void SetEntryLocked(string id, bool locked)
        {
            Game game = Current.Game;
            if (game == null || string.IsNullOrEmpty(id))
            {
                return;
            }

            FactionKnowledgeComponent component = game.GetComponent<FactionKnowledgeComponent>();
            if (component == null)
            {
                return;
            }

            if (locked)
            {
                component.lockedEntryIds.Add(id);
            }
            else
            {
                component.lockedEntryIds.Remove(id);
            }
        }

        /// <summary>
        /// 批量剔除锁定记录：条目被删除后调用（D54 / D55），删除即放弃锁定，防止集合残留空 id。
        /// </summary>
        /// <param name="ids">本次删除的条目 id 集合。</param>
        public static void RemoveLocks(IEnumerable<string> ids)
        {
            Game game = Current.Game;
            if (game == null || ids == null)
            {
                return;
            }

            FactionKnowledgeComponent component = game.GetComponent<FactionKnowledgeComponent>();
            if (component == null)
            {
                return;
            }

            foreach (string id in ids)
            {
                if (!string.IsNullOrEmpty(id))
                {
                    component.lockedEntryIds.Remove(id);
                }
            }
        }

        /// <summary>
        /// D21：登记 tag 主键的归属。若同一主键已被**另一个**派系占用（同名派系），
        /// 经 <see cref="KnowledgeLog.WarnOnce"/> 输出一次中文告警（带两个 <c>defName</c>）；
        /// 两条都照常写入、不消歧、不阻塞。
        /// </summary>
        /// <param name="tagOwnerDefNames">本次同步内「tag 主键 → defName」登记表。</param>
        /// <param name="faction">当前派系。</param>
        /// <param name="primaryKey">当前条目的 tag 主键（派系名）。</param>
        private static void WarnDuplicateFactionTag(
            Dictionary<string, string> tagOwnerDefNames, Faction faction, string primaryKey)
        {
            if (string.IsNullOrEmpty(primaryKey))
            {
                return;
            }

            string defName = faction.def != null ? faction.def.defName : faction.Name;
            string previousDefName;
            if (!tagOwnerDefNames.TryGetValue(primaryKey, out previousDefName))
            {
                tagOwnerDefNames[primaryKey] = defName;
                return;
            }

            if (!string.Equals(previousDefName, defName, StringComparison.Ordinal))
            {
                KnowledgeLog.WarnOnce(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    FactionKnowledgeConfig.LOG_KEY_DUPLICATE_FACTION_TAG,
                    string.Format(
                        FactionKnowledgeConfig.WARN_DUPLICATE_FACTION_TAG, previousDefName, defName));

                // 原版「古代人」固定生成 Ancients / AncientsHostile 这对同名派系（派系名相同、defName 不同），
                // 属原版预期行为；单独吐一句槽，省得玩家把这条重复当成 bug。
                // 用独立 key：WarnOnce 按 key 只放行一次，若被其它同名派系先占掉名额，这句就再也没机会出现。
                if (IsVanillaAncientsPair(previousDefName, defName))
                {
                    KnowledgeLog.WarnOnce(
                        KnowledgeLogConfig.MODULE_INJECTION,
                        FactionKnowledgeConfig.LOG_KEY_ANCIENTS_NAMESAKE_BANTER,
                        FactionKnowledgeConfig.WARN_ANCIENTS_NAMESAKE_BANTER);
                }
            }
        }

        /// <summary>
        /// 该对 <c>defName</c>（顺序无关）是否为原版「中立古代人 / 敌对古代人」这对同名派系。
        /// </summary>
        /// <param name="firstDefName">先遇到的派系 defName。</param>
        /// <param name="secondDefName">后遇到的派系 defName。</param>
        private static bool IsVanillaAncientsPair(string firstDefName, string secondDefName)
        {
            if (string.Equals(
                    firstDefName, FactionKnowledgeConfig.FACTION_DEFNAME_ANCIENTS, StringComparison.Ordinal)
                && string.Equals(
                    secondDefName, FactionKnowledgeConfig.FACTION_DEFNAME_ANCIENTS_HOSTILE, StringComparison.Ordinal))
            {
                return true;
            }

            return string.Equals(
                       firstDefName, FactionKnowledgeConfig.FACTION_DEFNAME_ANCIENTS_HOSTILE, StringComparison.Ordinal)
                   && string.Equals(
                       secondDefName, FactionKnowledgeConfig.FACTION_DEFNAME_ANCIENTS, StringComparison.Ordinal);
        }

        /// <summary>
        /// 判断「内容差异是否只源于好感度的小幅波动」，是则本次可以不重写。
        /// </summary>
        /// <remarks>
        /// 判定手法：把库内内容里的「上次写入的好感度句」整句替换为「当前好感度句」——
        /// 因为该句模板固定且数值唯一，替换是安全的。替换后若与新建内容逐字相同，
        /// 说明关系、领袖、据点、成员等**其它各段都没变**，差异只来自好感度数值；
        /// 此时再要求差值达到阈值才重写。
        /// 任何一处不成立（无基准 / 关系句结构变化 / 其它段变化）都返回 <c>false</c>，即照常重写。
        /// </remarks>
        private bool ShouldSkipMinorGoodwillChange(
            Faction faction, string existingContent, string newContent, int currentGoodwill)
        {
            // 关系句 / 好感度句本身的出现与否变了 → 结构性变化，必须重写
            if (!faction.HasGoodwill)
            {
                return false;
            }

            int lastGoodwill;
            if (!lastWrittenGoodwill.TryGetValue(faction.loadID, out lastGoodwill))
            {
                // 无基准（首次校正或刚读档）→ 保守重写，宁可多写一次也不留陈旧内容
                return false;
            }

            string oldSentence = string.Format(FactionKnowledgeConfig.FACTION_SEG_GOODWILL, lastGoodwill);
            string newSentence = string.Format(FactionKnowledgeConfig.FACTION_SEG_GOODWILL, currentGoodwill);
            string normalizedExisting = existingContent.Replace(oldSentence, newSentence);
            if (!string.Equals(normalizedExisting, newContent, StringComparison.Ordinal))
            {
                // 除好感度外还有别的段变了 → 必须重写
                return false;
            }

            int delta = currentGoodwill - lastGoodwill;
            if (delta < 0)
            {
                delta = -delta;
            }
            return delta < FactionInfoSettings.GoodwillRefreshThreshold;
        }

        /// <summary>当前游戏 tick；<c>TickManager</c> 不可用时返回 0。</summary>
        private static int CurrentTick
        {
            get { return Find.TickManager != null ? Find.TickManager.TicksGame : 0; }
        }

        /// <summary>
        /// 该派系的质变指纹相对**上次写入**是否发生了变化——即「质变」。
        /// 质变意味着内容里的核心事实被推翻，必须立刻改写，因此**不受**覆写冷却约束。
        /// </summary>
        /// <remarks>无基准（首次校正或刚读档）时返回 <c>true</c>：既然内容已经不一致，就立即校正一次。</remarks>
        private bool IsQualitativeChanged(Faction faction, string qualitativeKey)
        {
            string lastKey;
            if (!lastQualitativeKey.TryGetValue(faction.loadID, out lastKey))
            {
                return true;
            }
            return !string.Equals(lastKey, qualitativeKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// 非质变覆写的冷却是否已结束。
        /// 冷却时长取 <see cref="KnowledgeDebug.CurrentRewriteCooldownTicks"/>：常态 3 天，调试「快速刷新」开启时 1 小时。
        /// </summary>
        /// <remarks>无记录（首次校正或刚读档）时返回 <c>true</c>：允许立即校正一次陈旧内容。</remarks>
        private bool IsRewriteCooldownElapsed(Faction faction)
        {
            int lastTick;
            if (!lastWriteTick.TryGetValue(faction.loadID, out lastTick))
            {
                return true;
            }
            return CurrentTick - lastTick >= KnowledgeDebug.CurrentRewriteCooldownTicks;
        }

        /// <summary>
        /// 同步异种人常识：条目缺失则写入；已存在但内容不同（模板升级 / 出没派系变化）则重写；
        /// 条目已锁定时跳过。不做定时刷新——本方法仅在开档与读档时执行一次。
        /// 未启用 Biotech DLC 时整体跳过且不报错；
        /// 与派系同步互相独立：本方法自带外层 try/catch，自身失败不影响已完成的派系注入。
        /// </summary>
        /// <returns>本次实际写入的条数（未启用 Biotech 时为 0），供调用方汇总合计。</returns>
        private int SyncXenotypeKnowledge()
        {
            if (!FactionInfoSettings.IncludeXenotypes)
            {
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    FactionKnowledgeConfig.LOG_XENOTYPE_INJECTION_DISABLED);
                return 0;
            }

            if (!ModsConfig.BiotechActive)
            {
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    "异种人常识：未启用 Biotech DLC，本次跳过。");
                return 0;
            }

            int candidates = 0;
            int written = 0;
            int skippedExisting = 0;
            int skippedLocked = 0;
            int skippedEmpty = 0;

            try
            {
                // 先建反向索引，再取条目集合：索引只统计显式声明的派系-异种人关系
                List<Faction> targets = FactionKnowledgeBuilder.CollectTargets();
                Dictionary<XenotypeDef, List<string>> factionNamesByXenotype =
                    BuildXenotypeFactionIndex(targets);
                // 异种人 → 非人类种族（供体型段）：无法唯一确定时该项缺席，整段跳过
                Dictionary<XenotypeDef, ThingDef> raceByXenotype =
                    XenotypeKnowledgeBuilder.BuildXenotypeRaceIndex(targets);
                List<XenotypeDef> xenotypes =
                    XenotypeKnowledgeBuilder.CollectEntryXenotypesFromAll(targets);
                candidates = xenotypes.Count;

                for (int i = 0; i < xenotypes.Count; i++)
                {
                    XenotypeDef xenotype = xenotypes[i];
                    try
                    {
                        List<string> factionNames;
                        if (!factionNamesByXenotype.TryGetValue(xenotype, out factionNames))
                        {
                            factionNames = new List<string>();
                        }

                        ThingDef race;
                        if (!raceByXenotype.TryGetValue(xenotype, out race))
                        {
                            race = null;
                        }

                        // 定义原文让位（D43②，D57 起关闭）：仅在开关开启时查重，键取异种人 LabelCap
                        bool suppressDescription =
                            FactionKnowledgeConfig.ENABLE_DEF_DESCRIPTION_DEFERRAL
                            && RimTalkMemoryBridge.HasExternalEntryForTag(xenotype.LabelCap);

                        // 总览附加配置（D80 / FR-9.4）：按 defName 查独立配置；无配置则保持原样
                        XenotypeOverview overview = null;
                        if (xenotype != null)
                        {
                            XenotypeOverviewStore.TryGet(xenotype.defName, out overview);
                        }

                        string tag;
                        string content;
                        if (!XenotypeKnowledgeBuilder.TryBuild(
                            xenotype, race, factionNames, suppressDescription, overview, out tag, out content))
                        {
                            skippedEmpty++;
                            KnowledgeLog.Detail(
                                KnowledgeLogConfig.MODULE_INJECTION,
                                "忽略（无名称）：" + (xenotype != null ? xenotype.defName : "null"));
                            continue;
                        }

                        // 前缀传全语言变体：切换游戏语言后，旧语言注入的异种人条目仍须被识别。
                        // 主键固定取 LabelCap（tag 第一段）：总览配置追加 extraTags 后 tag 变为
                        // 「绮罗种,绮罗」仍能被找回，旧「绮罗种」条目也会被识别并重写（D80）。
                        string existingContent;
                        List<string> managedIds = RimTalkMemoryBridge.FindManagedIds(
                            xenotype.LabelCap, FactionKnowledgeConfig.XENOTYPE_CONTENT_PREFIX_VARIANTS, out existingContent);

                        // 锁定条目交给玩家手动维护，不刷新也不重写
                        if (managedIds.Count > 0 && HasLockedEntry(managedIds))
                        {
                            skippedLocked++;
                            KnowledgeLog.Detail(
                                KnowledgeLogConfig.MODULE_INJECTION,
                                "跳过（条目已锁定）：" + tag);
                            continue;
                        }

                        if (managedIds.Count > 0 &&
                            string.Equals(existingContent, content, StringComparison.Ordinal))
                        {
                            skippedExisting++;
                            KnowledgeLog.Detail(
                                KnowledgeLogConfig.MODULE_INJECTION,
                                "跳过（已存在）：" + tag);
                            continue;
                        }

                        // 内容有变（如模板升级 / 出没派系变化）或条目缺失：先整体清除再重写，避免残留多条
                        for (int j = 0; j < managedIds.Count; j++)
                        {
                            RimTalkMemoryBridge.Remove(managedIds[j]);
                        }

                        // 重要度（D81 / D83）：异种人条目走设置项（默认 0.90），无论是否挂载总览附加配置均生效
                        string id = RimTalkMemoryBridge.AddLore(
                            tag, content, FactionInfoSettings.KnowledgeImportanceXenotype,
                            canBeExtracted: FactionKnowledgeConfig.INJECTED_ENTRY_CAN_BE_EXTRACTED);
                        if (string.IsNullOrEmpty(id))
                        {
                            KnowledgeLog.Error(
                                KnowledgeLogConfig.MODULE_INJECTION,
                                "写入失败（上游未返回条目 id）：" + tag);
                            continue;
                        }

                        written++;
                        KnowledgeLog.Detail(
                            KnowledgeLogConfig.MODULE_INJECTION,
                            (managedIds.Count > 0 ? "已刷新：" : "已写入：") + content);
                    }
                    catch (Exception exception)
                    {
                        KnowledgeLog.Error(
                            KnowledgeLogConfig.MODULE_INJECTION,
                            "处理异种人失败：" + (xenotype != null ? xenotype.defName : "null"), exception);
                    }
                }
            }
            catch (Exception exception)
            {
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    "异种人常识注入整体失败（派系常识不受影响）。", exception);
            }

            KnowledgeLog.Summary(
                KnowledgeLogConfig.MODULE_INJECTION,
                "异种人常识：候选 " + candidates + " 个，" +
                "写入 " + written + " 条（含刷新），" +
                "跳过 " + skippedExisting + " 条（内容一致），" +
                "跳过 " + skippedLocked + " 条（条目已锁定），" +
                "忽略 " + skippedEmpty + " 个。");
            return written;
        }

        /// <summary>
        /// 建立「异种人 → 出没派系名」反向索引。
        /// 只统计**显式声明**的关系（<c>FactionDef.xenotypeSet</c> ∪ 主理念 <c>memes[].xenotypeSet</c>
        /// ∪ 兵种级 <c>PawnKindDef.xenotypeSet</c>），**不含基础异种人补差**：
        /// 否则每个派系都会把智人种列进去，列表噪声极大。
        /// </summary>
        private static Dictionary<XenotypeDef, List<string>> BuildXenotypeFactionIndex(List<Faction> factions)
        {
            Dictionary<XenotypeDef, List<string>> index = new Dictionary<XenotypeDef, List<string>>();
            if (factions == null)
            {
                return index;
            }

            for (int i = 0; i < factions.Count; i++)
            {
                Faction faction = factions[i];
                if (faction == null)
                {
                    continue;
                }
                string name = faction.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                List<XenotypeDef> xenotypes = XenotypeKnowledgeBuilder.CollectExplicitXenotypes(faction);
                for (int j = 0; j < xenotypes.Count; j++)
                {
                    XenotypeDef xenotype = xenotypes[j];
                    List<string> names;
                    if (!index.TryGetValue(xenotype, out names))
                    {
                        names = new List<string>();
                        index[xenotype] = names;
                    }
                    if (!names.Contains(name))
                    {
                        names.Add(name);
                    }
                }
            }
            return index;
        }
    }
}
