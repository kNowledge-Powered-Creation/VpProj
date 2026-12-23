using System;

namespace VpProj.Ui.Design
{
    /// <summary>
    /// 设计令牌：设计规范中全部可量化的取值集中在此，组件与页面只引用令牌、不写字面色值。
    /// 令牌是跨平台视觉一致的基础——同一份令牌驱动 Windows 与 macOS 渲染，
    /// 平台差异（系统字体、标题栏、输入法、快捷键修饰键）只允许出现在 <see cref="Window"/> 与 <see cref="PlatformHints"/>。
    /// </summary>
    public static class Tokens
    {
        // ---------------------------------------------------------------- 品牌与操作色
        /// <summary>品牌主色（品牌标识、必要选中态）。</summary>
        public const string Brand = "#9F67D2";
        /// <summary>常规紫色操作色（主按钮、可点击的紫色操作）。</summary>
        public const string Action = "#8752B7";
        /// <summary>紫色操作色悬浮态。</summary>
        public const string ActionHover = "#6F3F95";
        public const string BrandTint = "#F6F0FA";
        public const string BrandFaint = "#FAF8FC";
        public const string BrandBorder = "#EBDDF4";

        /// <summary>智能推荐类选中态：仅用于指定品牌强调入口。</summary>
        public const string AccentGradientFrom = "#EBDFFF";
        public const string AccentGradientTo = "#CBF2FB";
        public const string AccentGradientBorderFrom = "#BA6DFF";
        public const string AccentGradientBorderTo = "#4ED0FF";
        public const string AccentGradientText = "#6927B9";
        public const double AccentGradientAlpha = 0.30;

        // ---------------------------------------------------------------- 文字
        /// <summary>主文字。</summary>
        public const string TextPrimary = "#1F2329";
        public const string TextStrong = "#202124";
        /// <summary>次级正文。</summary>
        public const string TextSecondary = "#505762";
        public const string TextSecondaryAlt = "#596579";
        /// <summary>说明文字。</summary>
        public const string TextCaption = "#6B7382";
        /// <summary>时间与占位文字；不得承载关键信息。</summary>
        public const string TextPlaceholder = "#8A909B";

        // ---------------------------------------------------------------- 背景与描边
        public const string Surface = "#FFFFFF";
        public const string Workspace = "#F7F8FA";
        public const string FooterWeak = "#FAFAFA";
        public const string HoverNeutral = "#F7F7F7";
        public const string HoverNeutralAlt = "#F5F5F5";
        public const string PinnedRow = "#F8F8F8";
        public const string TagNeutralBg = "#F7F7F7";
        public const string TagNeutralText = "#7D7D7D";
        public const string Border = "#E6E6EB";
        public const string BorderAlt = "#E3E7ED";
        public const string Divider = "#EEF0F4";
        public const string WindowBorder = "#B8B8B8";
        public const string DarkSurface = "#303849";
        public const string BlackAction = "#202124";

        // ---------------------------------------------------------------- 状态语义色
        public const string StatusBlue = "#2563EB";
        public const string StatusPurple = "#B94EDB";
        public const string StatusGreen = "#16A34A";
        public const string StatusOrange = "#F59E0B";
        public const string StatusRed = "#EF4444";
        public const string StatusGray = "#8A9099";
        public const string StatusGrayRed = "#9E7576";

        // ---------------------------------------------------------------- 字号与行高
        /// <summary>环境提示、非关键辅助信息。</summary>
        public const double FontUiMin = 11;
        /// <summary>次要说明、时间、紧凑标签。</summary>
        public const double FontCaption = 12;
        /// <summary>常规正文、表单、按钮。</summary>
        public const double FontBody = 13;
        public const double FontBodyLarge = 14;
        /// <summary>模块标题。</summary>
        public const double FontSection = 14;
        /// <summary>弹窗标题、聊天顶部名称。</summary>
        public const double FontDialogTitle = 16;
        /// <summary>页面级标题。</summary>
        public const double FontPageTitle = 20;

        public const double LineHeightBody = 1.55;
        public const double LineHeightTitle = 1.35;

        /// <summary>字重：正文与标签 400，标题与关键信息加粗。</summary>
        public const int WeightRegular = 400;
        public const int WeightMedium = 500;
        public const int WeightSemibold = 600;

        // ---------------------------------------------------------------- 间距（4px 基准）
        public const int Space1 = 4;
        public const int Space2 = 8;
        public const int Space3 = 12;
        public const int Space4 = 16;
        public const int Space5 = 20;
        public const int Space6 = 24;
        /// <summary>间距基准：所有数值间距必须是该值的整数倍。</summary>
        public const int SpaceBase = 4;

        // ---------------------------------------------------------------- 尺寸
        public const int ButtonHeight = 32;
        public const int ButtonHeightTall = 36;
        public const int ButtonHeightCompact = 28;
        public const int ButtonHeightCompactMax = 30;
        public const int ButtonGap = 8;
        public const int InputHeight = 32;
        public const int InputPaddingHorizontal = 10;
        public const int IconRegular = 18;
        public const int IconCompact = 16;
        public const int IconControl = 16;
        /// <summary>Lucide 线宽（px）：常规 1.75，紧凑 1.6，控制在 1.5—2。</summary>
        public const double IconStroke = 1.75;
        public const double IconStrokeCompact = 1.6;

        public const int RibbonHeight = 96;
        public const int TitleBarHeight = 40;
        public const int StatusBarHeight = 28;
        public const int ThumbnailWidth = 200;
        public const int TaskPaneWidth = 256;

        // ---------------------------------------------------------------- 圆角
        public const int RadiusInput = 6;
        public const int RadiusButton = 6;
        public const int RadiusCard = 10;
        public const int RadiusCardMax = 12;
        public const int RadiusDialog = 12;
        public const int RadiusLoginForm = 20;
        public const int RadiusTag = 4;
        public const int RadiusTagMax = 6;
        public const int RadiusToast = 6;

        // ---------------------------------------------------------------- 阴影
        /// <summary>卡片阴影：0 1 3 0，黑 6%。</summary>
        public static readonly Shadow CardShadow = new Shadow(0, 1, 3, 0x0F);
        /// <summary>浮层阴影：0 4 20 0，黑 8%。</summary>
        public static readonly Shadow FloatingShadow = new Shadow(0, 4, 20, 0x14);
        /// <summary>独立大窗口阴影：0 12 40 0，黑 10%。</summary>
        public static readonly Shadow WindowShadow = new Shadow(0, 12, 40, 0x1A);

        // ---------------------------------------------------------------- 动效
        /// <summary>悬浮/选中/展开过渡（毫秒）。</summary>
        public const int MotionFast = 120;
        public const int MotionStandard = 160;
        public const int MotionSlow = 180;

        // ---------------------------------------------------------------- 字体族
        /// <summary>设计指定正文字体；缺失时逐级回退（平台回退链见 <see cref="Window"/> 字体链）。</summary>
        public const string FontFamily = "Alibaba PuHuiTi";

        /// <summary>把 #RRGGBB 解析为不透明度 1 的 ARGB 颜色。</summary>
        public static Argb Parse(string hex)
        {
            if (string.IsNullOrEmpty(hex)) throw new ArgumentException("色值不能为空", nameof(hex));
            var s = hex.TrimStart('#');
            if (s.Length == 3)
                s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            if (s.Length != 6) throw new FormatException("色值必须为 #RRGGBB：" + hex);
            return new Argb(
                (byte)0xFF,
                Convert.ToByte(s.Substring(0, 2), 16),
                Convert.ToByte(s.Substring(2, 2), 16),
                Convert.ToByte(s.Substring(4, 2), 16));
        }

        /// <summary>在给定底色上叠加指定不透明度的颜色（用于按钮态、状态底色、渐变透明）。</summary>
        public static Argb Blend(Argb top, double alpha, Argb bottom) => Argb.Blend(top, alpha, bottom);

        /// <summary>线性对比度（WCAG 相对亮度公式），用于自检正文与按钮的可读性阈值。</summary>
        public static double Contrast(Argb a, Argb b)
        {
            var la = a.RelativeLuminance();
            var lb = b.RelativeLuminance();
            var hi = Math.Max(la, lb);
            var lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }
    }

    /// <summary>ARGB 颜色。不依赖任何 UI 框架，同一值在两端渲染结果一致。</summary>
    public readonly struct Argb : IEquatable<Argb>
    {
        public Argb(byte a, byte r, byte g, byte b)
        {
            A = a; R = r; G = g; B = b;
        }

        public byte A { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public static Argb FromHex(string hex) => Tokens.Parse(hex);

        public static Argb Blend(Argb top, double alpha, Argb bottom)
        {
            var a = Math.Max(0.0, Math.Min(1.0, alpha));
            return new Argb(
                // 叠加后始终不透明：若按两色 alpha 加权，纯色底色（A=0）叠加后会残留半透明值，
                // 导致同一界面在不同构建路径下写成不同色值。
                (byte)0xFF,
                (byte)Math.Round(top.R * a + bottom.R * (1 - a)),
                (byte)Math.Round(top.G * a + bottom.G * (1 - a)),
                (byte)Math.Round(top.B * a + bottom.B * (1 - a)));
        }

        public static Argb WithAlpha(Argb c, double alpha) =>
            new Argb((byte)Math.Round(255 * Math.Max(0.0, Math.Min(1.0, alpha))), c.R, c.G, c.B);

        public double RelativeLuminance()
        {
            static double Channel(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }

        public string ToHex() => "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2");

        public string ToCss() => A == 0xFF
            ? ToHex()
            : $"rgba({R},{G},{B},{(A / 255.0):0.###})";

        public bool Equals(Argb other) => A == other.A && R == other.R && G == other.G && B == other.B;
        public override bool Equals(object obj) => obj is Argb other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(A, R, G, B);
        public override string ToString() => ToCss();
        public static bool operator ==(Argb a, Argb b) => a.Equals(b);
        public static bool operator !=(Argb a, Argb b) => !a.Equals(b);
    }

    /// <summary>阴影：水平偏移、垂直偏移、模糊半径、扩展、颜色与不透明度。</summary>
    public readonly struct Shadow
    {
        public Shadow(int offsetX, int offsetY, int blur, byte alpha)
        {
            OffsetX = offsetX; OffsetY = offsetY; Blur = blur; Alpha = alpha;
        }

        public int OffsetX { get; }
        public int OffsetY { get; }
        public int Blur { get; }
        public byte Alpha { get; }

        public double Opacity => Alpha / 255.0;

        public string ToCss(double scale = 1.0) =>
            $"{OffsetX * scale:0.##}px {OffsetY * scale:0.##}px {Blur * scale:0.##}px rgba(0,0,0,{Opacity:0.###})";
    }
}