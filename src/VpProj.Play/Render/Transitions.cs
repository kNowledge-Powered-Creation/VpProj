using System;
using System.Collections.Generic;
using VpProj.Play.Platform;

namespace VpProj.Play.Render
{
    /// <summary>
    /// 切换效果：名字、进度到画面参数（不透明度、位移、遮罩）的换算。
    /// 进度 0 为“上一页完全可见”，1 为“当前页完全可见”；曲线固定，不读系统动画速度设置。
    /// </summary>
    public static class TransitionModel
    {
        public static readonly IReadOnlyList<string> Known = new[] { "fade", "push", "wipe", "split", "cover", "zoom" };

        public static bool IsKnown(string id) => !string.IsNullOrEmpty(id) && Contains(id);

        private static bool Contains(string id)
        {
            foreach (var k in Known) if (k == id) return true;
            return false;
        }

        /// <summary>速度曲线：前 60% 走完 85% 的位移，末段收尾。两端一致，仅按进度计算。</summary>
        public static double Ease(double t)
        {
            var p = t < 0 ? 0 : t > 1 ? 1 : t;
            return p < 0.6 ? p / 0.6 * 0.85 : 0.85 + (p - 0.6) / 0.4 * 0.15;
        }

        public static TransitionFrame Frame(string transition, double progress)
        {
            var t = progress < 0 ? 0 : progress > 1 ? 1 : progress;
            var e = Ease(t);
            switch (transition)
            {
                case "fade":
                    return new TransitionFrame(t, e, 0, 0, 0, 1, e);
                case "push":
                    // 当前页从下方进入（位移 1-e），上一页被顶出（位移 -e），两者之和为 1。
                    return new TransitionFrame(t, 1, 1 - e, -e, 1, 1, e);
                case "cover":
                    return new TransitionFrame(t, 1, 0, 0, 0, 1, e);
                case "wipe":
                    return new TransitionFrame(t, 1, 0, 0, 0, e, e);
                case "split":
                    return new TransitionFrame(t, 1, 0, 0, 0, 0.5 + e / 2, e);
                case "zoom":
                    return new TransitionFrame(t, Math.Max(0.001, e), 0, 0, 0, 1, e);
                default:
                    return new TransitionFrame(1, 1, 0, 0, 0, 0, 1);
            }
        }
    }

    /// <summary>切换一帧的参数。<see cref="RevealFraction"/> 之外还有四种效果参数，渲染器各取所需。</summary>
    public readonly struct TransitionFrame
    {
        public TransitionFrame(double progress, double currentAlpha, double currentDy, double previousDy, double previousAlpha,
            double revealFraction, double eased)
        {
            Progress = progress;
            CurrentAlpha = currentAlpha;
            CurrentDy = currentDy;
            PreviousDy = previousDy;
            PreviousAlpha = previousAlpha;
            RevealFraction = revealFraction;
            Eased = eased;
        }

        public double Progress { get; }
        public double CurrentAlpha { get; }

        /// <summary>当前页纵向位移，占画面高度比例（正数向下）。</summary>
        public double CurrentDy { get; }

        /// <summary>上一页纵向位移比例（推入时被顶上去）。</summary>
        public double PreviousDy { get; }

        public double PreviousAlpha { get; }

        /// <summary>擦除/分割：当前页可见宽度比例。</summary>
        public double RevealFraction { get; }

        public double Eased { get; }

        public bool IsAnimating => Progress > 0 && Progress < 1;
    }

    /// <summary>
    /// 切换合成器：把“上一页 + 当前页 + 进度”合成为一帧绘制计划。
    /// 合成顺序固定：先确定是否需要先铺上一页，再叠当前页，最后擦除遮罩；两端共用同一实现。
    /// </summary>
    public static class TransitionComposer
    {
        /// <summary>背景：观众画面之外为纯黑（两端一致，不跟随系统主题）。</summary>
        public const string Backdrop = "#000000";

        public static ShowRenderPlan Compose(string transition, double progress, RectD stage, RectD viewport,
            IReadOnlyList<ShowOp> previousOps, IReadOnlyList<ShowOp> currentOps, bool blackout, bool whiteout)
        {
            var ops = new List<ShowOp>(64);
            ops.Add(ShowOp.Fill(Backdrop));

            if (blackout || whiteout)
            {
                // 黑屏/白屏：只保留整块屏幕颜色，画面内容全部隐去（计时仍在走）。
                var cover = new RectD(0, 0, viewport.W, viewport.H);
                ops.Add(ShowOp.Fill(cover, blackout ? "#000000" : "#FFFFFF"));
                return new ShowRenderPlan(0, 0, null, 1, stage, ops);
            }

            ops.Add(ShowOp.Fill(stage, Backdrop));
            var frame = TransitionModel.Frame(transition, progress);
            var hasPrevious = previousOps != null && (progress < 1 || frame.PreviousDy > 0);
            var needsPrevious = transition == "push" || transition == "cover" || transition == "zoom";

            if (needsPrevious && hasPrevious)
            {
                var dy = stage.H * frame.PreviousDy;
                foreach (var op in previousOps) ops.Add(op.With(frame.PreviousAlpha, 0, dy));
            }

            var currentDy = stage.H * frame.CurrentDy;
            if (transition == "zoom" && frame.Progress < 1)
            {
                var scale = 0.85 + 0.15 * frame.Eased;
                foreach (var op in currentOps) ops.Add(Scale(op, stage, scale));
            }
            else
            {
                foreach (var op in currentOps) ops.Add(op.With(frame.CurrentAlpha, 0, currentDy));
            }

            if (transition == "wipe" || transition == "split")
            {
                var revealX = stage.X + stage.W * frame.RevealFraction;
                if (transition == "wipe")
                {
                    if (revealX < stage.Right) ops.Add(ShowOp.Fill(new RectD(revealX, stage.Y, stage.Right - revealX, stage.H), Backdrop));
                    ops.Add(ShowOp.Fill(new RectD(revealX - 1, stage.Y, 1, stage.H), "#9F67D2"));
                }
                else
                {
                    // 分割：上下两块相向收拢，未揭示区域用背景盖住，中间留 1px 分界线。
                    var hidden = stage.H * (1 - frame.Eased) / 2;
                    ops.Add(ShowOp.Fill(new RectD(stage.X, stage.Y, stage.W, hidden), Backdrop));
                    ops.Add(ShowOp.Fill(new RectD(stage.X, stage.Bottom - hidden, stage.W, hidden), Backdrop));
                    ops.Add(ShowOp.Fill(new RectD(stage.X, stage.CenterY - 0.5, stage.W, 1), "#9F67D2"));
                }
            }

            return new ShowRenderPlan(0, 0, transition, progress, stage, ops);
        }

        private static ShowOp Scale(ShowOp op, RectD stage, double scale)
        {
            var w = stage.W * scale;
            var h = stage.H * scale;
            var x0 = stage.CenterX - w / 2;
            var y0 = stage.CenterY - h / 2;
            var fx = op.Rect.X <= stage.X + 0.01 && op.Rect.W >= stage.W - 0.01 ? 0 : (op.Rect.X - stage.X) / stage.W;
            var fyi = op.Rect.Y <= stage.Y + 0.01 && op.Rect.H >= stage.H - 0.01 ? 0 : (op.Rect.Y - stage.Y) / stage.H;
            var r = op.Rect.W >= stage.W - 0.01 && op.Rect.H >= stage.H - 0.01
                ? new RectD(x0, y0, w, h)
                : new RectD(x0 + fx * w, y0 + fyi * h, op.Rect.W * scale, op.Rect.H * scale);
            // 保留命令种类与文字格式：此前一律重建成“填充”，缩放放映时文字变成黑块、加粗与对齐丢失。
            return new ShowOp(op.Kind, r, op.Color, op.Text, op.Asset, op.StrokeWidth, op.Alpha, op.TextStyle, op.Radius,
                op.Bold, op.FontPoints * scale, op.Alignment);
        }
    }
}