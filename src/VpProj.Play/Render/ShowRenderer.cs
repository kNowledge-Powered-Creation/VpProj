using System;
using System.Collections.Generic;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Play.Platform;

namespace VpProj.Play.Render
{
    /// <summary>
    /// 放映渲染：按“舞台区域 + 一页内容”产出绘制计划。与界面层的编辑画布共用同一套版面换算，
    /// 因此“编辑所见”与“放映所得”位置一致；本类不含任何平台分支。
    /// </summary>
    public static class ShowRenderer
    {
        /// <summary>幻灯片与舞台的换算（等比缩放居中，留 24px 安全边）。</summary>
        public sealed class StageTransform
        {
            public StageTransform(long slideCx, long slideCy, RectD area, double padding = 24)
            {
                if (slideCx <= 0 || slideCy <= 0) throw new ArgumentOutOfRangeException(nameof(slideCx), "页面尺寸非法");
                SlideCx = slideCx;
                SlideCy = slideCy;
                var w = Math.Max(1, area.W - padding * 2);
                var h = Math.Max(1, area.H - padding * 2);
                Scale = Math.Min(w / slideCx, h / slideCy);
                var sw = slideCx * Scale;
                var sh = slideCy * Scale;
                X = area.X + (area.W - sw) / 2;
                Y = area.Y + (area.H - sh) / 2;
                Width = sw;
                Height = sh;
            }

            public long SlideCx { get; }
            public long SlideCy { get; }
            public double Scale { get; }
            public double X { get; }
            public double Y { get; }
            public double Width { get; }
            public double Height { get; }

            public RectD Bounds => new RectD(X, Y, Width, Height);

            /// <summary>幻灯片坐标（EMU）→ 设备无关像素。</summary>
            public RectD ToScreen(SlideRect r) =>
                new RectD(X + r.X * Scale, Y + r.Y * Scale, Math.Max(0, r.Cx * Scale), Math.Max(0, r.Cy * Scale));

            /// <summary>点位换算（用于文字内边距）。</summary>
            public double ToScreen(double emu) => emu * Scale;
        }

        /// <summary>渲染一帧：上一页（切换用）+ 当前页 + 画面叠层（页码、控制条、讲者段）。</summary>
        public static ShowRenderPlan Render(PresentedSlide slide, PresentedSlide previous, long slideCx, long slideCy,
            int slideCount, RectD viewport, ShowFrame frame, ShowState state, bool presenterNotesVisible,
            bool controlsVisible, string userName = null, bool blackout = false, bool whiteout = false)
        {
            if (slide == null) throw new ArgumentNullException(nameof(slide));
            if (slideCount <= 0) throw new ArgumentOutOfRangeException(nameof(slideCount), "页数必须为正");
            var transform = new StageTransform(slideCx, slideCy, viewport);
            var stage = transform.Bounds;
            var currentOps = SlideOps(slide, transform, MeasureLines);
            var previousOps = previous == null ? null : SlideOps(previous, transform, MeasureLines);
            var animating = frame.IsTransitioning;
            var plan = TransitionComposer.Compose(animating ? frame.Transition : null, animating ? frame.Progress : 1,
                stage, viewport, previousOps, currentOps, blackout, whiteout);

            var ops = new List<ShowOp>(plan.Ops.Count + 8);
            ops.AddRange(plan.Ops);
            if (blackout || whiteout)
            {
                // 黑屏/白屏：计时与翻页不受影响，但观众画面只保留整屏底色，叠层与页码一并隐去。
                return new ShowRenderPlan(slide.Index, frame.PreviousIndex, null, 1, stage, ops);
            }
            if (state != ShowState.Idle)
            {
                ops.Add(ShowOp.TextRun(new RectD(viewport.Right - 88, viewport.Bottom - 40, 72, 20),
                    (slide.Index + 1) + " / " + slideCount, "#FFFFFF", TextRole.PageNumber));
            }
            if (presenterNotesVisible && state != ShowState.Idle)
                ops.AddRange(PresenterOverlay(viewport, userName, slide.Index + 1, slideCount,
                    slide.Index + 1 < slideCount ? "第 " + (slide.Index + 2) + " 页" : "放映结束"));
            if (presenterNotesVisible && state != ShowState.Idle && !string.IsNullOrEmpty(slide.Notes))
                ops.AddRange(NotesOverlay(viewport, slide.Notes));
            if (controlsVisible && state != ShowState.Idle)
                ops.AddRange(Controls(viewport, slide.Index + 1, slideCount));
            return new ShowRenderPlan(slide.Index, frame.PreviousIndex, plan.Transition, plan.Progress, stage, ops);
        }

        /// <summary>播放控制条：上一页 / 下一页 / 页码 / 退出。位置与尺寸两端相同（居中、距底 32）。</summary>
        public static List<ShowOp> Controls(RectD viewport, int page, int slideCount)
        {
            var bar = new RectD(viewport.CenterX - 160, viewport.Bottom - 76, 320, 44);
            var ops = new List<ShowOp>(9);
            ops.Add(ShowOp.Shadow(bar, "#000000", 0.08, 8));
            ops.Add(ShowOp.Fill(bar, "#2A2D33", 0.92, 8));
            ops.Add(ShowOp.Icon(new RectD(bar.X + 8, bar.Y + 8, 28, 28), "chevron-left", "#FFFFFF", 1.5));
            ops.Add(ShowOp.Icon(new RectD(bar.X + 44, bar.Y + 8, 28, 28), "chevron-right", "#FFFFFF", 1.5));
            ops.Add(ShowOp.TextRun(new RectD(bar.X + 80, bar.Y + 12, 100, 20), page + " / " + slideCount, "#FFFFFF", TextRole.Body));
            ops.Add(ShowOp.Icon(new RectD(bar.Right - 36, bar.Y + 8, 28, 28), "x", "#FFFFFF", 1.5));
            return ops;
        }

        /// <summary>一页的内容命令：背景、对象（图形/文本/图片）。</summary>
        /// <summary>
        /// 计算一段文稿文字在给定宽度内折成几行。由界面层注入（字宽表在界面层）；
        /// 未注入时按单行处理。
        /// </summary>
        public static Func<string, double, bool, double, int> MeasureLines { get; set; }

        /// <param name="measureLines">折行计算（文字、字号像素、是否粗体、可用宽度 → 行数）；不传则用 <see cref="MeasureLines"/>，仍未设置时按单行。</param>
        public static List<ShowOp> SlideOps(PresentedSlide slide, StageTransform transform, Func<string, double, bool, double, int> measureLines = null)
        {
            measureLines ??= MeasureLines;
            var ops = new List<ShowOp>(Math.Max(8, slide.Objects.Count * 2));
            ops.Add(ShowOp.Fill(transform.Bounds, "#FFFFFF"));
            foreach (var o in slide.Objects)
            {
                var r = transform.ToScreen(o.Bounds);
                if (!string.IsNullOrEmpty(o.FillColor))
                    ops.Add(ShowOp.Fill(r, Normalize(o.FillColor)));
                if (!string.IsNullOrEmpty(o.LineColor) && o.LineWidthEmu > 0)
                    ops.Add(ShowOp.Stroke(r, Normalize(o.LineColor), Math.Max(1, transform.ToScreen(o.LineWidthEmu))));
                if (!string.IsNullOrEmpty(o.MediaPartName))
                {
                    ops.Add(ShowOp.Image(r, o.MediaPartName));
                    continue;
                }
                var y = r.Y + 4;
                foreach (var p in o.Paragraphs)
                {
                    if (string.IsNullOrEmpty(p.Text)) { y += DefaultPoints(o, p.Level) * 12700 * transform.Scale * LineHeight; continue; }
                    var x = r.X + 4 + (p.Level > 1 ? (p.Level - 1) * 16 : 0);
                    var w = Math.Max(1, r.W - 8 - (p.Level > 1 ? (p.Level - 1) * 16 : 0));
                    // 文字角色只区分标题占位符与其余：字号已由 DefaultPoints 给出，角色在这里只决定默认字重。
                    // 此前按“级别 1 即标题”取角色，正文占位符的一级要点和副标题在放映里全都变粗。
                    var style = IsTitle(o) ? TextRole.Title : TextRole.Body;
                    var alignment = p.Alignment == ParagraphAlignment.Center ? TextAlignment.Center
                        : p.Alignment == ParagraphAlignment.Right ? TextAlignment.Right : TextAlignment.Left;
                    // 字号与编辑画面同一张表（段内字号 > 占位符默认 > 级别默认），再按 1pt = 12700EMU 换到屏幕像素。
                    // 此前未设字号的段落按文字档位取固定的 14px：放映时标题只有编辑画面的一半不到。
                    var points = p.SizePt > 0 ? p.SizePt : DefaultPoints(o, p.Level);
                    var fontPx = points * 12700 * transform.Scale;
                    var lineH = fontPx * LineHeight;
                    // 按宽度折行后的实际行数决定这一段占的高度，下一段才不会压在折出来的行上。
                    var lineCount = measureLines == null ? 1 : Math.Max(1, measureLines(p.Text, fontPx, p.Bold || IsTitle(o), Math.Max(20, w)));
                    var textH = lineCount * lineH;
                    ops.Add(ShowOp.FormattedText(new RectD(x, y, w, textH), p.Text, "#000000", style, p.Bold || IsTitle(o), fontPx, alignment));
                    // 项目符号画成实心圆点（几何）而不是 “•” 字符：随包字体没有这个字形，
                    // 画出来会是一个实心方块（缺字占位）。
                    var dot = Math.Max(3, fontPx * 0.16);
                    if (p.Bullet) ops.Add(ShowOp.Fill(new RectD(x - dot - 8, y + (lineH - dot) / 2, dot, dot), "#000000", 1, dot / 2));
                    y += textH;
                }
            }
            return ops;
        }

        /// <summary>行高倍数：与界面层正文行高（Tokens.LineHeightBody）相同，放映与编辑画面的换行位置才会一致。</summary>
        private const double LineHeight = 1.55;

        /// <summary>是否标题占位符：只有它默认加粗（与编辑画面一致）。</summary>
        private static bool IsTitle(PresentedObject o) => o.Kind == "Placeholder" && o.Placeholder == "Title";

        /// <summary>
        /// 未显式设字号的段落所用字号（磅），与编辑画面同一张表：
        /// 标题占位符 44pt、副标题 32pt，其余按级别 28 / 24 / 20 / 18pt。
        /// </summary>
        private static double DefaultPoints(PresentedObject o, int level)
        {
            if (o.Kind == "Placeholder")
            {
                if (o.Placeholder == "Title") return 44;
                if (o.Placeholder == "SubTitle") return 32;
            }
            return level <= 1 ? 28 : level == 2 ? 24 : level == 3 ? 20 : 18;
        }

        /// <summary>讲者段（单屏放映时叠在画面左下）：页码、计时、下一页提示。双屏时由讲者屏使用同一段内容。</summary>
        public static List<ShowOp> PresenterOverlay(RectD viewport, string userName, int page, int slideCount, string nextLabel)
        {
            var ops = new List<ShowOp>(5);
            var panel = new RectD(viewport.X + 16, viewport.Bottom - 112, 320, 96);
            ops.Add(ShowOp.Shadow(panel, "#000000", 0.18, 12));
            ops.Add(ShowOp.Fill(panel, "#1C1E22", 0.92, 12));
            ops.Add(ShowOp.TextRun(new RectD(panel.X + 12, panel.Y + 8, panel.W - 24, 20),
                string.IsNullOrEmpty(userName) ? "讲者视图" : userName, "#FFFFFF", TextRole.Body));
            ops.Add(ShowOp.TextRun(new RectD(panel.X + 12, panel.Y + 32, panel.W - 24, 20),
                "第 " + page + " / " + slideCount + " 页", "#C8CDD6", TextRole.Caption));
            ops.Add(ShowOp.TextRun(new RectD(panel.X + 12, panel.Y + 56, panel.W - 24, 20),
                "下一页：" + nextLabel, "#C8CDD6", TextRole.Caption));
            return ops;
        }

        /// <summary>
        /// 单屏放映时的备注叠层：放在讲者段上方，逐行显示本页真实备注（最多 <see cref="MaxOverlayNoteLines"/> 行）。
        /// 单屏不占满画面，因此限制行数以不遮挡幻灯片主体；完整备注在双屏的讲者屏上显示。
        /// </summary>
        public static List<ShowOp> NotesOverlay(RectD viewport, string notes)
        {
            var lines = Presenter.PresenterLayout.PresenterNoteLines(
                new RectD(viewport.X + 16, viewport.Bottom - 112 - 20 - Presenter.PresenterLayout.NoteLineHeight * MaxOverlayNoteLines,
                    Math.Min(viewport.W - 32, 520), Presenter.PresenterLayout.NoteLineHeight * MaxOverlayNoteLines),
                notes, MaxOverlayNoteLines);
            var ops = new List<ShowOp>(lines.Count + 1);
            foreach (var line in lines) ops.Add(ShowOp.TextRun(line.Rect, line.Text, "#FFFFFF", TextRole.Caption));
            return ops;
        }

        /// <summary>单屏叠层最多显示的备注行数。</summary>
        public const int MaxOverlayNoteLines = 3;

        /// <summary>颜色统一为 #RRGGBB：编辑模型允许 “9F67D2” 简写，放映侧补齐后再交给窗口，避免两端色值解析口径不同。</summary>
        private static string Normalize(string color)
        {
            if (string.IsNullOrEmpty(color)) return null;
            var hex = color.StartsWith("#", StringComparison.Ordinal) ? color.Substring(1) : color;
            if (hex.Length == 6) return "#" + hex.ToUpperInvariant();
            if (hex.Length == 8) return "#" + hex.ToUpperInvariant();
            throw new FormatException("颜色值必须是 6 位或 8 位十六进制：" + color);
        }
    }
}