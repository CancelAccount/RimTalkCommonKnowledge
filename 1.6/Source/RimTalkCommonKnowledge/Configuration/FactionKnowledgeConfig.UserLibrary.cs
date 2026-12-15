using Verse;

namespace RimTalkCommonKnowledge
{
    /// <summary>
    /// 玩家常识库（跨存档）相关常量与界面文案（<see cref="FactionKnowledgeConfig"/> 的 partial 分片）。
    /// 与内置库不同：玩家库没有 <c>模组溯源映射.tsv</c>，也不按 <c>packageId</c> / DLC 筛选（D79）。
    /// </summary>
    public static partial class FactionKnowledgeConfig
    {
        #region 文件路径与格式

        /// <summary>用户库在 <c>Config</c> 下的根目录名。</summary>
        public const string USER_KNOWLEDGE_ROOT_FOLDER = "RimTalkCommonKnowledge";

        /// <summary>用户库子目录名。</summary>
        public const string USER_KNOWLEDGE_SUBFOLDER = "UserKnowledge";

        /// <summary>用户库唯一可写文件名。</summary>
        public const string USER_KNOWLEDGE_FILE_NAME = "UserKnowledge.txt";

        /// <summary>只读共享包目录名（相对用户库根目录）。</summary>
        public const string USER_KNOWLEDGE_PACKS_FOLDER = "packs";

        /// <summary>被编辑 / 删除淘汰的旧键文件名。</summary>
        public const string USER_KNOWLEDGE_RETIRED_FILE_NAME = "retired.txt";

        /// <summary>共享包文件匹配模式。</summary>
        public const string USER_KNOWLEDGE_FILE_PATTERN = "*.txt";

        /// <summary>临时写入后缀（原子写用）。</summary>
        public const string USER_KNOWLEDGE_TEMP_SUFFIX = ".tmp";

        /// <summary>覆盖前备份后缀。</summary>
        public const string USER_KNOWLEDGE_BACKUP_SUFFIX = ".bak";

        /// <summary>缺省匹配模式（与上游 <c>KeywordMatchMode.Any</c> 同名）。</summary>
        public const string USER_KNOWLEDGE_DEFAULT_MATCH_MODE = "Any";

        /// <summary>缺省重要度（与上游无头部行的默认值一致）。</summary>
        public const float USER_KNOWLEDGE_DEFAULT_IMPORTANCE = 0.5f;

        /// <summary>重要度写入小数位（与上游 <c>FormatForExport</c> 的 F2 一致）。</summary>
        public const int USER_KNOWLEDGE_IMPORTANCE_DECIMALS = 2;

        /// <summary>启用位在第 6 段中的字段序号（从 0 起）。</summary>
        public const int USER_KNOWLEDGE_ENABLED_FIELD_INDEX = 5;

        #endregion

        #region 设置持久化键

        /// <summary>设置持久化键：玩家常识库跨存档开关。</summary>
        public const string SETTINGS_KEY_ENABLE_USER_KNOWLEDGE = "enableUserKnowledge";

        /// <summary>设置持久化键：是否已完成存量玩家自建条目的一次性导出。</summary>
        public const string SETTINGS_KEY_USER_KNOWLEDGE_BOOTSTRAPPED = "userKnowledgeBootstrapped";

        #endregion

        #region 日志

        /// <summary>一次性告警 key：用户库文件读取失败（续现有 1~12 号 key）。</summary>
        public const int LOG_KEY_USER_KNOWLEDGE_READ_FAILED = 13;

        /// <summary>一次性告警 key：用户库文件保存失败。</summary>
        public const int LOG_KEY_USER_KNOWLEDGE_SAVE_FAILED = 14;

        /// <summary>一次性告警 key：用户库条目与本 mod 注入前缀冲突。</summary>
        public const int LOG_KEY_USER_KNOWLEDGE_OWN_CONTENT = 15;

        /// <summary>一次性告警 key：首次迁移可能误伤其他 mod 自动生成的条目。</summary>
        public const int LOG_KEY_USER_KNOWLEDGE_MIGRATION_RISK = 16;

        /// <summary>用户库读取失败告警。{0}=文件路径。</summary>
        public const string WARN_USER_KNOWLEDGE_READ_FAILED =
            "玩家常识库读取失败：{0}（本次会话不再写入，避免覆盖原文件）";

        /// <summary>用户库保存失败告警。{0}=异常信息。</summary>
        public const string WARN_USER_KNOWLEDGE_SAVE_FAILED = "玩家常识库保存失败：{0}";

        /// <summary>用户库条目与本 mod 注入前缀冲突的告警。{0}=文件路径。</summary>
        public const string WARN_USER_KNOWLEDGE_OWN_CONTENT =
            "玩家常识库存在与本 mod 注入前缀冲突的条目，已跳过：{0}";

        /// <summary>首次迁移风险告警。{0}=迁移条数。</summary>
        public const string WARN_USER_KNOWLEDGE_MIGRATION_RISK =
            "玩家常识库首次迁移了 {0} 条「玩家自建」条目；如其中包含其他 mod 自动生成的常识，请在设置页关闭用户库开关并清理用户目录。";

        /// <summary>用户库同步摘要。{0}=读取条数，{1}=导入条数，{2}=更新条数，{3}=回收条数，{4}=跳过条数。</summary>
        public const string LOG_USER_KNOWLEDGE_SUMMARY =
            "玩家常识库：读取 {0} 条，导入 {1} 条，更新 {2} 条，回收 {3} 条，跳过 {4} 条。";

        /// <summary>用户库开关关闭时的摘要。</summary>
        public const string LOG_USER_KNOWLEDGE_DISABLED = "玩家常识库：开关关闭，本次跳过。";

        /// <summary>存量迁移摘要。{0}=导出条数。</summary>
        public const string LOG_USER_KNOWLEDGE_BOOTSTRAP =
            "玩家常识库：已从当前存档导出 {0} 条「玩家自建」条目。";

        #endregion

        #region 界面文案

        /// <summary>设置页分组：玩家常识库。</summary>
        public static string MOD_SETTINGS_SECTION_USER_KNOWLEDGE =>
            "RTCK.Set.SectionUserKnowledge".Translate();

        /// <summary>设置项标题：玩家自建常识跨存档。</summary>
        public static string MOD_SETTINGS_ENABLE_USER_KNOWLEDGE =>
            "RTCK.Set.EnableUserKnowledge".Translate();

        /// <summary>设置项说明：玩家自建常识跨存档。</summary>
        public static string MOD_SETTINGS_ENABLE_USER_KNOWLEDGE_TIP =>
            "RTCK.Set.EnableUserKnowledgeTip".Translate();

        /// <summary>设置项：用户库目录显示格式。{0}=绝对路径。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_PATH_FORMAT =>
            "RTCK.Set.UserKnowledgePathFormat".Translate();

        /// <summary>按钮：复制用户库目录路径。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_COPY_PATH =>
            "RTCK.Set.UserKnowledgeCopyPath".Translate();

        /// <summary>提示：路径已复制。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_COPIED =>
            "RTCK.Set.UserKnowledgeCopied".Translate();

        /// <summary>按钮：重新载入玩家常识库。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_RELOAD =>
            "RTCK.Set.UserKnowledgeReload".Translate();

        /// <summary>提示：玩家常识库已重新载入。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_RELOADED =>
            "RTCK.Set.UserKnowledgeReloaded".Translate();

        /// <summary>按钮：把当前玩家自建条目存入跨存档库。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_BOOTSTRAP =>
            "RTCK.Set.UserKnowledgeBootstrap".Translate();

        /// <summary>按钮说明：一次性迁移当前存档的玩家自建条目。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_BOOTSTRAP_TIP =>
            "RTCK.Set.UserKnowledgeBootstrapTip".Translate();

        /// <summary>设置页可见提示：迁移可能误伤其他 mod 自动生成的常识条目。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_MIGRATION_WARNING =>
            "RTCK.Set.UserKnowledgeMigrationWarning".Translate();

        /// <summary>迁移结果提示。{0}=条数。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_BOOTSTRAP_RESULT_FORMAT =>
            "RTCK.Set.UserKnowledgeBootstrapResultFormat".Translate();

        /// <summary>按钮：清空旧版本回收记录。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_CLEAR_RETIRED =>
            "RTCK.Set.UserKnowledgeClearRetired".Translate();

        /// <summary>按钮说明：清空后旧条目可能被内置库补回。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_CLEAR_RETIRED_TIP =>
            "RTCK.Set.UserKnowledgeClearRetiredTip".Translate();

        /// <summary>清空回收记录结果提示。</summary>
        public static string MOD_SETTINGS_USER_KNOWLEDGE_CLEAR_RETIRED_RESULT =>
            "RTCK.Set.UserKnowledgeClearRetiredResult".Translate();

        /// <summary>导航子项：用户库（跨存档）。</summary>
        public static string MANAGER_NAV_USER_LIBRARY => "RTCK.Mgr.NavUserLibrary".Translate();

        /// <summary>列表行后缀：该条目位于用户库。</summary>
        public static string MANAGER_CROSS_SAVE_SUFFIX => "RTCK.Mgr.CrossSaveSuffix".Translate();

        /// <summary>导入框复选框：同时存入玩家常识库。</summary>
        public static string IMPORTER_SAVE_TO_USER_LIBRARY =>
            "RTCK.Imp.SaveToUserLibrary".Translate();

        /// <summary>导入框复选框说明。</summary>
        public static string IMPORTER_SAVE_TO_USER_LIBRARY_TIP =>
            "RTCK.Imp.SaveToUserLibraryTip".Translate();

        /// <summary>导入框：写入用户库的结果提示。{0}=条数。</summary>
        public static string IMPORTER_USER_LIBRARY_RESULT_FORMAT =>
            "RTCK.Imp.UserLibraryResultFormat".Translate();

        #endregion
    }
}
