using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Ui.Components
{
    /// <summary>组件通用状态。同一个组件在全部状态下占据同一矩形（规范要求：状态切换不得改变布局）。</summary>
    [Flags]
    public enum ControlState
    {
        Default = 0,
        Hover = 1,
        Pressed = 2,
        Selected = 4,
        Focused = 8,
        Disabled = 16,
        Loading = 32,
        Error = 64,
    }

    public sealed class ButtonOptions
    {
        public string Text { get; set; }
        public string Icon { get; set; }
        public ButtonVariant Variant { get; set; } = ButtonVariant.Primary;
        public ButtonSize Size { get; set; } = ButtonSize.Regular;
        /// <summary>悬浮提示与无障碍名称；图标按钮必填。</summary>
        public string ToolTip { get; set; }
        public bool Toggle { get; set; }
        public bool Selected { get; set; }
        public bool Disabled { get; set; }
        public bool Loading { get; set; }
        /// <summary>0 表示按内容宽度；功能区把单元格宽度作为上限传入，文字放不下时整行折成两行。</summary>
        public double Width { get; set; }
        /// <summary>0 表示用该尺寸的标准高度；功能区分组把剩余高度分给各行时传入。</summary>
        public double Height { get; set; }
    }

    public enum ButtonVariant
    {
        /// <summary>品牌主按钮（紫底白字）。</summary>
        Primary = 1,
        /// <summary>普通次操作（浅灰底深灰字）。</summary>
        Secondary = 2,
        /// <summary>纯文本按钮（无底色，用于功能区、对话框“取消”）。</summary>
        Ghost = 3,
        /// <summary>危险确认（红底白字）。</summary>
        Danger = 4,
        /// <summary>黑底白字：发送、问题卡片主操作。</summary>
        Contrast = 5,
        /// <summary>白底黑字 + 1px 黑描边：问题卡片次按钮。</summary>
        Outline = 6,
    }

    public enum ButtonSize
    {
        Regular = 1,
        Tall = 2,
        Compact = 3,
    }

    /// <summary>
    /// 按钮：高度按档位固定（32 / 36 / 28—30），圆角 6px，图标在左文字在右、间距 8px。
    /// 禁用态为纯中性灰，不靠降低透明度隐藏文案。
    /// </summary>
    public sealed class Button
    {
        public ButtonOptions Options { get; }

        public Button(ButtonOptions options)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrEmpty(options.Text) && string.IsNullOrEmpty(options.Icon))
                throw new ArgumentException("按钮必须有文字或图标");
            if (string.IsNullOrEmpty(options.Text) && string.IsNullOrEmpty(options.ToolTip))
                throw new ArgumentException("纯图标按钮必须提供悬浮提示与可访问名称");
        }

        public ControlState State { get; private set; }

        public double PreferredWidth
        {
            get
            {
                if (Options.Width > 0) return Options.Width;
                var h = Height;
                var w = 0.0;
                if (!string.IsNullOrEmpty(Options.Icon)) w += IconSize + Tokens.Space2;
                if (!string.IsNullOrEmpty(Options.Text))
                    w += TextMeasure.Wrap(Options.Text, Style, Math.Max(Options.Width > 0 ? Options.Width - (string.IsNullOrEmpty(Options.Icon) ? 0 : IconSize + Tokens.Space2) - HorizontalPadding * 2 : 1e6, 1)).Max(ln => TextMeasure.Width(ln, Style));
                w += HorizontalPadding * 2;
                return Math.Max(w, h);
            }
        }

        public double Height => Options.Height > 0 ? Options.Height : Options.Size switch
        {
            ButtonSize.Tall => Tokens.ButtonHeightTall,
            ButtonSize.Compact => Tokens.ButtonHeightCompact,
            _ => Tokens.ButtonHeight,
        };

        private double IconSize => Options.Size == ButtonSize.Compact ? Tokens.IconCompact : Tokens.IconRegular;

        private double HorizontalPadding => Options.Size == ButtonSize.Compact ? Tokens.Space2 : Tokens.Space3;

        public TextStyle Style => Options.Size == ButtonSize.Compact ? TextStyle.Body : TextStyle.Body;

        public void SetState(ControlState state) => State = state;

        public bool IsRectOnly => string.IsNullOrEmpty(Options.Text);

        public void Draw(Surface s, Rect rect)
        {
            if (s == null) return;
            var st = State;
            if (Options.Disabled) st |= ControlState.Disabled;
            if (Options.Loading) st |= ControlState.Loading;
            if (Options.Selected) st |= ControlState.Selected;

            var disabled = (st & ControlState.Disabled) != 0;
            var hover = (st & ControlState.Hover) != 0;
            var pressed = (st & ControlState.Pressed) != 0;

            var (bg, fg, border) = Resolve(st, hover, pressed, disabled);
            var radius = Tokens.RadiusButton;

            if (bg.HasValue) s.Fill(rect, bg.Value, radius);
            if (border.HasValue) s.Stroke(rect, border.Value, 1, radius);
            else if (Options.Variant == ButtonVariant.Ghost) s.Stroke(rect, Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 0), 1, radius);

            if ((st & ControlState.Focused) != 0)
                s.Stroke(rect.Inflate(-0.5), Tokens.Parse(disabled ? Tokens.TextPlaceholder : Tokens.ActionHover), 1, radius);

            if ((st & ControlState.Loading) != 0)
            {
                // 加载态：尺寸不变，左侧圆形进度环替换图标
                var box = new Rect(rect.X + HorizontalPadding, rect.Y + (rect.H - IconSize) / 2, IconSize, IconSize);
                var c = new Argb(fg.A, fg.R, fg.G, fg.B);
                var cx = box.X + box.W / 2;
                var cy = box.Y + box.H / 2;
                var pts = new List<(double, double)>();
                for (var i = 0; i <= 18; i++)
                {
                    var ang = Math.PI * 2 * i / 24.0;
                    pts.Add((cx + Math.Cos(ang) * box.W * 0.4, cy + Math.Sin(ang) * box.H * 0.4));
                }
                s.Path(pts, c, Tokens.IconStroke);
                var label = Options.Text ?? Options.ToolTip;
                s.Label(label, LabelRect(rect, hasIcon: true), TextStyle.Body.WithColor(c), TextAlign.Center);
                return;
            }

            var iconSize = IconSize;
            var textW = string.IsNullOrEmpty(Options.Text) ? 0 : TextMeasure.Width(Options.Text, Style);
            var total = (string.IsNullOrEmpty(Options.Icon) ? 0 : iconSize + (textW > 0 ? Tokens.Space2 : 0)) + textW;
            var x = rect.X + (rect.W - total) / 2;
            if (!string.IsNullOrEmpty(Options.Icon))
            {
                var box = new Rect(x, rect.Y + (rect.H - iconSize) / 2, iconSize, iconSize);
                s.Icon(Options.Icon, box, fg, Options.Size == ButtonSize.Compact ? Tokens.IconStrokeCompact : Tokens.IconStroke);
                x += iconSize + Tokens.Space2;
            }
            if (!string.IsNullOrEmpty(Options.Text))
            {
                // 宽度不够时整行折成两行（按行高居中），不截断命令名。
                var avail = Math.Max(0, rect.Right - x - HorizontalPadding);
                var style = TextStyle.Body.WithColor(fg);
                var lines = TextMeasure.Wrap(Options.Text, style, avail);
                if (lines.Count <= 1)
                    s.Label(Options.Text, new Rect(x, rect.Y, avail, rect.H), style, TextAlign.Left);
                else
                {
                    // 折行时每行只占一行高：文字块按可用宽度整体居中，行与行之间不重叠。
                    var lineH = style.Size * style.LineHeight;
                    var blockTop = rect.Y + (rect.H - lineH * lines.Count) / 2;
                    avail = Math.Min(avail, TextMeasure.Wrap(Options.Text, style, avail).Max(ln => TextMeasure.Width(ln, style)) + 1);
                    for (var li = 0; li < lines.Count; li++)
                        s.Label(lines[li], new Rect(x, blockTop + li * lineH, avail, lineH), style, TextAlign.Left);
                }
            }
        }

        private Rect LabelRect(Rect rect, bool hasIcon) =>
            new Rect(rect.X + (hasIcon ? HorizontalPadding + IconSize + Tokens.Space2 : HorizontalPadding),
                rect.Y, Math.Max(0, rect.W - 2 * HorizontalPadding - (hasIcon ? IconSize + Tokens.Space2 : 0)), rect.H);

        private (Argb? bg, Argb fg, Argb? border) Resolve(ControlState st, bool hover, bool pressed, bool disabled)
        {
            var disabledBg = Tokens.Parse("#F0F1F3");
            var disabledFg = Tokens.Parse(Tokens.TextPlaceholder);

            if (disabled) return (Options.Variant == ButtonVariant.Ghost || Options.Variant == ButtonVariant.Outline
                ? (Argb?)null : disabledBg, disabledFg,
                Options.Variant == ButtonVariant.Outline ? Tokens.Parse(Tokens.BorderAlt) : (Argb?)null);

            switch (Options.Variant)
            {
                case ButtonVariant.Primary:
                    return (Tokens.Parse(pressed || (st & ControlState.Selected) != 0 ? Tokens.ActionHover
                        : hover ? Tokens.ActionHover : Tokens.Action), Argb.FromHex("#FFFFFF"), null);
                case ButtonVariant.Danger:
                    return (Tokens.Parse(hover || pressed ? "#DC2626" : Tokens.StatusRed), Argb.FromHex("#FFFFFF"), null);
                case ButtonVariant.Contrast:
                    return (Tokens.Parse(hover ? "#000000" : Tokens.BlackAction), Argb.FromHex("#FFFFFF"), null);
                case ButtonVariant.Outline:
                    return (Argb.FromHex("#FFFFFF"), Tokens.Parse(hover ? Tokens.TextStrong : Tokens.TextPrimary),
                        Tokens.Parse(Tokens.TextStrong));
                case ButtonVariant.Secondary:
                    return (Tokens.Parse(hover || (st & ControlState.Selected) != 0 ? Tokens.HoverNeutralAlt : Tokens.HoverNeutral),
                        Tokens.Parse(Tokens.TextSecondary), null);
                default:
                    return (hover || pressed ? Tokens.Parse(Tokens.HoverNeutral) : (Argb?)null,
                        Tokens.Parse(Tokens.TextSecondary), null);
            }
        }
    }

    /// <summary>紧凑图标按钮：14—16px 图标，方形容器，必须带悬浮提示。</summary>
    public static class IconButton
    {
        public const double Size = 28;

        public static void Draw(Surface s, Rect rect, string icon, bool hover, bool disabled, string toolTip)
        {
            if (string.IsNullOrEmpty(toolTip)) throw new ArgumentException("纯图标按钮必须提供悬浮提示与可访问名称");
            if (hover && !disabled) s.Fill(rect, Tokens.Parse(Tokens.HoverNeutral), Tokens.RadiusButton);
            var fg = disabled ? Tokens.Parse(Tokens.TextPlaceholder) : Tokens.Parse(Tokens.TextCaption);
            var box = new Rect(rect.X + (rect.W - Tokens.IconCompact) / 2, rect.Y + (rect.H - Tokens.IconCompact) / 2,
                Tokens.IconCompact, Tokens.IconCompact);
            s.Icon(icon, box, fg, Tokens.IconStrokeCompact);
        }
    }

    /// <summary>分段切换：浅灰容器，选中项白底 + 1px #E6E6E6 描边圆角按钮，未选中项无独立描边；切换不改变尺寸。</summary>
    public static class Segmented
    {
        public const double Height = 32;

        public static void Draw(Surface s, Rect rect, IReadOnlyList<string> items, int selectedIndex, int hoverIndex, bool disabled = false)
        {
            if (items == null || items.Count == 0) return;
            s.Fill(rect, Tokens.Parse(disabled ? Tokens.FooterWeak : Tokens.HoverNeutralAlt), Tokens.RadiusButton);
            var padding = Tokens.Space1 / 2.0;
            var segW = (rect.W - padding * 2) / items.Count;
            for (var i = 0; i < items.Count; i++)
            {
                var seg = new Rect(rect.X + padding + i * segW, rect.Y + padding, segW, rect.H - padding * 2);
                if (i == selectedIndex)
                {
                    s.Fill(seg, Argb.FromHex("#FFFFFF"), Tokens.RadiusButton);
                    s.Stroke(seg, Tokens.Parse(Tokens.Border), 1, Tokens.RadiusButton);
                }
                else if (i == hoverIndex && !disabled)
                {
                    s.Fill(seg, Argb.FromHex("#FFFFFF"), Tokens.RadiusButton);
                }
                var fg = disabled ? Tokens.Parse(Tokens.TextPlaceholder)
                    : i == selectedIndex ? Tokens.Parse(Tokens.TextPrimary) : Tokens.Parse(Tokens.TextSecondary);
                s.Label(items[i], seg, TextStyle.Body.WithColor(fg), TextAlign.Center);
            }
        }
    }

    /// <summary>勾选框：未选为白底 1px 描边 4px 圆角；选中为紫底白色勾，且不受所在行悬浮/选中文字色影响。</summary>
    public static class Checkbox
    {
        public const double BoxSize = 16;

        public static void Draw(Surface s, Rect rect, string label, bool isChecked, bool hover, bool disabled, bool error = false)
        {
            var box = new Rect(rect.X, rect.Y + (rect.H - BoxSize) / 2, BoxSize, BoxSize);
            var border = disabled ? Tokens.Parse(Tokens.BorderAlt)
                : error ? Tokens.Parse(Tokens.StatusRed)
                : hover ? Tokens.Parse(Tokens.Action)
                : Tokens.Parse("#C9CCD2");
            if (isChecked)
            {
                s.Fill(box, Tokens.Parse(disabled ? "#D9DBDF" : Tokens.Action), Tokens.RadiusTag);
                var inset = new Rect(box.X + 3, box.Y + 3, BoxSize - 6, BoxSize - 6);
                s.Icon("check", inset, Argb.FromHex("#FFFFFF"), 2.4);
            }
            else
            {
                s.Fill(box, Tokens.Parse(disabled ? Tokens.HoverNeutralAlt : Tokens.Surface), Tokens.RadiusTag);
                s.Stroke(box, border, 1, Tokens.RadiusTag);
            }
            if (!string.IsNullOrEmpty(label))
                s.Label(label, new Rect(box.Right + Tokens.Space2, rect.Y, Math.Max(0, rect.Right - box.Right - Tokens.Space2), rect.H),
                    TextStyle.Body.WithColor(Tokens.Parse(disabled ? Tokens.TextPlaceholder : Tokens.TextSecondary)), TextAlign.Left);
        }
    }

    /// <summary>输入框：白底、1px 浅灰描边、8—12px 水平内边距；错误态用红色描边 + 明确文字，不取消焦点能力。</summary>
    public sealed class TextBox
    {
        public string Text { get; set; } = string.Empty;
        public string Placeholder { get; set; } = string.Empty;
        public bool Error { get; set; }
        public bool Disabled { get; set; }
        public bool Multiline { get; set; }
        public string Label { get; set; }

        public double PreferredHeight(double width = 0)
        {
            if (!Multiline) return Tokens.InputHeight;
            var lines = Math.Max(3, TextMeasure.Wrap(Text ?? string.Empty, TextStyle.Body, Math.Max(40, width - 20)).Count);
            return lines * Tokens.FontBody * Tokens.LineHeightBody + Tokens.Space3;
        }

        public void Draw(Surface s, Rect rect, bool focused, bool hover)
        {
            var heightOffset = string.IsNullOrEmpty(Label) ? 0.0 : Tokens.Space4 + Tokens.Space1;
            var box = new Rect(rect.X, rect.Y + heightOffset, rect.W, rect.H - heightOffset);
            if (!string.IsNullOrEmpty(Label))
                s.Label(Label, new Rect(rect.X, rect.Y, rect.W, Tokens.Space4),
                    TextStyle.Body.WithColor(Tokens.Parse(Disabled ? Tokens.TextPlaceholder : Tokens.TextSecondary)), TextAlign.Left);

            s.Fill(box, Tokens.Parse(Disabled ? Tokens.FooterWeak : Tokens.Surface), Tokens.RadiusInput);
            var border = Error ? Tokens.Parse(Tokens.StatusRed)
                : focused ? Tokens.Parse(Tokens.Action)
                : hover ? Tokens.Parse("#CFD3DA")
                : Tokens.Parse(Tokens.BorderAlt);
            s.Stroke(box, border, 1, Tokens.RadiusInput);

            var inner = new Rect(box.X + Tokens.InputPaddingHorizontal, box.Y,
                box.W - Tokens.InputPaddingHorizontal * 2, box.H);
            var value = Text ?? string.Empty;
            if (value.Length == 0)
            {
                s.Label(Placeholder, inner, TextStyle.Body.WithColor(Tokens.Parse(Tokens.TextPlaceholder)));
                return;
            }
            if (Multiline)
                s.Text(value, new Rect(inner.X, inner.Y + Tokens.Space1, inner.W, inner.H - Tokens.Space1 * 2),
                    TextStyle.Body.WithColor(Tokens.Parse(Disabled ? Tokens.TextPlaceholder : Tokens.TextPrimary)),
                    TextAlign.Left, TextVerticalAlign.Top, Tokens.FontBody * Tokens.LineHeightBody);
            else
                s.Label(value, inner, TextStyle.Body.WithColor(Tokens.Parse(Disabled ? Tokens.TextPlaceholder : Tokens.TextPrimary)));
        }
    }

    /// <summary>下拉框：白底 1px 描边 + 展开箭头；选项悬浮/选中用浅灰底黑字，不用大面积紫底白字。</summary>
    public sealed class ComboBox
    {
        public ComboBox(IReadOnlyList<string> items, int selectedIndex = -1)
        {
            Items = items ?? Array.Empty<string>();
            SelectedIndex = selectedIndex;
        }

        public IReadOnlyList<string> Items { get; }
        public int SelectedIndex { get; set; }
        public bool Open { get; set; }
        /// <summary>展开后的选项矩形（供命中登记）。</summary>
        public IReadOnlyList<Rect> OptionRects { get; private set; } = Array.Empty<Rect>();

        public string SelectedText => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : string.Empty;

        public double PopupHeight => Math.Min(Items.Count, 8) * Tokens.ButtonHeight + Tokens.Space2;

        public void Draw(Surface s, Rect rect, bool hover, bool disabled = false)
        {
            s.Fill(rect, Tokens.Parse(disabled ? Tokens.FooterWeak : Tokens.Surface), Tokens.RadiusInput);
            s.Stroke(rect, Tokens.Parse(Open || hover ? Tokens.Action : Tokens.BorderAlt), 1, Tokens.RadiusInput);
            var inner = new Rect(rect.X + Tokens.InputPaddingHorizontal, rect.Y, rect.W - Tokens.InputPaddingHorizontal * 2 - Tokens.IconCompact, rect.H);
            var textStyle = TextStyle.Body.WithColor(Tokens.Parse(disabled ? Tokens.TextPlaceholder : Tokens.TextPrimary));
            if (SelectedText.Length == 0) s.Label("请选择", inner, TextStyle.Body.WithColor(Tokens.Parse(Tokens.TextPlaceholder)));
            else s.Label(SelectedText, inner, textStyle);
            s.Icon(Open ? "chevron-up" : "chevron-down",
                new Rect(rect.Right - Tokens.Space2 - Tokens.IconCompact, rect.Y + (rect.H - Tokens.IconCompact) / 2, Tokens.IconCompact, Tokens.IconCompact),
                Tokens.Parse(Tokens.TextCaption), Tokens.IconStrokeCompact);

            if (!Open) { OptionRects = Array.Empty<Rect>(); return; }

            var popup = new Rect(rect.X, rect.Bottom + Tokens.Space1, rect.W, PopupHeight);
            s.Shadow(popup, Tokens.FloatingShadow, Tokens.RadiusButton);
            s.Fill(popup, Tokens.Parse(Tokens.Surface), Tokens.RadiusButton);
            s.Stroke(popup, Tokens.Parse(Tokens.BorderAlt), 1, Tokens.RadiusButton);

            var rects = new List<Rect>(Items.Count);
            var padding = Tokens.Space1;
            for (var i = 0; i < Items.Count; i++)
            {
                var opt = new Rect(popup.X + padding, popup.Y + padding + i * Tokens.ButtonHeight, popup.W - padding * 2, Tokens.ButtonHeight);
                if (rects.Count >= 8) break;
                rects.Add(opt);
            }
            OptionRects = rects;
        }

        /// <summary>给某个选项登记悬浮/选中态绘制（与 <see cref="Draw"/> 分离，避免绘制顺序受命中状态影响）。</summary>
        public void DrawOptions(Surface s, int hoverIndex)
        {
            for (var i = 0; i < OptionRects.Count; i++)
            {
                var opt = OptionRects[i];
                if (i == hoverIndex || i == SelectedIndex)
                    s.Fill(opt, Tokens.Parse(Tokens.HoverNeutral), Tokens.RadiusTag);
                s.Label(Items[i], new Rect(opt.X + Tokens.Space2, opt.Y, opt.W - Tokens.Space2 * 2, opt.H),
                    TextStyle.Body.WithColor(Tokens.Parse(Tokens.TextPrimary)), TextAlign.Left);
                if (i == SelectedIndex)
                    s.Icon("check", new Rect(opt.Right - Tokens.Space3 - Tokens.IconCompact, opt.Y + (opt.H - Tokens.IconCompact) / 2, Tokens.IconCompact, Tokens.IconCompact),
                        Tokens.Parse(Tokens.Action), Tokens.IconStrokeCompact);
            }
        }

        /// <summary>收起态的填充结果由调用方保存：本控件只负责呈现与把点击换算成索引。</summary>
        public int HitOption(double x, double y)
        {
            for (var i = 0; i < OptionRects.Count; i++)
                if (OptionRects[i].Contains(x, y)) return i;
            return -1;
        }
    }

    /// <summary>状态标签：浅底深字、4px 圆角、不加粗；必须同时给出文字，不只靠颜色表达状态。</summary>
    public enum StatusKind
    {
        Arranging = 1,   // 安排中/进行中：蓝
        Pending = 2,     // 待决策：橙
        ToConfirm = 3,   // 待确认：紫
        Done = 4,        // 已完成：绿
        Failed = 5,      // 失败/阻塞：红
        Idle = 6,        // 待安排/未开始/已停止：灰
        Terminated = 7,  // 已终止：灰红
    }

    public static class StatusTag
    {
        public static double Height => 20;

        public static Argb Foreground(StatusKind kind) => kind switch
        {
            StatusKind.Arranging => Tokens.Parse(Tokens.StatusBlue),
            StatusKind.Pending => Tokens.Parse(Tokens.StatusOrange),
            StatusKind.ToConfirm => Tokens.Parse(Tokens.StatusPurple),
            StatusKind.Done => Tokens.Parse(Tokens.StatusGreen),
            StatusKind.Failed => Tokens.Parse(Tokens.StatusRed),
            StatusKind.Terminated => Tokens.Parse(Tokens.StatusGrayRed),
            _ => Tokens.Parse(Tokens.StatusGray),
        };

        /// <summary>状态底色：对应色的浅色版本，不用整块高饱和底色。</summary>
        public static Argb Background(StatusKind kind) =>
            Argb.Blend(Foreground(kind), 0.12, Argb.FromHex("#FFFFFF"));

        public static double PreferredWidth(string text) =>
            TextMeasure.Width(text, TextStyle.Caption) + Tokens.Space3 * 2 - Tokens.Space1;

        public static void Draw(Surface s, Rect rect, string text, StatusKind kind)
        {
            if (string.IsNullOrEmpty(text)) throw new ArgumentException("状态标签必须带文字");
            var bg = Background(kind);
            var fg = Foreground(kind);
            s.Fill(rect, bg, Tokens.RadiusTag);
            s.Label(text, rect, TextStyle.Caption.WithColor(fg), TextAlign.Center);
        }
    }

    /// <summary>中性标签：#F7F7F7 底、#7D7D7D 字、不加粗；卡片悬浮时可同步加深底色。</summary>
    public static class NeutralTag
    {
        public static double Height => 20;

        public static void Draw(Surface s, Rect rect, string text, bool rowHover = false)
        {
            s.Fill(rect, Tokens.Parse(rowHover ? Tokens.HoverNeutralAlt : Tokens.TagNeutralBg), Tokens.RadiusTag);
            s.Label(text, rect, TextStyle.Caption.WithColor(Tokens.Parse(Tokens.TagNeutralText)), TextAlign.Center);
        }
    }

    /// <summary>未读计数：红底白字圆形/胶囊。</summary>
    public static class UnreadBadge
    {
        public static double Height => 18;

        public static void Draw(Surface s, Rect rect, int count)
        {
            if (count <= 0) return;
            s.Fill(rect, Tokens.Parse(Tokens.StatusRed), rect.H / 2);
            s.Label(count > 99 ? "99+" : count.ToString(), rect, TextStyle.Caption.WithColor(Argb.FromHex("#FFFFFF")), TextAlign.Center);
        }
    }

    /// <summary>提示浮窗：深灰底白字、13—14px、6px 圆角、上下 8px 左右 12px，长文本自动换行。</summary>
    public static class Toast
    {
        public static double WidthFor(string message) =>
            Math.Min(360, TextMeasure.Width(message, TextStyle.Body) + Tokens.Space3 * 2);

        public static double HeightFor(string message, double width)
        {
            var lines = Math.Max(1, TextMeasure.Wrap(message, TextStyle.Body, width - Tokens.Space3 * 2).Count);
            return lines * Tokens.FontBody * Tokens.LineHeightBody + Tokens.Space2 * 2;
        }

        public static void Draw(Surface s, Rect rect, string message)
        {
            s.Shadow(rect, Tokens.FloatingShadow, Tokens.RadiusToast);
            s.Fill(rect, Tokens.Parse(Tokens.DarkSurface), Tokens.RadiusToast);
            s.Text(message, rect.Inflate(-Tokens.Space3).WithHeight(rect.H),
                TextStyle.Body.WithColor(Argb.FromHex("#FFFFFF")), TextAlign.Left, TextVerticalAlign.Middle,
                Tokens.FontBody * Tokens.LineHeightBody);
        }
    }

    /// <summary>
    /// 弹窗：12—14px 圆角、白底、顶部栏与底部操作栏固定，长内容在中间滚动区。
    /// 普通业务弹窗不加黑色蒙版；只有需要阻断的确认场景由调用方传 dimBackdrop=true。
    /// </summary>
    public sealed class Dialog
    {
        public Dialog(string title, string message)
        {
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Message = message;
        }

        public string Title { get; }
        public string Message { get; }
        public List<(string Text, ButtonVariant Variant, string Id)> Actions { get; } =
            new List<(string, ButtonVariant, string)>();
        public bool DimBackdrop { get; set; }

        public double Width { get; set; } = 420;

        public double Height
        {
            get
            {
                var lines = Math.Max(1, TextMeasure.Wrap(Message ?? string.Empty, TextStyle.Body, Width - Tokens.Space6 * 2).Count);
                return Tokens.Space6 + Tokens.FontDialogTitle * Tokens.LineHeightTitle + Tokens.Space3
                     + lines * Tokens.FontBody * Tokens.LineHeightBody + Tokens.Space6 + Tokens.ButtonHeight + Tokens.Space4;
            }
        }

        public Rect Layout(Rect viewport)
        {
            var w = Math.Min(Width, viewport.W - Tokens.Space6 * 2);
            var h = Math.Min(Height, viewport.H - Tokens.Space6 * 2);
            return new Rect(viewport.X + (viewport.W - w) / 2, viewport.Y + (viewport.H - h) / 2, w, h);
        }

        public void Draw(Surface s, Rect viewport)
        {
            if (DimBackdrop)
                s.Fill(viewport, Argb.WithAlpha(Argb.FromHex("#000000"), 0.36));
            var box = Layout(viewport);
            s.Shadow(box, Tokens.WindowShadow, Tokens.RadiusDialog);
            s.Fill(box, Tokens.Parse(Tokens.Surface), Tokens.RadiusDialog);

            var titleBar = new Rect(box.X, box.Y, box.W, Tokens.Space6 + Tokens.FontDialogTitle * Tokens.LineHeightTitle);
            s.Label(Title, new Rect(titleBar.X + Tokens.Space6, titleBar.Y, titleBar.W - Tokens.Space6 * 2, Tokens.Space6 + Tokens.FontDialogTitle * Tokens.LineHeightTitle),
                TextStyle.DialogTitle, TextAlign.Left);

            var bodyTop = titleBar.Bottom + Tokens.Space3;
            var footerH = Tokens.ButtonHeight + Tokens.Space4;
            var body = new Rect(box.X + Tokens.Space6, bodyTop, box.W - Tokens.Space6 * 2,
                box.Bottom - footerH - bodyTop);
            s.ClipPush(body);
            s.Text(Message ?? string.Empty, body, TextStyle.Body, TextAlign.Left, TextVerticalAlign.Top,
                Tokens.FontBody * Tokens.LineHeightBody);
            s.ClipPop();

            // 底部操作栏：按钮右对齐、间隔 8px、垂直居中
            var x = box.Right - Tokens.Space6;
            for (var i = Actions.Count - 1; i >= 0; i--)
            {
                var b = new Button(new ButtonOptions { Text = Actions[i].Text, Variant = Actions[i].Variant });
                var w = b.PreferredWidth;
                x -= w;
                var rect = new Rect(x, box.Bottom - Tokens.Space4 - Tokens.ButtonHeight, w, Tokens.ButtonHeight);
                b.Draw(s, rect);
                x -= Tokens.ButtonGap;
            }
        }

        /// <summary>底部按钮矩形（供命中登记）。</summary>
        public IReadOnlyList<(Rect Rect, string Id)> ActionRects(Rect viewport)
        {
            var box = Layout(viewport);
            var list = new List<(Rect, string)>(Actions.Count);
            var x = box.Right - Tokens.Space6;
            for (var i = Actions.Count - 1; i >= 0; i--)
            {
                var b = new Button(new ButtonOptions { Text = Actions[i].Text, Variant = Actions[i].Variant });
                var w = b.PreferredWidth;
                x -= w;
                list.Add((new Rect(x, box.Bottom - Tokens.Space4 - Tokens.ButtonHeight, w, Tokens.ButtonHeight), Actions[i].Id));
                x -= Tokens.ButtonGap;
            }
            list.Reverse();
            return list;
        }
    }

    /// <summary>滚动条：细轨道 + 圆角滑块，轨道两边留 4px。</summary>
    public static class ScrollBar
    {
        public const double Thickness = 10;

        public static void Draw(Surface s, Rect track, double viewportSize, double contentSize, double offset, bool hover)
        {
            if (contentSize <= viewportSize + 0.5) return;
            var bar = new Rect(track.X + Tokens.Space1, track.Y, Math.Max(4, track.W - Tokens.Space1 * 2), track.H);
            s.Fill(bar, Tokens.Parse(Tokens.Divider), bar.W / 2);
            var ratio = viewportSize / contentSize;
            var knobH = Math.Max(24, bar.H * ratio);
            var maxOffset = contentSize - viewportSize;
            var knobY = bar.Y + (bar.H - knobH) * (maxOffset <= 0 ? 0 : Math.Min(1, offset / maxOffset));
            var knob = new Rect(bar.X, knobY, bar.W, knobH);
            s.Fill(knob, Tokens.Parse(hover ? "#C9CCD2" : "#D6D9DE"), bar.W / 2);
        }

        public static double OffsetForScroll(double contentSize, double viewportSize, double current, double delta)
        {
            var max = Math.Max(0, contentSize - viewportSize);
            return Math.Max(0, Math.Min(max, current + delta));
        }
    }
}