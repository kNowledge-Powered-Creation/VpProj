using System;
using System.Collections.Generic;
using System.Globalization;
using VpProj.Ui.Design;

namespace VpProj.Ui.Core
{
    public readonly struct Rect
    {
        public Rect(double x, double y, double w, double h)
        {
            X = x; Y = y; W = w; H = h;
        }

        public double X { get; }
        public double Y { get; }
        public double W { get; }
        public double H { get; }
        public double Right => X + W;
        public double Bottom => Y + H;
        public bool IsEmpty => W <= 0 || H <= 0;

        public bool Contains(double px, double py) => px >= X && px <= Right && py >= Y && py <= Bottom;

        public Rect Inflate(double d) => new Rect(X - d, Y - d, W + 2 * d, H + 2 * d);

        public Rect Offset(double dx, double dy) => new Rect(X + dx, Y + dy, W, H);

        public Rect WithHeight(double h) => new Rect(X, Y, W, h);

        public Rect WithWidth(double w) => new Rect(X, Y, w, H);

        /// <summary>在该矩形内按顺序切分若干行，返回每行矩形（间距为 <see cref="Tokens.SpaceBase"/> 的整数倍）。</summary>
        public Rect[] SplitRows(params double[] heights)
        {
            var result = new Rect[heights.Length];
            var y = Y;
            for (var i = 0; i < heights.Length; i++)
            {
                result[i] = new Rect(X, y, W, heights[i]);
                y += heights[i];
            }
            return result;
        }

        /// <summary>横向切分：首列固定宽，其余等分。</summary>
        public Rect[] SplitColumns(params double[] widths)
        {
            var result = new Rect[widths.Length];
            var x = X;
            for (var i = 0; i < widths.Length; i++)
            {
                result[i] = new Rect(x, Y, widths[i], H);
                x += widths[i];
            }
            return result;
        }

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.#},{1:0.#} {2:0.#}x{3:0.#})", X, Y, W, H);
    }

    public enum CommandKind
    {
        Fill = 1,
        Stroke = 2,
        Text = 3,
        Path = 4,
        ClipPush = 5,
        ClipPop = 6,
        Shadow = 7,
        /// <summary>实心椭圆（内切于 Rect）。</summary>
        Ellipse = 8,
        /// <summary>实心多边形（Points 为顶点）。</summary>
        Polygon = 9,
        /// <summary>位图（缩放铺满 Rect）。</summary>
        Image = 10,
        /// <summary>旋转组：Children 先按未旋转的样子画进一层，再整层绕 Points[0] 顺时针转 Angle 度贴上；Rect 为未旋转时的内容范围。</summary>
        Rotated = 11,
    }

    /// <summary>已解码的位图（BGRA、非预乘）。同一份字节只解码一次，由调用方缓存。</summary>
    public sealed class ImageBitmap
    {
        public ImageBitmap(int width, int height, byte[] bgra)
        {
            Width = width; Height = height; Bgra = bgra;
        }
        public int Width { get; }
        public int Height { get; }
        public byte[] Bgra { get; }
        /// <summary>整幅图是否不透明（光栅化走快速路径）。</summary>
        public bool Opaque { get; set; }
    }

    public enum TextAlign
    {
        Left = 1,
        Center = 2,
        Right = 3,
    }

    public enum TextVerticalAlign
    {
        Top = 1,
        Middle = 2,
        Bottom = 3,
    }

    /// <summary>
    /// 一条绘制指令。纯数据，不含任何平台对象：Windows 与 macOS 的适配层只是把它映射成各自框架的画布调用，
    /// 指令流相同即像素结构相同。
    /// </summary>
    public sealed class DrawCommand
    {
        public CommandKind Kind { get; set; }
        public Rect Rect { get; set; }
        public Argb Fill { get; set; }
        public Argb Stroke { get; set; }
        public double StrokeWidth { get; set; } = 1;
        public double Radius { get; set; }
        public string Text { get; set; }
        public TextStyle Style { get; set; }
        public TextAlign Align { get; set; } = TextAlign.Left;
        public TextVerticalAlign VAlign { get; set; } = TextVerticalAlign.Middle;
        public List<(double X, double Y)> Points { get; } = new List<(double, double)>();
        public bool Closed { get; set; }
        public Shadow Shadow { get; set; }
        public double LineHeight { get; set; }
        /// <summary>斜体（文字指令）：按字形高度做水平错切。</summary>
        public bool Italic { get; set; }
        /// <summary>位图指令的图源。</summary>
        public ImageBitmap Image { get; set; }
        /// <summary>整体不透明度（位图指令）。</summary>
        public double Opacity { get; set; } = 1;
        /// <summary>旋转组的角度（度，顺时针）。</summary>
        public double Angle { get; set; }
        /// <summary>旋转组里的指令。</summary>
        public List<DrawCommand> Children { get; set; }

        /// <summary>稳定键：同一界面在同一状态下产出的指令键序列必须一致（用于双端与回归比对）。</summary>
        public string StableKey()
        {
            var pts = Points.Count == 0 ? string.Empty : string.Join(";",
                Points.ConvertAll(p => p.X.ToString("0.###", CultureInfo.InvariantCulture) + ","
                                     + p.Y.ToString("0.###", CultureInfo.InvariantCulture)));
            return string.Format(CultureInfo.InvariantCulture,
                "{0}|{1:0.##},{2:0.##},{3:0.##},{4:0.##}|{5}|{6}|{7:0.##}|{8:0.###}|{9}|{10:0.##}|{11}|{12}",
                Kind, Rect.X, Rect.Y, Rect.W, Rect.H, Fill.ToCss(), Stroke.ToCss(), StrokeWidth, Radius,
                Text ?? string.Empty, Text == null ? 0 : Style.Size, Align, pts)
                + (Text == null || Style.Family == null ? string.Empty : "|font=" + Style.Family)
                + (Kind != CommandKind.Rotated ? string.Empty
                    : "|" + Angle.ToString("0.###", CultureInfo.InvariantCulture) + "[" + string.Join("/", (Children ?? new List<DrawCommand>()).ConvertAll(c => c.StableKey())) + "]");
        }
    }

    /// <summary>
    /// 绘制面：组件把自身状态渲染成有序绘制指令，不直接依赖任何 UI 框架。
    /// 具体窗口要把画面显示出来，只需实现 <see cref="RenderTarget"/>（或直接消费指令流）；
    /// 本层另带一个软件光栅器，用于离屏渲染与跨平台像素比对。
    /// </summary>
    public sealed class Surface
    {
        private readonly List<DrawCommand> _commands = new List<DrawCommand>(256);

        public IReadOnlyList<DrawCommand> Commands => _commands;

        public void Clear() => _commands.Clear();

        /// <summary>追加一条既有指令（用于过滤/派生绘制面）。</summary>
        public void Commands2(DrawCommand command)
        {
            if (command != null) _commands.Add(command);
        }

        public void Fill(Rect r, Argb color, double radius = 0)
        {
            if (r.IsEmpty) return;
            _commands.Add(new DrawCommand { Kind = CommandKind.Fill, Rect = r, Fill = color, Radius = radius });
        }

        public void Stroke(Rect r, Argb color, double width = 1, double radius = 0)
        {
            if (r.IsEmpty) return;
            _commands.Add(new DrawCommand { Kind = CommandKind.Stroke, Rect = r, Stroke = color, StrokeWidth = width, Radius = radius });
        }

        public void Shadow(Rect r, Shadow shadow, double radius = 0)
        {
            if (r.IsEmpty) return;
            _commands.Add(new DrawCommand { Kind = CommandKind.Shadow, Rect = r, Shadow = shadow, Radius = radius });
        }

        /// <summary>水平渐变填充（智能推荐强调态专用）。</summary>
        public void Gradient(Rect r, Argb from, Argb to, double radius, double alpha)
        {
            if (r.IsEmpty) return;
            _commands.Add(new DrawCommand
            {
                Kind = CommandKind.Fill,
                Rect = r,
                Fill = from,
                Stroke = to,
                Radius = radius,
                StrokeWidth = -alpha,
            });
        }

        public void Text(string text, Rect r, TextStyle style, TextAlign align = TextAlign.Left,
            TextVerticalAlign valign = TextVerticalAlign.Middle, double lineHeight = 0)
        {
            if (string.IsNullOrEmpty(text) || r.IsEmpty) return;
            _commands.Add(new DrawCommand
            {
                Kind = CommandKind.Text,
                Rect = r,
                Text = text,
                Style = style,
                Fill = style.Color,
                Align = align,
                VAlign = valign,
                LineHeight = lineHeight > 0 ? lineHeight : style.Size * style.LineHeight,
            });
        }

        /// <summary>
        /// 一行已排好版的文字：不折行、不截断，左上角即 (x, y)。幻灯片正文由排版器逐行给出位置后走这里，
        /// 画出来的位置与光标、选区计算用的是同一份排版结果。
        /// </summary>
        public void TextLine(string text, double x, double y, double width, TextStyle style, bool italic = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            _commands.Add(new DrawCommand
            {
                Kind = CommandKind.Text,
                Rect = new Rect(x, y, Math.Max(1, width), style.Size * style.LineHeight),
                Text = text,
                Style = style,
                Fill = style.Color,
                Align = TextAlign.Left,
                VAlign = TextVerticalAlign.Middle,
                LineHeight = 0,
                Italic = italic,
            });
        }

        public void Ellipse(Rect r, Argb color)
        {
            if (r.IsEmpty) return;
            _commands.Add(new DrawCommand { Kind = CommandKind.Ellipse, Rect = r, Fill = color });
        }

        public void Polygon(IEnumerable<(double X, double Y)> points, Argb color)
        {
            var cmd = new DrawCommand { Kind = CommandKind.Polygon, Fill = color };
            cmd.Points.AddRange(points);
            if (cmd.Points.Count < 3) return;
            _commands.Add(cmd);
        }

        public void Image(Rect r, ImageBitmap image, double opacity = 1)
        {
            if (r.IsEmpty || image == null) return;
            _commands.Add(new DrawCommand { Kind = CommandKind.Image, Rect = r, Image = image, Opacity = opacity });
        }

        /// <summary>单行文字（自动纵向居中、按宽度截断）。</summary>
        public void Label(string text, Rect r, TextStyle style, TextAlign align = TextAlign.Left)
        {
            if (string.IsNullOrEmpty(text) || r.IsEmpty) return;
            var fitted = TextMeasure.Fit(text, style, r.W);
            Text(fitted, new Rect(r.X, r.Y, r.W, r.H), style, align, TextVerticalAlign.Middle, style.Size * style.LineHeight);
        }

        public void Path(IEnumerable<(double X, double Y)> points, Argb color, double width, bool closed = false)
        {
            var cmd = new DrawCommand { Kind = CommandKind.Path, Stroke = color, StrokeWidth = width, Closed = closed };
            cmd.Points.AddRange(points);
            if (cmd.Points.Count < 2) return;
            _commands.Add(cmd);
        }

        /// <summary>Lucide 图标：按 24 视框路径等比缩放进给定方框，线宽随尺寸换算。</summary>
        public void Icon(string name, Rect box, Argb color, double stroke = Tokens.IconStroke)
        {
            var scale = box.W / Icons.ViewBox;
            foreach (var path in Icons.Paths(name))
                foreach (var (poly, closed) in IconPaths.Parse(path))
                {
                    var pts = new List<(double, double)>(poly.Count);
                    foreach (var (px, py) in poly)
                        pts.Add((box.X + px * scale, box.Y + py * scale));
                    var width = stroke * Math.Max(0.5, box.W / 18.0);
                    var cmd = new DrawCommand { Kind = CommandKind.Path, Stroke = color, StrokeWidth = width, Closed = closed };
                    cmd.Points.AddRange(pts);
                    _commands.Add(cmd);
                }
        }

        public void ClipPush(Rect r) => _commands.Add(new DrawCommand { Kind = CommandKind.ClipPush, Rect = r });
        public void ClipPop() => _commands.Add(new DrawCommand { Kind = CommandKind.ClipPop });

        private readonly Stack<(int Start, Rect Content, double PivotX, double PivotY, double Angle)> _rotations
            = new Stack<(int, Rect, double, double, double)>();

        /// <summary>开始一个旋转组：此后到 <see cref="EndRotate"/> 之间画的内容整体绕 pivot 顺时针旋转 deg 度。</summary>
        public void BeginRotate(Rect content, double pivotX, double pivotY, double deg) =>
            _rotations.Push((_commands.Count, content, pivotX, pivotY, deg));

        public void EndRotate()
        {
            if (_rotations.Count == 0) return;
            var (start, content, px, py, deg) = _rotations.Pop();
            if (start >= _commands.Count) return;
            var cmd = new DrawCommand { Kind = CommandKind.Rotated, Rect = content, Angle = deg, Children = _commands.GetRange(start, _commands.Count - start) };
            cmd.Points.Add((px, py));
            _commands.RemoveRange(start, _commands.Count - start);
            _commands.Add(cmd);
        }
    }

    /// <summary>
    /// 把 SVG 路径（M/L/H/V/C/S/Q/A/Z，绝对与相对两种写法）归一成折线；曲线按 8 段线性化。
    /// </summary>
    internal static class IconPaths
    {
        public static List<(List<(double, double)> Points, bool Closed)> Parse(string data)
        {
            var result = new List<(List<(double, double)>, bool)>();
            var tokens = Tokenize(data);
            var i = 0;
            var current = new List<(double, double)>();
            double x = 0, y = 0, startX = 0, startY = 0;
            // 上一条曲线的第二控制点：S / s 以它的镜像作为第一控制点。
            double ctrlX = 0, ctrlY = 0;
            var hadCurve = false;
            string cmd = null;

            void Flush(bool closed)
            {
                if (current.Count > 1) result.Add((current, closed));
                current = new List<(double, double)>();
            }

            while (i < tokens.Count)
            {
                var token = tokens[i];
                if (token.Length == 1 && char.IsLetter(token[0])) { cmd = token; i++; }
                else if (cmd == null) { i++; continue; }
                else if (cmd == "M") cmd = "L";
                else if (cmd == "m") cmd = "l";
                else if (cmd == "Z" || cmd == "z") { i++; continue; }

                var rel = char.IsLower(cmd[0]);
                double bx = rel ? x : 0, by = rel ? y : 0;
                var curve = false;
                switch (char.ToUpperInvariant(cmd[0]))
                {
                    case 'M':
                        if (i + 1 >= tokens.Count) { i = tokens.Count; break; }
                        Flush(false);
                        x = bx + Num(tokens[i++]); y = by + Num(tokens[i++]);
                        startX = x; startY = y;
                        current.Add((x, y));
                        break;
                    case 'L':
                        if (i + 1 >= tokens.Count) { i = tokens.Count; break; }
                        x = bx + Num(tokens[i++]); y = by + Num(tokens[i++]);
                        current.Add((x, y));
                        break;
                    case 'H':
                        x = bx + Num(tokens[i++]);
                        current.Add((x, y));
                        break;
                    case 'V':
                        y = by + Num(tokens[i++]);
                        current.Add((x, y));
                        break;
                    case 'C':
                    {
                        if (i + 5 >= tokens.Count) { i = tokens.Count; break; }
                        var x1 = bx + Num(tokens[i++]); var y1 = by + Num(tokens[i++]);
                        var x2 = bx + Num(tokens[i++]); var y2 = by + Num(tokens[i++]);
                        var x3 = bx + Num(tokens[i++]); var y3 = by + Num(tokens[i++]);
                        AddCubic(current, x, y, x1, y1, x2, y2, x3, y3);
                        ctrlX = x2; ctrlY = y2; x = x3; y = y3; curve = true;
                        break;
                    }
                    case 'S':
                    {
                        if (i + 3 >= tokens.Count) { i = tokens.Count; break; }
                        var x1 = hadCurve ? 2 * x - ctrlX : x; var y1 = hadCurve ? 2 * y - ctrlY : y;
                        var x2 = bx + Num(tokens[i++]); var y2 = by + Num(tokens[i++]);
                        var x3 = bx + Num(tokens[i++]); var y3 = by + Num(tokens[i++]);
                        AddCubic(current, x, y, x1, y1, x2, y2, x3, y3);
                        ctrlX = x2; ctrlY = y2; x = x3; y = y3; curve = true;
                        break;
                    }
                    case 'Q':
                    {
                        if (i + 3 >= tokens.Count) { i = tokens.Count; break; }
                        var qx = bx + Num(tokens[i++]); var qy = by + Num(tokens[i++]);
                        var x3 = bx + Num(tokens[i++]); var y3 = by + Num(tokens[i++]);
                        AddCubic(current, x, y, x + (qx - x) * 2 / 3, y + (qy - y) * 2 / 3, x3 + (qx - x3) * 2 / 3, y3 + (qy - y3) * 2 / 3, x3, y3);
                        x = x3; y = y3;
                        break;
                    }
                    case 'A':
                    {
                        if (i + 6 >= tokens.Count) { i = tokens.Count; break; }
                        var rx = Math.Abs(Num(tokens[i++])); var ry = Math.Abs(Num(tokens[i++]));
                        var rotation = Num(tokens[i++]);
                        var largeArc = Num(tokens[i++]) > 0;
                        var sweep = Num(tokens[i++]) > 0;
                        var ex = bx + Num(tokens[i++]); var ey = by + Num(tokens[i++]);
                        AddArc(current, x, y, ex, ey, rx, ry, rotation, largeArc, sweep);
                        x = ex; y = ey;
                        break;
                    }
                    case 'Z':
                        if (current.Count > 1) current.Add((startX, startY));
                        Flush(true);
                        x = startX; y = startY;
                        current.Add((x, y));
                        break;
                    default:
                        i++;
                        break;
                }
                hadCurve = curve;
            }
            Flush(false);
            return result;
        }

        /// <summary>三次贝塞尔按 8 段线性化。</summary>
        private static void AddCubic(List<(double, double)> pts, double x, double y,
            double x1, double y1, double x2, double y2, double x3, double y3)
        {
            for (var s = 1; s <= 8; s++)
            {
                var u = s / 8.0;
                var iu = 1 - u;
                var bx = iu * iu * iu * x + 3 * iu * iu * u * x1 + 3 * iu * u * u * x2 + u * u * u * x3;
                var by = iu * iu * iu * y + 3 * iu * iu * u * y1 + 3 * iu * u * u * y2 + u * u * u * y3;
                pts.Add((bx, by));
            }
        }

        /// <summary>圆弧（A 指令）：按 SVG 规范从端点参数换算出圆心与起止角，再等角度采样。</summary>
        private static void AddArc(List<(double, double)> pts, double sx, double sy, double ex, double ey,
            double rx, double ry, double rotationDeg, bool largeArc, bool sweep)
        {
            if (rx < 1e-9 || ry < 1e-9 || (Math.Abs(sx - ex) < 1e-9 && Math.Abs(sy - ey) < 1e-9)) { pts.Add((ex, ey)); return; }
            var phi = rotationDeg * Math.PI / 180;
            var cos = Math.Cos(phi); var sin = Math.Sin(phi);
            var dx = (sx - ex) / 2; var dy = (sy - ey) / 2;
            var x1 = cos * dx + sin * dy;
            var y1 = -sin * dx + cos * dy;
            var lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
            if (lambda > 1) { var k = Math.Sqrt(lambda); rx *= k; ry *= k; }
            var num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
            var den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
            var coef = den < 1e-12 ? 0 : Math.Sqrt(Math.Max(0, num / den)) * (largeArc == sweep ? -1 : 1);
            var cxp = coef * rx * y1 / ry;
            var cyp = -coef * ry * x1 / rx;
            var cx = cos * cxp - sin * cyp + (sx + ex) / 2;
            var cy = sin * cxp + cos * cyp + (sy + ey) / 2;
            var a0 = Math.Atan2((y1 - cyp) / ry, (x1 - cxp) / rx);
            var a1 = Math.Atan2((-y1 - cyp) / ry, (-x1 - cxp) / rx);
            var delta = a1 - a0;
            if (sweep && delta < 0) delta += Math.PI * 2;
            if (!sweep && delta > 0) delta -= Math.PI * 2;
            var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 12)));
            for (var s = 1; s <= steps; s++)
            {
                var a = a0 + delta * s / steps;
                var px = Math.Cos(a) * rx; var py = Math.Sin(a) * ry;
                pts.Add((cos * px - sin * py + cx, sin * px + cos * py + cy));
            }
        }

        private static double Num(string s)
        {
            // 同一坐标组内可能出现紧跟负号的紧凑写法（如 "1-7"），已在分词阶段切开
            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static List<string> Tokenize(string data)
        {
            var tokens = new List<string>(64);
            var buf = new System.Text.StringBuilder(8);
            foreach (var ch in data)
            {
                if (char.IsLetter(ch))
                {
                    if (buf.Length > 0) { tokens.Add(buf.ToString()); buf.Clear(); }
                    tokens.Add(ch.ToString());
                }
                else if (ch == ' ' || ch == ',')
                {
                    if (buf.Length > 0) { tokens.Add(buf.ToString()); buf.Clear(); }
                }
                else if (ch == '-' && buf.Length > 0)
                {
                    tokens.Add(buf.ToString()); buf.Clear(); buf.Append(ch);
                }
                else if (ch == '.')
                {
                    // 数字中的小数点与“相邻两个数”的简写（如 ".7.3"）区分：仅当前数已含小数点时切分
                    if (buf.ToString().IndexOf('.') >= 0) { tokens.Add(buf.ToString()); buf.Clear(); }
                    if (buf.Length == 0) buf.Append('0');
                    buf.Append(ch);
                }
                else buf.Append(ch);
            }
            if (buf.Length > 0) tokens.Add(buf.ToString());
            return tokens;
        }
    }

    /// <summary>
    /// 文本度量：按字符类别估算宽度（CJK 全宽、西文按字形平均宽、空白按 0.28em）。
    /// 用于截断、对齐与布局自检；真实显示由框架文本引擎负责，但换行点与截断位置两端一致。
    /// </summary>
    public static class TextMeasure
    {
        public static double Width(string text, TextStyle style)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var em = style.Size;
            var w = 0.0;
            var family = style.Family;
            foreach (var ch in text)
                w += Advance(ch, em, style.Weight, family);
            return w;
        }

        public static double Advance(char ch, double em, int weight) => Advance(ch, em, weight, null);

        /// <summary>同上；family 指定了字体且该字体里有这个字时按它的字宽，否则按默认字体。</summary>
        public static double Advance(char ch, double em, int weight, string family)
        {
            var bold = weight >= Tokens.WeightSemibold ? 1.03 : 1.0;
            if (family != null)
            {
                var chosen = FontBook.Find(family);
                if (chosen != null && chosen.Has(ch)) return chosen.Advance(ch, em) * bold;
            }
            // 有真实字形的字符一律用字体度量：宽度与画出的字形严格一致，
            // 汉字、全角标点、拉丁字母与数字不会因“估算表”与字形不一致而挤在一起。
            var font = CjkFont.Default;
            if (font != null && font.Has(ch)) return font.Advance(ch, em) * bold;
            if (ch == ' ') return 0.28 * em;
            if (ch >= 0x2E80 || (ch >= 0xFF00 && ch <= 0xFFEF)) return em * bold;
            if (ch >= '0' && ch <= '9') return 0.56 * em * bold;
            if (ch >= 'A' && ch <= 'Z') return 0.66 * em * bold;
            if (ch >= 'a' && ch <= 'z') return 0.54 * em * bold;
            if (",.;:'|!il()[]".IndexOf(ch) >= 0) return 0.30 * em;
            return 0.52 * em * bold;
        }

        /// <summary>按宽度截断并以省略号收尾（长文件名与列表标题不得溢出容器）。</summary>
        public static string Fit(string text, TextStyle style, double maxWidth)
        {
            if (string.IsNullOrEmpty(text) || Width(text, style) <= maxWidth) return text;
            const string ellipsis = "…";
            var budget = maxWidth - Width(ellipsis, style);
            if (budget <= 0) return string.Empty;
            var acc = 0.0;
            var cut = 0;
            foreach (var ch in text)
            {
                acc += Advance(ch, style.Size, style.Weight);
                if (acc > budget) break;
                cut++;
            }
            return text.Substring(0, cut) + ellipsis;
        }

        /// <summary>按宽度折行（正文自然换行）；显式 \n 强制分段。</summary>
        public static IReadOnlyList<string> Wrap(string text, TextStyle style, double maxWidth)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            foreach (var paragraph in text.Split('\n'))
            {
                if (paragraph.Length == 0) { lines.Add(string.Empty); continue; }
                var line = new System.Text.StringBuilder();
                var w = 0.0;
                foreach (var ch in paragraph)
                {
                    var a = Advance(ch, style.Size, style.Weight);
                    if (w + a > maxWidth && line.Length > 0)
                    {
                        lines.Add(line.ToString());
                        line.Clear();
                        w = 0;
                        if (ch == ' ') continue;
                    }
                    line.Append(ch);
                    w += a;
                }
                if (line.Length > 0) lines.Add(line.ToString());
            }
            return lines;
        }
    }
}