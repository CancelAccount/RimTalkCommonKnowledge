using System;
using System.Collections.Generic;
using System.Text;
using Verse;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 玩家常识库与当前存档的同步器（FR-23 / D72~D79）。
    ///
    /// 只在新档 <c>StartedNewGame</c> 与读档 <c>LoadedGame</c> 执行一次，且**先于**
    /// <see cref="KnowledgeBaseImporter"/>：
    /// ① 清理 retired 键对应的旧条目；
    /// ② 导入库内缺失的用户库条目；
    /// ③ 同步已存在条目的重要度 / 匹配模式 / 启用态 / 两个扩展位；
    /// ④ 首次升级时把当前存档「玩家自建」条目一次性写入用户库。
    ///
    /// 用户库不做 <c>packageId</c> / DLC 门槛（D79），因此这里不读取
    /// <c>模组溯源映射.tsv</c>，也不调用任何 mod 启用判定。
    /// </summary>
    public static class UserKnowledgeImporter
    {
        /// <summary>
        /// 执行一次用户库同步。
        /// </summary>
        /// <returns>本次从用户库导入的条数（供调用方汇总）。</returns>
        public static int Run()
        {
            if (!FactionInfoSettings.EnableUserKnowledge)
            {
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    FactionKnowledgeConfig.LOG_USER_KNOWLEDGE_DISABLED);
                return 0;
            }
            if (!RimTalkMemoryBridge.IsLibraryAvailable)
            {
                return 0;
            }

            try
            {
                UserKnowledgeStore.EnsureLoaded();

                // 首次升级：先把当前存档里已有的玩家自建条目录入用户库。
                if (!FactionInfoSettings.UserKnowledgeBootstrapped)
                {
                    ImportCurrentPlayerEntries(false);
                }

                int removed = RemoveRetiredEntries();
                int imported = ImportMissingEntries();
                int updated;
                int skipped;
                SyncExistingEntries(out updated, out skipped);

                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    string.Format(
                        FactionKnowledgeConfig.LOG_USER_KNOWLEDGE_SUMMARY,
                        UserKnowledgeStore.Entries.Count,
                        imported,
                        updated,
                        removed,
                        skipped));
                return imported;
            }
            catch (Exception exception)
            {
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "玩家常识库同步整体失败（内置库与派系注入不受影响）。",
                    exception);
                return 0;
            }
        }

        /// <summary>
        /// 把当前存档里「非本 mod、非预设库」的条目一次性写入用户库。
        /// 供首次升级自动迁移与设置页手工同步共用。
        /// </summary>
        /// <param name="force">为真时忽略「已完成迁移」标记，手工按钮使用。</param>
        /// <returns>本次写入的条数。</returns>
        public static int ImportCurrentPlayerEntries(bool force)
        {
            if (!FactionInfoSettings.EnableUserKnowledge
                || !RimTalkMemoryBridge.IsLibraryAvailable
                || !UserKnowledgeStore.WriteEnabled)
            {
                return 0;
            }
            if (!force && FactionInfoSettings.UserKnowledgeBootstrapped)
            {
                return 0;
            }

            KnowledgeSourceIndex.EnsureBuilt();
            if (KnowledgeSourceIndex.Blocks.Count == 0)
            {
                // 来源索引不可用时无法区分预设库与玩家自建，跳过本次，避免把内置库误迁进用户库。
                KnowledgeLog.Detail(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "来源索引不可用，跳过玩家自建条目迁移。");
                return 0;
            }

            HashSet<string> retired = UserKnowledgeStore.RetiredKeysSnapshot;
            List<KnowledgeEntrySnapshot> all = RimTalkMemoryBridge.GetAllSnapshots();
            int written = 0;

            for (int i = 0; i < all.Count; i++)
            {
                KnowledgeEntrySnapshot snapshot = all[i];
                if (snapshot == null || string.IsNullOrEmpty(snapshot.Tag))
                {
                    continue;
                }
                if (RimTalkMemoryBridge.StartsWithAny(
                        snapshot.Content, FactionKnowledgeConfig.FACTION_CONTENT_PREFIX_VARIANTS)
                    || RimTalkMemoryBridge.StartsWithAny(
                        snapshot.Content, FactionKnowledgeConfig.XENOTYPE_CONTENT_PREFIX_VARIANTS))
                {
                    continue;
                }

                string block;
                string mod;
                if (KnowledgeSourceIndex.TryGetSource(snapshot.Tag, snapshot.Content, out block, out mod))
                {
                    continue;
                }

                string key = RimTalkMemoryBridge.MakeTagContentKey(snapshot.Tag, snapshot.Content);
                if (retired.Contains(key) || UserKnowledgeStore.ContainsKey(key))
                {
                    continue;
                }

                if (UserKnowledgeStore.UpsertFromSnapshot(snapshot, false))
                {
                    written++;
                }
            }

            if (written > 0 && UserKnowledgeStore.SavePending())
            {
                FactionInfoSettings.UserKnowledgeBootstrapped = true;
                KnowledgeLog.Summary(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    string.Format(FactionKnowledgeConfig.LOG_USER_KNOWLEDGE_BOOTSTRAP, written));

                // 自动迁移没有交互确认，额外给一条告警，提醒可能误迁其他 mod 的自动生成条目。
                if (!force)
                {
                    KnowledgeLog.WarnOnce(
                        KnowledgeLogConfig.MODULE_USER_LIBRARY,
                        FactionKnowledgeConfig.LOG_KEY_USER_KNOWLEDGE_MIGRATION_RISK,
                        string.Format(
                            FactionKnowledgeConfig.WARN_USER_KNOWLEDGE_MIGRATION_RISK, written));
                }
            }
            return written;
        }

        /// <summary>按 retired 键清理库内旧版本；返回实际删除条数。</summary>
        private static int RemoveRetiredEntries()
        {
            HashSet<string> retired = UserKnowledgeStore.RetiredKeysSnapshot;
            return RimTalkMemoryBridge.RemoveByKeys(retired);
        }

        /// <summary>把用户库中库内缺失的条目一次性导入；返回上游实际写入条数。</summary>
        private static int ImportMissingEntries()
        {
            HashSet<string> existingKeys = RimTalkMemoryBridge.GetExistingTagContentKeys();
            List<UserKnowledgeStore.UserKnowledgeEntry> missing =
                new List<UserKnowledgeStore.UserKnowledgeEntry>();

            IReadOnlyList<UserKnowledgeStore.UserKnowledgeEntry> entries = UserKnowledgeStore.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                UserKnowledgeStore.UserKnowledgeEntry entry = entries[i];
                if (!existingKeys.Contains(entry.Key))
                {
                    missing.Add(entry);
                }
            }

            if (missing.Count == 0)
            {
                return 0;
            }

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < missing.Count; i++)
            {
                AppendLine(builder, missing[i].RawLine);
            }

            int imported = RimTalkMemoryBridge.ImportKnowledgeText(builder.ToString());

            // 上游导入默认启用；第 6 段为停用的条目在导入后补设。
            for (int i = 0; i < missing.Count; i++)
            {
                UserKnowledgeStore.UserKnowledgeEntry entry = missing[i];
                if (entry.IsEnabled)
                {
                    continue;
                }
                string id = RimTalkMemoryBridge.FindIdByKey(entry.Tag, entry.Content);
                if (!string.IsNullOrEmpty(id))
                {
                    RimTalkMemoryBridge.SetEnabled(id, false);
                }
            }
            return imported;
        }

        /// <summary>追加一行到导入负载（行间以 LF 分隔）。</summary>
        private static void AppendLine(StringBuilder builder, string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }
            builder.Append(line);
        }

        /// <summary>
        /// 同步已存在条目的元数据：重要度 / 匹配模式 / 启用态 / 允许提取 / 允许匹配。
        /// 标签与正文一致，故不重写正文、不失效标签缓存；锁定条目跳过（D55）。
        /// </summary>
        /// <param name="updated">输出：实际更新的条目数。</param>
        /// <param name="skipped">输出：锁定或找不到条目的条数。</param>
        private static void SyncExistingEntries(out int updated, out int skipped)
        {
            updated = 0;
            skipped = 0;

            Dictionary<string, List<KnowledgeEntrySnapshot>> byKey =
                new Dictionary<string, List<KnowledgeEntrySnapshot>>(StringComparer.Ordinal);
            List<KnowledgeEntrySnapshot> all = RimTalkMemoryBridge.GetAllSnapshots();
            for (int i = 0; i < all.Count; i++)
            {
                KnowledgeEntrySnapshot snapshot = all[i];
                if (snapshot == null || string.IsNullOrEmpty(snapshot.Id))
                {
                    continue;
                }
                string key = RimTalkMemoryBridge.MakeTagContentKey(snapshot.Tag, snapshot.Content);
                List<KnowledgeEntrySnapshot> bucket;
                if (!byKey.TryGetValue(key, out bucket))
                {
                    bucket = new List<KnowledgeEntrySnapshot>();
                    byKey[key] = bucket;
                }
                bucket.Add(snapshot);
            }

            IReadOnlyList<UserKnowledgeStore.UserKnowledgeEntry> entries = UserKnowledgeStore.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                UserKnowledgeStore.UserKnowledgeEntry entry = entries[i];
                List<KnowledgeEntrySnapshot> bucket;
                if (!byKey.TryGetValue(entry.Key, out bucket))
                {
                    skipped++;
                    continue;
                }

                for (int j = 0; j < bucket.Count; j++)
                {
                    KnowledgeEntrySnapshot snapshot = bucket[j];
                    if (RimTalkMemoryBridge.IsLocked(snapshot.Id))
                    {
                        skipped++;
                        continue;
                    }
                    if (!HasMetaDifference(snapshot, entry))
                    {
                        continue;
                    }

                    if (RimTalkMemoryBridge.UpdateMeta(
                        snapshot.Id,
                        entry.Importance,
                        entry.MatchMode,
                        entry.IsEnabled,
                        entry.CanBeExtracted,
                        entry.CanBeMatched))
                    {
                        updated++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
            }
        }

        /// <summary>快照与用户库条目是否存在元数据差异。</summary>
        private static bool HasMetaDifference(
            KnowledgeEntrySnapshot snapshot, UserKnowledgeStore.UserKnowledgeEntry entry)
        {
            if (snapshot.IsEnabled != entry.IsEnabled
                || snapshot.CanBeExtracted != entry.CanBeExtracted
                || snapshot.CanBeMatched != entry.CanBeMatched)
            {
                return true;
            }

            float delta = snapshot.Importance - entry.Importance;
            if (delta < 0f)
            {
                delta = -delta;
            }
            if (delta > 0.001f)
            {
                return true;
            }

            string snapshotMode = snapshot.MatchMode;
            string entryMode = entry.MatchMode;
            return !string.Equals(
                snapshotMode ?? FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_MATCH_MODE,
                entryMode ?? FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_MATCH_MODE,
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
