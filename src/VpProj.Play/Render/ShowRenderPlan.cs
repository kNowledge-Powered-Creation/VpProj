using System;
using System.Collections.Generic;
using VpProj.Play.Platform;

namespace VpProj.Play.Render
{
    /// <summary>绘制命令种类。放映模块只产出命令，两端由各自窗口把命令画到屏幕。</summary>
    public enum ShowOpKind
    {
        Fill = 1,
        Stroke = 2,
        Text = 3,
        Image = 4,
        Icon = 5,
        Shadow = 6,
    }

    /// <summary>一条绘制命令。数值字段全为设备无关像素、颜色为 #RRGGBB 或 #AARRGGBB。</summary>
    public sealed class ShowOp : IEquatable<ShowOp>
    {
        internal ShowOp(ShowOpKind kind, RectD rect, string color, string text, string asset, double strokeWidth, double alpha,
            TextRole textStyle, double radius, bool bold = false, double fontPoints = 0, TextAlignment alignment = TextAlignment.Left)
        {
            Kind = kind;
            Rect = rect;
            Color = color;
            Text = text;
            Asset = asset;
            StrokeWidth = strokeWidth;
            Alpha = alpha;
            TextStyle = textStyle;
            Radius = radius;
            Bold = bold;
            FontPoints = fontPoints;
            Alignment = alignment;
        }

        /// <summary>文字是否加粗（段内格式）。非文字命令为 false。</summary>
        public bool Bold { get; }

        /// <summary>文字字号（设备无关像素，0 表示按文字档位取默认）。非文字命令为 0。</summary>
        public double FontPoints { get; }

        /// <summary>文字水平对齐（段内格式）。非文字命令为左对齐。</summary>
        public TextAlignment Alignment { get; }

        public ShowOpKind Kind { get; }
        public RectD Rect { get; }

        /// <summary>填充色 / 描边色 / 文字色 / 阴影色。</summary>
        public string Color { get; }
        public string Text { get; }

        /// <summary>图片部件名或图标名。</summary>
        public string Asset { get; }

        /// <summary>描边宽度（设备无关像素）；非描边命令为 0。</summary>
        public double StrokeWidth { get; }

        /// <summary>不透明度 0—1。</summary>
        public double Alpha { get; }
        public TextRole TextStyle { get; }

        /// <summary>圆角半径（设备无关像素），0 为直角。</summary>
        public double Radius { get; }

        public static ShowOp Fill(RectD rect, string color, double alpha = 1, double radius = 0) =>
            new ShowOp(ShowOpKind.Fill, rect, color, null, null, 0, alpha, TextRole.None, radius);

        public static ShowOp Fill(string color, double alpha = 1) =>
            new ShowOp(ShowOpKind.Fill, default, color, null, null, 0, alpha, TextRole.None, 0);

        public static ShowOp Stroke(RectD rect, string color, double width = 1, double radius = 0) =>
            new ShowOp(ShowOpKind.Stroke, rect, color, null, null, width, 1, TextRole.None, radius);

        public static ShowOp TextRun(RectD rect, string text, string color, TextRole style) =>
            new ShowOp(ShowOpKind.Text, rect, color, text, null, 0, 1, style, 0);

        /// <summary>带段内格式的文字：加粗、字号（设备无关像素）与对齐由文稿里的段落设置决定。</summary>
        public static ShowOp FormattedText(RectD rect, string text, string color, TextRole style, bool bold, double fontPoints, TextAlignment alignment) =>
            new ShowOp(ShowOpKind.Text, rect, color, text, null, 0, 1, style, 0, bold, fontPoints, alignment);

        public static ShowOp Image(RectD rect, string asset) =>
            new ShowOp(ShowOpKind.Image, rect, null, null, asset, 0, 1, TextRole.None, 0);

        public static ShowOp Icon(RectD rect, string asset, string color, double strokeWidth) =>
            new ShowOp(ShowOpKind.Icon, rect, color, null, asset, strokeWidth, 1, TextRole.None, 0);

        public static ShowOp Shadow(RectD rect, string color, double alpha, double radius = 0) =>
            new ShowOp(ShowOpKind.Shadow, rect, color, null, null, 0, alpha, TextRole.None, radius);

        /// <summary>变换后的副本（透明度、偏移）。切换动画与裁切都经此产出，不改变原命令。</summary>
        public ShowOp With(double alpha, double dx = 0, double dy = 0) =>
            new ShowOp(Kind, Rect.Translate(dx, dy), Color, Text, Asset, StrokeWidth,
                Math.Max(0, Math.Min(1, Alpha * alpha)), TextStyle, Radius, Bold, FontPoints, Alignment);

        public bool Equals(ShowOp other) =>
            other != null && other.Kind == Kind && other.Rect.Equals(Rect)
            && string.Equals(other.Color, Color, StringComparison.Ordinal)
            && string.Equals(other.Text, Text, StringComparison.Ordinal)
            && string.Equals(other.Asset, Asset, StringComparison.Ordinal)
            && other.StrokeWidth.Equals(StrokeWidth) && other.Alpha.Equals(Alpha) && other.TextStyle == TextStyle
            && other.Radius.Equals(Radius) && other.Bold == Bold
            && other.FontPoints.Equals(FontPoints) && other.Alignment == Alignment;

        public override bool Equals(object obj) => Equals(obj as ShowOp);

        public override int GetHashCode() => HashCode.Combine(Kind, Rect, Color, Text, Asset, StrokeWidth, Alpha, Radius);

        /// <summary>稳定比较键：不含浮点的区域输出，用于“两端逐条比对”与回归基线。</summary>
        public string Key() =>
            Kind + "|" + Color + "|" + Text + "|" + Asset + "|" + WindowRules.FormatNumber(StrokeWidth, 2)
            + "|" + WindowRules.FormatNumber(Alpha, 4) + "|" + TextStyle + "|" + WindowRules.FormatNumber(Radius, 1)
            + "|" + (Bold ? 1 : 0) + "|" + WindowRules.FormatNumber(FontPoints, 1) + "|" + Alignment
            + "|" + WindowRules.FormatNumber(Rect.X, 2)
            + "," + WindowRules.FormatNumber(Rect.Y, 2) + "," + WindowRules.FormatNumber(Rect.W, 2) + "," + WindowRules.FormatNumber(Rect.H, 2);

        public override string ToString() => Key();
    }

    /// <summary>文字水平对齐。</summary>
    public enum TextAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2,
    }

    /// <summary>文字档位：只用于选择字号与字重，字体名由宿主按字体回退链解析（不影响布局尺寸）。</summary>
    public enum TextRole
    {
        None = 0,
        Title = 1,
        Body = 2,
        Caption = 3,
        PageNumber = 4,
        Timer = 5,
    }

    /// <summary>
    /// 一次放映帧的完整绘制计划：决定“画什么、画在哪”的全部信息。
    /// 两端对同一份文稿、同一页、同一进度必须产出逐条相同的计划（<see cref="Key"/> 可直接比对）。
    /// </summary>
    public sealed class ShowRenderPlan
    {
        public ShowRenderPlan(int index, int previousIndex, string transition, double progress, RectD stage, IReadOnlyList<ShowOp> ops)
        {
            Index = index;
            PreviousIndex = previousIndex;
            Transition = transition;
            Progress = progress;
            Stage = stage;
            Ops = ops;
        }

        public int Index { get; }
        public int PreviousIndex { get; }
        public string Transition { get; }
        public double Progress { get; }

        /// <summary>观众画面的舞台区域（按屏幕可用区域等比居中）。</summary>
        public RectD Stage { get; }

        public IReadOnlyList<ShowOp> Ops { get; }

        public IReadOnlyList<string> Key()
        {
            var keys = new List<string>(Ops.Count);
            foreach (var op in Ops) keys.Add(op.Key());
            return keys;
        }
    }

    internal static class RectExtensions
    {
        public static RectD Translate(this RectD r, double dx, double dy) => new RectD(r.X + dx, r.Y + dy, r.W, r.H);
    }
}