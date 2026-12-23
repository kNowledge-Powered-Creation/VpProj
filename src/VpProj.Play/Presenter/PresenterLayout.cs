using System;
using System.Collections.Generic;
using VpProj.Play.Platform;
using VpProj.Play.Render;

namespace VpProj.Play.Presenter
{
    /// <summary>一块窗口的绘制内容：窗口标识、屏幕、区域与命令。</summary>
    public sealed class WindowFrame
    {
        public WindowFrame(string windowId, string screenId, RectD area, IReadOnlyList<ShowOp> ops)
        {
            WindowId = windowId;
            ScreenId = screenId;
            Area = area;
            Ops = ops;
        }

        public string WindowId { get; }
        public string ScreenId { get; }
        public RectD Area { get; }
        public IReadOnlyList<ShowOp> Ops { get; }

        public IReadOnlyList<string> Key()
        {
            var list = new List<string>(Ops.Count);
            foreach (var op in Ops) list.Add(op.Key());
            return list;
        }
    }

    /// <summary>
    /// 演讲者视图布局：双屏时在讲者屏放“当前页 + 下一页 + 计时 + 页码”；
    /// 单屏时这些内容以叠层形式出现在观众画面内左上角。两种形态的数值口径相同，切换屏幕不会改变计时或页码。
    /// </summary>
    public static class PresenterLayout
    {
        /// <summary>讲者屏内边距与两页缩略的间距（设备无关像素）。</summary>
        public const int Padding = 16;
        public const int Gap = 12;
        public const double ThumbAspect = 16.0 / 9.0;

        /// <summary>讲者屏布局：左侧当前页（大）、右侧下一页（小），底部计时与页码。</summary>
        public static ShowRenderPlan Compose(ScreenInfo screen, int currentIndex, int nextIndex, int slideCount,
            long elapsedMs, long timeOnSlideMs, string transitionLabel, bool paused, string userName, string notes = null)
        {
            if (screen == null) throw new ArgumentNullException(nameof(screen));
            var area = screen.WorkArea;
            var ops = new List<ShowOp>(16);
            ops.Add(ShowOp.Fill(area, "#14161A"));

            var header = new RectD(area.X + Padding, area.Y + Padding, area.W - Padding * 2, 28);
            ops.Add(ShowOp.TextRun(header, string.IsNullOrEmpty(userName) ? "讲者视图" : userName, "#FFFFFF", TextRole.Title));

            var footerH = 72.0;
            var contentTop = header.Bottom + Gap;
            var contentH = Math.Max(80, area.Bottom - footerH - contentTop - Padding);
            var thumbW = Math.Min(area.W * 0.62, (contentH - 28) * ThumbAspect);
            var current = new RectD(area.X + Padding, contentTop + 28, thumbW, thumbW / ThumbAspect);
            ops.Add(ShowOp.TextRun(new RectD(current.X, contentTop, thumbW, 24), "当前页", "#A0A8B8", TextRole.Caption));
            ops.Add(ShowOp.Fill(current, "#2A2D33", 1, 8));
            ops.Add(ShowOp.Image(current, "slide:" + currentIndex));

            var nextX = current.Right + Gap * 2;
            var nextW = Math.Max(80, area.Right - Padding - nextX);
            var next = new RectD(nextX, contentTop + 28, nextW, nextW / ThumbAspect);
            ops.Add(ShowOp.TextRun(new RectD(next.X, contentTop, nextW, 24), "下一页", "#A0A8B8", TextRole.Caption));
            ops.Add(ShowOp.Fill(next, "#2A2D33", 1, 8));
            if (nextIndex >= 0 && nextIndex < slideCount) ops.Add(ShowOp.Image(next, "slide:" + nextIndex));
            else ops.Add(ShowOp.TextRun(next, "放映结束", "#8A9099", TextRole.Body));

            var clockY = area.Bottom - footerH + 8;
            ops.Add(ShowOp.TextRun(new RectD(area.X + Padding, clockY, 220, 32),
                WindowRules.FormatDuration(elapsedMs), "#FFFFFF", TextRole.Timer));
            ops.Add(ShowOp.TextRun(new RectD(area.X + Padding + 232, clockY, 120, 32),
                WindowRules.FormatDuration(timeOnSlideMs), "#A0A8B8", TextRole.Timer));
            ops.Add(ShowOp.TextRun(new RectD(area.X + Padding, clockY + 36, area.W - Padding * 2, 24),
                "第 " + (currentIndex + 1) + " / " + slideCount + " 页 · 切换：" + transitionLabel + (paused ? " · 已暂停" : string.Empty),
                "#C8CDD6", TextRole.Caption));

            // 演讲者备注：显示每页的真实备注文本（无备注时给出明确提示，而不是固定文案）。
            var notesTop = current.Bottom + Gap;
            var notesW = Math.Max(80, area.W - Padding * 2);
            var notesH = Math.Max(24, clockY - notesTop - 4);
            ops.Add(ShowOp.TextRun(new RectD(area.X + Padding, notesTop, notesW, 24), "备注", "#A0A8B8", TextRole.Caption));
            var text = string.IsNullOrEmpty(notes) ? "本页没有备注" : notes;
            var color = string.IsNullOrEmpty(notes) ? "#8A9099" : "#FFFFFF";
            var notesArea = new RectD(area.X + Padding, notesTop + 26, notesW, notesH - 26);
            foreach (var line in PresenterNoteLines(notesArea, text, Math.Max(1, (int)(notesArea.H / NoteLineHeight))))
                ops.Add(ShowOp.TextRun(line.Rect, line.Text, color, TextRole.Body));
            return new ShowRenderPlan(currentIndex, nextIndex, null, 1, current, ops);
        }

        /// <summary>备注区每行高度（设备无关像素）。</summary>
        public const int NoteLineHeight = 22;

        /// <summary>每行可容纳的字符数（保守估算，保证长备注不越出讲者屏右边界）。</summary>
        public const int NoteCharsPerLine = 48;

        /// <summary>
        /// 备注文本 → 逐行绘制命令：先按换行硬分段，单段过长再按宽度折行；超出区域高度的行不绘制。
        /// 行矩形按给定区域自上而下排布，调用方无需再算位置。
        /// </summary>
        public static IReadOnlyList<(RectD Rect, string Text)> PresenterNoteLines(RectD area, string notes, int maxLines)
        {
            var lines = new List<(RectD, string)>();
            if (string.IsNullOrEmpty(notes) || area.IsEmpty || maxLines <= 0) return lines;
            foreach (var raw in notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                for (var offset = 0; offset < Math.Max(1, raw.Length); offset += NoteCharsPerLine)
                {
                    if (lines.Count >= maxLines) return lines;
                    var take = Math.Min(NoteCharsPerLine, raw.Length - offset);
                    var y = area.Y + lines.Count * NoteLineHeight;
                    lines.Add((new RectD(area.X, y, area.W, NoteLineHeight), raw.Substring(offset, Math.Max(0, take))));
                }
            }
            return lines;
        }

        /// <summary>
        /// 把观众画面与讲者画面组装成窗口命令集：窗口标识固定为 audience / presenter，便于系统层复用窗口。
        /// 区域取窗口方案给出的舞台区域，屏幕标识同出一处；任一为空即视为单屏放映（只有观众窗口）。
        /// </summary>
        public static IReadOnlyList<WindowFrame> Windows(ShowFramePlan plan, ShowWindowPlan window)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (window == null) throw new ArgumentNullException(nameof(window));
            var frames = new List<WindowFrame>(2)
            {
                new WindowFrame("audience", window.FullScreenScreenId, window.StageArea, plan.Audience.Ops),
            };
            if (plan.Presenter != null && window.SeparatePresenterScreen)
                frames.Add(new WindowFrame("presenter", window.Displays.Presenter.Id, window.Displays.Presenter.WorkArea, plan.Presenter.Ops));
            return frames;
        }
    }
}