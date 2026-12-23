using System;
using System.Collections.Generic;
using VpProj.Edit.Model;

namespace VpProj.Edit.Interop
{
    /// <summary>
    /// 放映视图：编辑模块把自身模型投影成放映只读模型。投影逐字段映射，不做重排与丢弃；
    /// 放映只读此处产出的结构，不持有 <see cref="SlideDeck"/>，因此编辑的后续改动只能经再次投影进入放映。
    /// </summary>
    public static class DeckPresenter
    {
        public static PresentedDeck Project(SlideDeck deck) => Project(deck, null);

        /// <param name="indices">只投影这些页（按给定次序，放映里重新从 0 编号）；null 表示全部。用于放映时跳过隐藏页。</param>
        public static PresentedDeck Project(SlideDeck deck, IReadOnlyList<int> indices)
        {
            if (deck == null) throw new ArgumentNullException(nameof(deck));
            var count = indices?.Count ?? deck.Slides.Count;
            var slides = new List<PresentedSlide>(count);
            for (var i = 0; i < count; i++)
            {
                var slide = deck.Slides[indices == null ? i : indices[i]];
                var objects = new List<PresentedObject>(slide.Objects.Count);
                foreach (var o in slide.Objects) objects.Add(ProjectObject(o));
                slides.Add(new PresentedSlide(slide.Id, i, slide.Transition, slide.Notes, objects));
            }
            return new PresentedDeck(DeckContract.Version, deck.Revision, deck.Size.Cx, deck.Size.Cy, slides);
        }

        private static PresentedObject ProjectObject(SlideObject o)
        {
            var paragraphs = new List<TextParagraph>(o.Paragraphs.Count);
            foreach (var p in o.Paragraphs) paragraphs.Add(p.Clone());
            return new PresentedObject(
                o.Id,
                o.Kind.ToString(),
                o.Placeholder.ToString(),
                o.Geometry?.ToString() ?? string.Empty,
                o.Bounds,
                o.FillColor,
                o.LineColor,
                o.LineWidthEmu,
                o.MediaPartName,
                o.PlainText,
                paragraphs);
        }

        /// <summary>
        /// 放映侧入口自检：确认放映视图来自当前契约版本、字段集合完整、版本号非负。
        /// 不一致时返回原因（非 null），放映页必须拒绝启动，不允许以旧字段解释新模型。
        /// </summary>
        public static string VerifyContract(PresentedDeck view)
        {
            if (view == null) return "放映视图为空";
            var versionProblems = VpProj.Contracts.SharedDeckModel.VerifyVersion(view.ContractVersion);
            if (versionProblems.Count > 0) return string.Join("；", versionProblems);
            var fieldProblems = VpProj.Contracts.SharedDeckModel.Verify(DeckContract.FieldDescriptors);
            if (fieldProblems.Count > 0) return "放映视图字段与契约不符：" + string.Join("；", fieldProblems);
            if (view.Revision < 0) return "版本号非法：" + view.Revision;
            if (view.SlideCx <= 0 || view.SlideCy <= 0) return "页面尺寸非法";
            if (view.Slides == null) return "页集合缺失";
            for (var i = 0; i < view.Slides.Count; i++)
            {
                var slide = view.Slides[i];
                if (slide == null) return "第 " + (i + 1) + " 页为空";
                if (slide.Index != i) return "第 " + (i + 1) + " 页顺序号不一致：" + slide.Index;
                foreach (var o in slide.Objects)
                    if (o == null) return "第 " + (i + 1) + " 页存在空对象";
            }
            return null;
        }

        /// <summary>
        /// 双向一致性核对：编辑模型 → 放映视图 → 按字段回读，逐字段比对。
        /// 任一处不等即视为“编辑所见≠放映所得”，返回失败原因（供保存前自检与测试共用）。
        /// </summary>
        public static string Verify(SlideDeck deck)
        {
            var view = Project(deck);
            if (view.ContractVersion != DeckContract.Version)
                return "契约版本不一致：" + view.ContractVersion;
            if (view.Revision != deck.Revision)
                return "版本号不一致：" + view.Revision + "≠" + deck.Revision;
            if (view.SlideCx != deck.Size.Cx || view.SlideCy != deck.Size.Cy)
                return "页面尺寸不一致";
            if (view.Slides.Count != deck.Slides.Count)
                return $"页数不一致：放映{view.Slides.Count}≠编辑{deck.Slides.Count}";

            for (var i = 0; i < deck.Slides.Count; i++)
            {
                var edit = deck.Slides[i];
                var show = view.Slides[i];
                if (show.Id != edit.Id || show.Index != i)
                    return $"第 {i + 1} 页身份/顺序不一致";
                if (ToWire(show.Transition) != ToWire(edit.Transition))
                    return $"第 {i + 1} 页切换效果不一致";
                if ((show.Notes ?? string.Empty) != (edit.Notes ?? string.Empty))
                    return $"第 {i + 1} 页备注不一致";
                if (show.Objects.Count != edit.Objects.Count)
                    return $"第 {i + 1} 页对象数不一致：放映{show.Objects.Count}≠编辑{edit.Objects.Count}";

                for (var k = 0; k < edit.Objects.Count; k++)
                {
                    var eo = edit.Objects[k];
                    var po = show.Objects[k];
                    var where = $"第 {i + 1} 页第 {k + 1} 个对象";
                    if (po.Id != eo.Id) return where + "身份不一致";
                    if (po.Kind != eo.Kind.ToString()) return where + "类型不一致";
                    if (po.Placeholder != eo.Placeholder.ToString()) return where + "占位符不一致";
                    if (po.Geometry != (eo.Geometry?.ToString() ?? string.Empty)) return where + "形状不一致";
                    if (!po.Bounds.Equals(eo.Bounds)) return where + "位置尺寸不一致";
                    if (po.FillColor != eo.FillColor) return where + "填充色不一致";
                    if (po.LineColor != eo.LineColor) return where + "描边色不一致";
                    if (po.LineWidthEmu != eo.LineWidthEmu) return where + "描边宽度不一致";
                    if (po.MediaPartName != eo.MediaPartName) return where + "图片部件不一致";
                    if (po.Text != eo.PlainText) return where + "文本不一致";
                    if (po.Paragraphs.Count != eo.Paragraphs.Count) return where + "段落数不一致";
                    for (var pi = 0; pi < eo.Paragraphs.Count; pi++)
                        if (!po.Paragraphs[pi].StructurallyEquals(eo.Paragraphs[pi])) return where + "段落级别/符号/文本不一致";
                }
            }
            return null;
        }

        private static string ToWire(string transition) => string.IsNullOrEmpty(transition) ? "-" : transition;
    }
}