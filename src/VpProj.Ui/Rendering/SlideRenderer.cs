using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using VpProj.Edit.Model;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Ui.Rendering
{
    /// <summary>
    /// 画布映射：把幻灯片坐标（EMU）映射到界面矩形。比例只由容器与实际页面尺寸决定，
    /// 与平台无关——同一容器尺寸在两端得到相同缩放与偏移。
    /// </summary>
    public readonly struct CanvasTransform
    {
        public CanvasTransform(SlideSize size, Rect frame)
        {
            Size = size;
            Frame = frame;
            var sx = frame.W / size.Cx;
            var sy = frame.H / size.Cy;
            Scale = Math.Min(sx, sy);
            var w = size.Cx * Scale;
            var h = size.Cy * Scale;
            OffsetX = frame.X + (frame.W - w) / 2;
            OffsetY = frame.Y + (frame.H - h) / 2;
            Width = w;
            Height = h;
        }

        public SlideSize Size { get; }
        public Rect Frame { get; }
        public double Scale { get; }
        public double OffsetX { get; }
        public double OffsetY { get; }
        public double Width { get; }
        public double Height { get; }

        /// <summary>幻灯片在界面上的实际矩形。</summary>
        public Rect SlideRect => new Rect(OffsetX, OffsetY, Width, Height);

        public double X(long emu) => OffsetX + emu * Scale;
        public double Y(long emu) => OffsetY + emu * Scale;
        public double Length(long emu) => emu * Scale;

        public Rect Map(SlideRect r) => new Rect(X(r.X), Y(r.Y), Length(r.Cx), Length(r.Cy));

        public long ToEmuX(double x) => (long)Math.Round((x - OffsetX) / Scale);
        public long ToEmuY(double y) => (long)Math.Round((y - OffsetY) / Scale);
        public long ToEmuLength(double len) => (long)Math.Round(len / Scale);
    }

    /// <summary>排好版的一行文字。Start / Length 是它在所属段落文字里的字符区间（各行首尾相接，合起来就是整段）。</summary>
    public sealed class LaidLine
    {
        public int Paragraph;
        public int Start;
        public int Length;
        public string Text;
        /// <summary>文字起点（已按对齐方式算好）。</summary>
        public double X;
        public double Top;
        public double Height;
        public double Width;
        /// <summary>这一行可用区域的左边与宽度（对齐、点击定位用）。</summary>
        public double AreaX;
        public double AreaW;
        public TextStyle Style;
        public bool Italic;
        public bool Underline;
        public bool Strike;
        public bool Bullet;
        public double BulletX;
        public bool LastOfParagraph;
        /// <summary>段内混排时，这一行按格式切成的小段（行内下标）；整行一种格式时为 null。</summary>
        public List<LineSegment> Segments;
        public double Bottom => Top + Height;

        /// <summary>行内第 i 个字符的字宽（混排时按它所在小段的字重算）。</summary>
        public double AdvanceAt(int i)
        {
            var style = Style;
            if (Segments != null)
                foreach (var seg in Segments)
                    if (i >= seg.Start && i < seg.Start + seg.Length) { style = seg.Style; break; }
            return TextMeasure.Advance(Text[i], style.Size, style.Weight, style.Family);
        }

        /// <summary>行首到行内第 n 个字符之前的宽度：光标、选区、点击定位都用它，与画出来的字对得上。</summary>
        public double WidthTo(int n)
        {
            n = Math.Max(0, Math.Min(n, Text.Length));
            if (Segments == null) return TextMeasure.Width(Text.Substring(0, n), Style);
            var w = 0.0;
            foreach (var seg in Segments)
            {
                if (seg.Start >= n) break;
                var end = Math.Min(n, seg.Start + seg.Length);
                for (var i = seg.Start; i < end; i++) w += TextMeasure.Advance(Text[i], seg.Style.Size, seg.Style.Weight, seg.Style.Family);
            }
            return w;
        }
    }

    /// <summary>一行里格式相同的一小段。</summary>
    public sealed class LineSegment
    {
        public int Start;
        public int Length;
        public TextStyle Style;
        public bool Italic;
        public bool Underline;
        public bool Strike;
    }

    /// <summary>
    /// 幻灯片文字排版：编辑画布、缩略图、放映画面、光标与选区全部用这一份结果，
    /// 因此“画出来的字”“光标的位置”“点击落到哪个字”永远对得上。
    /// </summary>
    public sealed class SlideTextLayout
    {
        public List<LaidLine> Lines { get; } = new List<LaidLine>(8);
        public Rect Inner { get; private set; }
        public double ContentTop { get; private set; }
        public double ContentBottom { get; private set; }

        /// <summary>段落的显示字号（磅）：段内字号优先，否则取母版 / 级别默认。</summary>
        public static double Points(TextParagraph p, SlideObjectKind kind, PlaceholderCapability placeholder, Theme theme) =>
            p.SizePt > 0 ? p.SizePt : (theme ?? DefaultTheme).DefaultPoints(kind, placeholder, p.Level);

        private static readonly Theme DefaultTheme = new Theme();

        public static SlideTextLayout Build(Rect box, SlideObjectKind kind, PlaceholderCapability placeholder,
            IReadOnlyList<TextParagraph> paragraphs, Theme theme, double pxPerEmu)
        {
            theme ??= DefaultTheme;
            var layout = new SlideTextLayout();
            var insetX = TextMetrics.InsetXEmu * pxPerEmu;
            var insetY = TextMetrics.InsetYEmu * pxPerEmu;
            var inner = new Rect(box.X + insetX, box.Y + insetY, Math.Max(1, box.W - insetX * 2), Math.Max(1, box.H - insetY * 2));
            layout.Inner = inner;
            var defaultColor = Tokens.Parse(theme.TextColor);
            var y = inner.Y;
            for (var pi = 0; pi < paragraphs.Count; pi++)
            {
                var p = paragraphs[pi];
                var basePoints = theme.DefaultPoints(kind, placeholder, p.Level);
                var whole = TextRuns.ParagraphFormat(p);
                var style = StyleOf(whole, basePoints, pxPerEmu, defaultColor, theme);
                var px = style.Size;
                var levelIndent = (Math.Max(1, p.Level) - 1) * TextMetrics.LevelIndentEmu * pxPerEmu;
                var hang = p.Bullet ? TextMetrics.BulletHangEmu * pxPerEmu : 0;
                var areaX = inner.X + levelIndent + hang;
                var areaW = Math.Max(px, inner.W - levelIndent - hang);
                // 行距：单倍行距 × 段落指定的倍数（没写即 1）。
                var spacing = TextMetrics.LineSpacing * (p.LineSpacing > 0 ? p.LineSpacing : 1.0);
                var text = p.Text ?? string.Empty;
                var mix = CharFormats.For(p, text, basePoints, pxPerEmu, defaultColor, theme);
                var first = true;
                var lines = mix == null ? Wrap(text, style, areaW, (bool[])null) : Wrap(text, areaW, mix.AdvanceAt);
                foreach (var (start, length) in lines)
                {
                    var segment = text.Substring(start, length);
                    var segments = mix?.Split(start, length);
                    // 一行里字号不一样时，行高按最大的那个字号算；各段文字共用一条基线。
                    var linePx = px;
                    if (segments != null && segments.Count > 0)
                    {
                        linePx = 0;
                        foreach (var seg in segments) linePx = Math.Max(linePx, seg.Style.Size);
                    }
                    var lineH = linePx * spacing;
                    var line = new LaidLine
                    {
                        Paragraph = pi, Start = start, Length = length, Text = segment,
                        Top = y, Height = lineH,
                        AreaX = areaX, AreaW = areaW, Style = linePx == px ? style : style.WithSize(linePx),
                        Italic = p.Italic, Underline = p.Underline, Strike = p.Strike,
                        Bullet = p.Bullet && first,
                        Segments = segments,
                    };
                    // 行尾空格不参与对齐宽度（与文字处理软件一致），但仍属于这一行。
                    var w = line.WidthTo(segment.TrimEnd(' ').Length);
                    line.X = p.Alignment == ParagraphAlignment.Center ? areaX + (areaW - w) / 2
                        : p.Alignment == ParagraphAlignment.Right ? areaX + areaW - w : areaX;
                    line.Width = line.WidthTo(length);
                    // 符号贴着文字走：居中 / 右对齐的段落，圆点也跟着在文字左侧。
                    line.BulletX = line.X - hang;
                    layout.Lines.Add(line);
                    first = false;
                    y += lineH;
                }
                layout.Lines[layout.Lines.Count - 1].LastOfParagraph = true;
            }
            layout.ContentTop = inner.Y;
            layout.ContentBottom = y;

            // 形状里的文字纵向居中（与 PowerPoint 形状的默认锚点一致）；占位符与文本框顶端对齐。
            if (kind == SlideObjectKind.Shape && layout.Lines.Count > 0)
            {
                var shift = (inner.H - (y - inner.Y)) / 2;
                foreach (var l in layout.Lines) l.Top += shift;
                layout.ContentTop += shift;
                layout.ContentBottom += shift;
            }
            return layout;
        }

        /// <summary>
        /// 折行：返回各行在原文里的 (起点, 长度)。西文按词折行（在最近的空格后断开），中日韩文字可在任意字后断开；
        /// 一个字符都不丢——空格留在行尾，所以各行长度之和恒等于原文长度，光标下标可以直接对应。
        /// </summary>
        public static List<(int Start, int Length)> Wrap(string text, TextStyle style, double maxWidth) => Wrap(text, style, maxWidth, null);

        /// <summary>同上；<paramref name="bold"/> 给出每个字是否加粗（段内混排时字宽逐字不同），为 null 时整段用 style 的字重。</summary>
        public static List<(int Start, int Length)> Wrap(string text, TextStyle style, double maxWidth, bool[] bold)
        {
            var result = new List<(int, int)>(2);
            if (string.IsNullOrEmpty(text)) { result.Add((0, 0)); return result; }
            var lineStart = 0;
            var w = 0.0;
            var lastBreak = -1;     // 可断点：该下标之前可以换行
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                var a = TextMeasure.Advance(ch, style.Size, WeightAt(style, bold, i));
                if (ch != ' ' && w + a > maxWidth && i > lineStart)
                {
                    var cut = lastBreak > lineStart ? lastBreak : i;
                    result.Add((lineStart, cut - lineStart));
                    lineStart = cut;
                    lastBreak = -1;
                    w = 0;
                    for (var k = lineStart; k < i; k++) w += TextMeasure.Advance(text[k], style.Size, WeightAt(style, bold, k));
                }
                w += a;
                if (ch == ' ' || IsCjk(ch)) lastBreak = i + 1;
                else if (i + 1 < text.Length && IsCjk(text[i + 1])) lastBreak = i + 1;
            }
            result.Add((lineStart, text.Length - lineStart));
            return result;
        }

        /// <summary>同上；逐字给出字宽（段内字号、字体、字重不一样时用）。</summary>
        public static List<(int Start, int Length)> Wrap(string text, double maxWidth, Func<int, double> advance)
        {
            var result = new List<(int, int)>(2);
            if (string.IsNullOrEmpty(text)) { result.Add((0, 0)); return result; }
            var lineStart = 0;
            var w = 0.0;
            var lastBreak = -1;
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                var a = advance(i);
                if (ch != ' ' && w + a > maxWidth && i > lineStart)
                {
                    var cut = lastBreak > lineStart ? lastBreak : i;
                    result.Add((lineStart, cut - lineStart));
                    lineStart = cut;
                    lastBreak = -1;
                    w = 0;
                    for (var k = lineStart; k < i; k++) w += advance(k);
                }
                w += a;
                if (ch == ' ' || IsCjk(ch)) lastBreak = i + 1;
                else if (i + 1 < text.Length && IsCjk(text[i + 1])) lastBreak = i + 1;
            }
            result.Add((lineStart, text.Length - lineStart));
            return result;
        }

        /// <summary>
        /// 一种文字格式对应的画法。字体：没指定、就是主题字体、或这台机器上没装的，一律用默认字体。
        /// </summary>
        internal static TextStyle StyleOf(CharFormat f, double basePoints, double pxPerEmu, Argb defaultColor, Theme theme)
        {
            var px = Math.Max(0.5, (f.SizePt > 0 ? f.SizePt : basePoints) * 12700 * pxPerEmu);
            var color = defaultColor;
            if (!string.IsNullOrEmpty(f.Color))
            {
                try { color = Tokens.Parse(f.Color); } catch (FormatException) { color = defaultColor; }
            }
            return TextStyle.ForSlide(px, f.Bold).WithColor(color).WithFamily(FamilyFor(f.Font, theme));
        }

        /// <summary>画这个字体名要用哪个字体：返回 null 表示默认字体。</summary>
        public static string FamilyFor(string font, Theme theme)
        {
            if (string.IsNullOrWhiteSpace(font)) return null;
            if (string.Equals(font, Tokens.FontFamily, StringComparison.OrdinalIgnoreCase)) return null;
            if (theme != null && (string.Equals(font, theme.MajorFont, StringComparison.OrdinalIgnoreCase) || string.Equals(font, theme.MinorFont, StringComparison.OrdinalIgnoreCase))) return null;
            return Core.FontBook.Find(font) != null ? font : null;
        }

        private static int WeightAt(TextStyle style, bool[] bold, int i) =>
            bold == null || i >= bold.Length ? style.Weight : bold[i] ? Tokens.WeightSemibold : Tokens.WeightRegular;

        private static bool IsCjk(char ch) => ch >= 0x2E80;

        /// <summary>
        /// 段内混排时每个字的画法：逐字格式由 <see cref="TextRuns.Resolve"/> 给出（与保存用同一套规则），这里只把它换成字号、字重、颜色、字体。
        /// </summary>
        private sealed class CharFormats
        {
            private CharFormat[] _formats;
            private TextStyle[] _styles;
            private string _text;

            public static CharFormats For(TextParagraph p, string text, double basePoints, double pxPerEmu, Argb defaultColor, Theme theme)
            {
                if (p.RunFormat == null || text.Length == 0) return null;
                var formats = TextRuns.Resolve(p);
                var f = new CharFormats { _formats = formats, _styles = new TextStyle[formats.Length], _text = text };
                for (var i = 0; i < formats.Length; i++)
                    f._styles[i] = i > 0 && formats[i].Equals(formats[i - 1]) ? f._styles[i - 1] : StyleOf(formats[i], basePoints, pxPerEmu, defaultColor, theme);
                return f;
            }

            public double AdvanceAt(int i) => TextMeasure.Advance(_text[i], _styles[i].Size, _styles[i].Weight, _styles[i].Family);

            /// <summary>把 [start, start+length) 这一行切成格式相同的小段（下标相对行首）。</summary>
            public List<LineSegment> Split(int start, int length)
            {
                var list = new List<LineSegment>(2);
                var from = 0;
                for (var i = 1; i <= length; i++)
                {
                    var a = start + from;
                    var b = start + i;
                    if (i < length && _formats[b].Equals(_formats[a])) continue;
                    list.Add(new LineSegment
                    {
                        Start = from, Length = i - from,
                        Style = _styles[a],
                        Italic = _formats[a].Italic, Underline = _formats[a].Underline, Strike = _formats[a].Strike,
                    });
                    from = i;
                }
                return list;
            }
        }

        public int LineIndexOf(int paragraph, int offset)
        {
            var last = -1;
            for (var i = 0; i < Lines.Count; i++)
            {
                var l = Lines[i];
                if (l.Paragraph != paragraph) continue;
                last = i;
                if (offset < l.Start + l.Length || (l.LastOfParagraph && offset <= l.Start + l.Length)) return i;
            }
            return last;
        }

        /// <summary>光标矩形（X、顶、高）。</summary>
        public (double X, double Top, double Height) Caret(int paragraph, int offset)
        {
            var li = LineIndexOf(paragraph, offset);
            if (li < 0) return (Inner.X, Inner.Y, 16);
            var l = Lines[li];
            var within = Math.Max(0, Math.Min(offset - l.Start, l.Length));
            return (l.X + l.WidthTo(within), l.Top, l.Height);
        }

        /// <summary>行内横坐标 → 字符下标（落在字的左半边算它之前，右半边算它之后）。</summary>
        public static int OffsetAt(LaidLine l, double x)
        {
            var cx = l.X;
            var text = l.Text;
            // 行尾的空格属于本行，但光标不越过它落到“下一行开头”的位置之外。
            var limit = l.LastOfParagraph ? text.Length : text.TrimEnd(' ').Length;
            for (var i = 0; i < limit; i++)
            {
                var a = l.AdvanceAt(i);
                if (x < cx + a / 2) return l.Start + i;
                cx += a;
            }
            return l.Start + limit;
        }

        /// <summary>画布坐标 → (段, 字符下标)。点在文字上方落到首行，下方落到末行。</summary>
        public (int Paragraph, int Offset) Hit(double x, double y)
        {
            if (Lines.Count == 0) return (0, 0);
            var line = Lines[Lines.Count - 1];
            for (var i = 0; i < Lines.Count; i++)
                if (y < Lines[i].Bottom) { line = Lines[i]; break; }
            return (line.Paragraph, OffsetAt(line, x));
        }
    }

    /// <summary>图片解码与缓存：同一份图片字节只解码一次。PNG 由内置解码器处理，其余格式交给窗口层接入的系统解码器。</summary>
    public static class SlideImages
    {
        private static readonly ConditionalWeakTable<byte[], Holder> Cache = new ConditionalWeakTable<byte[], Holder>();

        private sealed class Holder { public ImageBitmap Bitmap; }

        /// <summary>系统解码器（JPEG / GIF / BMP 等）：由窗口层在启动时接上；未接入时这些格式显示占位框。</summary>
        public static Func<byte[], ImageBitmap> SystemDecoder { get; set; }

        public static ImageBitmap Get(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8) return null;
            if (Cache.TryGetValue(bytes, out var holder)) return holder.Bitmap;
            ImageBitmap bitmap = null;
            if (PngReader.TryDecode(bytes, out var png))
            {
                var bgra = new byte[png.Rgba.Length];
                var opaque = true;
                for (var i = 0; i + 3 < bgra.Length; i += 4)
                {
                    bgra[i] = png.Rgba[i + 2]; bgra[i + 1] = png.Rgba[i + 1]; bgra[i + 2] = png.Rgba[i]; bgra[i + 3] = png.Rgba[i + 3];
                    if (bgra[i + 3] != 255) opaque = false;
                }
                bitmap = new ImageBitmap(png.Width, png.Height, bgra) { Opaque = opaque };
            }
            else if (SystemDecoder != null)
            {
                try { bitmap = SystemDecoder(bytes); }
                catch (Exception) { bitmap = null; }
            }
            Cache.Add(bytes, new Holder { Bitmap = bitmap });
            return bitmap;
        }
    }

    /// <summary>
    /// 幻灯片渲染：编辑画布、缩略图与放映页共用同一实现，因而“编辑所见即放映所得”。
    /// </summary>
    public static class SlideRenderer
    {
        public const string BackgroundColor = "#FFFFFF";

        /// <summary>渲染所需的单页视图。</summary>
        public interface IRenderableSlide
        {
            IReadOnlyList<RenderableObject> Objects { get; }
            IReadOnlyList<PlaceholderHint> Placeholders { get; }
            double Opacity { get; }
            double OffsetYFraction { get; }
        }

        public sealed class RenderableObject
        {
            public Guid Id { get; set; }
            public SlideObjectKind Kind { get; set; }
            /// <summary>占位符语义（标题/副标题/正文）；非占位符为 None。决定字号档位。</summary>
            public PlaceholderCapability Placeholder { get; set; }
            public ShapeGeometry? Geometry { get; set; }
            public SlideRect Bounds { get; set; }
            public bool FlipH { get; set; }
            public bool FlipV { get; set; }
            public string FillColor { get; set; }
            public string LineColor { get; set; }
            public long LineWidthEmu { get; set; }
            public IReadOnlyList<TextParagraph> Paragraphs { get; set; } = Array.Empty<TextParagraph>();
            public byte[] ImageBytes { get; set; }
            public long PixelCx { get; set; }
            public long PixelCy { get; set; }
            public string Name { get; set; }
            /// <summary>预设形状名（三角形、圆角矩形等）；基本形状为 null。</summary>
            public string PresetShape { get; set; }
            /// <summary>旋转角（度，顺时针，绕对象框中心）。</summary>
            public double RotationDeg { get; set; }
            /// <summary>自由路径轮廓（归一化）；没有时为 null。</summary>
            public ShapeOutline CustomOutline { get; set; }
            /// <summary>表格内容（表格对象才有）。</summary>
            public TableVisual Table { get; set; }
            /// <summary>正在编辑的单元格（文字由编辑层画）及其编辑缓冲区；没有时行号为 -1。</summary>
            public int EditingRow { get; set; } = -1;
            public int EditingColumn { get; set; } = -1;
            public IReadOnlyList<TextParagraph> EditingParagraphs { get; set; }
        }

        /// <summary>空占位符的编辑态提示（仅编辑画布绘制，放映不显示）。</summary>
        public sealed class PlaceholderHint
        {
            public SlideRect Bounds { get; set; }
            public string Text { get; set; }
            public PlaceholderCapability Placeholder { get; set; }
        }

        public static RenderableObject FromModel(SlideObject o, IReadOnlyDictionary<string, byte[]> media)
        {
            byte[] bytes = null;
            if (o.MediaPartName != null && media != null) media.TryGetValue(o.MediaPartName, out bytes);
            return new RenderableObject
            {
                Id = o.Id,
                Kind = o.Kind,
                Placeholder = o.Placeholder,
                Geometry = o.Geometry,
                Bounds = o.Bounds,
                FlipH = o.FlipH,
                FlipV = o.FlipV,
                FillColor = o.FillColor,
                LineColor = o.LineColor,
                LineWidthEmu = o.LineWidthEmu,
                Paragraphs = o.Paragraphs,
                ImageBytes = bytes,
                PixelCx = o.PixelCx,
                PixelCy = o.PixelCy,
                PresetShape = o.PresetShape,
                RotationDeg = o.RotationDeg,
                CustomOutline = o.CustomOutline,
                Table = o.Table,
            };
        }

        /// <summary>一次整页绘制的可选项。</summary>
        public sealed class PaintOptions
        {
            /// <summary>画空占位符的虚线框与“单击此处添加…”提示（只有编辑画布需要）。</summary>
            public bool PlaceholderHints;
            /// <summary>这个对象的文字不画（正在编辑：文字由编辑层按编辑缓冲区画）。</summary>
            public Guid? SkipTextOf;
            /// <summary>拖动 / 缩放预览时的临时位置；不在表里的对象按文稿里的位置画。</summary>
            public IReadOnlyDictionary<Guid, SlideRect> BoundsOverride;
            /// <summary>正在编辑的表格单元格（配合 SkipTextOf）：这一格的文字不画，行高按 EditingCellParagraphs 排。</summary>
            public int EditingCellRow = -1, EditingCellColumn = -1;
            public IReadOnlyList<TextParagraph> EditingCellParagraphs;
            /// <summary>拖旋转手柄预览时的临时角度。</summary>
            public IReadOnlyDictionary<Guid, double> RotationOverride;
            /// <summary>整页不透明度以外的位移（推入切换）：以页高为单位。</summary>
            public double OffsetYFraction;
            /// <summary>页面底色之外再画 1px 边线（缩略图）。</summary>
            public bool Border;
        }

        /// <summary>按文稿模型绘制整页：底色（随母版配色映射）+ 全部对象。</summary>
        public static void PaintSlide(Surface s, CanvasTransform t, Slide slide, Theme theme, IReadOnlyDictionary<string, byte[]> media,
            PaintOptions options = null)
        {
            if (s == null || slide == null) return;
            theme ??= new Theme();
            options ??= new PaintOptions();
            var page = t.SlideRect;
            var dy = t.Height * options.OffsetYFraction;
            if (dy != 0) page = page.Offset(0, dy);
            s.Fill(page, Tokens.Parse(theme.BackgroundColor));
            s.ClipPush(page);
            DrawBackdrop(s, t, slide.Backdrop, page, theme, media, dy);
            // 只读显示项（表格、图表框、组合里的形状）按它们在原文件里的叠放位置穿插在可编辑对象之间。
            var visuals = slide.Visuals;
            var nextVisual = 0;
            var objectIndex = 0;
            foreach (var o in slide.Objects)
            {
                while (nextVisual < visuals.Count && visuals[nextVisual].Order <= objectIndex)
                    DrawVisual(s, t, visuals[nextVisual++], theme, media, dy);
                objectIndex++;
                var bounds = o.Bounds;
                if (options.BoundsOverride != null && options.BoundsOverride.TryGetValue(o.Id, out var moved)) bounds = moved;
                var r = t.Map(bounds);
                if (dy != 0) r = r.Offset(0, dy);
                if (r.Right < page.X - 2 || r.X > page.Right + 2 || r.Bottom < page.Y - 2 || r.Y > page.Bottom + 2) continue;
                var ro = FromModel(o, media);
                ro.Bounds = bounds;
                if (options.RotationOverride != null && options.RotationOverride.TryGetValue(o.Id, out var turnedTo)) ro.RotationDeg = turnedTo;
                var empty = o.Kind == SlideObjectKind.Placeholder && o.PlainText.Length == 0;
                var skipText = options.SkipTextOf.HasValue && options.SkipTextOf.Value == o.Id;
                if (skipText && o.Kind == SlideObjectKind.Table)
                {
                    ro.EditingRow = options.EditingCellRow; ro.EditingColumn = options.EditingCellColumn; ro.EditingParagraphs = options.EditingCellParagraphs;
                }
                if (empty && options.PlaceholderHints && !skipText)
                    DrawHint(s, r, o.Placeholder, theme, t.Scale, TextMetrics.PlaceholderAlignment(slide.Layout, o.Placeholder));
                DrawObjectCore(s, r, ro, theme, t.Scale, !skipText);
            }
            while (nextVisual < visuals.Count) DrawVisual(s, t, visuals[nextVisual++], theme, media, dy);
            s.ClipPop();
            if (options.Border) s.Stroke(page, Tokens.Parse(Tokens.Border), 1);
        }

        /// <summary>页面衬底：背景色 → 背景图（铺满整页）→ 母版与版式上的装饰图形。文件没给的部分保持主题底色。</summary>
        private static void DrawBackdrop(Surface s, CanvasTransform t, SlideBackdrop backdrop, Rect page, Theme theme,
            IReadOnlyDictionary<string, byte[]> media, double dy)
        {
            if (backdrop == null) return;
            var color = ParseColor(backdrop.Color);
            if (color.HasValue) s.Fill(page, color.Value);
            if (backdrop.MediaPartName != null && media != null && media.TryGetValue(backdrop.MediaPartName, out var bytes) && bytes != null)
            {
                var picture = new RenderableObject { Id = Guid.Empty, Kind = SlideObjectKind.Picture, ImageBytes = bytes };
                DrawObjectCore(s, page, picture, theme, t.Scale, false);
            }
            foreach (var visual in backdrop.Visuals) DrawVisual(s, t, visual, theme, media, dy);
        }

        private static void DrawVisual(Surface s, CanvasTransform t, SlideVisual v, Theme theme, IReadOnlyDictionary<string, byte[]> media, double dy)
        {
            var r = t.Map(v.Bounds);
            if (dy != 0) r = r.Offset(0, dy);
            if (v.Shape != null)
            {
                var ro = FromModel(v.Shape, media);
                DrawObjectCore(s, r, ro, theme, t.Scale, true);
                return;
            }
            if (v.Table != null)
            {
                DrawTable(s, r, v.Table, theme, t.Scale);
                return;
            }
            if (v.Chart != null)
            {
                ChartRenderer.Draw(s, r, v.Chart, t.Scale);
                return;
            }
            // 读不出数据的图表、SmartArt、嵌入对象：只画一个带说明的框，表明“这里有内容，本软件不显示，保存时保留”。
            s.Fill(r, Tokens.Parse(Tokens.HoverNeutral));
            DashedRect(s, r, Tokens.Parse(Tokens.BorderAlt));
            var size = Math.Max(4, Math.Min(18 * 12700 * t.Scale, r.H * 0.3));
            var style = TextStyle.ForSlide(size, false).WithColor(Tokens.Parse(Tokens.TextPlaceholder));
            var text = (v.Label ?? "对象") + "（保存时保留，此处不显示内容）";
            if (TextMeasure.Width(text, style) > r.W - 8) text = v.Label ?? "对象";
            if (size < 4.5 || TextMeasure.Width(text, style) > r.W) return;
            s.TextLine(text, r.X + (r.W - TextMeasure.Width(text, style)) / 2, r.Y + (r.H - size * style.LineHeight) / 2, r.W, style);
        }

        /// <summary>表格里一个单元格排好版的结果。</summary>
        public sealed class TableCellBox
        {
            public int Row, Column;
            /// <summary>单元格的范围（行高已按文字撑开）。</summary>
            public Rect Box;
            /// <summary>文字排版；空单元格为 null。</summary>
            public SlideTextLayout Layout;
            public Argb? Fill;
            public bool Header;
        }

        /// <summary>标题行的显示样式：白字加粗（文字自己设了颜色的保持原色）。只影响显示，不改文稿。</summary>
        public static IReadOnlyList<TextParagraph> CellDisplayParagraphs(IReadOnlyList<TextParagraph> paragraphs, bool header)
        {
            if (!header) return paragraphs;
            var copy = new List<TextParagraph>(paragraphs.Count);
            foreach (var para in paragraphs)
            {
                var c = para.Clone();
                c.Bold = true;
                if (c.Color == null) c.Color = "FFFFFF";
                copy.Add(c);
            }
            return copy;
        }

        /// <summary>
        /// 表格排版：列宽、行高按比例铺满表格框，文字放不下的行再往下撑开。
        /// 配色按 PowerPoint 默认的“中度样式 2”：标题行主题色底白字加粗，其余行隔行浅色；单元格自己写了底色的按单元格的。
        /// replaceRow / replaceColumn 指定的单元格改用 replacement 的段落排（正在编辑的单元格按编辑缓冲区排）。
        /// </summary>
        public static List<TableCellBox> LayoutTable(Rect r, TableVisual table, Theme theme, double pxPerEmu,
            int replaceRow = -1, int replaceColumn = -1, IReadOnlyList<TextParagraph> replacement = null)
        {
            var result = new List<TableCellBox>();
            var cols = table.ColumnWidths.Count;
            if (cols == 0 || table.Rows.Count == 0) return result;
            long total = 0;
            foreach (var w in table.ColumnWidths) total += Math.Max(0, w);
            if (total <= 0) return result;
            long totalH = 0;
            foreach (var row in table.Rows) totalH += Math.Max(0, row.Height);
            var xs = new double[cols + 1];
            xs[0] = r.X;
            for (var i = 0; i < cols; i++) xs[i + 1] = xs[i] + r.W * Math.Max(0, table.ColumnWidths[i]) / total;

            theme ??= new Theme();
            var accent = ParseColor(theme.Accent1) ?? Tokens.Parse("#4472C4");
            var white = Tokens.Parse("#FFFFFF");
            var band1 = Mix(accent, white, 0.60);
            var band2 = Mix(accent, white, 0.80);
            var styled = table.HeaderRow || table.BandedRows;

            var y = r.Y;
            for (var ri = 0; ri < table.Rows.Count; ri++)
            {
                var row = table.Rows[ri];
                var header = table.HeaderRow && ri == 0;
                var rowH = Math.Max(totalH > 0 ? r.H * Math.Max(0, row.Height) / totalH : r.H / table.Rows.Count, 2);
                var first = result.Count;
                var col = 0;
                for (var ci = 0; ci < row.Cells.Count; ci++)
                {
                    var cell = row.Cells[ci];
                    if (col >= cols) break;
                    var span = Math.Min(cell.GridSpan, cols - col);
                    var box = new Rect(xs[col], y, xs[col + span] - xs[col], rowH);
                    col += span;
                    if (cell.Merged) continue;
                    Argb? fill = ParseColor(cell.FillColor);
                    if (!fill.HasValue && styled)
                        fill = header ? accent : table.BandedRows ? ((ri - (table.HeaderRow ? 1 : 0)) % 2 == 0 ? band1 : band2) : band2;
                    IReadOnlyList<TextParagraph> source = ri == replaceRow && ci == replaceColumn && replacement != null ? replacement : cell.Paragraphs;
                    var paragraphs = CellDisplayParagraphs(source, header);
                    var layout = paragraphs.Count == 0 ? null : SlideTextLayout.Build(box, SlideObjectKind.TextBox, PlaceholderCapability.None, paragraphs, theme, pxPerEmu);
                    if (layout != null) rowH = Math.Max(rowH, layout.ContentBottom - y + TextMetrics.InsetYEmu * pxPerEmu);
                    result.Add(new TableCellBox { Row = ri, Column = ci, Box = box, Layout = layout, Fill = fill, Header = header });
                }
                for (var k = first; k < result.Count; k++) result[k].Box = new Rect(result[k].Box.X, y, result[k].Box.W, rowH);
                y += rowH;
            }
            return result;
        }

        private static void DrawTable(Surface s, Rect r, TableVisual table, Theme theme, double pxPerEmu,
            int skipRow = -1, int skipColumn = -1, IReadOnlyList<TextParagraph> editing = null)
        {
            var styled = table.HeaderRow || table.BandedRows;
            var grid = styled ? Tokens.Parse("#FFFFFF") : Tokens.Parse(Tokens.BorderAlt);
            foreach (var cell in LayoutTable(r, table, theme, pxPerEmu, skipRow, skipColumn, editing))
            {
                if (cell.Fill.HasValue) s.Fill(cell.Box, cell.Fill.Value);
                s.Stroke(cell.Box, grid, 1);
                // 正在编辑的单元格：文字由编辑层画（带光标与选区）。
                if (cell.Layout != null && !(cell.Row == skipRow && cell.Column == skipColumn)) DrawLayout(s, cell.Layout);
            }
        }

        private static Argb Mix(Argb a, Argb b, double toB) => new Argb(255,
            (byte)Math.Round(a.R + (b.R - a.R) * toB), (byte)Math.Round(a.G + (b.G - a.G) * toB), (byte)Math.Round(a.B + (b.B - a.B) * toB));

        public static string HintText(PlaceholderCapability cap) => cap switch
        {
            PlaceholderCapability.Title => "单击此处添加标题",
            PlaceholderCapability.SubTitle => "单击此处添加副标题",
            _ => "单击此处添加文本",
        };

        /// <summary>空占位符：虚线框 + 灰色提示语（按占位符自己的字号显示，与 PowerPoint 一致）。只画在界面上，不进文件。</summary>
        private static void DrawHint(Surface s, Rect r, PlaceholderCapability cap, Theme theme, double pxPerEmu,
            ParagraphAlignment alignment = ParagraphAlignment.Left)
        {
            DashedRect(s, r, Tokens.Parse(Tokens.StatusGray));
            var hint = new TextParagraph(HintText(cap), 1, cap == PlaceholderCapability.Body) { Color = theme.DarkBackground ? "A0A4AB" : "8A909B", Alignment = alignment };
            var layout = SlideTextLayout.Build(r, SlideObjectKind.Placeholder, cap, new[] { hint }, theme, pxPerEmu);
            DrawLayout(s, layout);
        }

        public static void DashedRect(Surface s, Rect r, Argb color, double dash = 4, double gap = 3)
        {
            for (var x = r.X; x < r.Right; x += dash + gap)
            {
                var w = Math.Min(dash, r.Right - x);
                s.Fill(new Rect(x, r.Y, w, 1), color);
                s.Fill(new Rect(x, r.Bottom - 1, w, 1), color);
            }
            for (var y = r.Y; y < r.Bottom; y += dash + gap)
            {
                var h = Math.Min(dash, r.Bottom - y);
                s.Fill(new Rect(r.X, y, 1, h), color);
                s.Fill(new Rect(r.Right - 1, y, 1, h), color);
            }
        }

        /// <summary>绘制整页（兼容入口：按可渲染视图画）。</summary>
        public static void DrawSlide(Surface s, CanvasTransform t, IRenderableSlide slide, bool editing, Guid? selectedId = null,
            PlaceholderCapability? titleCapability = null)
        {
            if (s == null || slide == null) return;
            var theme = new Theme();
            var page = t.SlideRect;
            var dy = t.Height * slide.OffsetYFraction;
            if (slide.OffsetYFraction != 0) page = page.Offset(0, dy);
            s.Fill(page, Tokens.Parse(BackgroundColor));
            if (editing)
                foreach (var hint in slide.Placeholders)
                    DrawHint(s, t.Map(hint.Bounds), hint.Placeholder, theme, t.Scale);
            foreach (var o in slide.Objects)
            {
                var r = t.Map(o.Bounds);
                if (slide.OffsetYFraction != 0) r = r.Offset(0, dy);
                DrawObjectCore(s, r, o, theme, t.Scale, true);
            }
        }

        public static void DrawObject(Surface s, Rect r, RenderableObject o, CanvasTransform t, bool editing, bool selected) =>
            DrawObjectCore(s, r, o, new Theme(), t.Scale, true);

        private static void DrawObjectCore(Surface s, Rect r, RenderableObject o, Theme theme, double pxPerEmu, bool withText)
        {
            var turned = Math.Abs(o.RotationDeg % 360) > 0.01;
            switch (o.Kind)
            {
                case SlideObjectKind.Picture:
                    // 旋转的图片：整张图画进旋转组，由绘图层整体转过去。
                    if (turned) s.BeginRotate(r.Inflate(1), r.X + r.W / 2, r.Y + r.H / 2, o.RotationDeg);
                    DrawPicture(s, r, o);
                    if (turned) s.EndRotate();
                    return;
                case SlideObjectKind.Shape:
                    DrawShape(s, r, o, pxPerEmu);
                    break;
                case SlideObjectKind.Table:
                    if (o.Table != null) DrawTable(s, r, o.Table, theme, pxPerEmu, o.EditingRow, o.EditingColumn, o.EditingParagraphs);
                    return;
            }
            if (!withText || o.Paragraphs == null || o.Paragraphs.Count == 0) return;
            if (o.Geometry == ShapeGeometry.Line || o.Geometry == ShapeGeometry.Arrow) return;
            var layout = SlideTextLayout.Build(r, o.Kind, o.Placeholder, o.Paragraphs, theme, pxPerEmu);
            if (!turned) { DrawLayout(s, layout); return; }
            // 旋转对象里的文字：形状轮廓已按多边形转好，文字画进旋转组跟着转。组的范围取对象框与文字实际占位的并集。
            double x0 = r.X, y0 = r.Y, x1 = r.Right, y1 = r.Bottom;
            foreach (var l in layout.Lines)
            {
                x0 = Math.Min(x0, l.Bullet ? Math.Min(l.X, l.BulletX) : l.X); x1 = Math.Max(x1, l.X + l.Width + l.Style.Size);
                y0 = Math.Min(y0, l.Top); y1 = Math.Max(y1, l.Top + l.Height + l.Style.Size * 0.2);
            }
            s.BeginRotate(new Rect(x0, y0, x1 - x0, y1 - y0), r.X + r.W / 2, r.Y + r.H / 2, o.RotationDeg);
            DrawLayout(s, layout);
            s.EndRotate();
        }

        /// <summary>把排好版的文字画出来（项目符号画成圆点、下划线画成细线）。</summary>
        public static void DrawLayout(Surface s, SlideTextLayout layout)
        {
            foreach (var l in layout.Lines)
            {
                var size = l.Style.Size;
                if (l.Bullet)
                {
                    var dot = Math.Max(1.5, size * 0.18);
                    s.Ellipse(new Rect(l.BulletX + size * 0.12, l.Top + (l.Height - dot) / 2 + size * 0.03, dot, dot), l.Style.Color);
                }
                if (l.Length == 0) continue;
                if (size < 4)
                {
                    // 缩得太小的文字（缩略图里的小字号）画成一条淡色横线：保留“这里有一行字”的版面信息。
                    var w = Math.Min(l.Width, l.AreaW);
                    if (w > 0.5) s.Fill(new Rect(l.X, l.Top + l.Height * 0.35, w, Math.Max(1, size * 0.45)), Argb.WithAlpha(l.Style.Color, 0.45));
                    continue;
                }
                // 字形框在行内纵向居中：指令矩形的顶要扣掉样式自带行高与实际行高之差的一半。
                var glyphTop = l.Top + (l.Height - size) / 2;
                var rectTop = glyphTop - (l.Style.LineHeight - 1) * size / 2;
                if (l.Segments != null)
                {
                    // 段内混排：一小段一小段地画，各用自己的字重、颜色、斜体与下划线。
                    var visibleLength = l.Text.TrimEnd(' ').Length;
                    foreach (var seg in l.Segments)
                    {
                        var sx = l.X + l.WidthTo(seg.Start);
                        var sw = l.WidthTo(seg.Start + seg.Length) - l.WidthTo(seg.Start);
                        // 字号比这一行最大的字小的小段：往下挪到同一条基线上（基线在字顶下方 0.88 个字号处）。
                        var ss = seg.Style.Size;
                        var segGlyphTop = glyphTop + (size - ss) * 0.88;
                        var segRectTop = segGlyphTop - (seg.Style.LineHeight - 1) * ss / 2;
                        if (ss >= 4) s.TextLine(l.Text.Substring(seg.Start, seg.Length), sx, segRectTop, sw + ss, seg.Style, seg.Italic);
                        else if (sw > 0.5) s.Fill(new Rect(sx, segGlyphTop + ss * 0.35, sw, Math.Max(1, ss * 0.45)), Argb.WithAlpha(seg.Style.Color, 0.45));
                        if (!seg.Underline && !seg.Strike) continue;
                        var uw = l.WidthTo(Math.Min(visibleLength, seg.Start + seg.Length)) - l.WidthTo(seg.Start);
                        if (uw <= 0) continue;
                        if (seg.Underline) s.Fill(new Rect(sx, segGlyphTop + ss * 1.02, uw, Math.Max(1, ss * 0.06)), seg.Style.Color);
                        if (seg.Strike) s.Fill(new Rect(sx, segGlyphTop + ss * 0.56, uw, Math.Max(1, ss * 0.06)), seg.Style.Color);
                    }
                    continue;
                }
                s.TextLine(l.Text, l.X, rectTop, l.Width + size, l.Style, l.Italic);
                if (l.Underline || l.Strike)
                {
                    var w = TextMeasure.Width(l.Text.TrimEnd(' '), l.Style);
                    if (l.Underline) s.Fill(new Rect(l.X, glyphTop + size * 1.02, w, Math.Max(1, size * 0.06)), l.Style.Color);
                    if (l.Strike) s.Fill(new Rect(l.X, glyphTop + size * 0.56, w, Math.Max(1, size * 0.06)), l.Style.Color);
                }
            }
        }

        /// <summary>直线 / 箭头的两个端点（按翻转确定方向：默认左上到右下）。</summary>
        public static ((double X, double Y) From, (double X, double Y) To) LineEnds(Rect r, bool flipH, bool flipV)
        {
            var x1 = flipH ? r.Right : r.X; var x2 = flipH ? r.X : r.Right;
            var y1 = flipV ? r.Bottom : r.Y; var y2 = flipV ? r.Y : r.Bottom;
            return ((x1, y1), (x2, y2));
        }

        private static void DrawShape(Surface s, Rect r, RenderableObject o, double pxPerEmu)
        {
            var fill = ParseColor(o.FillColor);
            var line = ParseColor(o.LineColor);
            var width = Math.Max(1, o.LineWidthEmu * pxPerEmu);
            var turned = Math.Abs(o.RotationDeg % 360) > 0.01;
            if (o.Geometry == ShapeGeometry.Rectangle || o.Geometry == null || (o.Geometry == ShapeGeometry.Ellipse && turned))
            {
                // 预设形状（三角形、菱形、块箭头……）与旋转过的矩形 / 椭圆：画成多边形。普通矩形走下面的原路径。
                if (o.Geometry != ShapeGeometry.Ellipse && o.CustomOutline != null)
                {
                    // 自由路径：每段轮廓按对象框放大、翻转、旋转后，闭合且要填充的填色，再描边。
                    foreach (var path in o.CustomOutline.Paths)
                    {
                        var pts = new List<(double X, double Y)>(path.Points.Count);
                        foreach (var (px, py) in path.Points) pts.Add((r.X + px * r.W, r.Y + py * r.H));
                        if (o.FlipH || o.FlipV) PresetShapes.Flip(pts, r, o.FlipH, o.FlipV);
                        if (turned) PresetShapes.Rotate(pts, r, o.RotationDeg);
                        if (fill.HasValue && path.Fill && pts.Count >= 3) s.Polygon(pts, fill.Value);
                        if (line.HasValue && path.Stroke) s.Path(pts, line.Value, width, path.Closed);
                    }
                    return;
                }
                var outline = o.Geometry == ShapeGeometry.Ellipse ? PresetShapes.Ellipse(r) : PresetShapes.Outline(o.PresetShape, r);
                if (outline == null && turned) outline = PresetShapes.Rectangle(r);
                if (outline != null)
                {
                    if (o.FlipH || o.FlipV) PresetShapes.Flip(outline, r, o.FlipH, o.FlipV);
                    if (turned) PresetShapes.Rotate(outline, r, o.RotationDeg);
                    if (fill.HasValue) s.Polygon(outline, fill.Value);
                    if (line.HasValue) s.Path(outline, line.Value, width, true);
                    return;
                }
            }
            switch (o.Geometry)
            {
                case ShapeGeometry.Ellipse:
                    if (fill.HasValue) s.Ellipse(r, fill.Value);
                    if (line.HasValue) StrokeEllipse(s, r, line.Value, width);
                    break;
                case ShapeGeometry.Line:
                case ShapeGeometry.Arrow:
                {
                    if (!line.HasValue) break;
                    var (from, to) = LineEnds(r, o.FlipH, o.FlipV);
                    if (turned)
                    {
                        var ends = new List<(double X, double Y)> { from, to };
                        PresetShapes.Rotate(ends, r, o.RotationDeg);
                        from = ends[0]; to = ends[1];
                    }
                    if (o.Geometry == ShapeGeometry.Line) { s.Path(new[] { from, to }, line.Value, width); break; }
                    // 箭头：线段 + 终点处的实心三角（长约 4.5 倍线宽，至少 8px 见得着）。
                    var dx = to.X - from.X; var dy = to.Y - from.Y;
                    var len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 0.5) break;
                    var ux = dx / len; var uy = dy / len;
                    var head = Math.Min(len, Math.Max(3 * pxPerEmu * 12700 * 2, width * 4.5));
                    var half = head * 0.5;
                    var bx = to.X - ux * head; var by = to.Y - uy * head;
                    s.Path(new[] { from, (bx + ux * 0.5, by + uy * 0.5) }, line.Value, width);
                    s.Polygon(new[] { to, (bx - uy * half, by + ux * half), (bx + uy * half, by - ux * half) }, line.Value);
                    break;
                }
                default:
                    if (fill.HasValue) s.Fill(r, fill.Value, 0);
                    if (line.HasValue) s.Stroke(r.Inflate(width / 2), line.Value, width, 0);
                    break;
            }
        }

        private static void StrokeEllipse(Surface s, Rect r, Argb color, double width)
        {
            var pts = new List<(double, double)>();
            var cx = r.X + r.W / 2;
            var cy = r.Y + r.H / 2;
            var n = (int)Math.Max(24, Math.Min(96, (r.W + r.H) / 4));
            for (var i = 0; i <= n; i++)
            {
                var a = Math.PI * 2 * i / n;
                pts.Add((cx + Math.Cos(a) * r.W / 2, cy + Math.Sin(a) * r.H / 2));
            }
            s.Path(pts, color, width);
        }

        private static void DrawPicture(Surface s, Rect r, RenderableObject o)
        {
            var bmp = SlideImages.Get(o.ImageBytes);
            if (bmp == null)
            {
                // 无法解码的图片：绘制中性占位框 + 图标，不伪造内容
                s.Fill(r, Tokens.Parse(Tokens.HoverNeutral), 0);
                s.Stroke(r, Tokens.Parse(Tokens.BorderAlt), 1, 0);
                var side = Math.Min(r.W, r.H) * 0.4;
                if (side >= 6)
                    s.Icon("image", new Rect(r.X + (r.W - side) / 2, r.Y + (r.H - side) / 2, side, side),
                        Tokens.Parse(Tokens.TextPlaceholder));
                return;
            }
            // 图片铺满对象框（与 PowerPoint 的 stretch 填充一致）：对象框的宽高比由插入与缩放时保持。
            s.Image(r, bmp);
            var line = ParseColor(o.LineColor);
            if (line.HasValue && o.LineWidthEmu > 0) s.Stroke(r, line.Value, 1, 0);
        }

        /// <summary>段落对齐从模型取值映射到绘制指令的取值。</summary>
        public static TextAlign ToUiAlign(ParagraphAlignment alignment) => alignment switch
        {
            ParagraphAlignment.Center => TextAlign.Center,
            ParagraphAlignment.Right => TextAlign.Right,
            _ => TextAlign.Left,
        };

        /// <summary>占位符默认字号（磅，默认母版）：标题 44、副标题 32，正文按级别。</summary>
        public static double TitleFontPoints(PlaceholderCapability capability) => capability switch
        {
            PlaceholderCapability.Title => Theme.DefaultTitleSizePt,
            PlaceholderCapability.SubTitle => Theme.DefaultBodySizePt + 4,
            _ => 0,
        };

        public static Argb? ParseColor(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            try { return Tokens.Parse(hex); }
            catch (FormatException) { return null; }
        }
    }

    /// <summary>最小 PNG 解码：8 位 RGB/RGBA、非隔行。用于把图片对象渲染到画布；不支持时由调用方回退为占位框。</summary>
    internal static class PngReader
    {
        public sealed class Bitmap
        {
            public int Width { get; set; }
            public int Height { get; set; }
            public byte[] Rgba { get; set; }

            public Argb Get(int x, int y)
            {
                var i = (y * Width + x) * 4;
                return new Argb(Rgba[i + 3], Rgba[i], Rgba[i + 1], Rgba[i + 2]);
            }
        }

        public static bool TryDecode(byte[] data, out Bitmap bitmap)
        {
            bitmap = null;
            if (data == null || data.Length < 33) return false;
            if (data[0] != 0x89 || data[1] != 'P' || data[2] != 'N' || data[3] != 'G') return false;

            var pos = 8;
            int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
            var idat = new List<byte>(data.Length);
            while (pos + 8 <= data.Length)
            {
                var len = ReadInt(data, pos);
                var type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
                var body = pos + 8;
                if (len < 0 || body + len > data.Length) return false;
                switch (type)
                {
                    case "IHDR":
                        width = ReadInt(data, body);
                        height = ReadInt(data, body + 4);
                        bitDepth = data[body + 8];
                        colorType = data[body + 9];
                        interlace = data[body + 12];
                        break;
                    case "IDAT":
                        for (var i = 0; i < len; i++) idat.Add(data[body + i]);
                        break;
                    case "IEND":
                        pos = data.Length;
                        continue;
                }
                pos = body + len + 4;
            }

            if (width <= 0 || height <= 0 || bitDepth != 8 || interlace != 0) return false;
            var channels = colorType switch { 2 => 3, 6 => 4, 0 => 1, 4 => 2, _ => 0 };
            if (channels == 0) return false;

            var raw = Inflate(idat.ToArray());
            if (raw == null) return false;
            var stride = width * channels;
            if (raw.Length < (stride + 1) * height) return false;

            var pixels = new byte[stride * height];
            var prev = new byte[stride];
            for (var y = 0; y < height; y++)
            {
                var filter = raw[y * (stride + 1)];
                var row = new byte[stride];
                Buffer.BlockCopy(raw, y * (stride + 1) + 1, row, 0, stride);
                Unfilter(filter, row, prev, channels);
                Buffer.BlockCopy(row, 0, pixels, y * stride, stride);
                prev = row;
            }

            var rgba = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                switch (channels)
                {
                    case 4:
                        rgba[i * 4 + 0] = pixels[i * 4 + 0];
                        rgba[i * 4 + 1] = pixels[i * 4 + 1];
                        rgba[i * 4 + 2] = pixels[i * 4 + 2];
                        rgba[i * 4 + 3] = pixels[i * 4 + 3];
                        break;
                    case 3:
                        rgba[i * 4 + 0] = pixels[i * 3 + 0];
                        rgba[i * 4 + 1] = pixels[i * 3 + 1];
                        rgba[i * 4 + 2] = pixels[i * 3 + 2];
                        rgba[i * 4 + 3] = 255;
                        break;
                    case 2:
                        rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = pixels[i * 2 + 0];
                        rgba[i * 4 + 3] = pixels[i * 2 + 1];
                        break;
                    default:
                        rgba[i * 4 + 0] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = pixels[i];
                        rgba[i * 4 + 3] = 255;
                        break;
                }
            }
            bitmap = new Bitmap { Width = width, Height = height, Rgba = rgba };
            return true;
        }

        private static void Unfilter(byte filter, byte[] row, byte[] prev, int bpp)
        {
            switch (filter)
            {
                case 0: return;
                case 1:
                    for (var i = bpp; i < row.Length; i++) row[i] = (byte)(row[i] + row[i - bpp]);
                    return;
                case 2:
                    for (var i = 0; i < row.Length; i++) row[i] = (byte)(row[i] + prev[i]);
                    return;
                case 3:
                    for (var i = 0; i < row.Length; i++)
                    {
                        var left = i >= bpp ? row[i - bpp] : 0;
                        row[i] = (byte)(row[i] + ((left + prev[i]) >> 1));
                    }
                    return;
                case 4:
                    for (var i = 0; i < row.Length; i++)
                    {
                        var a = i >= bpp ? row[i - bpp] : 0;
                        var b = prev[i];
                        var c = i >= bpp ? prev[i - bpp] : 0;
                        var p = a + b - c;
                        var pa = Math.Abs(p - a); var pb = Math.Abs(p - b); var pc = Math.Abs(p - c);
                        var pred = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                        row[i] = (byte)(row[i] + pred);
                    }
                    return;
            }
        }

        private static int ReadInt(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];

        private static byte[] Inflate(byte[] zlib)
        {
            if (zlib.Length < 3) return null;
            try
            {
                using var input = new System.IO.MemoryStream(zlib, 2, zlib.Length - 2);
                using var deflate = new System.IO.Compression.DeflateStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = new System.IO.MemoryStream(zlib.Length * 3);
                deflate.CopyTo(output);
                return output.ToArray();
            }
            catch (Exception ex) when (ex is System.IO.InvalidDataException || ex is ArgumentException)
            {
                return null;
            }
        }
    }
}