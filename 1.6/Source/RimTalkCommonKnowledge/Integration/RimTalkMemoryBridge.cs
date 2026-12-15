using System;
using System.Collections.Generic;
using System.Text;
using RimTalk.Memory;
using Verse;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 上游 RimTalk-Expand Memory 常识库的唯一桥接层。
    /// 本工程内只有此文件 <c>using RimTalk.Memory</c>，其余代码不感知上游类型，
    /// 便于日后上游改签名或改用反射时只改这一处。
    /// </summary>
    public static class RimTalkMemoryBridge
    {
        /// <summary>
        /// 上游常识库当前是否可用。
        /// 必须为真才可写入：<c>Current.Game == null</c> 时上游 <c>MemoryManager.GetCommonKnowledge()</c>
        /// 会返回一个**游离的空库**（不是 null），写进去的内容会静默丢失。
        /// </summary>
        public static bool IsLibraryAvailable
        {
            get { return Current.Game != null; }
        }

        /// <summary>
        /// 写入一条「世界观」类常识，并显式开启「可提取 / 可匹配」两个扩展开关。
        /// </summary>
        /// <param name="tag">触发标签。多个触发词用 <c>FactionKnowledgeConfig.TAG_SEPARATOR</c> 并列。</param>
        /// <param name="content">注入内容，**必须为单行**（换行会破坏上游导入导出格式）。</param>
        /// <param name="importance">重要度，0~1。</param>
        /// <param name="isEnabled">是否启用，默认 <c>true</c>；新增条目时允许直接建为停用（D53）。</param>
        /// <param name="canBeExtracted">是否允许提取，默认 <c>true</c>（编辑页可改）。</param>
        /// <param name="canBeMatched">是否允许匹配，默认 <c>true</c>（编辑页可改）。</param>
        /// <returns>成功返回条目 id；失败返回 null（上游内部已 catch 并 <c>Log.Error</c>）。</returns>
        /// <remarks>
        /// 用 <c>AddKnowledgeEx</c> 而非 <c>AddKnowledge</c>：后者完全不动两个扩展开关，
        /// 而它们在 <c>ExtendedKnowledgeEntry</c> 侧表里新建时的默认值是 **false**
        /// —— 即 <c>AddKnowledge</c> 写出的条目既不提供链式线索、也不能被链式命中。
        /// 默认参数为两者都放开（玩家自建条目口径）；自动注入的派系 / 异种人条目
        /// 由调用点传 <c>FactionKnowledgeConfig.INJECTED_ENTRY_CAN_BE_EXTRACTED</c>。
        /// </remarks>
        public static string AddLore(
            string tag, string content, float importance, bool isEnabled = true,
            bool canBeExtracted = true, bool canBeMatched = true)
        {
            string id = CommonKnowledgeAPI.AddKnowledgeEx(
                tag,
                content,
                importance,
                KeywordMatchMode.Any,
                FactionKnowledgeConfig.TARGET_PAWN_ALL,
                canBeExtracted,
                canBeMatched);
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            // AddKnowledgeEx 同样不设置分类；按设置补设为「世界观」以让 UI 正确归类。
            // 关闭该设置则不写分类，退化为上游按 tag 自动猜分类（实测会落到「其它」，见证据 ⑦）。
            if (FactionInfoSettings.CategoryAlwaysLore)
            {
                CommonKnowledgeEntry entry = CommonKnowledgeAPI.FindKnowledgeById(id);
                if (entry != null)
                {
                    entry.category = KnowledgeEntryCategory.Lore;
                }
            }

            // 上游新增无启用态参数，显式停用时补设。
            if (!isEnabled)
            {
                CommonKnowledgeAPI.SetKnowledgeEnabled(id, false);
            }
            return id;
        }

        /// <summary>
        /// 找出「本 mod 管理的」条目 id：要求条目 tag 的**第一段**与 <paramref name="primaryTag"/> 全等，
        /// 且内容以 <paramref name="contentPrefixes"/> 中**任一语言变体**开头。
        /// </summary>
        /// <remarks>
        /// 两处都必须这么判：
        /// ① 上游 <c>FindKnowledge</c> 是 **tag 子串**匹配，查「帝国」会连带命中「新帝国」，
        ///    不再做一次全等判会误删/误判他人条目；
        /// ② 本 mod 会把特征异种人名追加到 tag 尾段，tag 会随派系成员构成变化，
        ///    因此只能用**稳定的第一段（派系名）**作主键，不能用整串 tag 比对。
        /// 内容前缀传**变体数组**而非单值：玩家切换游戏语言后，库内旧语言条目仍需被识别，
        /// 否则会被当作缺失而重复注入。
        /// </remarks>
        public static List<string> FindManagedIds(string primaryTag, string[] contentPrefixes)
        {
            string ignoredContent;
            return FindManagedIds(primaryTag, contentPrefixes, out ignoredContent);
        }

        /// <summary>
        /// 找出「本 mod 管理的」条目 id，并同时给出**第一条**的内容。
        /// 定时刷新需要先用内容做比对，再用 id 列表整体清除（防止异常情况下残留多条）。
        /// </summary>
        /// <param name="primaryTag">主键：派系名（tag 第一段）。</param>
        /// <param name="contentPrefixes">内容前缀的全部语言变体，用于区分本 mod 的派系条目与异种人条目。</param>
        /// <param name="firstContent">输出：第一条条目的内容；无条目时为 <c>null</c>。</param>
        public static List<string> FindManagedIds(string primaryTag, string[] contentPrefixes, out string firstContent)
        {
            firstContent = null;

            List<CommonKnowledgeEntry> entries = FindManagedEntries(primaryTag, contentPrefixes);
            List<string> result = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                result.Add(entries[i].id);
            }

            if (entries.Count > 0)
            {
                firstContent = entries[0].content;
            }
            return result;
        }

        /// <summary>
        /// 本 mod 管理的条目对象集合。
        /// **上游类型只在本类内部流转**，不通过公开签名外泄。
        /// </summary>
        private static List<CommonKnowledgeEntry> FindManagedEntries(string primaryTag, string[] contentPrefixes)
        {
            List<CommonKnowledgeEntry> result = new List<CommonKnowledgeEntry>();
            if (string.IsNullOrEmpty(primaryTag))
            {
                return result;
            }

            List<CommonKnowledgeEntry> found = CommonKnowledgeAPI.FindKnowledge(primaryTag);
            if (found == null)
            {
                return result;
            }

            for (int i = 0; i < found.Count; i++)
            {
                CommonKnowledgeEntry entry = found[i];
                if (entry == null || string.IsNullOrEmpty(entry.content))
                {
                    continue;
                }

                // 借上游自己的切分逻辑（带缓存的 public 方法），保持分隔符口径一致
                List<string> entryTags = entry.GetTags();
                if (entryTags == null || entryTags.Count == 0)
                {
                    continue;
                }

                if (string.Equals(entryTags[0], primaryTag, StringComparison.Ordinal) &&
                    StartsWithAny(entry.content, contentPrefixes))
                {
                    result.Add(entry);
                }
            }
            return result;
        }

        /// <summary>
        /// 按**内容里的固定句**找出本 mod 管理的条目 id，并给出**第一条**的内容。
        /// 专供「名字会变」的条目（我方派系）：派系改名或飞船改名后 tag 已变，
        /// 用主键查库会找不到旧条目、导致旧条目残留成重复项；而内容里的固定句与名字无关，
        /// 故改用它识别——旧条目无论当时叫什么名字都能被找回并删除。
        /// </summary>
        /// <param name="contentMarkers">
        /// 内容固定句的全部语言变体：玩家切换游戏语言后，库内旧语言条目仍须能被找回，
        /// 故对每个变体各做一次子串查找并合并结果（按 id 去重）。
        /// </param>
        /// <param name="contentPrefixes">内容前缀的全部语言变体，用于限定是本 mod 的哪一类条目。</param>
        /// <param name="firstContent">输出：第一条条目的内容；无条目时为 <c>null</c>。</param>
        public static List<string> FindManagedIdsByContent(
            string[] contentMarkers, string[] contentPrefixes, out string firstContent)
        {
            firstContent = null;
            List<string> result = new List<string>();
            if (contentMarkers == null || contentMarkers.Length == 0)
            {
                return result;
            }

            // 上游这是**子串**匹配，故必须再用内容前缀限定一次，避免误伤他人条目；
            // 每个语言变体各查一次，合并同一批 id（HashSet 去重，防止同一内容同时命中多个变体）。
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int v = 0; v < contentMarkers.Length; v++)
            {
                string marker = contentMarkers[v];
                if (string.IsNullOrEmpty(marker))
                {
                    continue;
                }

                List<CommonKnowledgeEntry> found = CommonKnowledgeAPI.FindKnowledgeByContent(marker);
                if (found == null)
                {
                    continue;
                }

                for (int i = 0; i < found.Count; i++)
                {
                    CommonKnowledgeEntry entry = found[i];
                    if (entry == null || string.IsNullOrEmpty(entry.id) || string.IsNullOrEmpty(entry.content))
                    {
                        continue;
                    }
                    if (!StartsWithAny(entry.content, contentPrefixes))
                    {
                        continue;
                    }
                    if (!seen.Add(entry.id))
                    {
                        continue;
                    }

                    result.Add(entry.id);
                    if (firstContent == null)
                    {
                        firstContent = entry.content;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 上游常识库里是否存在**非本 mod 注入**的、以 <paramref name="defLabel"/> 为**首段标签**的条目
        /// ——即「社区常识库是否已覆盖该 Def」。
        /// 必须排除本 mod 自己的条目：隐藏派系的实例名与 <c>def.LabelCap</c> 同字，
        /// 本 mod 自己写下的条目会以同一标签命中，若不过滤会误判为「社区已覆盖」，
        /// 导致内容在「含 / 不含定义原文」之间来回抖动，目前社区库文本取自def，因此本开关设false。
        /// </para>
        /// </remarks>
        public static bool HasExternalEntryForTag(string defLabel)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(defLabel))
            {
                return false;
            }

            // 上游这是**子串**匹配（且匹配的是整串 tag 字段），故下面还要用首段全等再判一次
            List<CommonKnowledgeEntry> found = CommonKnowledgeAPI.FindKnowledge(defLabel);
            if (found == null)
            {
                return false;
            }

            for (int i = 0; i < found.Count; i++)
            {
                CommonKnowledgeEntry entry = found[i];
                if (entry == null || string.IsNullOrEmpty(entry.content) || IsOwnContent(entry.content))
                {
                    continue;
                }

                List<string> entryTags = entry.GetTags();
                if (entryTags == null || entryTags.Count == 0)
                {
                    continue;
                }
                if (string.Equals(entryTags[0], defLabel, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>内容是否由本 mod 注入（以任一本 mod 内容前缀的任一语言变体开头）。</summary>
        private static bool IsOwnContent(string content)
        {
            return StartsWithAny(content, FactionKnowledgeConfig.FACTION_CONTENT_PREFIX_VARIANTS)
                || StartsWithAny(content, FactionKnowledgeConfig.XENOTYPE_CONTENT_PREFIX_VARIANTS);
        }

        /// <summary>
        /// 内容是否由本 mod 注入（公开入口，供用户库导入 / 回收时跳过注入条目）。
        /// </summary>
        /// <param name="content">待判定正文。</param>
        public static bool IsOwnInjectedContent(string content)
        {
            return IsOwnContent(content);
        }

        /// <summary>
        /// 按「标签 + 内容」精确定位条目 id。
        /// 上游 <c>FindKnowledge</c> 是 tag 子串匹配，故此处必须再做一次全等判定。
        /// </summary>
        /// <param name="tag">标签。</param>
        /// <param name="content">正文。</param>
        /// <returns>找到返回条目 id；库不可用 / 未命中返回 <c>null</c>。</returns>
        public static string FindIdByKey(string tag, string content)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(tag))
            {
                return null;
            }

            List<CommonKnowledgeEntry> found = CommonKnowledgeAPI.FindKnowledge(tag);
            if (found == null)
            {
                return null;
            }

            for (int i = 0; i < found.Count; i++)
            {
                CommonKnowledgeEntry entry = found[i];
                if (entry == null || string.IsNullOrEmpty(entry.id))
                {
                    continue;
                }
                if (string.Equals(entry.tag, tag, StringComparison.Ordinal)
                    && string.Equals(entry.content, content, StringComparison.Ordinal))
                {
                    return entry.id;
                }
            }
            return null;
        }

        /// <summary>
        /// 按「标签 + 内容」键删除库内条目；默认跳过本 mod 注入条目。
        /// 供用户库 retired 回收使用（D73）。
        /// </summary>
        /// <param name="key">由 <see cref="MakeTagContentKey"/> 生成的键。</param>
        /// <returns>实际删除条数。</returns>
        public static int RemoveByKey(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return 0;
            }
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            keys.Add(key);
            return RemoveByKeys(keys);
        }

        /// <summary>
        /// 按一组「标签 + 内容」键批量删除库内条目；一次遍历，跳过本 mod 注入条目。
        /// </summary>
        /// <param name="keys">由 <see cref="MakeTagContentKey"/> 生成的键集合。</param>
        /// <returns>实际删除条数。</returns>
        public static int RemoveByKeys(HashSet<string> keys)
        {
            if (!IsLibraryAvailable || keys == null || keys.Count == 0)
            {
                return 0;
            }

            List<CommonKnowledgeEntry> all = CommonKnowledgeAPI.GetAllKnowledge();
            if (all == null)
            {
                return 0;
            }

            List<string> ids = new List<string>();
            for (int i = 0; i < all.Count; i++)
            {
                CommonKnowledgeEntry entry = all[i];
                if (entry == null || string.IsNullOrEmpty(entry.id))
                {
                    continue;
                }
                if (IsOwnContent(entry.content))
                {
                    continue;
                }
                if (!keys.Contains(MakeTagContentKey(entry.tag, entry.content)))
                {
                    continue;
                }
                ids.Add(entry.id);
            }

            int removed = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                if (CommonKnowledgeAPI.RemoveKnowledge(ids[i]))
                {
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>
        /// 只同步条目的元数据（重要度 / 匹配模式 / 启用态 / 两个扩展位），不改标签与正文。
        /// 供用户库读档同步使用，避免无谓的正文重写与标签缓存失效。
        /// </summary>
        /// <param name="id">条目 id。</param>
        /// <param name="importance">重要度（上游内部钳制 0~1）。</param>
        /// <param name="matchMode">匹配模式名称（Any / All）；为空或无法解析时保持原值。</param>
        /// <param name="isEnabled">是否启用。</param>
        /// <param name="canBeExtracted">是否允许提取。</param>
        /// <param name="canBeMatched">是否允许匹配。</param>
        /// <returns>重要度与启用态均写入成功返回 <c>true</c>。</returns>
        public static bool UpdateMeta(
            string id, float importance, string matchMode, bool isEnabled,
            bool canBeExtracted, bool canBeMatched)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(id))
            {
                return false;
            }

            CommonKnowledgeEntry entry = CommonKnowledgeAPI.FindKnowledgeById(id);
            if (entry == null)
            {
                return false;
            }
            if (!CommonKnowledgeAPI.UpdateKnowledgeImportance(id, importance))
            {
                return false;
            }
            if (!CommonKnowledgeAPI.SetKnowledgeEnabled(id, isEnabled))
            {
                return false;
            }

            KeywordMatchMode parsedMode;
            if (!string.IsNullOrEmpty(matchMode)
                && Enum.TryParse<KeywordMatchMode>(matchMode, true, out parsedMode))
            {
                // matchMode 为 public 字段，匹配时直接读取，无需失效标签缓存。
                entry.matchMode = parsedMode;
            }

            ExtendedKnowledgeEntry.SetCanBeExtracted(entry, canBeExtracted);
            ExtendedKnowledgeEntry.SetCanBeMatched(entry, canBeMatched);
            return true;
        }

        /// <summary>
        /// 取上游条目的标准导出单行（五段，不含启用位）。
        /// 调用方按需用 <see cref="UserKnowledgeStore.ComposeLine"/> 补第 6 段。
        /// </summary>
        /// <param name="id">条目 id。</param>
        /// <returns>单行文本；条目不存在返回 <c>null</c>。</returns>
        public static string GetEntryLine(string id)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(id))
            {
                return null;
            }
            CommonKnowledgeEntry entry = CommonKnowledgeAPI.FindKnowledgeById(id);
            return entry == null ? null : entry.FormatForExport();
        }

        /// <summary>
        /// 内容是否以给定前缀数组中的**任一变体**开头（Ordinal 比较）。
        /// 供查库与界面分类共用：内容前缀随游戏语言翻译，库内可能同时存在多种语言写下的条目，
        /// 一律按变体数组匹配，不能只比当前语言。
        /// </summary>
        /// <param name="content">待判定内容；为 <c>null</c> / 空串时返回 <c>false</c>。</param>
        /// <param name="prefixes">前缀变体数组；为 <c>null</c> / 空数组时返回 <c>false</c>。</param>
        public static bool StartsWithAny(string content, string[] prefixes)
        {
            if (string.IsNullOrEmpty(content) || prefixes == null)
            {
                return false;
            }
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (!string.IsNullOrEmpty(prefixes[i]) &&
                    content.StartsWith(prefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>按条目 id 删除一条常识。</summary>
        public static bool Remove(string id)
        {
            return CommonKnowledgeAPI.RemoveKnowledge(id);
        }

        /// <summary>
        /// 按 id 更新条目的四个字段：标签、正文、重要度、启用态。
        /// 内部组合调用上游四个 Update API；标签 / 正文更新上游内部已调
        /// <c>InvalidateCache</c>，正文更新还会同步向量库，重要度上游内部钳制 0~1。
        /// </summary>
        /// <param name="id">条目 id。</param>
        /// <param name="tag">新标签（调用方须已校验非空、单行）。</param>
        /// <param name="content">新正文（调用方须已校验非空、单行）。</param>
        /// <param name="importance">重要度（0~1，上游内部会钳制）。</param>
        /// <param name="isEnabled">是否启用。</param>
        /// <returns>四项全部更新成功返回 <c>true</c>；库不可用 / 条目不存在 / 任一更新失败返回 <c>false</c>。</returns>
        /// <remarks>
        /// 先确认条目存在再逐项更新：四个上游方法各自独立、找不到 id 才返回 <c>false</c>，
        /// 若不预检会出现「改了一半才发现条目不存在」的半成品状态。
        /// </remarks>
        public static bool UpdateEntry(
            string id, string tag, string content, float importance, bool isEnabled,
            bool canBeExtracted, bool canBeMatched)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(id))
            {
                return false;
            }
            CommonKnowledgeEntry entry = CommonKnowledgeAPI.FindKnowledgeById(id);
            if (entry == null)
            {
                return false;
            }

            if (!CommonKnowledgeAPI.UpdateKnowledgeTag(id, tag))
            {
                return false;
            }
            if (!CommonKnowledgeAPI.UpdateKnowledge(id, content))
            {
                return false;
            }
            if (!CommonKnowledgeAPI.UpdateKnowledgeImportance(id, importance))
            {
                return false;
            }
            if (!CommonKnowledgeAPI.SetKnowledgeEnabled(id, isEnabled))
            {
                return false;
            }

            // 两个扩展开关存于按 id 的 side-table、不改正文，故无需失效缓存或同步向量库；
            // Set 方法内部只做 null 检查（entry 已判非空），无失败分支。
            ExtendedKnowledgeEntry.SetCanBeExtracted(entry, canBeExtracted);
            ExtendedKnowledgeEntry.SetCanBeMatched(entry, canBeMatched);
            return true;
        }

        /// <summary>
        /// 查询某条目是否在当前存档被锁定（FR-21）。
        /// 锁定集合存于 <see cref="FactionKnowledgeComponent"/>（存档内），故无存档时恒为 <c>false</c>。
        /// </summary>
        /// <param name="id">条目 id。</param>
        public static bool IsLocked(string id)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(id))
            {
                return false;
            }

            FactionKnowledgeComponent component = Current.Game.GetComponent<FactionKnowledgeComponent>();
            return component != null && component.IsEntryLocked(id);
        }

        /// <summary>
        /// 直接切换条目启用状态（供列表行内的开关调用）。
        /// </summary>
        /// <param name="id">条目 id。</param>
        /// <param name="enabled">目标状态。</param>
        /// <returns>库可用、条目存在且上游写入成功时为 <c>true</c>。</returns>
        public static bool SetEnabled(string id, bool enabled)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(id))
            {
                return false;
            }
            if (CommonKnowledgeAPI.FindKnowledgeById(id) == null)
            {
                return false;
            }
            return CommonKnowledgeAPI.SetKnowledgeEnabled(id, enabled);
        }

        /// <summary>
        /// 生成「标签 + 内容」判重键（D45）。
        /// 用控制字符 <see cref="FactionKnowledgeConfig.KNOWLEDGE_KEY_SEPARATOR"/> 分隔两部分，
        /// 避免标签或正文里出现相同拼接串而被误判为同一条。
        /// </summary>
        /// <param name="tag">条目标签（整串原样，不切分）。</param>
        /// <param name="content">条目内容。</param>
        public static string MakeTagContentKey(string tag, string content)
        {
            return (tag ?? string.Empty)
                + FactionKnowledgeConfig.KNOWLEDGE_KEY_SEPARATOR
                + (content ?? string.Empty);
        }

        /// <summary>
        /// 取上游常识库**现有全部条目**的「标签 + 内容」键集合，供预设库导入做差集（D45）。
        /// 上游 <c>ImportFromText</c> 为纯追加、零去重，故差集必须由本 mod 自己算。
        /// </summary>
        /// <returns>键集合；库不可用时为空集合（调用方应据此整体跳过导入）。</returns>
        public static HashSet<string> GetExistingTagContentKeys()
        {
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            List<CommonKnowledgeEntry> all = CommonKnowledgeAPI.GetAllKnowledge();
            if (all == null)
            {
                return keys;
            }

            for (int i = 0; i < all.Count; i++)
            {
                CommonKnowledgeEntry entry = all[i];
                if (entry == null)
                {
                    continue;
                }
                keys.Add(MakeTagContentKey(entry.tag, entry.content));
            }
            return keys;
        }

        /// <summary>
        /// 按 id 集合导出条目为上游标准多行文本（每行一条）。
        /// </summary>
        /// <param name="ids">要导出的条目 id；重复 id 只导出一次，库内找不到的 id 跳过。</param>
        /// <returns>多行文本；无有效条目时为空字符串。格式与上游 <c>FormatForExport</c> 完全一致，可回导。</returns>
        /// <remarks>
        /// 必须在桥接层按 id 取上游条目再调其 <c>FormatForExport()</c>（public），
        /// 而不是在界面侧拼字符串——导出头含 <c>matchMode</c>，中立快照不携带该字段，
        /// 且集中走上游方法可保证格式永不漂移。
        /// </remarks>
        public static string ExportEntriesToText(IEnumerable<string> ids)
        {
            if (!IsLibraryAvailable || ids == null)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder();
            HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);

            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id) || !done.Add(id))
                {
                    continue;
                }

                CommonKnowledgeEntry entry = CommonKnowledgeAPI.FindKnowledgeById(id);
                if (entry != null)
                {
                    builder.AppendLine(entry.FormatForExport());
                }
            }
            return builder.ToString();
        }

        /// <summary>
        /// 把上游标准格式文本导入常识库（纯新增、不清库）。
        /// </summary>
        /// <param name="text">多行文本，每行一条；空行自动忽略。</param>
        /// <returns>上游实际写入条数；库不可用或文本为空时为 0。</returns>
        /// <remarks>
        /// 上游 <c>ImportFromText</c> **零去重**——同一行重复导入会产生重复条目，
        /// 调用方须先自行过滤（导入对话框默认按「标签+正文」去重）。
        /// </remarks>
        public static int ImportEntries(string text)
        {
            if (!IsLibraryAvailable || string.IsNullOrEmpty(text))
            {
                return 0;
            }
            return CommonKnowledgeAPI.ImportFromText(text, false);
        }

        /// <summary>
        /// 取库内**全部条目**的中立快照，供本 mod 自建界面（FR-16）读取。
        /// 上游类型只在本类内部流转，不外泄。
        /// </summary>
        /// <returns>快照列表；库不可用或为空时返回空列表（不返回 <c>null</c>）。</returns>
        public static List<KnowledgeEntrySnapshot> GetAllSnapshots()
        {
            List<KnowledgeEntrySnapshot> result = new List<KnowledgeEntrySnapshot>();
            List<CommonKnowledgeEntry> all = CommonKnowledgeAPI.GetAllKnowledge();
            if (all == null)
            {
                return result;
            }

            for (int i = 0; i < all.Count; i++)
            {
                CommonKnowledgeEntry entry = all[i];
                if (entry == null)
                {
                    continue;
                }

                result.Add(new KnowledgeEntrySnapshot
                {
                    Id = entry.id,
                    Tag = entry.tag,
                    Content = entry.content,
                    Importance = entry.importance,
                    IsEnabled = entry.isEnabled,
                    CanBeExtracted = ExtendedKnowledgeEntry.CanBeExtracted(entry),
                    CanBeMatched = ExtendedKnowledgeEntry.CanBeMatched(entry),
                    MatchMode = entry.matchMode.ToString()
                });
            }
            return result;
        }

        /// <summary>
        /// 把块文件原文导入上游常识库。
        /// </summary>
        /// <param name="text">块文件内容：每行一条，保持上游原格式。</param>
        /// <returns>上游实际写入的条数。</returns>
        /// <remarks>
        /// <c>clearExisting</c> 恒为 <c>false</c>：传 <c>true</c> 会清空玩家整个常识库（证据 ㊼）。
        /// 该 API **零去重**，差集须由调用方在导入前自行完成。
        /// </remarks>
        public static int ImportKnowledgeText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            return CommonKnowledgeAPI.ImportFromText(text, false);
        }
    }
}
