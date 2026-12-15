using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Verse;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 玩家常识库的文件源（D72~D79）。
    ///
    /// 用户库与随包内置库的区别：
    /// ① 位置在 <c>Config/RimTalkCommonKnowledge/UserKnowledge/</c>，跨存档且不随 mod 更新覆盖；
    /// ② 没有 <c>模组溯源映射.tsv</c>，不按 <c>packageId</c> / DLC 筛选（D79）；
    /// ③ <c>UserKnowledge.txt</c> 是本 mod 唯一写入口，<c>packs/*.txt</c> 是只读共享包，
    ///    <c>retired.txt</c> 记录被编辑 / 删除淘汰的旧键，用于在其他存档读档时清理旧版本（D73）。
    ///
    /// 行格式与内置库一致，并在方括号内追加第 6 段启用位：
    /// <c>[标签|重要度|匹配模式|可提取|可匹配|启用]正文</c>。
    /// 上游 <c>ParseLine</c> 只读前 5 段，故该文件仍可被上游 / 社区包直接导入。
    /// </summary>
    public static class UserKnowledgeStore
    {
        #region 条目 DTO

        /// <summary>用户库中的一条常识（中立 DTO，不携带上游类型）。</summary>
        public sealed class UserKnowledgeEntry
        {
            /// <summary>触发标签（整串原样）。</summary>
            public string Tag;

            /// <summary>正文（单行）。</summary>
            public string Content;

            /// <summary>「标签 + 内容」判重键。</summary>
            public string Key;

            /// <summary>原始行文本（导入时原样回传上游）。</summary>
            public string RawLine;

            /// <summary>重要度 0~1。</summary>
            public float Importance;

            /// <summary>匹配模式名称（<c>Any</c> / <c>All</c>）。</summary>
            public string MatchMode;

            /// <summary>是否允许提取。</summary>
            public bool CanBeExtracted;

            /// <summary>是否允许匹配。</summary>
            public bool CanBeMatched;

            /// <summary>是否启用。</summary>
            public bool IsEnabled;

            /// <summary>来源文件绝对路径。</summary>
            public string SourceFile;

            /// <summary>是否物理存在于可写文件 <c>UserKnowledge.txt</c>（否则来自只读共享包）。</summary>
            public bool FromUserFile;
        }

        #endregion

        #region 字段与路径

        /// <summary>合并后的全部用户库条目（按 key 排序）。</summary>
        private static readonly List<UserKnowledgeEntry> entries = new List<UserKnowledgeEntry>();

        /// <summary>key → 条目（用户文件覆盖共享包）。</summary>
        private static readonly Dictionary<string, UserKnowledgeEntry> entriesByKey =
            new Dictionary<string, UserKnowledgeEntry>(StringComparer.Ordinal);

        /// <summary>物理存在于用户文件中的 key。</summary>
        private static readonly HashSet<string> userFileKeys = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>被淘汰的旧 key。</summary>
        private static readonly HashSet<string> retiredKeys = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>被淘汰的旧条目（用于重写 retired.txt）。</summary>
        private static readonly Dictionary<string, UserKnowledgeEntry> retiredEntriesByKey =
            new Dictionary<string, UserKnowledgeEntry>(StringComparer.Ordinal);

        /// <summary>是否已载入。</summary>
        private static bool loaded;

        /// <summary>本次会话是否允许写盘；读取失败时置假，避免覆盖原文件。</summary>
        private static bool writeEnabled = true;

        /// <summary>用户库根目录；配置路径不可用时为 <c>null</c>。</summary>
        public static string RootDir
        {
            get
            {
                string config = GenFilePaths.ConfigFolderPath;
                if (string.IsNullOrEmpty(config))
                {
                    return null;
                }
                return Path.Combine(
                    config,
                    FactionKnowledgeConfig.USER_KNOWLEDGE_ROOT_FOLDER,
                    FactionKnowledgeConfig.USER_KNOWLEDGE_SUBFOLDER);
            }
        }

        /// <summary>唯一可写文件路径。</summary>
        public static string UserFilePath
        {
            get
            {
                string root = RootDir;
                return root == null
                    ? null
                    : Path.Combine(root, FactionKnowledgeConfig.USER_KNOWLEDGE_FILE_NAME);
            }
        }

        /// <summary>只读共享包目录。</summary>
        public static string PacksDir
        {
            get
            {
                string root = RootDir;
                return root == null
                    ? null
                    : Path.Combine(root, FactionKnowledgeConfig.USER_KNOWLEDGE_PACKS_FOLDER);
            }
        }

        /// <summary>旧版本回收记录文件路径。</summary>
        public static string RetiredFilePath
        {
            get
            {
                string root = RootDir;
                return root == null
                    ? null
                    : Path.Combine(root, FactionKnowledgeConfig.USER_KNOWLEDGE_RETIRED_FILE_NAME);
            }
        }

        /// <summary>合并后的全部用户库条目（只读视图）。</summary>
        public static IReadOnlyList<UserKnowledgeEntry> Entries
        {
            get
            {
                EnsureLoaded();
                return entries;
            }
        }

        /// <summary>本次会话是否允许写盘。</summary>
        public static bool WriteEnabled
        {
            get
            {
                EnsureLoaded();
                return writeEnabled;
            }
        }

        /// <summary>retired 键集合的副本（供内置库导入跳过）。</summary>
        public static HashSet<string> RetiredKeysSnapshot
        {
            get
            {
                EnsureLoaded();
                return new HashSet<string>(retiredKeys, StringComparer.Ordinal);
            }
        }

        #endregion

        #region 载入

        /// <summary>首次使用时载入用户库；已载入则直接返回。</summary>
        public static void EnsureLoaded()
        {
            if (loaded)
            {
                return;
            }
            loaded = true;
            try
            {
                LoadCore();
            }
            catch (Exception exception)
            {
                writeEnabled = false;
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "玩家常识库载入失败，本次会话不写入。",
                    exception);
            }
        }

        /// <summary>丢弃缓存并重新载入（设置页「重新载入」按钮）。</summary>
        public static void Reload()
        {
            loaded = false;
            EnsureLoaded();
        }

        /// <summary>清空内存状态并读取三类文件：retired → packs → 用户文件。</summary>
        private static void LoadCore()
        {
            entries.Clear();
            entriesByKey.Clear();
            userFileKeys.Clear();
            retiredKeys.Clear();
            retiredEntriesByKey.Clear();
            writeEnabled = true;

            string root = RootDir;
            if (string.IsNullOrEmpty(root))
            {
                writeEnabled = false;
                KnowledgeLog.Warn(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "配置目录不可用，玩家常识库本次跳过。");
                return;
            }

            LoadRetiredFile();
            LoadPackFiles();
            LoadUserFile();

            // 用户文件可以重新收录 retired 中的键；其余 retired 键从合并结果中剔除。
            foreach (string key in retiredKeys)
            {
                entriesByKey.Remove(key);
            }

            RebuildEntryList();
        }

        /// <summary>读取 retired.txt；失败时会话内禁写，避免丢失回收记录。</summary>
        private static void LoadRetiredFile()
        {
            string path = RetiredFilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                writeEnabled = false;
                KnowledgeLog.WarnOnce(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    FactionKnowledgeConfig.LOG_KEY_USER_KNOWLEDGE_READ_FAILED,
                    string.Format(FactionKnowledgeConfig.WARN_USER_KNOWLEDGE_READ_FAILED, path));
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "读取玩家常识库回收记录失败。",
                    exception);
                return;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                UserKnowledgeEntry entry;
                if (!TryParseLine(lines[i], out entry))
                {
                    continue;
                }
                retiredKeys.Add(entry.Key);
                retiredEntriesByKey[entry.Key] = entry;
            }
        }

        /// <summary>读取 packs/ 下的全部共享包（只读，按文件名序，先到先得）。</summary>
        private static void LoadPackFiles()
        {
            string dir = PacksDir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(
                    dir,
                    FactionKnowledgeConfig.USER_KNOWLEDGE_FILE_PATTERN,
                    SearchOption.AllDirectories);
            }
            catch (Exception exception)
            {
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "枚举玩家常识库共享包失败：" + dir,
                    exception);
                return;
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                LoadFile(files[i], fromUserFile: false);
            }
        }

        /// <summary>读取唯一可写文件；失败时会话内禁写。</summary>
        private static void LoadUserFile()
        {
            string path = UserFilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }
            LoadFile(path, fromUserFile: true);
        }

        /// <summary>
        /// 读取单个文件并合并进内存。
        /// 用户文件同键覆盖共享包；共享包之间先到先得。
        /// </summary>
        /// <param name="path">文件绝对路径。</param>
        /// <param name="fromUserFile">是否来自唯一可写文件。</param>
        private static void LoadFile(string path, bool fromUserFile)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                if (fromUserFile)
                {
                    writeEnabled = false;
                }
                KnowledgeLog.WarnOnce(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    FactionKnowledgeConfig.LOG_KEY_USER_KNOWLEDGE_READ_FAILED,
                    string.Format(FactionKnowledgeConfig.WARN_USER_KNOWLEDGE_READ_FAILED, path));
                KnowledgeLog.Error(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    "读取玩家常识库文件失败：" + path,
                    exception);
                return;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                UserKnowledgeEntry entry;
                if (!TryParseLine(lines[i], out entry))
                {
                    continue;
                }

                // 内容带本 mod 注入前缀的条目归属动态注入，不纳入用户库（D79）。
                if (IsOwnInjectedContent(entry.Content))
                {
                    KnowledgeLog.WarnOnce(
                        KnowledgeLogConfig.MODULE_USER_LIBRARY,
                        FactionKnowledgeConfig.LOG_KEY_USER_KNOWLEDGE_OWN_CONTENT,
                        string.Format(FactionKnowledgeConfig.WARN_USER_KNOWLEDGE_OWN_CONTENT, path));
                    continue;
                }

                entry.SourceFile = path;
                entry.FromUserFile = fromUserFile;

                if (fromUserFile)
                {
                    userFileKeys.Add(entry.Key);
                    // 用户文件重新收录该键 → 撤销 retired。
                    retiredKeys.Remove(entry.Key);
                    retiredEntriesByKey.Remove(entry.Key);
                    entriesByKey[entry.Key] = entry;
                }
                else if (!entriesByKey.ContainsKey(entry.Key))
                {
                    entriesByKey[entry.Key] = entry;
                }
            }
        }

        /// <summary>按 key 排序重建只读列表。</summary>
        private static void RebuildEntryList()
        {
            entries.Clear();
            foreach (KeyValuePair<string, UserKnowledgeEntry> pair in entriesByKey)
            {
                entries.Add(pair.Value);
            }
            entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        }

        #endregion

        #region 查询

        /// <summary>某条目是否位于用户库（共享包或用户文件）。</summary>
        /// <param name="tag">标签。</param>
        /// <param name="content">正文。</param>
        public static bool ContainsKey(string tag, string content)
        {
            if (!FactionInfoSettings.EnableUserKnowledge)
            {
                return false;
            }
            EnsureLoaded();
            return entriesByKey.ContainsKey(RimTalkMemoryBridge.MakeTagContentKey(tag, content));
        }

        /// <summary>某 key 是否位于用户库。</summary>
        /// <param name="key">「标签 + 内容」键。</param>
        public static bool ContainsKey(string key)
        {
            if (!FactionInfoSettings.EnableUserKnowledge)
            {
                return false;
            }
            EnsureLoaded();
            return !string.IsNullOrEmpty(key) && entriesByKey.ContainsKey(key);
        }

        #endregion

        #region 写入

        /// <summary>
        /// 从上游条目 id 读取当前行并写入用户库（新增 / 编辑后写穿）。
        /// </summary>
        /// <param name="id">上游条目 id。</param>
        /// <param name="isEnabled">启用态；用于补第 6 段。</param>
        /// <param name="oldTag">编辑前的标签；新增传 <c>null</c>。</param>
        /// <param name="oldContent">编辑前的正文；新增传 <c>null</c>。</param>
        /// <returns>写入成功返回 <c>true</c>；开关关闭 / 写盘禁用 / 条目缺失返回 <c>false</c>。</returns>
        public static bool UpsertFromLibrary(
            string id, bool isEnabled, string oldTag, string oldContent)
        {
            EnsureLoaded();
            if (!CanWrite())
            {
                return false;
            }

            string raw = RimTalkMemoryBridge.GetEntryLine(id);
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            UserKnowledgeEntry entry;
            if (!TryParseLine(ComposeLine(raw, isEnabled), out entry))
            {
                return false;
            }
            return Upsert(entry, oldTag, oldContent);
        }

        /// <summary>把当前存档快照写入用户库（存量迁移 / 手工同步）。</summary>
        /// <param name="snapshot">条目中立快照。</param>
        public static bool UpsertFromSnapshot(KnowledgeEntrySnapshot snapshot, bool save = true)
        {
            EnsureLoaded();
            if (!CanWrite() || snapshot == null || string.IsNullOrEmpty(snapshot.Tag))
            {
                return false;
            }
            if (ContainsLineBreak(snapshot.Tag) || ContainsLineBreak(snapshot.Content))
            {
                return false;
            }

            UserKnowledgeEntry entry = new UserKnowledgeEntry
            {
                Tag = snapshot.Tag,
                Content = snapshot.Content ?? string.Empty,
                Importance = ClampImportance(snapshot.Importance),
                MatchMode = NormalizeMatchMode(snapshot.MatchMode),
                CanBeExtracted = snapshot.CanBeExtracted,
                CanBeMatched = snapshot.CanBeMatched,
                IsEnabled = snapshot.IsEnabled
            };
            entry.Key = RimTalkMemoryBridge.MakeTagContentKey(entry.Tag, entry.Content);
            entry.RawLine = BuildLine(entry);
            return Upsert(entry, null, null, save);
        }

        /// <summary>切换用户库条目的启用态；共享包条目会被提升进用户文件。</summary>
        /// <param name="tag">标签。</param>
        /// <param name="content">正文。</param>
        /// <param name="enabled">目标启用态。</param>
        /// <param name="save">为假时只改内存，由调用方批量结束后统一 <see cref="SavePending"/>。</param>
        public static bool SetEnabled(string tag, string content, bool enabled, bool save = true)
        {
            EnsureLoaded();
            if (!CanWrite())
            {
                return false;
            }

            string key = RimTalkMemoryBridge.MakeTagContentKey(tag, content);
            UserKnowledgeEntry current;
            if (!entriesByKey.TryGetValue(key, out current))
            {
                return false;
            }
            if (current.IsEnabled == enabled)
            {
                return true;
            }

            UserKnowledgeEntry entry = Clone(current);
            entry.IsEnabled = enabled;
            entry.RawLine = BuildLine(entry);
            entry.FromUserFile = true;
            entry.SourceFile = UserFilePath;
            entriesByKey[key] = entry;
            retiredKeys.Remove(key);
            retiredEntriesByKey.Remove(key);
            return save ? Save() : true;
        }

        /// <summary>
        /// 删除用户库条目：移出当前用户文件并写入 retired，供其他存档读档时清理旧版本。
        /// </summary>
        /// <param name="tag">标签。</param>
        /// <param name="content">正文。</param>
        /// <param name="save">为假时只改内存，由调用方批量结束后统一 <see cref="SavePending"/>。</param>
        public static bool Retire(string tag, string content, bool save = true)
        {
            EnsureLoaded();
            if (!CanWrite())
            {
                return false;
            }

            string key = RimTalkMemoryBridge.MakeTagContentKey(tag, content);
            UserKnowledgeEntry old;
            if (!entriesByKey.TryGetValue(key, out old))
            {
                return false;
            }

            RetireKeyInternal(key, old);
            return save ? Save() : true;
        }

        /// <summary>
        /// 把多行上游格式文本写入用户库（导入框「同时存入」）。
        /// 仅新增 / 覆盖用户文件，不直接写上游库；调用方仍负责上游导入。
        /// </summary>
        /// <param name="text">多行文本，每行一条。</param>
        /// <param name="sourceName">来源说明（仅用于日志）。</param>
        /// <returns>实际写入的唯一条目数。</returns>
        public static int ImportText(string text, string sourceName)
        {
            EnsureLoaded();
            if (!CanWrite() || string.IsNullOrEmpty(text))
            {
                return 0;
            }

            string[] lines = text.Split(
                new char[2] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            HashSet<string> touched = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < lines.Length; i++)
            {
                UserKnowledgeEntry entry;
                if (!TryParseLine(lines[i], out entry))
                {
                    continue;
                }
                if (IsOwnInjectedContent(entry.Content))
                {
                    continue;
                }

                entry.FromUserFile = true;
                entry.SourceFile = UserFilePath;
                entriesByKey[entry.Key] = entry;
                userFileKeys.Add(entry.Key);
                retiredKeys.Remove(entry.Key);
                retiredEntriesByKey.Remove(entry.Key);
                touched.Add(entry.Key);
            }

            if (touched.Count == 0 || !Save())
            {
                return 0;
            }

            KnowledgeLog.Detail(
                KnowledgeLogConfig.MODULE_USER_LIBRARY,
                string.Format("玩家常识库：从 {0} 写入 {1} 条。", sourceName ?? "导入", touched.Count));
            return touched.Count;
        }

        /// <summary>清空旧版本回收记录（设置页按钮）。</summary>
        public static bool ClearRetired()
        {
            EnsureLoaded();
            if (!CanWrite())
            {
                return false;
            }
            retiredKeys.Clear();
            retiredEntriesByKey.Clear();
            if (!Save())
            {
                return false;
            }

            // 重新载入，让被 retired 压住的共享包条目立即回到内存列表。
            Reload();
            return true;
        }

        /// <summary>把批量修改统一写盘（配合 <c>save:false</c> 的重载）。</summary>
        public static bool SavePending()
        {
            return Save();
        }

        /// <summary>把五段上游行补成六段（第 6 段为启用位）。</summary>
        /// <param name="fiveFieldLine">上游 <c>FormatForExport</c> 输出的单行文本。</param>
        /// <param name="isEnabled">启用态。</param>
        /// <returns>六段行；输入无方括号头时原样返回。</returns>
        public static string ComposeLine(string fiveFieldLine, bool isEnabled)
        {
            if (string.IsNullOrEmpty(fiveFieldLine))
            {
                return fiveFieldLine;
            }
            int close = fiveFieldLine.IndexOf(']');
            if (close < 0)
            {
                return fiveFieldLine;
            }
            return fiveFieldLine.Substring(0, close)
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + (isEnabled ? "True" : "False")
                + fiveFieldLine.Substring(close);
        }

        /// <summary>把条目写进用户文件（同键覆盖），并按需回收旧键。</summary>
        /// <param name="entry">新条目。</param>
        /// <param name="oldTag">编辑前标签；无旧键传 <c>null</c>。</param>
        /// <param name="oldContent">编辑前正文；无旧键传 <c>null</c>。</param>
        private static bool Upsert(
            UserKnowledgeEntry entry, string oldTag, string oldContent, bool save = true)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Key))
            {
                return false;
            }

            if (oldTag != null || oldContent != null)
            {
                string oldKey = RimTalkMemoryBridge.MakeTagContentKey(
                    oldTag ?? string.Empty, oldContent ?? string.Empty);
                if (!string.Equals(oldKey, entry.Key, StringComparison.Ordinal))
                {
                    UserKnowledgeEntry oldEntry;
                    if (entriesByKey.TryGetValue(oldKey, out oldEntry))
                    {
                        RetireKeyInternal(oldKey, oldEntry);
                    }
                }
            }

            entry.FromUserFile = true;
            entry.SourceFile = UserFilePath;
            entriesByKey[entry.Key] = entry;
            userFileKeys.Add(entry.Key);
            retiredKeys.Remove(entry.Key);
            retiredEntriesByKey.Remove(entry.Key);
            return save ? Save() : true;
        }

        /// <summary>把某个键移出合并结果并登记到 retired。</summary>
        private static void RetireKeyInternal(string key, UserKnowledgeEntry oldEntry)
        {
            entriesByKey.Remove(key);
            userFileKeys.Remove(key);
            if (oldEntry != null)
            {
                retiredEntriesByKey[key] = oldEntry;
            }
            retiredKeys.Add(key);
        }

        #endregion

        #region 保存

        /// <summary>把用户文件与回收记录原子写盘。</summary>
        private static bool Save()
        {
            if (!CanWrite())
            {
                return false;
            }

            // 批量修改（save:false）只在最后一次写盘时重建一次只读列表，避免 O(N²)。
            RebuildEntryList();

            string userPath = UserFilePath;
            string retiredPath = RetiredFilePath;
            if (string.IsNullOrEmpty(userPath) || string.IsNullOrEmpty(retiredPath))
            {
                return false;
            }

            List<UserKnowledgeEntry> userEntries = new List<UserKnowledgeEntry>();
            foreach (KeyValuePair<string, UserKnowledgeEntry> pair in entriesByKey)
            {
                if (pair.Value.FromUserFile)
                {
                    userEntries.Add(pair.Value);
                }
            }
            userEntries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

            List<UserKnowledgeEntry> retired = new List<UserKnowledgeEntry>(retiredEntriesByKey.Values);
            retired.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

            List<string> userLines = new List<string>(userEntries.Count);
            for (int i = 0; i < userEntries.Count; i++)
            {
                userLines.Add(userEntries[i].RawLine);
            }

            List<string> retiredLines = new List<string>(retired.Count);
            for (int i = 0; i < retired.Count; i++)
            {
                retiredLines.Add(retired[i].RawLine);
            }

            bool ok = AtomicWrite(userPath, userLines);
            if (ok)
            {
                ok = AtomicWrite(retiredPath, retiredLines);
            }
            return ok;
        }

        /// <summary>原子写：先写 .tmp，备份 .bak，再替换正式文件。</summary>
        private static bool AtomicWrite(string path, List<string> lines)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tmp = path + FactionKnowledgeConfig.USER_KNOWLEDGE_TEMP_SUFFIX;
                File.WriteAllLines(tmp, lines.ToArray(), new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    string backup = path + FactionKnowledgeConfig.USER_KNOWLEDGE_BACKUP_SUFFIX;
                    try
                    {
                        // 同目录内原子替换，避免「先删后移」的窗口丢文件。
                        File.Replace(tmp, path, backup, true);
                        return true;
                    }
                    catch (Exception)
                    {
                        // 某些 Mono / 文件系统不支持 Replace，退化为备份 + 删除 + 移动。
                        File.Copy(path, backup, true);
                        File.Delete(path);
                    }
                }
                File.Move(tmp, path);
                return true;
            }
            catch (Exception exception)
            {
                KnowledgeLog.WarnOnce(
                    KnowledgeLogConfig.MODULE_USER_LIBRARY,
                    FactionKnowledgeConfig.LOG_KEY_USER_KNOWLEDGE_SAVE_FAILED,
                    string.Format(FactionKnowledgeConfig.WARN_USER_KNOWLEDGE_SAVE_FAILED, exception.Message));
                return false;
            }
        }

        /// <summary>开关与写盘状态是否允许写入。</summary>
        private static bool CanWrite()
        {
            return FactionInfoSettings.EnableUserKnowledge
                && writeEnabled
                && !string.IsNullOrEmpty(RootDir);
        }

        #endregion

        #region 行解析

        /// <summary>
        /// 解析一行用户库文本。格式与上游一致，额外读取第 6 段启用位。
        /// 无方括号头的行按「通用」标签、重要度 0.5、匹配模式 Any 处理（与上游 <c>ParseLine</c> 同口径）。
        /// </summary>
        /// <param name="rawLine">原始单行文本。</param>
        /// <param name="entry">输出条目；无效行返回 <c>false</c>。</param>
        internal static bool TryParseLine(string rawLine, out UserKnowledgeEntry entry)
        {
            entry = null;
            string line = rawLine == null ? string.Empty : rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                return false;
            }

            int open = line.IndexOf('[');
            int close = open >= 0 ? line.IndexOf(']', open + 1) : -1;

            if (open < 0 || close < 0 || close <= open)
            {
                entry = new UserKnowledgeEntry
                {
                    Tag = FactionKnowledgeConfig.KNOWLEDGE_DEFAULT_TAG,
                    Content = line,
                    Importance = FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_IMPORTANCE,
                    MatchMode = FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_MATCH_MODE,
                    CanBeExtracted = false,
                    CanBeMatched = false,
                    IsEnabled = true,
                    RawLine = line
                };
                entry.Key = RimTalkMemoryBridge.MakeTagContentKey(entry.Tag, entry.Content);
                return true;
            }

            string header = line.Substring(open + 1, close - open - 1).Trim();
            string content = line.Substring(close + 1).Trim();
            if (content.Length == 0)
            {
                return false;
            }

            string[] fields = header.Split(FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR);
            string tag = fields.Length > 0 ? fields[0].Trim() : string.Empty;
            if (tag.Length == 0)
            {
                tag = FactionKnowledgeConfig.KNOWLEDGE_DEFAULT_TAG;
            }

            float importance = FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_IMPORTANCE;
            if (fields.Length > 1)
            {
                TryParseImportance(fields[1], out importance);
            }

            string matchMode = fields.Length > 2
                ? NormalizeMatchMode(fields[2])
                : FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_MATCH_MODE;

            bool canBeExtracted = false;
            if (fields.Length > 3)
            {
                bool.TryParse(fields[3].Trim(), out canBeExtracted);
            }

            bool canBeMatched = false;
            if (fields.Length > 4)
            {
                bool.TryParse(fields[4].Trim(), out canBeMatched);
            }

            bool isEnabled = true;
            int enabledIndex = FactionKnowledgeConfig.USER_KNOWLEDGE_ENABLED_FIELD_INDEX;
            if (fields.Length > enabledIndex)
            {
                bool parsed;
                if (bool.TryParse(fields[enabledIndex].Trim(), out parsed))
                {
                    isEnabled = parsed;
                }
            }

            entry = new UserKnowledgeEntry
            {
                Tag = tag,
                Content = content,
                Importance = ClampImportance(importance),
                MatchMode = matchMode,
                CanBeExtracted = canBeExtracted,
                CanBeMatched = canBeMatched,
                IsEnabled = isEnabled,
                RawLine = line
            };
            entry.Key = RimTalkMemoryBridge.MakeTagContentKey(entry.Tag, entry.Content);
            return true;
        }

        /// <summary>按当前条目字段拼出六段行。</summary>
        private static string BuildLine(UserKnowledgeEntry entry)
        {
            string importance = entry.Importance.ToString(
                "F" + FactionKnowledgeConfig.USER_KNOWLEDGE_IMPORTANCE_DECIMALS,
                CultureInfo.InvariantCulture);
            return "["
                + entry.Tag
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + importance
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + NormalizeMatchMode(entry.MatchMode)
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + (entry.CanBeExtracted ? "True" : "False")
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + (entry.CanBeMatched ? "True" : "False")
                + FactionKnowledgeConfig.KNOWLEDGE_TAG_FIELD_SEPARATOR
                + (entry.IsEnabled ? "True" : "False")
                + "]"
                + entry.Content;
        }

        /// <summary>解析重要度：先按不变文化，再按当前文化；失败保持默认值。</summary>
        private static bool TryParseImportance(string text, out float value)
        {
            value = FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_IMPORTANCE;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            string trimmed = text.Trim();
            if (float.TryParse(
                    trimmed,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out value))
            {
                return true;
            }
            return float.TryParse(trimmed, out value);
        }

        /// <summary>匹配模式规范化：空值回 Any，未知值原样保留。</summary>
        private static string NormalizeMatchMode(string matchMode)
        {
            if (string.IsNullOrEmpty(matchMode))
            {
                return FactionKnowledgeConfig.USER_KNOWLEDGE_DEFAULT_MATCH_MODE;
            }
            return matchMode.Trim();
        }

        /// <summary>重要度钳制到 0~1。</summary>
        private static float ClampImportance(float value)
        {
            if (value < FactionKnowledgeConfig.IMPORTANCE_MIN)
            {
                return FactionKnowledgeConfig.IMPORTANCE_MIN;
            }
            return value > FactionKnowledgeConfig.IMPORTANCE_MAX
                ? FactionKnowledgeConfig.IMPORTANCE_MAX
                : value;
        }

        /// <summary>是否包含换行（用户库行必须单行）。</summary>
        private static bool ContainsLineBreak(string text)
        {
            return !string.IsNullOrEmpty(text)
                && (text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0);
        }

        /// <summary>内容是否以本 mod 注入前缀开头。</summary>
        private static bool IsOwnInjectedContent(string content)
        {
            return RimTalkMemoryBridge.StartsWithAny(
                       content, FactionKnowledgeConfig.FACTION_CONTENT_PREFIX_VARIANTS)
                   || RimTalkMemoryBridge.StartsWithAny(
                       content, FactionKnowledgeConfig.XENOTYPE_CONTENT_PREFIX_VARIANTS);
        }

        /// <summary>浅拷贝条目，避免原地改动共享引用。</summary>
        private static UserKnowledgeEntry Clone(UserKnowledgeEntry source)
        {
            return new UserKnowledgeEntry
            {
                Tag = source.Tag,
                Content = source.Content,
                Key = source.Key,
                RawLine = source.RawLine,
                Importance = source.Importance,
                MatchMode = source.MatchMode,
                CanBeExtracted = source.CanBeExtracted,
                CanBeMatched = source.CanBeMatched,
                IsEnabled = source.IsEnabled,
                SourceFile = source.SourceFile,
                FromUserFile = source.FromUserFile
            };
        }

        #endregion
    }
}
