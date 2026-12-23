using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Contracts
{
    /// <summary>
    /// 共享文稿模型契约（编辑模块 ISlideEditor 与放映模块 ShowRunner 之间）。
    ///
    /// 约束：编辑与播放必须基于同一份内存文稿模型交互，数据状态同步；放映启动即取快照，
    /// 之后编辑不改变本次放映画面；放映侧只读，不修改文稿模型结构。
    ///
    /// 字段清单以“类型:属性名”表示，是两端共同编译的唯一来源：编辑侧投影（DeckPresenter）与
    /// 放映侧启动校验（ShowRunner）都调用此处，任何一侧新增/改名/删除字段而未同步，编译或启动即失败，
    /// 不允许出现“以旧字段解释新模型”的静默不一致。
    /// </summary>
    public static class SharedDeckModel
    {
        /// <summary>契约版本。改动字段集合必须同时提升此版本，版本不一致时放映在启动阶段拒绝。</summary>
        public const string Version = "1.1.0";

        /// <summary>演示文稿层字段（顺序即文档呈现顺序）。</summary>
        public static readonly IReadOnlyList<string> DeckFields = new[]
        {
            "deck:contractVersion", "deck:revision", "deck:slideCx", "deck:slideCy", "deck:slides",
        };

        /// <summary>页面层字段。</summary>
        public static readonly IReadOnlyList<string> SlideFields = new[]
        {
            "slide:id", "slide:index", "slide:transition", "slide:notes", "slide:objects",
        };

        /// <summary>页内对象层字段。</summary>
        public static readonly IReadOnlyList<string> ObjectFields = new[]
        {
            "object:id", "object:kind", "object:placeholder", "object:geometry", "object:bounds",
            "object:fillColor", "object:lineColor", "object:lineWidthEmu", "object:mediaPartName",
            "object:text", "object:paragraphs", "object:hasText",
        };

        /// <summary>全量字段清单（放映侧只允许读取此处列出的字段）。</summary>
        public static readonly IReadOnlyList<string> Fields =
            DeckFields.Concat(SlideFields).Concat(ObjectFields).ToArray();

        /// <summary>字段所属层级：层次名 → 该层字段（用于按层核对与生成说明）。</summary>
        public static IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> ByLevel() =>
            new[]
            {
                new KeyValuePair<string, IReadOnlyList<string>>("文稿", DeckFields),
                new KeyValuePair<string, IReadOnlyList<string>>("页面", SlideFields),
                new KeyValuePair<string, IReadOnlyList<string>>("页内对象", ObjectFields),
            };

        /// <summary>
        /// 核对投影方注册的字段清单与本契约是否完全一致（集合相同，不看去重顺序之外的排列）。
        /// 返回不一致项描述；空表示一致。
        /// </summary>
        public static IReadOnlyList<string> Verify(IReadOnlyList<string> registeredFields)
        {
            var problems = new List<string>();
            if (registeredFields == null)
            {
                problems.Add("投影方未注册字段清单");
                return problems;
            }

            var registered = new HashSet<string>(registeredFields, StringComparer.Ordinal);
            var expected = new HashSet<string>(Fields, StringComparer.Ordinal);
            foreach (var missing in Fields.Where(f => !registered.Contains(f)))
                problems.Add("投影方缺少字段：" + missing);
            foreach (var extra in registeredFields.Where(f => !expected.Contains(f)))
                problems.Add("投影方多出契约外字段：" + extra);
            if (registeredFields.Count != registered.Count)
                problems.Add("投影方字段清单存在重复项");
            return problems;
        }

        /// <summary>
        /// 核对两端声明的版本：空值、不等、或与契约常量不符均判失败（放映必须在启动阶段拒绝）。
        /// </summary>
        public static IReadOnlyList<string> VerifyVersion(string declaredVersion)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(declaredVersion)) problems.Add("未声明契约版本");
            else if (!string.Equals(declaredVersion, Version, StringComparison.Ordinal))
                problems.Add("契约版本不一致：放映侧 " + Version + " / 文稿侧 " + declaredVersion);
            return problems;
        }
    }
}