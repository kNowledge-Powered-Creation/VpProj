using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VpProj.Edit.Model;
using VpProj.Edit.Ooxml;
using Cpart = VpProj.Edit.Ooxml.SlidePartWriter;

namespace VpProj.Edit.Session
{
    /// <summary>
    /// 编辑模块对外能力的唯一实现：<see cref="ISlideEditor"/>。
    /// 边界约束在本类内落实为可检查的不变量：
    /// ① 文件访问只经 <see cref="IPresentationStore"/>（不直接碰 ZIP/XML 文件）；
    /// ② 模型修改只在指令内部发生，且每条指令先拍快照、失败即回滚；
    /// ③ 每页归属单一母版，模块内不存在“新建母版”的入口；
    /// ④ 正文级别上限 5 级，越界指令被拒绝而非截断。
    /// </summary>
    public sealed partial class SlideEditorSession : ISlideEditor, IEditHistory, ISlideEditorExtras, Collaboration.ISessionMediaSource
    {
        public const int MaxParagraphLevel = 5;

        /// <summary>当前实现版本；与放映侧契约版本相互独立（契约版本由 DeckContract.Version 维护）。</summary>
        public const string ImplementationVersion = "1.0.0";

        private readonly IPresentationStore _store;
        private readonly UndoStack _undo = new UndoStack();
        private long _revision;

        /// <summary>连续键入的合并窗口（毫秒）：窗口内对同一对象的文本提交视为一次编辑。</summary>
        public const long TextMergeWindowMs = 1500;

        private readonly Func<long> _clockMs;

        /// <summary>
        /// 时钟可注入：合并窗口按“距上次同类提交经过的时间”判定，不读系统绝对计时值。
        /// 系统计时值（<see cref="Environment.TickCount64"/>）在 Windows 与 macOS 上的量程与起点不同，
        /// 用绝对值做整除分窗会令窗口边界随平台漂移（同一串键入在一端合并、另一端拆成多步）。
        /// </summary>
        public SlideEditorSession(IPresentationStore store) : this(store, null) { }

        public SlideEditorSession(IPresentationStore store, Func<long> clockMilliseconds)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _clockMs = clockMilliseconds ?? (() => Environment.TickCount64);
            Deck = new SlideDeck();
        }

        public SlideDeck Deck { get; }

        // ------------------------------------------------------------------ 幻灯片增删与顺序

        public EditResult AddSlide(Guid? afterSlideId, SlideLayoutKind layout)
        {
            if (!Enum.IsDefined(typeof(SlideLayoutKind), layout))
                return EditResult.Fail(EditErrorCode.NotSupported, "不支持的版式类型");

            var snapshot = TakeSnapshot();
            int insertAt;
            if (afterSlideId.HasValue)
            {
                var idx = Deck.IndexOf(afterSlideId.Value);
                if (idx < 0)
                {
                    Rollback(snapshot);
                    return EditResult.Fail(EditErrorCode.NotTarget, "插入位置所在页不存在");
                }
                insertAt = idx + 1;
            }
            else
            {
                insertAt = Deck.Slides.Count;
            }

            var slide = CreateSlide(layout);
            Deck.Slides.Insert(insertAt, slide);
            Commit("插入幻灯片", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success($"已插入“{LayoutCaption(layout)}”版式幻灯片，位于第 {insertAt + 1} 页");
            result.SlideOrder = Order();
            result.AffectedObjectIds = new[] { slide.Id };
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult DeleteSlide(Guid slideId)
        {
            var idx = Deck.IndexOf(slideId);
            if (idx < 0) return EditResult.Fail(EditErrorCode.NotTarget, "要删除的幻灯片不存在");
            if (Deck.Slides.Count <= 1)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "演示文稿至少需要保留一页，最后一页不能删除");

            var snapshot = TakeSnapshot();
            Deck.Slides.RemoveAt(idx);
            Commit("删除幻灯片", RollbackKey(snapshot), snapshot);

            var next = Deck.Slides[Math.Min(idx, Deck.Slides.Count - 1)];
            var result = EditResult.Success($"已删除第 {idx + 1} 页，当前选中第 {Math.Min(idx, Deck.Slides.Count - 1) + 1} 页");
            result.SlideOrder = Order();
            result.AffectedObjectIds = new[] { next.Id };
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult MoveSlide(Guid slideId, int targetIndex)
        {
            var idx = Deck.IndexOf(slideId);
            if (idx < 0) return EditResult.Fail(EditErrorCode.NotTarget, "要移动的幻灯片不存在");
            if (targetIndex < 0 || targetIndex >= Deck.Slides.Count)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "目标位置超出页面范围");

            if (targetIndex == idx)
            {
                var noop = EditResult.Success("位置未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }

            var snapshot = TakeSnapshot();
            var slide = Deck.Slides[idx];
            Deck.Slides.RemoveAt(idx);
            Deck.Slides.Insert(targetIndex, slide);
            // 位置移动类连续操作合并为一步（撤销粒度与 PowerPoint 拖拽一致）。
            Commit("移动幻灯片", "move:" + slideId, snapshot);

            var result = EditResult.Success($"已将幻灯片移动到第 {targetIndex + 1} 页");
            result.SlideOrder = Order();
            result.AffectedObjectIds = new[] { slideId };
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult DuplicateSlide(Guid slideId)
        {
            var idx = Deck.IndexOf(slideId);
            if (idx < 0) return EditResult.Fail(EditErrorCode.NotTarget, "要复制的幻灯片不存在");

            var snapshot = TakeSnapshot();
            // 副本必须是新页身份：同 id 页在模型与放映视图里无法与源页区分。
            var copy = Deck.Slides[idx].CloneAsNew(Guid.NewGuid());
            Deck.Slides.Insert(idx + 1, copy);
            Commit("复制幻灯片", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success($"已复制为第 {idx + 2} 页");
            result.SlideOrder = Order();
            result.AffectedObjectIds = new[] { copy.Id };
            result.Revision = BumpRevision();
            return result;
        }

        // ------------------------------------------------------------------ 文本与图形

        public EditResult SetText(TextEditRequest request)
        {
            if (request?.Paragraphs == null) return EditResult.Fail(EditErrorCode.NotSupported, "文本内容不能为空");
            var slide = Deck.FindSlide(request.SlideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var obj = slide.Objects.FirstOrDefault(o => o.Id == request.ObjectId);
            if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            if (!obj.IsTextBearing) return EditResult.Fail(EditErrorCode.NotSupported, "图片不支持文本编辑");

            foreach (var p in request.Paragraphs)
            {
                if (p == null) return EditResult.Fail(EditErrorCode.NotSupported, "段落不能为 null");
                if (p.Level < 1 || p.Level > MaxParagraphLevel)
                    return EditResult.Fail(EditErrorCode.ConstraintViolated,
                        $"正文最多 {MaxParagraphLevel} 级缩进，当前为第 {p.Level} 级");
            }

            if (StructurallyEqual(obj.Paragraphs, request.Paragraphs))
            {
                var noop = EditResult.Success("文本未变化");
                noop.AffectedObjectIds = new[] { obj.Id };
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }

            var snapshot = TakeSnapshot();
            obj.Paragraphs.Clear();
            foreach (var p in request.Paragraphs) obj.Paragraphs.Add(p.Clone());
            // 文本编辑是高频、可连续合并的编辑：同一时刻内的连续提交合并为一步，
            // 与“拖动位置合并”一致，避免一次连续键入占满撤销栈。
            Commit("编辑文本", request.NoMerge ? null : MergeKeyOfText(request.ObjectId), snapshot);

            var result = EditResult.Success($"已更新文本（{obj.Paragraphs.Count} 段）");
            result.AffectedObjectIds = new[] { obj.Id };
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult InsertObject(Guid slideId, SlideObjectKind kind, ShapeGeometry? geometry, SlideRect bounds)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (kind != SlideObjectKind.TextBox && kind != SlideObjectKind.Shape)
                return EditResult.Fail(EditErrorCode.NotSupported, "此入口只插入文本框或形状");
            if (kind == SlideObjectKind.Shape && (!geometry.HasValue || !Enum.IsDefined(typeof(ShapeGeometry), geometry.Value)))
                return EditResult.Fail(EditErrorCode.NotSupported, "不支持的形状类型");
            var isLine = kind == SlideObjectKind.Shape && (geometry == ShapeGeometry.Line || geometry == ShapeGeometry.Arrow);
            // 直线允许宽或高为 0（水平线 / 垂直线），但不能两者都为 0。
            if (isLine ? (bounds.Cx < 0 || bounds.Cy < 0 || bounds.Cx + bounds.Cy <= 0) : bounds.IsEmpty)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "插入尺寸必须大于 0");

            var snapshot = TakeSnapshot();
            // 形状默认样式取自主题：主色的浅色调填充、主色描边（换主题时随主题色同步）；直线只有描边；文本框无填充无描边。
            var obj = new SlideObject(Guid.NewGuid(), kind)
            {
                Geometry = kind == SlideObjectKind.Shape ? geometry : null,
                Bounds = bounds,
                FillColor = kind == SlideObjectKind.Shape && !isLine ? Theme.TintOf(Deck.Theme.Accent1) : null,
                LineColor = kind == SlideObjectKind.Shape ? Deck.Theme.Accent1 : null,
                LineWidthEmu = isLine ? 19050L : 12700L,
            };
            slide.Objects.Add(obj);
            Commit("插入" + (kind == SlideObjectKind.TextBox ? "文本框" : "形状"), RollbackKey(snapshot), snapshot);

            var result = EditResult.Success(kind == SlideObjectKind.TextBox ? "已插入文本框，当前为对象选中态" : "已插入形状，当前为对象选中态");
            result.AffectedObjectIds = new[] { obj.Id };
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult InsertPicture(InsertPictureRequest request)
        {
            if (request?.Content == null || request.Content.Length == 0)
                return EditResult.Fail(EditErrorCode.NotSupported, "图片内容为空");
            if (request.PixelCx <= 0 || request.PixelCy <= 0)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "图片像素尺寸无效");
            var slide = Deck.FindSlide(request.SlideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (!MediaFormats.TryGet(request.Format, out var ext))
                return EditResult.Fail(EditErrorCode.NotSupported, "不支持的图片格式");

            var snapshot = TakeSnapshot();
            // 内容相同的图片复用同一个媒体部件；否则取“全包已用序号之外”的新名字，不覆盖原文件里的图片。
            var partName = FindSameMedia(request.Content, ext);
            if (partName == null)
            {
                _mediaCounter = Math.Max(_mediaCounter + 1, NextFreeMediaIndex());
                partName = "/ppt/media/image" + _mediaCounter + "." + ext;
                _media[partName] = (byte[])request.Content.Clone();
            }

            var bounds = request.FitToCanvas
                ? FitToCanvas(request.PixelCx, request.PixelCy)
                : new SlideRect(838200, 1825625, request.PixelCx * 9525L, request.PixelCy * 9525L);

            var obj = new SlideObject(Guid.NewGuid(), SlideObjectKind.Picture)
            {
                Bounds = bounds,
                MediaPartName = partName,
                PixelCx = request.PixelCx,
                PixelCy = request.PixelCy,
            };
            slide.Objects.Add(obj);
            Commit("插入图片", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success($"已插入图片（{bounds.Cx}x{bounds.Cy} EMU，等比缩放）");
            result.AffectedObjectIds = new[] { obj.Id };
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult SetObjectStyle(ObjectStyleRequest request)
        {
            if (request == null) return EditResult.Fail(EditErrorCode.NotSupported, "属性请求为空");
            var slide = Deck.FindSlide(request.SlideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var obj = slide.Objects.FirstOrDefault(o => o.Id == request.ObjectId);
            if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");

            if (request.Bounds.HasValue && (obj.IsLine
                    ? (request.Bounds.Value.Cx < 0 || request.Bounds.Value.Cy < 0 || request.Bounds.Value.Cx + request.Bounds.Value.Cy <= 0)
                    : request.Bounds.Value.IsEmpty))
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "对象尺寸必须大于 0");
            if (request.FillColor != null && !IsRgb(request.FillColor))
                return EditResult.Fail(EditErrorCode.NotSupported, "填充色须为 6 位十六进制，例如 9F67D2");
            if (request.LineColor != null && !IsRgb(request.LineColor))
                return EditResult.Fail(EditErrorCode.NotSupported, "描边色须为 6 位十六进制，例如 9F67D2");
            if (request.LineWidthEmu.HasValue && request.LineWidthEmu.Value <= 0)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "描边宽度必须大于 0");

            var snapshot = TakeSnapshot();
            if (request.Bounds.HasValue) obj.Bounds = request.Bounds.Value;
            if (request.ClearFill) obj.FillColor = null;
            else if (request.FillColor != null) obj.FillColor = request.FillColor.ToUpperInvariant();
            if (request.ClearLine) obj.LineColor = null;
            else if (request.LineColor != null) obj.LineColor = request.LineColor.ToUpperInvariant();
            if (request.LineWidthEmu.HasValue) obj.LineWidthEmu = request.LineWidthEmu.Value;
            // 只改位置 / 大小（拖动、缩放）：每次提交都是独立的一步撤销（与 PowerPoint 一致），不合并。
            // 改颜色 / 描边等仍按对象合并，避免连续微调刷屏。
            var boundsOnly = request.Bounds.HasValue && request.FillColor == null && !request.ClearFill
                && request.LineColor == null && !request.ClearLine && !request.LineWidthEmu.HasValue;
            Commit("设置对象格式", boundsOnly ? RollbackKey(snapshot) : "style:" + request.ObjectId, snapshot);

            var result = EditResult.Success("已应用对象格式");
            result.AffectedObjectIds = new[] { obj.Id };
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult DeleteObject(Guid slideId, Guid objectId)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var idx = slide.Objects.FindIndex(o => o.Id == objectId);
            if (idx < 0) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");

            var snapshot = TakeSnapshot();
            var removed = slide.Objects[idx];
            slide.Objects.RemoveAt(idx);
            if (removed.Kind == SlideObjectKind.Picture && !MediaStillReferenced(removed.MediaPartName))
                _media.Remove(removed.MediaPartName);
            Commit("删除对象", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success("已删除对象");
            result.AffectedObjectIds = new[] { objectId };
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        // ------------------------------------------------------------------ 版式 / 主题 / 页面设置

        public EditResult ApplyLayout(Guid slideId, SlideLayoutKind layout)
        {
            if (!Enum.IsDefined(typeof(SlideLayoutKind), layout))
                return EditResult.Fail(EditErrorCode.NotSupported, "不支持的版式类型");
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");

            var snapshot = TakeSnapshot();
            var changes = PlaceholderReconciler.Apply(slide, layout, Cpart.LayoutPlaceholders(layout), LayoutPartNameOf(layout), Deck.Size);
            ApplyBackdrop(slide, false);
            Commit("切换版式", RollbackKey(snapshot), snapshot);

            var materialized = changes.Count(c => c.Outcome == PlaceholderReconcile.MaterializedAsTextBox);
            var message = materialized == 0
                ? $"已切换为“{Cpart.LayoutDisplayName(layout)}”版式"
                : $"已切换为“{Cpart.LayoutDisplayName(layout)}”版式，{materialized} 处无对应占位符的内容已转为文本框";
            var result = EditResult.Success(message);
            result.PlaceholderChanges = changes;
            result.SlideOrder = Order();
            result.AffectedObjectIds = slide.Objects.Select(o => o.Id).ToArray();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult ApplyTheme(ThemeRequest request)
        {
            if (request == null) return EditResult.Fail(EditErrorCode.NotSupported, "主题请求为空");
            foreach (var color in new[] { request.Accent1, request.Accent2, request.Accent3 })
                if (color != null && !IsRgb(color))
                    return EditResult.Fail(EditErrorCode.NotSupported, "主题色须为 6 位十六进制，例如 9F67D2");
            if (string.IsNullOrWhiteSpace(request.MajorFont) && string.IsNullOrWhiteSpace(request.MinorFont)
                && request.Accent1 == null && request.Accent2 == null && request.Accent3 == null)
                return EditResult.Fail(EditErrorCode.NotSupported, "主题修改内容为空");

            var snapshot = TakeSnapshot();
            var theme = Deck.Theme;
            var oldAccent1 = theme.Accent1;
            if (request.Accent1 != null) theme.Accent1 = request.Accent1.ToUpperInvariant();
            if (request.Accent2 != null) theme.Accent2 = request.Accent2.ToUpperInvariant();
            if (request.Accent3 != null) theme.Accent3 = request.Accent3.ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(request.MajorFont)) theme.MajorFont = request.MajorFont.Trim();
            if (!string.IsNullOrWhiteSpace(request.MinorFont)) theme.MinorFont = request.MinorFont.Trim();
            theme.Revision++;

            // 主题色同步：已直接引用旧 Accent1 的对象跟随切换，避免“主题改了但页面上还是旧紫”。
            var retinted = 0;
            if (request.Accent1 != null)
            {
                foreach (var s in Deck.Slides)
                {
                    foreach (var o in s.Objects)
                    {
                        if (string.Equals(o.FillColor, oldAccent1, StringComparison.OrdinalIgnoreCase))
                        {
                            o.FillColor = theme.Accent1;
                            retinted++;
                        }
                        else if (string.Equals(o.FillColor, Theme.TintOf(oldAccent1), StringComparison.OrdinalIgnoreCase))
                        {
                            // 默认形状的浅色填充跟着主色走（不计入“引用品牌色”的对象数）。
                            o.FillColor = Theme.TintOf(theme.Accent1);
                        }
                        if (string.Equals(o.LineColor, oldAccent1, StringComparison.OrdinalIgnoreCase))
                        {
                            o.LineColor = theme.Accent1;
                            retinted++;
                        }
                    }
                }
            }
            Commit("修改主题", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success(retinted == 0 ? "已更新主题" : $"已更新主题，{retinted} 处引用品牌色的对象同步变更");
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult ApplyPageSetup(PageSetupRequest request)
        {
            if (request == null || request.Cx <= 0 || request.Cy <= 0)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "页面尺寸必须大于 0");
            if (request.Cx == Deck.Size.Cx && request.Cy == Deck.Size.Cy)
            {
                var noop = EditResult.Success("页面尺寸未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }

            var snapshot = TakeSnapshot();
            // 与 PowerPoint 的“确保适合”一致：占位符随版式按宽、高比例伸缩；
            // 其余对象（形状、图片、文本框、线条）等比缩放，中心点按比例落到新页面上，内容不会跑到页面外。
            var sx = (double)request.Cx / Deck.Size.Cx;
            var sy = (double)request.Cy / Deck.Size.Cy;
            var uniform = Math.Min(sx, sy);
            foreach (var slide in Deck.Slides)
                foreach (var o in slide.Objects)
                {
                    var b = o.Bounds;
                    if (o.Kind == SlideObjectKind.Placeholder)
                    {
                        o.Bounds = new SlideRect((long)Math.Round(b.X * sx), (long)Math.Round(b.Y * sy),
                            (long)Math.Round(b.Cx * sx), (long)Math.Round(b.Cy * sy));
                        continue;
                    }
                    var w = (long)Math.Round(b.Cx * uniform);
                    var h = (long)Math.Round(b.Cy * uniform);
                    var cx = (b.X + b.Cx / 2.0) * sx;
                    var cy = (b.Y + b.Cy / 2.0) * sy;
                    o.Bounds = new SlideRect((long)Math.Round(cx - w / 2.0), (long)Math.Round(cy - h / 2.0), w, h);
                }
            Deck.Size = new SlideSize(request.Cx, request.Cy);
            Commit("幻灯片大小", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success($"页面尺寸已设为 {request.Cx}x{request.Cy} EMU");
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult SetTransition(Guid slideId, string transition)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (!string.IsNullOrEmpty(transition) && !Transitions.IsKnown(transition))
                return EditResult.Fail(EditErrorCode.NotSupported, $"不支持的切换效果：{transition}");

            var snapshot = TakeSnapshot();
            slide.Transition = string.IsNullOrEmpty(transition) ? null : transition; // 每页至多一个，覆盖旧值
            Commit("设置切换效果", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success(string.IsNullOrEmpty(transition) ? "已取消切换效果" : $"已设置切换效果：{Transitions.DisplayName(transition)}");
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        /// <summary>演讲者备注上限：单页备注按字符计的合理上限，超出直接拒绝而不是静默截断。</summary>
        public const int MaxNotesLength = 32000;

        public EditResult SetNotes(Guid slideId, string notes)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var value = (notes ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            if (value.Length > MaxNotesLength)
                return EditResult.Fail(EditErrorCode.NotSupported, "备注过长：单页最多 " + MaxNotesLength + " 个字符");

            var snapshot = TakeSnapshot();
            slide.Notes = value;
            Commit("编辑备注", RollbackKey(snapshot), snapshot);

            var result = EditResult.Success(value.Length == 0 ? "已清除备注" : "已保存备注");
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        // ------------------------------------------------------------------ 查找 / 替换（仅幻灯片正文）

        public FindResult Find(FindRequest request)
        {
            if (string.IsNullOrEmpty(request?.Needle))
                return new FindResult(false, "查找内容不能为空");

            var matches = new List<TextMatch>();
            for (var i = 0; i < Deck.Slides.Count; i++)
            {
                var slide = Deck.Slides[i];
                if (request.SlideId.HasValue && slide.Id != request.SlideId.Value) continue;
                foreach (var obj in slide.Objects)
                {
                    for (var p = 0; p < obj.Paragraphs.Count; p++)
                    {
                        var text = obj.Paragraphs[p].Text;
                        var start = IndexOf(text, request.Needle, request.MatchCase, 0);
                        while (start >= 0)
                        {
                            matches.Add(new TextMatch
                            {
                                SlideId = slide.Id,
                                ObjectId = obj.Id,
                                ParagraphIndex = p,
                                Start = start,
                                Length = request.Needle.Length,
                                Text = request.Needle,
                            });
                            start = IndexOf(text, request.Needle, request.MatchCase, start + request.Needle.Length);
                        }
                    }
                }
            }

            var result = new FindResult(true, matches.Count == 0 ? "未找到匹配内容" : $"找到 {matches.Count} 处匹配");
            result.Matches = matches;
            return result;
        }

        public ReplaceResult ReplaceAll(ReplaceRequest request)
        {
            if (string.IsNullOrEmpty(request?.Needle))
                return new ReplaceResult(false, "替换内容不能为空", 0);
            var replacement = request.Replacement ?? string.Empty;

            var hits = Find(new FindRequest { Needle = request.Needle, MatchCase = request.MatchCase, SlideId = request.SlideId });
            if (hits.Matches.Count == 0) return new ReplaceResult(true, "未找到匹配内容", 0);

            var snapshot = TakeSnapshot();
            var count = 0;
            foreach (var slide in Deck.Slides)
            {
                if (request.SlideId.HasValue && slide.Id != request.SlideId.Value) continue;
                foreach (var obj in slide.Objects)
                {
                    foreach (var paragraph in obj.Paragraphs)
                    {
                        var text = paragraph.Text;
                        var comparison = request.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                        var replaced = ReplaceOrdinal(text, request.Needle, replacement, comparison, out var n);
                        if (n == 0) continue;
                        paragraph.Text = replaced;
                        count += n;
                    }
                }
            }
            Commit("查找替换", RollbackKey(snapshot), snapshot);

            var result = new ReplaceResult(true, $"已替换 {count} 处", count) { Revision = BumpRevision() };
            return result;
        }

        // ------------------------------------------------------------------ 撤销 / 恢复

        public EditResult Undo()
        {
            var step = _undo.PopUndo();
            if (step == null) return EditResult.Fail(EditErrorCode.NotTarget, "没有可撤销的操作");
            step.Undo();
            var result = EditResult.Success("已撤销：" + step.Label);
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        public EditResult Redo()
        {
            var step = _undo.PopRedo();
            if (step == null) return EditResult.Fail(EditErrorCode.NotTarget, "没有可恢复的操作");
            step.Redo();
            var result = EditResult.Success("已恢复：" + step.Label);
            result.SlideOrder = Order();
            result.Revision = BumpRevision();
            return result;
        }

        /// <summary>撤销栈当前步数（自检与界面提示用；不属于对外编辑指令面）。</summary>
        public int UndoDepth => _undo.Count;

        /// <summary>恢复栈当前步数（同上）。</summary>
        public int RedoDepth => _undo.RedoCount;

        // ------------------------------------------------------------------ 打开 / 保存（只经 IPresentationStore）

        public OpenResult Open(string path)
        {
            try
            {
                var deck = _store.Load(path, out var title, out var author, out var size);
                if (deck == null) return new OpenResult(false, "文件读写模块未返回文稿模型");

                Deck.Slides.Clear();
                foreach (var s in deck.Slides) Deck.Slides.Add(s.Clone());
                Deck.Theme = deck.Theme.Clone();
                Deck.MediaBlobs = new Dictionary<string, byte[]>(deck.MediaBlobs, StringComparer.OrdinalIgnoreCase);
                _media = new Dictionary<string, byte[]>(deck.MediaBlobs, StringComparer.OrdinalIgnoreCase);
                Deck.Size = size;
                Deck.Title = title;
                Deck.Author = author;
                Deck.Source = deck.Source;
                _undo.Clear();
                // 包内图片在 Deck.MediaBlobs / Deck.Source 里；_media 只放本次会话新插入的图片。
                _media.Clear();
                _mediaCounter = 0;
                _revision++;
                Deck.Revision = _revision;
                Deck.SavedRevision = _revision;

                return new OpenResult(true, $"已打开“{title}”，共 {Deck.Slides.Count} 页")
                {
                    Title = title,
                    SlideCount = Deck.Slides.Count,
                    Revision = _revision,
                };
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is InvalidDataException)
            {
                return new OpenResult(false, "文件无法打开：" + ex.Message);
            }
        }

        public SaveResult Save(string path)
        {
            if (string.IsNullOrEmpty(path)) return new SaveResult(false, "保存路径不能为空");
            try
            {
                // 保存期间让模型带上本次会话新插入的图片字节：任何存储实现都能取到，不依赖额外接线。
                var loaded = Deck.MediaBlobs;
                var merged = new Dictionary<string, byte[]>(loaded, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in _media) merged[kv.Key] = kv.Value;
                Deck.MediaBlobs = merged;
                try { _store.Save(Deck, path); }
                finally { Deck.MediaBlobs = loaded; }
                Deck.SavedRevision = _revision;
                return new SaveResult(true, "已保存") { SavedRevision = _revision };
            }
            catch (Exception ex)
            {
                // 任何失败都不能让程序退出：文件是先写临时文件再替换的，失败时原文件保持原样。
                var reason = ex is UnauthorizedAccessException ? "没有写入权限（" + ex.Message + "）"
                    : ex is IOException ? ex.Message
                    : ex.GetType().Name + "：" + ex.Message;
                return new SaveResult(false, "保存失败，原文件未被修改：" + reason + "（目标：" + path + "）");
            }
        }

        // ------------------------------------------------------------------ 内部

        private Dictionary<string, byte[]> _media = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private int _mediaCounter;

        /// <summary>
        /// 下一个可用媒体序号：撤销会整体回滚媒体清单，但序号不随之回退，
        /// 若不比对现存部件名，多次撤销后可能覆盖仍被引用的旧图片部件。
        /// </summary>
        private int NextFreeMediaIndex()
        {
            var taken = new HashSet<int>();
            void Collect(IEnumerable<string> names)
            {
                const string prefix = "/ppt/media/image";
                foreach (var name in names)
                {
                    if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    var end = prefix.Length;
                    while (end < name.Length && char.IsDigit(name[end])) end++;
                    if (end > prefix.Length && end - prefix.Length < 9
                        && int.TryParse(name.Substring(prefix.Length, end - prefix.Length), out var n)) taken.Add(n);
                }
            }
            Collect(_media.Keys);
            Collect(Deck.MediaBlobs.Keys);
            if (Deck.Source != null) Collect(Deck.Source.Parts.Keys);
            var next = 1;
            while (taken.Contains(next)) next++;
            return next;
        }

        /// <summary>本次会话里已插入过内容完全相同的图片时返回它的部件名（同一张图不重复入包）。</summary>
        private string FindSameMedia(byte[] content, string ext)
        {
            foreach (var kv in _media)
            {
                if (kv.Value.Length != content.Length || !kv.Key.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase)) continue;
                var same = true;
                for (var i = 0; i < content.Length && same; i++) same = kv.Value[i] == content[i];
                if (same) return kv.Key;
            }
            return null;
        }
        private long _snapshotSequence;

        /// <summary>媒体部件清单（只读副本）：由文件读写模块在保存时并入包；只经媒体取用接口对外提供。</summary>
        internal IReadOnlyDictionary<string, byte[]> MediaParts
        {
            get
            {
                var merged = new Dictionary<string, byte[]>(Deck.MediaBlobs, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in _media) merged[kv.Key] = kv.Value;
                return merged;
            }
        }

        bool Collaboration.ISessionMediaSource.TryGetMedia(string partName, out byte[] bytes)
        {
            if (partName != null && _media.TryGetValue(partName, out var found))
            {
                bytes = found;
                return true;
            }
            if (partName != null && Deck.MediaBlobs.TryGetValue(partName, out var loaded))
            {
                bytes = loaded;
                return true;
            }
            bytes = null;
            return false;
        }

        private sealed class Snapshot
        {
            public List<Slide> Slides;
            public Theme Theme;
            public SlideSize Size;
            public string Title;
            public string Author;
            public Dictionary<string, byte[]> Media;
            public Dictionary<string, byte[]> Blobs;
            public long Sequence;

            public Action Rollback;
        }

        private Snapshot TakeSnapshot()
        {
            var snap = new Snapshot
            {
                Slides = DeckSnapshot.Copy(Deck.Slides),
                Theme = Deck.Theme.Clone(),
                Size = Deck.Size,
                Title = Deck.Title,
                Author = Deck.Author,
                Media = new Dictionary<string, byte[]>(_media, StringComparer.OrdinalIgnoreCase),
                Blobs = new Dictionary<string, byte[]>(Deck.MediaBlobs, StringComparer.OrdinalIgnoreCase),
                Sequence = ++_snapshotSequence,
            };
            snap.Rollback = () =>
            {
                DeckSnapshot.Restore(Deck, snap.Slides, snap.Theme, snap.Size, snap.Title, snap.Author);
                _media.Clear();
                foreach (var kv in snap.Media) _media.Add(kv.Key, kv.Value);
                Deck.MediaBlobs = new Dictionary<string, byte[]>(snap.Blobs, StringComparer.OrdinalIgnoreCase);
            };
            return snap;
        }

        private void Rollback(Snapshot snapshot)
        {
            snapshot.Rollback();
        }

        /// <summary>
        /// 记录一步可撤销操作。撤销需要“回到操作前”，恢复需要“回到操作后”，
        /// 因此同时持有两份快照：操作前（本参数）与操作完成后重建的一份。
        /// </summary>
        private void Commit(string label, string mergeKey, Snapshot before)
        {
            var after = TakeSnapshot();
            _undo.Push(label, mergeKey,
                () => before.Rollback(),
                () => after.Rollback());
        }

        /// <summary>
        /// 文本编辑的合并键：同一对象、距上次文本提交不超过 <see cref="TextMergeWindowMs"/> 的连续提交合并为一步。
        /// 窗口按“经过时间”判定，与平台计时器起点、量程无关。
        /// </summary>
        private string MergeKeyOfText(Guid objectId)
        {
            var now = _clockMs();
            var elapsed = _lastTextCommitMs.HasValue ? now - _lastTextCommitMs.Value : long.MaxValue;
            if (!_lastTextCommitMs.HasValue || elapsed >= TextMergeWindowMs || elapsed < 0)
            {
                _lastTextCommitMs = now;
                _textMergeRun++;
            }
            else
            {
                _lastTextCommitMs = now;
            }
            return "text:" + objectId.ToString("N") + ":" + _textMergeRun.ToString(CultureInfo.InvariantCulture);
        }

        private long? _lastTextCommitMs;
        private long _textMergeRun;

        private string RollbackKey(Snapshot snapshot) => "rb:" + snapshot.Sequence.ToString(CultureInfo.InvariantCulture);

        private long BumpRevision()
        {
            _revision++;
            Deck.Revision = _revision;
            return _revision;
        }

        private Guid[] Order()
        {
            var order = new Guid[Deck.Slides.Count];
            for (var i = 0; i < order.Length; i++) order[i] = Deck.Slides[i].Id;
            return order;
        }

        /// <summary>
        /// 按页的版式给它配上原文件里的衬底（背景、母版与版式上的装饰）。选哪个版式部件与保存时的规则相同：
        /// 类型相符的版式；没有时新页用第一个版式，换版式的页保持它原来的版式。
        /// </summary>
        private void ApplyBackdrop(Slide slide, bool isNew)
        {
            var source = Deck.Source;
            if (source == null)
            {
                // 新建的文稿没有母版装饰：衬底就是页自己设的背景。
                slide.Backdrop = slide.OwnBackground;
                return;
            }
            Slide original = null;
            if (!isNew && slide.SourcePartName != null) source.Slides.TryGetValue(slide.SourcePartName, out original);
            // 版式没换过的页用它在文件里实际挂着的那个版式部件（同一种版式文件里可能有好几个）。
            var part = original != null && original.Layout == slide.Layout ? original.LayoutPartName : null;
            part ??= source.LayoutPartOfType(Ooxml.SlidePartWriter.LayoutTypeName(slide.Layout));
            if (part == null) part = original != null ? original.LayoutPartName : isNew ? source.FirstLayoutPart() : null;
            slide.Backdrop = source.Compose(part, slide.OwnBackground, slide.HideMasterShapes);
        }

        private Slide CreateSlide(SlideLayoutKind layout)
        {
            var slide = new Slide(Guid.NewGuid(), layout, Deck.MasterPartName) { LayoutPartName = LayoutPartNameOf(layout) };
            ApplyBackdrop(slide, true);
            foreach (var ph in Cpart.LayoutPlaceholders(layout))
            {
                slide.Objects.Add(new SlideObject(Guid.NewGuid(), SlideObjectKind.Placeholder)
                {
                    Placeholder = ph,
                    Bounds = PlaceholderReconciler.DefaultBounds(layout, ph, Deck.Size),
                });
            }
            return slide;
        }

        private static string LayoutPartNameOf(SlideLayoutKind layout) => layout switch
        {
            SlideLayoutKind.TitleLayout => "/ppt/slideLayouts/slideLayout1.xml",
            SlideLayoutKind.TitleAndContent => "/ppt/slideLayouts/slideLayout2.xml",
            SlideLayoutKind.TitleOnly => "/ppt/slideLayouts/slideLayout3.xml",
            _ => "/ppt/slideLayouts/slideLayout4.xml",
        };

        private static string LayoutCaption(SlideLayoutKind layout) => Cpart.LayoutDisplayName(layout);

        private SlideRect FitToCanvas(long pixelCx, long pixelCy)
        {
            // 版心：左右 0.875in、上 1.0in、下 0.5in 的可用区，等比缩放到版心内并居中。
            var margin = SlideRect.FromPoints(0.875 * 72, 1.0 * 72, 0.875 * 72, 0.5 * 72);
            long availCx = Deck.Size.Cx - margin.X - margin.Cx;
            long availCy = Deck.Size.Cy - margin.Y - margin.Cy;
            var scale = Math.Min((double)availCx / pixelCx, (double)availCy / pixelCy);
            long cx = (long)Math.Round(pixelCx * scale);
            long cy = (long)Math.Round(pixelCy * scale);
            return new SlideRect(margin.X + (availCx - cx) / 2, margin.Y + (availCy - cy) / 2, cx, cy);
        }

        private bool MediaStillReferenced(string partName) =>
            Deck.Slides.Any(s => string.Equals(s.OwnBackground?.MediaPartName, partName, StringComparison.OrdinalIgnoreCase)
                || s.Objects.Any(o => string.Equals(o.MediaPartName, partName, StringComparison.OrdinalIgnoreCase)));

        private static bool StructurallyEqual(IReadOnlyList<TextParagraph> a, IReadOnlyList<TextParagraph> b)
        {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++)
                if (!a[i].StructurallyEquals(b[i])) return false;
            return true;
        }

        private static bool IsRgb(string value) =>
            value.Length == 6 && value.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'));

        private static int IndexOf(string haystack, string needle, bool matchCase, int start)
        {
            if (haystack == null || start < 0 || start > haystack.Length - needle.Length) return -1;
            return haystack.IndexOf(needle, start, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }

        private static string ReplaceOrdinal(string text, string needle, string replacement, StringComparison comparison, out int count)
        {
            var result = new System.Text.StringBuilder(text.Length);
            var i = 0;
            count = 0;
            while (i <= text.Length - needle.Length)
            {
                if (string.Compare(text, i, needle, 0, needle.Length, comparison) == 0)
                {
                    result.Append(replacement);
                    i += needle.Length;
                    count++;
                }
                else
                {
                    result.Append(text[i]);
                    i++;
                }
            }
            if (i < text.Length) result.Append(text, i, text.Length - i);
            return result.ToString();
        }
    }

    internal static class MediaFormats
    {
        public static bool TryGet(ImageFormat format, out string extension)
        {
            switch (format)
            {
                case ImageFormat.Png: extension = "png"; return true;
                case ImageFormat.Jpeg: extension = "jpg"; return true;
                case ImageFormat.Gif: extension = "gif"; return true;
                case ImageFormat.Bmp: extension = "bmp"; return true;
                case ImageFormat.Svg: extension = "svg"; return true;
                default: extension = null; return false;
            }
        }
    }

    internal static class Transitions
    {
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "fade", "淡出" },
            { "push", "推入" },
            { "wipe", "擦除" },
            { "split", "分割" },
            { "cover", "覆盖" },
            { "zoom", "缩放" },
        };

        public static bool IsKnown(string id) => Known.ContainsKey(id);
        public static string DisplayName(string id) => Known.TryGetValue(id, out var v) ? v : id;
    }
}