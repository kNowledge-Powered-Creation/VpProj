using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Edit.Model
{
    /// <summary>段落：文本 + 级别（1—5）+ 项目符号开关。级别 1 为一级段落，对应 OOXML a:pPr@lvl 省略。</summary>
    public sealed class TextParagraph
    {
        public TextParagraph(string text, int level = 1, bool bullet = false)
        {
            Text = text ?? string.Empty;
            Level = level;
            Bullet = bullet;
        }

        public TextParagraph(string text, int level, bool bullet, bool bold, double sizePt, ParagraphAlignment alignment)
        {
            Text = text ?? string.Empty;
            Level = level;
            Bullet = bullet;
            Bold = bold;
            SizePt = sizePt;
            Alignment = alignment;
        }

        public string Text { get; set; }
        public int Level { get; set; }
        public bool Bullet { get; set; }

        /// <summary>整段加粗。</summary>
        public bool Bold { get; set; }

        /// <summary>段内字号（磅）；0 表示沿用对象默认字号（标题/正文按占位符与级别）。</summary>
        public double SizePt { get; set; }

        /// <summary>段落水平对齐。</summary>
        public ParagraphAlignment Alignment { get; set; }

        /// <summary>整段倾斜。</summary>
        public bool Italic { get; set; }

        /// <summary>整段下划线。</summary>
        public bool Underline { get; set; }

        /// <summary>字体颜色（6 位十六进制，不带 #）；null 表示沿用母版配色映射的文字色。</summary>
        public string Color { get; set; }

        /// <summary>整段删除线。</summary>
        public bool Strike { get; set; }

        /// <summary>字体名；null 表示沿用主题字体。</summary>
        public string Font { get; set; }

        /// <summary>行距（单倍行距的倍数，如 1.5）；0 表示文件没写，按单倍行距。</summary>
        public double LineSpacing { get; set; }

        /// <summary>
        /// 段内各段文字各自的格式：文件里这一段由多种格式的文字拼成时才有，否则为 null。
        /// 整段的 Bold / Italic / Underline / Color 仍是编辑用的“整段取值”；显示时没被改过的属性按这里的分段取值画。
        /// </summary>
        public TextRunFormat RunFormat { get; set; }

        public TextParagraph Clone() => new TextParagraph(Text, Level, Bullet, Bold, SizePt, Alignment)
        {
            Italic = Italic, Underline = Underline, Color = Color, RunFormat = RunFormat,
            Strike = Strike, Font = Font, LineSpacing = LineSpacing,
        };

        public bool StructurallyEquals(TextParagraph other) =>
            other != null && other.Level == Level && other.Bullet == Bullet
            && other.Bold == Bold && other.SizePt == SizePt && other.Alignment == Alignment
            && other.Italic == Italic && other.Underline == Underline
            && string.Equals(other.Color ?? string.Empty, Color ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && other.Strike == Strike && other.LineSpacing == LineSpacing
            && string.Equals(other.Font ?? string.Empty, Font ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && string.Equals(other.Text, Text, StringComparison.Ordinal)
            && TextRuns.SameAuthored(this, other);

        /// <summary>把另一段的格式（不含文字）套到本段：格式刷与回车续段共用。</summary>
        public void CopyFormatFrom(TextParagraph source)
        {
            if (source == null) return;
            Bold = source.Bold; Italic = source.Italic; Underline = source.Underline;
            SizePt = source.SizePt; Alignment = source.Alignment; Color = source.Color;
            Strike = source.Strike; Font = source.Font; LineSpacing = source.LineSpacing;
        }
    }

    /// <summary>页面衬底：背景与母版 / 版式上的装饰图形。内容不可变，可在多页之间共享。</summary>
    public sealed class SlideBackdrop
    {
        /// <summary>背景色（6 位十六进制）；null 表示文件没给，按主题底色。</summary>
        public string Color { get; internal set; }
        /// <summary>背景图的媒体部件名；没有时为 null。背景图铺满整页。</summary>
        public string MediaPartName { get; internal set; }
        /// <summary>母版与版式上不是占位符的图形（徽标、色块、线条等），按母版在下、版式在上的次序。</summary>
        public IReadOnlyList<SlideVisual> Visuals { get; internal set; } = Array.Empty<SlideVisual>();
    }

    /// <summary>一段格式相同的文字在段落文字里的区间与格式。</summary>
    public readonly struct TextSpan
    {
        public TextSpan(int start, int length, bool bold, bool italic, bool underline, string color)
            : this(start, length, bold, italic, underline, color, false, 0, null)
        {
        }

        public TextSpan(int start, int length, bool bold, bool italic, bool underline, string color, bool strike, double sizePt, string font)
        {
            Start = start; Length = length; Bold = bold; Italic = italic; Underline = underline; Color = color;
            Strike = strike; SizePt = sizePt; Font = font;
        }

        public TextSpan(int start, int length, CharFormat f)
            : this(start, length, f.Bold, f.Italic, f.Underline, f.Color, f.Strike, f.SizePt, f.Font)
        {
        }

        public CharFormat Format => new CharFormat { Bold = Bold, Italic = Italic, Underline = Underline, Color = Color, Strike = Strike, SizePt = SizePt, Font = Font };
        public TextSpan Resized(int start, int length) => new TextSpan(start, length, Format);

        public int Start { get; }
        public int Length { get; }
        public bool Bold { get; }
        public bool Italic { get; }
        public bool Underline { get; }
        /// <summary>6 位十六进制；null 表示默认文字色。</summary>
        public string Color { get; }
        public bool Strike { get; }
        /// <summary>字号（磅）；0 表示对象的默认字号。</summary>
        public double SizePt { get; }
        /// <summary>字体名；null 表示主题字体。</summary>
        public string Font { get; }
    }

    /// <summary>一个字的显示格式（已经把整段取值与分段取值合并好）。</summary>
    public struct CharFormat : IEquatable<CharFormat>
    {
        public bool Bold, Italic, Underline, Strike;
        /// <summary>6 位十六进制；null 表示默认文字色。</summary>
        public string Color;
        /// <summary>字号（磅）；0 表示对象的默认字号。</summary>
        public double SizePt;
        /// <summary>字体名；null 表示主题字体。</summary>
        public string Font;

        public bool Equals(CharFormat o) => Bold == o.Bold && Italic == o.Italic && Underline == o.Underline && Strike == o.Strike && SizePt == o.SizePt
            && string.Equals(Color ?? string.Empty, o.Color ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Font ?? string.Empty, o.Font ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        public override bool Equals(object obj) => obj is CharFormat o && Equals(o);
        public override int GetHashCode() => (Bold ? 1 : 0) | (Italic ? 2 : 0) | (Underline ? 4 : 0) | (Strike ? 8 : 0) ^ SizePt.GetHashCode();
    }

    /// <summary>改一个字的格式（局部套用格式时逐字调用）。</summary>
    public delegate void CharFormatChange(ref CharFormat format);

    /// <summary>
    /// 段内文字格式的运算：把“整段取值 + 分段取值”合并成逐字格式，以及在此之上的局部改格式、拆段、并段。
    /// 画布、保存、编辑三处都用这里的同一套规则，所以看到的格式与存出去的格式一致。
    /// </summary>
    public static class TextRuns
    {
        /// <summary>整段取值（没有分段格式的段落，每个字都是它）。</summary>
        public static CharFormat ParagraphFormat(TextParagraph p) => new CharFormat
        {
            Bold = p.Bold, Italic = p.Italic, Underline = p.Underline, Strike = p.Strike, Color = p.Color, SizePt = p.SizePt, Font = p.Font,
        };

        /// <summary>
        /// 逐字格式（长度等于文字长度）。某一项整段属性仍等于记下分段格式时的值，就按各段文字自己的取值；
        /// 之后整段改过的那一项则全段统一。
        /// </summary>
        public static CharFormat[] Resolve(TextParagraph p)
        {
            var text = p.Text ?? string.Empty;
            var result = new CharFormat[text.Length];
            var whole = ParagraphFormat(p);
            var rf = p.RunFormat;
            if (rf == null)
            {
                for (var i = 0; i < result.Length; i++) result[i] = whole;
                return result;
            }
            var map = rf.MapFor(text);
            var spans = rf.Spans;
            var keepBold = p.Bold == rf.BaseBold;
            var keepItalic = p.Italic == rf.BaseItalic;
            var keepUnderline = p.Underline == rf.BaseUnderline;
            var keepStrike = p.Strike == rf.BaseStrike;
            var keepSize = p.SizePt == rf.BaseSizePt;
            var keepColor = string.Equals(p.Color ?? string.Empty, rf.BaseColor ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            var keepFont = string.Equals(p.Font ?? string.Empty, rf.BaseFont ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < result.Length; i++)
            {
                var span = spans[map[i]];
                result[i] = new CharFormat
                {
                    Bold = keepBold ? span.Bold : whole.Bold,
                    Italic = keepItalic ? span.Italic : whole.Italic,
                    Underline = keepUnderline ? span.Underline : whole.Underline,
                    Strike = keepStrike ? span.Strike : whole.Strike,
                    SizePt = keepSize ? span.SizePt : whole.SizePt,
                    Color = keepColor ? (span.Color ?? rf.DefaultColor) : whole.Color,
                    Font = keepFont ? span.Font : whole.Font,
                };
            }
            return result;
        }

        /// <summary>光标处的格式：光标前一个字的格式；在段首取第一个字；空段落取整段取值。功能区按钮的按下态用它。</summary>
        public static CharFormat FormatAt(TextParagraph p, int offset)
        {
            var text = p.Text ?? string.Empty;
            if (text.Length == 0 || p.RunFormat == null) return ParagraphFormat(p);
            var formats = Resolve(p);
            return formats[Math.Max(0, Math.Min(formats.Length - 1, offset - 1))];
        }

        /// <summary>把逐字格式记到段落上（相邻同格式的字并成一段）。此后保存按这些分段原样写出。</summary>
        public static void Author(TextParagraph p, CharFormat[] formats)
        {
            var text = p.Text ?? string.Empty;
            if (formats == null || formats.Length != text.Length) throw new ArgumentException("逐字格式的个数要与文字长度一致", nameof(formats));
            if (text.Length == 0) { p.RunFormat = null; return; }
            var spans = new List<TextSpan>(4);
            var from = 0;
            for (var i = 1; i <= formats.Length; i++)
            {
                if (i < formats.Length && formats[i].Equals(formats[from])) continue;
                spans.Add(new TextSpan(from, i - from, formats[from]));
                from = i;
            }
            p.RunFormat = new TextRunFormat(text, spans, p.Bold, p.Italic, p.Underline, p.Color)
            {
                BaseStrike = p.Strike, BaseSizePt = p.SizePt, BaseFont = p.Font, Authored = true,
            };
        }

        /// <summary>改 [start, start+length) 这些字的格式。返回是否真的改了。</summary>
        public static bool ApplyRange(TextParagraph p, int start, int length, CharFormatChange change)
        {
            var text = p.Text ?? string.Empty;
            start = Math.Max(0, Math.Min(text.Length, start));
            length = Math.Max(0, Math.Min(text.Length - start, length));
            if (length == 0 || change == null) return false;
            var formats = Resolve(p);
            var changed = false;
            for (var i = start; i < start + length; i++)
            {
                var before = formats[i];
                change(ref formats[i]);
                if (!formats[i].Equals(before)) changed = true;
            }
            if (!changed) return false;
            Author(p, formats);
            return true;
        }

        /// <summary>
        /// 改整段的格式。没有分段格式、或分段格式是文件里读来的：只改整段取值（保存时只在原有文字段上改这一项）；
        /// 分段格式是本次编辑里设出来的：逐字改，不留“整段盖住分段”的中间状态。
        /// </summary>
        public static void ApplyWhole(TextParagraph p, CharFormatChange change)
        {
            if (change == null) return;
            if (p.RunFormat != null && p.RunFormat.Authored && !string.IsNullOrEmpty(p.Text))
            {
                var formats = Resolve(p);
                for (var i = 0; i < formats.Length; i++) change(ref formats[i]);
                var summary = ParagraphFormat(p);
                change(ref summary);
                SetParagraphFormat(p, summary);
                Author(p, formats);
                return;
            }
            var whole = ParagraphFormat(p);
            change(ref whole);
            SetParagraphFormat(p, whole);
        }

        private static void SetParagraphFormat(TextParagraph p, CharFormat f)
        {
            p.Bold = f.Bold; p.Italic = f.Italic; p.Underline = f.Underline; p.Strike = f.Strike;
            p.Color = f.Color; p.SizePt = f.SizePt; p.Font = f.Font;
        }

        /// <summary>文字被改过之后，让本次编辑里设出的分段格式跟上当前文字（新键入的字并入光标前那一段）。</summary>
        public static void Rebase(TextParagraph p)
        {
            var rf = p.RunFormat;
            if (rf == null || !rf.Authored || string.Equals(rf.SourceText, p.Text ?? string.Empty, StringComparison.Ordinal)) return;
            Author(p, Resolve(p));
        }

        /// <summary>在 at 处把段落一分为二：p 留下前半，返回后半（段落属性相同，各自带着自己的文字格式）。</summary>
        public static TextParagraph Split(TextParagraph p, int at)
        {
            var text = p.Text ?? string.Empty;
            at = Math.Max(0, Math.Min(text.Length, at));
            var formats = p.RunFormat != null ? Resolve(p) : null;
            var tail = new TextParagraph(text.Substring(at), p.Level, p.Bullet);
            tail.CopyFormatFrom(p);
            p.Text = text.Substring(0, at);
            if (formats != null)
            {
                var head = new CharFormat[at];
                Array.Copy(formats, head, at);
                var rest = new CharFormat[formats.Length - at];
                Array.Copy(formats, at, rest, 0, rest.Length);
                Author(p, head);
                Author(tail, rest);
            }
            return tail;
        }

        /// <summary>把 first 的前 keep 个字与 second 从 from 起的字接成一段，结果留在 first 里；段落属性取 first 的。</summary>
        public static void Join(TextParagraph first, int keep, TextParagraph second, int from)
        {
            var a = first.Text ?? string.Empty;
            var b = second.Text ?? string.Empty;
            keep = Math.Max(0, Math.Min(a.Length, keep));
            from = Math.Max(0, Math.Min(b.Length, from));
            var mixed = first.RunFormat != null || second.RunFormat != null
                || (b.Length - from > 0 && keep > 0 && !ParagraphFormat(first).Equals(ParagraphFormat(second)));
            if (!mixed)
            {
                first.Text = a.Substring(0, keep) + b.Substring(from);
                return;
            }
            var fa = Resolve(first);
            var fb = Resolve(second);
            var joined = new CharFormat[keep + b.Length - from];
            Array.Copy(fa, joined, keep);
            Array.Copy(fb, from, joined, keep, b.Length - from);
            first.Text = a.Substring(0, keep) + b.Substring(from);
            Author(first, joined);
        }

        /// <summary>两段里只要有一段的分段格式是本次编辑设出来的，就要逐字比较；否则视为相同（由整段属性决定）。</summary>
        public static bool SameAuthored(TextParagraph a, TextParagraph b)
        {
            var authoredA = a.RunFormat != null && a.RunFormat.Authored;
            var authoredB = b.RunFormat != null && b.RunFormat.Authored;
            if (!authoredA && !authoredB) return true;
            if (ReferenceEquals(a.RunFormat, b.RunFormat)) return true;
            var fa = Resolve(a);
            var fb = Resolve(b);
            if (fa.Length != fb.Length) return false;
            for (var i = 0; i < fa.Length; i++) if (!fa[i].Equals(fb[i])) return false;
            return true;
        }
    }

    /// <summary>
    /// 一个段落读入时的分段格式。内容不可变，可在段落副本之间共享。
    /// 段落文字被编辑后，分段按“前后公共部分不动、新键入的文字并入光标前那一段”的规则跟着走——
    /// 与保存时在原文件上改字的规则相同，所以画布上看到的格式与保存出的文件一致。
    /// </summary>
    public sealed class TextRunFormat
    {
        private readonly string _sourceText;
        private readonly TextSpan[] _spans;
        private string _cachedText;
        private int[] _cachedMap;

        public TextRunFormat(string sourceText, IReadOnlyList<TextSpan> spans, bool baseBold, bool baseItalic, bool baseUnderline, string baseColor)
        {
            if (spans == null || spans.Count == 0) throw new ArgumentException("至少要有一段文字", nameof(spans));
            _sourceText = sourceText ?? string.Empty;
            _spans = spans.ToArray();
            BaseBold = baseBold; BaseItalic = baseItalic; BaseUnderline = baseUnderline; BaseColor = baseColor;
        }

        /// <summary>读入时的整段取值：整段属性仍等于它，说明用户没改过这一项，显示按分段格式。</summary>
        public bool BaseBold { get; }
        public bool BaseItalic { get; }
        public bool BaseUnderline { get; }
        public string BaseColor { get; internal set; }
        public bool BaseStrike { get; set; }
        public double BaseSizePt { get; set; }
        public string BaseFont { get; set; }
        /// <summary>
        /// true = 这些分段是本次编辑里设出来的（选中一部分文字改了格式）；保存时按它们写出各段文字。
        /// false = 从文件读来的，只用于显示，保存时原文件的文字段不动。
        /// </summary>
        public bool Authored { get; set; }
        /// <summary>记下分段格式时的段落文字。</summary>
        public string SourceText => _sourceText;
        /// <summary>分段没写颜色时的默认色（形状样式规定的文字色）；null 表示主题默认文字色。</summary>
        public string DefaultColor { get; internal set; }

        public IReadOnlyList<TextSpan> Spans => _spans;

        /// <summary>当前文字的每个字符属于哪一段（下标指向 <see cref="Spans"/>）；文字为空时返回空数组。</summary>
        public int[] MapFor(string text)
        {
            text ??= string.Empty;
            var cachedText = _cachedText;
            var cachedMap = _cachedMap;
            if (cachedMap != null && string.Equals(cachedText, text, StringComparison.Ordinal)) return cachedMap;

            var source = new int[_sourceText.Length];
            for (var si = 0; si < _spans.Length; si++)
                for (var k = 0; k < _spans[si].Length && _spans[si].Start + k < source.Length; k++) source[_spans[si].Start + k] = si;

            int[] map;
            if (string.Equals(text, _sourceText, StringComparison.Ordinal)) map = source;
            else
            {
                var max = Math.Min(_sourceText.Length, text.Length);
                var prefix = 0;
                while (prefix < max && _sourceText[prefix] == text[prefix]) prefix++;
                var suffix = 0;
                while (suffix < max - prefix && _sourceText[_sourceText.Length - 1 - suffix] == text[text.Length - 1 - suffix]) suffix++;
                // 与保存时的规则一致：并入光标前一个字符所在的那一段；在段首键入则并入第一段。
                var attach = prefix > 0 ? source[prefix - 1] : 0;
                map = new int[text.Length];
                for (var i = 0; i < prefix; i++) map[i] = source[i];
                for (var i = prefix; i < text.Length - suffix; i++) map[i] = attach;
                for (var i = 0; i < suffix; i++) map[text.Length - suffix + i] = source[_sourceText.Length - suffix + i];
            }
            _cachedMap = map;
            _cachedText = text;
            return map;
        }
    }

    /// <summary>段落水平对齐（对应 OOXML a:pPr@algn）。</summary>
    public enum ParagraphAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2,
    }

    /// <summary>
    /// 画布对象：占位符、文本框、图形、图片共用一种表示。
    /// 对象身份由 <see cref="Id"/> 稳定标识（模块内 Guid），跨会话保持；
    /// 文件中的 cNvPr/@id 仅在保存期分配，界面不依赖它。
    /// </summary>
    public sealed class SlideObject
    {
        internal SlideObject(Guid id, SlideObjectKind kind)
        {
            Id = id;
            Kind = kind;
        }

        public Guid Id { get; }

        public SlideObjectKind Kind { get; internal set; }

        /// <summary>占位符种类；非占位符对象为 None。</summary>
        public PlaceholderCapability Placeholder { get; internal set; }

        /// <summary>形状种类；非形状对象为 null。</summary>
        public ShapeGeometry? Geometry { get; internal set; }

        public SlideRect Bounds { get; internal set; }

        /// <summary>水平 / 垂直翻转：直线与箭头用它表达方向（左上→右下为不翻转）。</summary>
        public bool FlipH { get; internal set; }
        public bool FlipV { get; internal set; }

        /// <summary>是否直线类对象（直线 / 箭头）：没有填充与文字，允许宽或高为 0。</summary>
        public bool IsLine => Kind == SlideObjectKind.Shape && (Geometry == ShapeGeometry.Line || Geometry == ShapeGeometry.Arrow);

        /// <summary>文本内容。形状/图片可为空列表（图片无文本，形状可无文本）。</summary>
        public List<TextParagraph> Paragraphs { get; } = new List<TextParagraph>(4);

        /// <summary>填充色（6 位十六进制，不带 #）；null 表示无填充。</summary>
        public string FillColor { get; internal set; }

        /// <summary>描边色（6 位十六进制）；null 表示无描边。</summary>
        public string LineColor { get; internal set; }

        /// <summary>描边宽度（EMU）；仅描边存在时有意义。</summary>
        public long LineWidthEmu { get; internal set; } = 12700L;

        /// <summary>图片部件名（如 /ppt/media/image1.png），仅图片对象有值。</summary>
        public string MediaPartName { get; internal set; }

        /// <summary>图片原始像素宽高，供等比缩放计算。</summary>
        public long PixelCx { get; internal set; }
        public long PixelCy { get; internal set; }

        /// <summary>
        /// 文件里的预设形状名（圆角矩形、三角形、菱形、块箭头等）——本软件只会画矩形 / 椭圆 / 线 / 箭头四种，
        /// 其余形状按 <see cref="Geometry"/>（矩形）编辑，但显示与保存沿用这个名字。四种基本形状时为 null。
        /// </summary>
        public string PresetShape { get; internal set; }

        /// <summary>旋转角（度，顺时针，绕对象框中心）。</summary>
        public double RotationDeg { get; internal set; }

        /// <summary>
        /// 自由路径（custGeom）的轮廓：曲线已折成线段，坐标归一到对象框（0—1）。只用于显示，以及给复制出来的副本写回形状；
        /// 原对象保存时文件里的路径原样保留。没有自由路径时为 null。
        /// </summary>
        public ShapeOutline CustomOutline { get; internal set; }

        /// <summary>表格内容（<see cref="SlideObjectKind.Table"/> 才有）。列宽、行高按比例铺满对象框。</summary>
        public TableVisual Table { get; internal set; }

        /// <summary>
        /// 来源标识：对象读自哪个页部件的第几个形状元素（“部件名#序号”）；本软件新建的对象为 null。
        /// 保存时据此在原 XML 上只改动被编辑的属性，模型不认识的内容（效果、超链接、扩展等）原样留在原位。
        /// </summary>
        internal string SourceKey { get; set; }

        public string PlainText
        {
            get
            {
                if (Paragraphs.Count == 0) return string.Empty;
                var parts = new string[Paragraphs.Count];
                for (var i = 0; i < Paragraphs.Count; i++) parts[i] = Paragraphs[i].Text;
                return string.Join("\n", parts);
            }
        }

        /// <summary>是否为文本承载对象（可进入文本编辑）。</summary>
        public bool IsTextBearing => Kind == SlideObjectKind.Placeholder || Kind == SlideObjectKind.TextBox || (Kind == SlideObjectKind.Shape && !IsLine);

        /// <summary>深拷贝：界面层复制/粘贴与撤销快照共用，拷贝后与原对象互不影响。</summary>
        public SlideObject Clone()
        {
            var copy = new SlideObject(Id, Kind)
            {
                Placeholder = Placeholder,
                Geometry = Geometry,
                Bounds = Bounds,
                FlipH = FlipH,
                FlipV = FlipV,
                FillColor = FillColor,
                LineColor = LineColor,
                LineWidthEmu = LineWidthEmu,
                MediaPartName = MediaPartName,
                PixelCx = PixelCx,
                PixelCy = PixelCy,
                SourceKey = SourceKey,
                PresetShape = PresetShape,
                RotationDeg = RotationDeg,
                CustomOutline = CustomOutline,
                Table = Table?.Clone(),
            };
            foreach (var p in Paragraphs) copy.Paragraphs.Add(p.Clone());
            return copy;
        }

        internal void CopyFrom(SlideObject source)
        {
            Placeholder = source.Placeholder;
            Geometry = source.Geometry;
            PresetShape = source.PresetShape;
            RotationDeg = source.RotationDeg;
            CustomOutline = source.CustomOutline;
            Table = source.Table?.Clone();
            Bounds = source.Bounds;
            FlipH = source.FlipH;
            FlipV = source.FlipV;
            FillColor = source.FillColor;
            LineColor = source.LineColor;
            LineWidthEmu = source.LineWidthEmu;
            MediaPartName = source.MediaPartName;
            PixelCx = source.PixelCx;
            PixelCy = source.PixelCy;
            Paragraphs.Clear();
            foreach (var p in source.Paragraphs) Paragraphs.Add(p.Clone());
        }
    }

    /// <summary>一页幻灯片。</summary>
    public sealed class Slide
    {
        internal Slide(Guid id, SlideLayoutKind layout, string masterPartName)
        {
            Id = id;
            Layout = layout;
            MasterPartName = masterPartName;
        }

        public Guid Id { get; }

        public SlideLayoutKind Layout { get; internal set; }

        /// <summary>所属母版部件名；本期只允许一个母版，字段保留以约束“不新建母版”。</summary>
        public string MasterPartName { get; }

        /// <summary>版式部件名（/ppt/slideLayouts/slideLayoutN.xml）。</summary>
        public string LayoutPartName { get; internal set; }

        public List<SlideObject> Objects { get; } = new List<SlideObject>(8);

        /// <summary>切换效果标识（如 fade）；null 表示无切换。每页至多一个。</summary>
        public string Transition { get; internal set; }

        /// <summary>演讲者备注：放映时显示在讲者屏的每页提示文字。空字符串表示该页没有备注。</summary>
        public string Notes { get; internal set; } = string.Empty;

        /// <summary>隐藏的幻灯片：编辑时照常显示（缩略图有标记），放映时跳过。</summary>
        public bool Hidden { get; internal set; }

        /// <summary>来源页部件名（如 /ppt/slides/slide3.xml）；本软件新建的页为 null。复制页沿用源页的部件作骨架。</summary>
        internal string SourcePartName { get; set; }

        /// <summary>
        /// 只读的显示内容：文件里有、但本软件不能编辑的对象（表格、图表框、组合里的形状与图片等）。
        /// 画布与放映按它们在原文件里的叠放位置画出来，不能选中；保存时这些对象由原文件原样带回，与此列表无关。
        /// </summary>
        public IReadOnlyList<SlideVisual> Visuals { get; internal set; } = Array.Empty<SlideVisual>();

        /// <summary>
        /// 页面衬底（只读显示）：背景色 / 背景图，以及母版与版式上的装饰图形。来自打开的文件；新建文稿为 null（按主题底色画）。
        /// 保存时不写它——背景与母版内容由原文件原样带回。
        /// </summary>
        public SlideBackdrop Backdrop { get; internal set; }

        /// <summary>这一页自己在文件里设的背景（盖过版式与母版的背景）；没有时为 null。</summary>
        internal SlideBackdrop OwnBackground { get; set; }

        /// <summary>页自己设的背景（只读视图）；没有时为 null。</summary>
        public SlideBackdrop OwnBackgroundView => OwnBackground;

        /// <summary>这一页在文件里声明了“不显示母版上的图形”。</summary>
        internal bool HideMasterShapes { get; set; }

        internal Slide Clone()
        {
            var copy = new Slide(Id, Layout, MasterPartName) { LayoutPartName = LayoutPartName, Transition = Transition, Notes = Notes, SourcePartName = SourcePartName, Visuals = Visuals, Backdrop = Backdrop, OwnBackground = OwnBackground, HideMasterShapes = HideMasterShapes, Hidden = Hidden };
            foreach (var o in Objects) copy.Objects.Add(o.Clone());
            return copy;
        }

        /// <summary>复制为新页：页与页内对象全部换新 id，内容保持不变（复制页不得与源页同身份）。</summary>
        internal Slide CloneAsNew(Guid newSlideId)
        {
            var copy = new Slide(newSlideId, Layout, MasterPartName) { LayoutPartName = LayoutPartName, Transition = Transition, Notes = Notes, SourcePartName = SourcePartName, Visuals = Visuals, Backdrop = Backdrop, OwnBackground = OwnBackground, HideMasterShapes = HideMasterShapes, Hidden = Hidden };
            foreach (var o in Objects)
            {
                var clone = o.Clone();
                var fresh = new SlideObject(Guid.NewGuid(), clone.Kind)
                {
                    Placeholder = clone.Placeholder,
                    Geometry = clone.Geometry,
                    Bounds = clone.Bounds,
                    FlipH = clone.FlipH,
                    FlipV = clone.FlipV,
                    FillColor = clone.FillColor,
                    LineColor = clone.LineColor,
                    LineWidthEmu = clone.LineWidthEmu,
                    MediaPartName = clone.MediaPartName,
                    PixelCx = clone.PixelCx,
                    PixelCy = clone.PixelCy,
                    SourceKey = clone.SourceKey,
                    PresetShape = clone.PresetShape,
                    RotationDeg = clone.RotationDeg,
                    CustomOutline = clone.CustomOutline,
                    Table = clone.Table,
                };
                foreach (var p in clone.Paragraphs) fresh.Paragraphs.Add(p);
                copy.Objects.Add(fresh);
            }
            return copy;
        }
    }

    /// <summary>一个只读显示项：组合里的形状 / 图片、表格，或一个带说明文字的占位框（图表、SmartArt、嵌入对象等）。</summary>
    public sealed class SlideVisual
    {
        /// <summary>叠放位置：画在第几个可编辑对象之前（等于它在原文件里前面有几个可编辑对象）。</summary>
        public int Order { get; internal set; }
        public SlideRect Bounds { get; internal set; }
        /// <summary>组合里的形状或图片（位置已换算到页面坐标）；不是这类时为 null。</summary>
        public SlideObject Shape { get; internal set; }
        /// <summary>表格；不是表格时为 null。</summary>
        public TableVisual Table { get; internal set; }
        /// <summary>占位框上的说明文字（图表、SmartArt 等只显示一个框）；其它类型为 null。</summary>
        public string Label { get; internal set; }
        /// <summary>图表部件名（读入时记下，用来取图表数据）；不是图表时为 null。</summary>
        internal string ChartPartName { get; set; }
        /// <summary>图表的显示数据；读不出来（不认识的图表类型）或不是图表时为 null，此时只画占位框。</summary>
        public ChartVisual Chart { get; internal set; }
    }

    public enum ChartKind { Column, Bar, Line, Area, Pie, Doughnut }

    /// <summary>图表的显示数据（来自图表部件里缓存的数值）。只读。</summary>
    public sealed class ChartVisual
    {
        public ChartKind Kind { get; set; }
        public string Title { get; set; }
        public List<string> Categories { get; } = new List<string>();
        public List<ChartSeries> Series { get; } = new List<ChartSeries>();
        /// <summary>堆积（柱形、条形、面积）。</summary>
        public bool Stacked { get; set; }
        /// <summary>百分比堆积。</summary>
        public bool Percent { get; set; }
        public bool HasLegend { get; set; }
    }

    public sealed class ChartSeries
    {
        public string Name { get; set; }
        /// <summary>各分类上的数值；缺值为 null。</summary>
        public List<double?> Values { get; } = new List<double?>();
        /// <summary>系列颜色（6 位十六进制）。</summary>
        public string Color { get; set; }
        /// <summary>饼图 / 圆环各扇区的颜色；其它图表为空。</summary>
        public List<string> PointColors { get; } = new List<string>();
    }

    /// <summary>表格的显示数据：列宽、行高、各单元格文字与底色。</summary>
    public sealed class TableVisual
    {
        public List<long> ColumnWidths { get; } = new List<long>();
        public List<TableRowVisual> Rows { get; } = new List<TableRowVisual>();
        /// <summary>首行按标题行样式显示。</summary>
        public bool HeaderRow { get; set; }
        /// <summary>隔行底色。</summary>
        public bool BandedRows { get; set; }

        /// <summary>有合并单元格（跨行 / 跨列）：这样的表格只改文字，不增删行列。</summary>
        public bool HasMergedCells
        {
            get
            {
                foreach (var row in Rows)
                    foreach (var cell in row.Cells)
                        if (cell.Merged || cell.GridSpan > 1 || cell.RowSpan > 1) return true;
                return false;
            }
        }

        public TableVisual Clone()
        {
            var copy = new TableVisual { HeaderRow = HeaderRow, BandedRows = BandedRows };
            copy.ColumnWidths.AddRange(ColumnWidths);
            foreach (var row in Rows)
            {
                var r = new TableRowVisual { Height = row.Height };
                foreach (var cell in row.Cells)
                {
                    var c = new TableCellVisual { FillColor = cell.FillColor, GridSpan = cell.GridSpan, RowSpan = cell.RowSpan, Merged = cell.Merged };
                    foreach (var p in cell.Paragraphs) c.Paragraphs.Add(p.Clone());
                    r.Cells.Add(c);
                }
                copy.Rows.Add(r);
            }
            return copy;
        }

        /// <summary>行数、列数、列宽、行高、表头 / 隔行设置都相同（不比较单元格内容）。</summary>
        public bool SameStructure(TableVisual other)
        {
            if (other == null || HeaderRow != other.HeaderRow || BandedRows != other.BandedRows) return false;
            if (ColumnWidths.Count != other.ColumnWidths.Count || Rows.Count != other.Rows.Count) return false;
            for (var i = 0; i < ColumnWidths.Count; i++) if (ColumnWidths[i] != other.ColumnWidths[i]) return false;
            for (var i = 0; i < Rows.Count; i++)
                if (Rows[i].Height != other.Rows[i].Height || Rows[i].Cells.Count != other.Rows[i].Cells.Count) return false;
            return true;
        }

        public bool SameContent(TableVisual other)
        {
            if (!SameStructure(other)) return false;
            for (var r = 0; r < Rows.Count; r++)
                for (var c = 0; c < Rows[r].Cells.Count; c++)
                {
                    TableCellVisual a = Rows[r].Cells[c], b = other.Rows[r].Cells[c];
                    if (!string.Equals(a.FillColor ?? string.Empty, b.FillColor ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return false;
                    if (a.GridSpan != b.GridSpan || a.RowSpan != b.RowSpan || a.Merged != b.Merged || a.Paragraphs.Count != b.Paragraphs.Count) return false;
                    for (var i = 0; i < a.Paragraphs.Count; i++) if (!a.Paragraphs[i].StructurallyEquals(b.Paragraphs[i])) return false;
                }
            return true;
        }
    }

    public sealed class TableRowVisual
    {
        public long Height { get; set; }
        public List<TableCellVisual> Cells { get; } = new List<TableCellVisual>();
    }

    public sealed class TableCellVisual
    {
        public List<TextParagraph> Paragraphs { get; } = new List<TextParagraph>();
        /// <summary>单元格底色（6 位十六进制）；null 表示按表格样式。</summary>
        public string FillColor { get; set; }
        public int GridSpan { get; set; } = 1;
        public int RowSpan { get; set; } = 1;
        /// <summary>被合并掉的单元格（不单独画）。</summary>
        public bool Merged { get; set; }
    }

    /// <summary>页面设置：幻灯片宽高（EMU）。</summary>
    public readonly struct SlideSize
    {
        public SlideSize(long cx, long cy)
        {
            Cx = cx;
            Cy = cy;
        }

        public long Cx { get; }
        public long Cy { get; }
    }

    /// <summary>主题：颜色方案与字体方案。修改后作用于母版 clrMap、版式与已用主题色的对象。</summary>
    public sealed class Theme
    {
        public string Accent1 { get; set; } = "9F67D2";
        public string Accent2 { get; set; } = "8752B7";
        public string Accent3 { get; set; } = "6F3F95";
        public string Dk2 { get; set; } = "1F2329";
        public string Lt2 { get; set; } = "F7F8FA";
        public string Hlink { get; set; } = "8752B7";
        public string MajorFont { get; set; } = "Alibaba PuHuiTi";
        public string MinorFont { get; set; } = "Alibaba PuHuiTi";
        public int Revision { get; set; }

        /// <summary>母版标题样式字号（磅）：未单独设字号的标题按此显示与写出。</summary>
        public double MasterTitleSizePt { get; set; } = DefaultTitleSizePt;

        /// <summary>母版正文一级字号（磅）：二至五级依次递减（见 <see cref="BodyLevelPoints"/>）。</summary>
        public double MasterBodySizePt { get; set; } = DefaultBodySizePt;

        /// <summary>母版配色映射：false = 浅色背景深色文字（bg1=lt1 / tx1=dk1），true = 深色背景浅色文字（bg1=dk1 / tx1=lt1）。</summary>
        public bool DarkBackground { get; set; }

        /// <summary>主色的浅色调（约 10% 浓度），用作新形状的默认填充。默认品牌紫对应设计稿里的 F6F0FA。</summary>
        public static string TintOf(string accent)
        {
            if (string.IsNullOrEmpty(accent) || accent.Length != 6) return "F6F0FA";
            if (string.Equals(accent, "9F67D2", StringComparison.OrdinalIgnoreCase)) return "F6F0FA";
            try
            {
                var r = Convert.ToInt32(accent.Substring(0, 2), 16);
                var g = Convert.ToInt32(accent.Substring(2, 2), 16);
                var b = Convert.ToInt32(accent.Substring(4, 2), 16);
                int Mix(int c) => (int)Math.Round(255 - (255 - c) * 0.1);
                return Mix(r).ToString("X2") + Mix(g).ToString("X2") + Mix(b).ToString("X2");
            }
            catch (FormatException) { return "F6F0FA"; }
        }

        public const double DefaultTitleSizePt = 44;
        public const double DefaultBodySizePt = 28;

        /// <summary>正文各级字号（磅）：一级取母版正文字号，其后每级递减（默认 28 / 24 / 20 / 18 / 18）。</summary>
        public double BodyLevelPoints(int level)
        {
            var step = level <= 1 ? 0 : level == 2 ? 4 : level == 3 ? 8 : 10;
            return Math.Max(8, MasterBodySizePt - step);
        }

        /// <summary>副标题字号（磅）：比正文一级大 4 磅（默认 32）。</summary>
        public double SubTitlePoints => MasterBodySizePt + 4;

        /// <summary>对象内一个段落未单独设字号时的默认字号（磅）：界面、放映与文件写出共用这一张表。</summary>
        public double DefaultPoints(SlideObjectKind kind, PlaceholderCapability placeholder, int level)
        {
            if (kind == SlideObjectKind.Placeholder)
            {
                if (placeholder == PlaceholderCapability.Title) return MasterTitleSizePt;
                if (placeholder == PlaceholderCapability.SubTitle) return SubTitlePoints;
                return BodyLevelPoints(level);
            }
            // 文本框与形状使用主题正文样式的固定字号（基线 B-D09：不继承占位符字号）。
            return level <= 1 ? 18 : level == 2 ? 16 : 14;
        }

        /// <summary>页面背景色（6 位十六进制）：由配色映射决定。</summary>
        public string BackgroundColor => DarkBackground ? "000000" : "FFFFFF";

        /// <summary>默认文字色（6 位十六进制）：由配色映射决定。</summary>
        public string TextColor => DarkBackground ? "FFFFFF" : "000000";

        internal Theme Clone() => new Theme
        {
            Accent1 = Accent1, Accent2 = Accent2, Accent3 = Accent3, Dk2 = Dk2, Lt2 = Lt2, Hlink = Hlink,
            MajorFont = MajorFont, MinorFont = MinorFont, Revision = Revision,
            MasterTitleSizePt = MasterTitleSizePt, MasterBodySizePt = MasterBodySizePt, DarkBackground = DarkBackground,
        };
    }

    /// <summary>
    /// 文稿模型：编辑模块的唯一可变状态。界面与文件读写模块都只通过它的只读视图观察，
    /// 不允许持有其内部集合做原地修改（修改只能经指令）。
    /// </summary>
    public sealed class SlideDeck
    {
        public const long DefaultSlideCx = 12192000L;
        public const long DefaultSlideCy = 6858000L;

        public SlideDeck()
        {
            MasterPartName = "/ppt/slideMasters/slideMaster1.xml";
            Size = new SlideSize(DefaultSlideCx, DefaultSlideCy);
        }

        public string Title { get; set; } = "演示文稿";
        public string Author { get; set; } = "VP Proj";
        public SlideSize Size { get; set; }
        public string MasterPartName { get; }

        /// <summary>内容版本号：任何成功指令都会 +1，撤销/恢复同样 +1。</summary>
        public long Revision { get; set; }

        /// <summary>保存基线版本号：最近一次成功打开/保存时的 Revision；两者不等即“有未保存更改”。</summary>
        public long SavedRevision { get; set; }

        public bool HasUnsavedChanges => Revision != SavedRevision;

        public Theme Theme { get; set; } = new Theme();

        /// <summary>
        /// 自带图片字节的副本：文件读写模块保存时可经 <see cref="Collaboration.ISessionMediaSource"/> 取到，
        /// 因此打开→编辑→再保存不需要任何额外接线。返回时复制引用（字节本身不可变）。
        /// </summary>
        internal Dictionary<string, byte[]> MediaBlobs { get; set; } =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        public List<Slide> Slides { get; } = new List<Slide>(8);

        /// <summary>
        /// 打开的原文件（全部部件的原始字节与读入时的模型快照）；新建的文稿为 null。
        /// 有它时保存以原包为基底：没被编辑的部件逐字节写回，被编辑的页只在原 XML 上打补丁。
        /// </summary>
        internal Ooxml.PackageSource Source { get; set; }

        /// <summary>幻灯片模型层不暴露 OPC 包；保存与打开一律走文件读写模块接口。</summary>
        internal Slide CloneSlide(int index) => Slides[index].Clone();

        internal int IndexOf(Guid slideId)
        {
            for (var i = 0; i < Slides.Count; i++)
                if (Slides[i].Id == slideId) return i;
            return -1;
        }

        internal Slide FindSlide(Guid slideId)
        {
            var i = IndexOf(slideId);
            return i < 0 ? null : Slides[i];
        }
    }

    /// <summary>文字排版的固定度量（EMU）：写文件与画布排版共用，保证“所见”与 PowerPoint 打开后的结果一致。</summary>
    public static class TextMetrics
    {
        /// <summary>文本框左右内边距（0.1 英寸）与上下内边距（0.05 英寸）：PowerPoint 的默认值。</summary>
        public const long InsetXEmu = 91440;
        public const long InsetYEmu = 45720;
        /// <summary>每一级的缩进（0.5 英寸）。</summary>
        public const long LevelIndentEmu = 457200;
        /// <summary>项目符号的悬挂缩进（0.375 英寸）。</summary>
        public const long BulletHangEmu = 342900;
        /// <summary>单倍行距相对字号的倍数。</summary>
        public const double LineSpacing = 1.2;

        /// <summary>占位符的默认对齐：标题幻灯片上的标题与副标题居中，其余左对齐（与 PowerPoint 的内置版式一致）。</summary>
        public static ParagraphAlignment PlaceholderAlignment(SlideLayoutKind layout, PlaceholderCapability placeholder) =>
            placeholder == PlaceholderCapability.SubTitle || (placeholder == PlaceholderCapability.Title && layout == SlideLayoutKind.TitleLayout)
                ? ParagraphAlignment.Center
                : ParagraphAlignment.Left;

        public static long MarginLeftEmu(int level, bool bullet) =>
            (Math.Max(1, level) - 1) * LevelIndentEmu + (bullet ? BulletHangEmu : 0);
    }

    /// <summary>自由路径的一段轮廓：一串归一化（0—1）的点。</summary>
    public sealed class OutlinePath
    {
        public OutlinePath(IReadOnlyList<(double X, double Y)> points, bool closed, bool fill, bool stroke)
        {
            Points = points; Closed = closed; Fill = fill; Stroke = stroke;
        }
        public IReadOnlyList<(double X, double Y)> Points { get; }
        public bool Closed { get; }
        public bool Fill { get; }
        public bool Stroke { get; }
    }

    /// <summary>自由路径形状的全部轮廓（不可变）。</summary>
    public sealed class ShapeOutline
    {
        public ShapeOutline(IReadOnlyList<OutlinePath> paths) { Paths = paths; }
        public IReadOnlyList<OutlinePath> Paths { get; }
    }
}
