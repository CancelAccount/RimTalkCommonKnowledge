using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 单个异种人的「总览附加」配置（D80 / FR-9.4）：
    /// 把原种族总览条目并入自动异种人条目，避免单独占 1 个注入名额。
    /// </summary>
    public sealed class XenotypeOverview
    {
        /// <summary>匹配键：<c>XenotypeDef.defName</c>（不随游戏语言变化）。</summary>
        public string DefName;

        /// <summary>追加到自动条目 tag 尾段的额外触发词（已净化、去重）。</summary>
        public readonly List<string> ExtraTags = new List<string>();

        /// <summary>追加在自动条目已有内容末尾的总览文本（单行）。</summary>
        public string OverviewText;
    }

    /// <summary>
    /// 读取并缓存 <c>KnowledgeBase/异种人总览.tsv</c>（D80 / FR-9.4）。
    /// 表头：<c>defName	extraTags	overview</c>；<c>#</c> 开头为注释；
    /// 文件不存在视为空表（无附加、不告警）；坏行跳过并 <c>WarnOnce</c> 告警一次。
    /// 异种人条目重要度由 D81 统一固定 0.90，本配置不再提供 importance 覆盖列。
    /// </summary>
    public static class XenotypeOverviewStore
    {
        private const string HEADER_FIRST_COLUMN = "defName";
        private const int COLUMN_COUNT = 3;

        private static Dictionary<string, XenotypeOverview> cached;
        private static bool loaded;

        /// <summary>按 <c>XenotypeDef.defName</c> 取总览配置；未配置返回 <c>false</c>。</summary>
        public static bool TryGet(string defName, out XenotypeOverview overview)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(defName) && cached.TryGetValue(defName, out overview))
            {
                return true;
            }
            overview = null;
            return false;
        }

        /// <summary>首次访问时读取配置并缓存（进程内只读一次）。</summary>
        private static void EnsureLoaded()
        {
            if (loaded)
            {
                return;
            }
            loaded = true;
            cached = new Dictionary<string, XenotypeOverview>(StringComparer.Ordinal);

            try
            {
                string root = FactionInfoMod.ContentRootDir;
                if (string.IsNullOrEmpty(root))
                {
                    return;
                }
                string fileName = FactionKnowledgeConfig.XENOTYPE_OVERVIEW_FILE_NAME;
                string path = Path.Combine(
                    root, FactionKnowledgeConfig.KNOWLEDGE_BASE_FOLDER, fileName);
                if (!File.Exists(path))
                {
                    return;
                }

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    ParseLine(fileName, i + 1, lines[i]);
                }
            }
            catch (Exception exception)
            {
                cached.Clear();
                KnowledgeLog.WarnOnce(
                    KnowledgeLogConfig.MODULE_INJECTION,
                    FactionKnowledgeConfig.LOG_KEY_XENOTYPE_OVERVIEW_READ_FAILED,
                    string.Format(
                        FactionKnowledgeConfig.WARN_XENOTYPE_OVERVIEW_READ_FAILED,
                        FactionKnowledgeConfig.XENOTYPE_OVERVIEW_FILE_NAME,
                        exception.Message));
            }
        }

        /// <summary>解析单行 TSV；坏行 / 重复键跳过并一次性告警。</summary>
        private static void ParseLine(string fileName, int lineNo, string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                return;
            }
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                return;
            }

            string[] columns = rawLine.Split(new[] { '\t' }, COLUMN_COUNT);
            string defName = columns[0].Trim();
            if (columns.Length == 1 &&
                string.Equals(defName, HEADER_FIRST_COLUMN, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (columns.Length < COLUMN_COUNT)
            {
                WarnBadLine(fileName, lineNo, "列数不足 3 列");
                return;
            }
            if (string.Equals(defName, HEADER_FIRST_COLUMN, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (string.IsNullOrEmpty(defName))
            {
                WarnBadLine(fileName, lineNo, "defName 为空");
                return;
            }
            if (cached.ContainsKey(defName))
            {
                WarnBadLine(fileName, lineNo, "重复的 defName：" + defName);
                return;
            }

            XenotypeOverview overview = new XenotypeOverview { DefName = defName };

            // extraTags：按上游标签分隔符拆分，逐段净化并去重
            string[] rawTags = columns[1].Split(
                FactionKnowledgeConfig.TAG_SEPARATOR_CHARS, StringSplitOptions.RemoveEmptyEntries);
            HashSet<string> seenTags = new HashSet<string>(StringComparer.Ordinal) { defName };
            for (int i = 0; i < rawTags.Length; i++)
            {
                string part = FactionKnowledgeBuilder.SanitizeTagPart(rawTags[i].Trim()).Trim();
                if (string.IsNullOrEmpty(part) || !seenTags.Add(part))
                {
                    continue;
                }
                overview.ExtraTags.Add(part);
            }

            // overview：保证单行（换行 / 制表符折成空格）
            overview.OverviewText = columns[2]
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Replace('\t', ' ')
                .Trim();

            cached[defName] = overview;
        }

        /// <summary>坏行告警（<c>WarnOnce</c>：同类问题只提示一次，避免刷屏）。</summary>
        private static void WarnBadLine(string fileName, int lineNo, string reason)
        {
            KnowledgeLog.WarnOnce(
                KnowledgeLogConfig.MODULE_INJECTION,
                FactionKnowledgeConfig.LOG_KEY_XENOTYPE_OVERVIEW_BAD_ROW,
                string.Format(
                    FactionKnowledgeConfig.WARN_XENOTYPE_OVERVIEW_BAD_ROW,
                    fileName + " 第 " + lineNo + " 行：" + reason));
        }
    }
}
