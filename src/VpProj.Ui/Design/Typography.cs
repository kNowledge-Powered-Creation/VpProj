using System;
using System.Collections.Generic;

namespace VpProj.Ui.Design
{
    /// <summary>页面字号档位。字号不在控件上随手指定，统一从令牌取。</summary>
    public enum TextStyleKind
    {
        /// <summary>页面级标题，20px / 600。</summary>
        PageTitle = 1,
        /// <summary>弹窗标题、顶部名称，16px / 600。</summary>
        DialogTitle = 2,
        /// <summary>模块标题，14px / 500—600。</summary>
        Section = 3,
        /// <summary>正文、表单、按钮，13—14px / 400。</summary>
        Body = 4,
        /// <summary>次要说明、时间、紧凑标签，12px / 400。</summary>
        Caption = 5,
    }

    /// <summary>字号、字重与行高。</summary>
    public readonly struct TextStyle
    {
        private TextStyle(TextStyleKind kind, double size, int weight, double lineHeight, Argb color, string family = null)
        {
            Kind = kind; Size = size; Weight = weight; LineHeight = lineHeight; Color = color; Family = family;
        }

        /// <summary>字体名；null 表示默认字体（随产物携带的那一份）。只有幻灯片上的文字会指定。</summary>
        public string Family { get; }

        public TextStyle WithFamily(string family) => new TextStyle(Kind, Size, Weight, LineHeight, Color, string.IsNullOrEmpty(family) ? null : family);

        /// <summary>换字号，其余不变。</summary>
        public TextStyle WithSize(double size) => new TextStyle(Kind, size, Weight, LineHeight, Color, Family);

        public TextStyleKind Kind { get; }
        public double Size { get; }
        public int Weight { get; }
        public double LineHeight { get; }
        public Argb Color { get; }

        public bool IsTitleWeight => Weight >= Tokens.WeightSemibold;

        public static TextStyle PageTitle => new TextStyle(TextStyleKind.PageTitle, Tokens.FontPageTitle,
            Tokens.WeightSemibold, Tokens.LineHeightTitle, Tokens.Parse(Tokens.TextPrimary));

        public static TextStyle DialogTitle => new TextStyle(TextStyleKind.DialogTitle, Tokens.FontDialogTitle,
            Tokens.WeightSemibold, Tokens.LineHeightTitle, Tokens.Parse(Tokens.TextPrimary));

        public static TextStyle Section => new TextStyle(TextStyleKind.Section, Tokens.FontSection,
            Tokens.WeightSemibold, Tokens.LineHeightTitle, Tokens.Parse(Tokens.TextPrimary));

        public static TextStyle Body => new TextStyle(TextStyleKind.Body, Tokens.FontBody,
            Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextPrimary));

        public static TextStyle BodyLarge => new TextStyle(TextStyleKind.Body, Tokens.FontBodyLarge,
            Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextPrimary));

        public static TextStyle Caption => new TextStyle(TextStyleKind.Caption, Tokens.FontCaption,
            Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextCaption));

        public static TextStyle Placeholder => new TextStyle(TextStyleKind.Caption, Tokens.FontCaption,
            Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextPlaceholder));

        /// <summary>次级正文（说明性段落，不与主正文抢对比度）。</summary>
        public static TextStyle Secondary => new TextStyle(TextStyleKind.Body, Tokens.FontBody,
            Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextSecondary));

        public TextStyle WithColor(Argb color) => new TextStyle(Kind, Size, Weight, LineHeight, color, Family);

        /// <summary>按版面比例换算的字号（画布缩放后与幻灯片字号一致），字重与行高沿用正文档位。</summary>
        public static TextStyle ForSlide(double size, bool bold) => new TextStyle(
            bold ? TextStyleKind.Section : TextStyleKind.Body, size,
            bold ? Tokens.WeightSemibold : Tokens.WeightRegular, Tokens.LineHeightBody, Tokens.Parse(Tokens.TextPrimary));

        /// <summary>文字整行加粗只允许用于标题与关键信息：本方法用于把标题降回常规字重时拒绝误用。</summary>
        public TextStyle WithWeight(int weight)
        {
            if (weight == Tokens.WeightSemibold && Kind != TextStyleKind.PageTitle
                && Kind != TextStyleKind.DialogTitle && Kind != TextStyleKind.Section)
                throw new InvalidOperationException("仅标题类文字可使用 600 字重");
            return new TextStyle(Kind, Size, weight, LineHeight, Color, Family);
        }
    }

    /// <summary>
    /// 字体回退链：首选设计指定字体，缺失时回退系统无衬线字体。
    /// 回退链按平台给出，但只影响字体名，不影响字号、字重、行高与布局尺寸，因此双端视觉结构一致。
    /// </summary>
    public static class Typography
    {
        public static IReadOnlyList<string> ChainFor(PlatformKind platform)
        {
            switch (platform)
            {
                case PlatformKind.Windows:
                    return new[]
                    {
                        Tokens.FontFamily, "Alibaba PuHuiTi 3.0", "Microsoft YaHei UI", "Microsoft YaHei",
                        "Segoe UI", "Noto Sans SC", "Arial",
                    };
                case PlatformKind.MacOS:
                    return new[]
                    {
                        Tokens.FontFamily, "Alibaba PuHuiTi 3.0", "PingFang SC", "Hiragino Sans GB",
                        "Noto Sans SC", "Helvetica Neue", "Arial",
                    };
                case PlatformKind.Linux:
                    return new[]
                    {
                        Tokens.FontFamily, "Alibaba PuHuiTi 3.0", "Noto Sans CJK SC", "Noto Sans SC",
                        "WenQuanYi Micro Hei", "DejaVu Sans", "Arial",
                    };
                default:
                    return new[] { Tokens.FontFamily, "Noto Sans SC", "Noto Sans CJK SC", "Arial" };
            }
        }

        /// <summary>按链取第一个可用字体；都不可用时取链尾（通用无衬线），不返回空。</summary>
        public static string Resolve(PlatformKind platform, Func<string, bool> isInstalled)
        {
            var chain = ChainFor(platform);
            foreach (var name in chain)
                if (isInstalled != null && isInstalled(name)) return name;
            return chain[chain.Count - 1];
        }
    }

    public enum PlatformKind
    {
        Windows = 1,
        MacOS = 2,
        Other = 3,
        Linux = 4,
    }

    /// <summary>
    /// 窗口与平台差异：只允许平台特有的系统行为出现在这里。
    /// 任何影响视觉的取值都不在此处按平台分支——否则双端呈现就不一致。
    /// </summary>
    public static class Window
    {
        /// <summary>窗口最小尺寸（设计单位 = 设备无关像素）。</summary>
        public const int MinWidth = 1024;
        public const int MinHeight = 640;

        /// <summary>标题栏高度在两端相同：不使用系统自绘标题栏高度。</summary>
        public static int TitleBarHeightFor(PlatformKind platform) => Tokens.TitleBarHeight;

        /// <summary>标题栏按钮顺序随平台习惯（macOS 在左、Windows 在右），但按钮尺寸与图标样式一致。</summary>
        public static bool TitleButtonsOnLeft(PlatformKind platform) => platform == PlatformKind.MacOS;

        /// <summary>菜单里显示的修饰键：macOS 用 ⌘，Windows 用 Ctrl；不改变功能与文案主体。</summary>
        public static string ModifierLabel(PlatformKind platform) =>
            platform == PlatformKind.MacOS ? "⌘" : "Ctrl";

        /// <summary>快捷键描述（菜单右侧展示，如 “Ctrl+S / ⌘S”）。</summary>
        public static string ShortcutLabel(PlatformKind platform, string key) =>
            ModifierLabel(platform) + key;

        /// <summary>缩放系数：设计单位即设备无关像素，双端都按界面缩放因子换算同一数值，不做平台特调。</summary>
        public static double ScaleFor(double interfaceScale) => interfaceScale <= 0 ? 1.0 : interfaceScale;

        /// <summary>渲染时使用的字体名。</summary>
        public static string FontFor(PlatformKind platform) =>
            Typography.Resolve(platform, null);
    }

    /// <summary>平台提示：只用于说明性文案，不改变行为与视觉。</summary>
    public static class PlatformHints
    {
        public static string FileDialogCaption(PlatformKind platform) =>
            platform == PlatformKind.MacOS ? "macOS" : platform == PlatformKind.Linux ? "Linux" : "Windows";

        /// <summary>关闭未保存文稿时的提示。两端同一文案，避免同一条规则两套说法。</summary>
        public const string UnsavedPrompt = "当前文稿有未保存的更改，是否保存？";
    }
}