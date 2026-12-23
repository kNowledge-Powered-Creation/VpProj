using System;
using System.Collections.Generic;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 幻灯片部件 → 编辑模型的读取。读取只做映射，不做纠错：结构无法识别的部件抛 <see cref="FormatException"/>，
    /// 由调用方（打开流程）决定提示语。
    /// </summary>
    /// <summary>
    /// 主题色表：主题的 12 个色槽（dk1 / lt1 / dk2 / lt2 / accent1—6 / hlink / folHlink）加母版的配色映射
    /// （bg1 / tx1 / bg2 / tx2 → 色槽）。用来把文件里的“主题色”解析成具体 RGB。
    /// </summary>
    internal sealed class ThemeColors
    {
        private readonly Dictionary<string, string> _slots = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "bg1", "lt1" }, { "tx1", "dk1" }, { "bg2", "lt2" }, { "tx2", "dk2" },
        };

        public void SetSlot(string slot, string rgb) { if (!string.IsNullOrEmpty(rgb) && rgb.Length == 6) _slots[slot] = rgb.ToUpperInvariant(); }
        public void SetMapping(string name, string slot) { if (!string.IsNullOrEmpty(slot)) _map[name] = slot; }

        public string Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_map.TryGetValue(name, out var mapped)) name = mapped;
            return _slots.TryGetValue(name, out var rgb) ? rgb : null;
        }

        public static string Preset(string name)
        {
            switch (name)
            {
                case "black": return "000000";
                case "white": return "FFFFFF";
                case "red": return "FF0000";
                case "green": return "008000";
                case "blue": return "0000FF";
                case "yellow": return "FFFF00";
                case "gray": case "grey": return "808080";
                case "orange": return "FFA500";
                default: return null;
            }
        }

        /// <summary>套用颜色修饰（子元素）：lumMod / lumOff 调亮度，tint 向白色靠，shade 向黑色靠；透明度等不处理。</summary>
        public static string ApplyModifiers(string rgb, XmlElement color)
        {
            double r = Convert.ToInt32(rgb.Substring(0, 2), 16), g = Convert.ToInt32(rgb.Substring(2, 2), 16), b = Convert.ToInt32(rgb.Substring(4, 2), 16);
            var changed = false;
            foreach (XmlNode node in color.ChildNodes)
            {
                if (!(node is XmlElement mod) || !double.TryParse(mod.GetAttribute("val"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var raw)) continue;
                var v = raw / 100000.0;
                switch (mod.LocalName)
                {
                    case "tint": r = r * v + 255 * (1 - v); g = g * v + 255 * (1 - v); b = b * v + 255 * (1 - v); changed = true; break;
                    case "shade": r *= v; g *= v; b *= v; changed = true; break;
                    case "lumMod":
                    case "lumOff":
                    {
                        ToHsl(r, g, b, out var h, out var s, out var l);
                        l = mod.LocalName == "lumMod" ? l * v : l + v;
                        FromHsl(h, s, Math.Max(0, Math.Min(1, l)), out r, out g, out b);
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed) return rgb;
            return Hex(r) + Hex(g) + Hex(b);
        }

        private static string Hex(double v) => ((int)Math.Round(Math.Max(0, Math.Min(255, v)))).ToString("X2");

        private static void ToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            r /= 255; g /= 255; b /= 255;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (max - min < 1e-9) { h = 0; s = 0; return; }
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }

        private static void FromHsl(double h, double s, double l, out double r, out double g, out double b)
        {
            if (s < 1e-9) { r = g = b = l * 255; return; }
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            r = Channel(p, q, h + 1.0 / 3) * 255;
            g = Channel(p, q, h) * 255;
            b = Channel(p, q, h - 1.0 / 3) * 255;
        }

        private static double Channel(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
    }

    internal static class SlidePartReader
    {
        private const string A = SlidePartWriter.DrawingNs;
        private const string P = SlidePartWriter.MainNs;
        private const string R = SlidePartWriter.RelNs;

        /// <param name="relsPartNameOf">由页部件名解析其关系部件内容的回调（读取关系由调用方负责拼路径）。</param>
        public static Slide ReadSlide(byte[] xml, SlideLayoutKind layout, string layoutPartName, string masterPartName,
            Func<byte[], IReadOnlyDictionary<string, string>> readRels = null,
            IReadOnlyDictionary<PlaceholderCapability, SlideRect> inherited = null,
            IReadOnlyDictionary<string, SlideRect> inheritedByIdx = null, ThemeColors colors = null)
        {
            _colors = colors;
            try { return ReadSlideCore(xml, layout, layoutPartName, masterPartName, readRels, inherited, inheritedByIdx); }
            finally { _colors = null; }
        }

        /// <summary>当前这次读取用的主题色表（主题色 → RGB）；没有时主题色读不出，按“未设置”处理。</summary>
        [ThreadStatic] private static ThemeColors _colors;

        private static Slide ReadSlideCore(byte[] xml, SlideLayoutKind layout, string layoutPartName, string masterPartName,
            Func<byte[], IReadOnlyDictionary<string, string>> readRels,
            IReadOnlyDictionary<PlaceholderCapability, SlideRect> inherited,
            IReadOnlyDictionary<string, SlideRect> inheritedByIdx)
        {
            var doc = Load(xml);
            var slide = new Slide(Guid.NewGuid(), layout, masterPartName) { LayoutPartName = layoutPartName };
            var relTargets = readRels?.Invoke(xml);
            var root = doc.DocumentElement;
            if (root == null || root.LocalName != "sld" || root.NamespaceURI != P)
                throw new FormatException("slide root element is not p:sld");

            var cSld = Child(root, "cSld", P);
            var tree = cSld == null ? null : Child(cSld, "spTree", P);
            var visuals = new List<SlideVisual>();
            if (tree != null)
            {
                foreach (XmlNode node in tree.ChildNodes)
                {
                    var el = node as XmlElement;
                    if (el == null) continue;
                    if (el.LocalName == "sp" && el.NamespaceURI == P) slide.Objects.Add(ReadShape(el, inherited, "nvSpPr", inheritedByIdx));
                    // PowerPoint 画的直线 / 箭头是连接线（p:cxnSp）：结构与形状相同，只是没有文字。
                    else if (el.LocalName == "cxnSp" && el.NamespaceURI == P) slide.Objects.Add(ReadShape(el, null, "nvCxnSpPr"));
                    else if (el.LocalName == "pic" && el.NamespaceURI == P) slide.Objects.Add(ReadPicture(el, relTargets));
                    // 直接放在页面上的表格：可编辑对象（位置、尺寸、单元格文字、增删行列）。组合里的表格仍只读显示。
                    else if (IsTableFrame(el)) slide.Objects.Add(ReadTableObject(el));
                    // 其余（表格 / 图表框 / 组合 / 兼容性包装）不能编辑，读成只读显示项；保存时由原文件原样带回。
                    else ReadVisual(el, GroupMap.Identity, slide.Objects.Count, visuals, relTargets, 0);
                }
            }
            if (visuals.Count > 0) slide.Visuals = visuals;

            // 页自己的背景与“不显示母版图形”声明：与版式 / 母版的衬底合成由调用方完成。
            var own = ReadBackground(cSld, relTargets);
            if (own != null) slide.OwnBackground = own;
            slide.HideMasterShapes = IsOff(root.GetAttribute("showMasterSp"));
            slide.Hidden = IsOff(root.GetAttribute("show"));

            slide.Transition = ReadTransition(root);

            return slide;
        }

        /// <summary>
        /// 读本页的切换效果名。扩展效果（如 p14:prism）按规范包在 mc:AlternateContent 里，
        /// 并附一个基础效果作回退（mc:Fallback）：模型里记回退的那个，放映时按它播；原节点保存时原样保留。
        /// </summary>
        private static string ReadTransition(XmlElement root)
        {
            var transition = Child(root, "transition", P);
            if (transition == null)
            {
                foreach (XmlNode node in root.ChildNodes)
                {
                    if (!(node is XmlElement alt) || alt.LocalName != "AlternateContent") continue;
                    XmlElement choice = null, fallback = null;
                    foreach (XmlNode branch in alt.ChildNodes)
                    {
                        if (!(branch is XmlElement be)) continue;
                        var t = Child(be, "transition", P);
                        if (t == null) continue;
                        if (be.LocalName == "Fallback") fallback = t;
                        else if (choice == null) choice = t;
                    }
                    transition = fallback ?? choice;
                    if (transition != null) break;
                }
            }
            if (transition == null) return null;
            foreach (XmlNode node in transition.ChildNodes)
                if (node is XmlElement effect && effect.LocalName != "sndAc" && effect.LocalName != "extLst") return effect.LocalName;
            return null;
        }

        private static SlideObject ReadShape(XmlElement sp, IReadOnlyDictionary<PlaceholderCapability, SlideRect> inherited = null,
            string nvName = "nvSpPr", IReadOnlyDictionary<string, SlideRect> inheritedByIdx = null)
        {
            var nv = Child(sp, nvName, P);
            var nvPr = nv == null ? null : Child(nv, "nvPr", P);
            var ph = nvPr == null ? null : Child(nvPr, "ph", P);

            SlideObject obj;
            if (ph != null)
            {
                obj = new SlideObject(Guid.NewGuid(), SlideObjectKind.Placeholder)
                {
                    Placeholder = ParsePlaceholder(ph.GetAttribute("type")),
                };
            }
            else
            {
                var cnv = nv == null ? null : Child(nv, "cNvSpPr", P);
                var hasTxBox = cnv != null && string.Equals(cnv.GetAttribute("txBox"), "1", StringComparison.Ordinal);
                obj = new SlideObject(Guid.NewGuid(), hasTxBox ? SlideObjectKind.TextBox : SlideObjectKind.Shape)
                {
                    Geometry = ShapeGeometry.Rectangle,
                };
            }

            var spPr = Child(sp, "spPr", P);
            if (spPr != null)
            {
                obj.Bounds = ReadBounds(spPr);
                var style = Child(sp, "style", P);
                // 填充：显式写了就按显式的（纯色 / 渐变取首个色标 / 无填充）；没写时取形状样式引用的主题填充。
                if (HasFill(spPr)) obj.FillColor = ReadFillColor(spPr);
                else obj.FillColor = StyleColor(style, "fillRef");
                var ln = Child(spPr, "ln", A);
                if (ln != null)
                {
                    var w = ln.GetAttribute("w");
                    if (!string.IsNullOrEmpty(w) && long.TryParse(w, out var width)) obj.LineWidthEmu = width;
                }
                if (ln != null && HasFill(ln)) obj.LineColor = ReadFillColor(ln);
                else obj.LineColor = StyleColor(style, "lnRef");
                var geom = Child(spPr, "prstGeom", A);
                if (geom != null)
                {
                    var prst = geom.GetAttribute("prst");
                    obj.Geometry = ParseGeometry(prst);
                    // 块箭头（rightArrow）是有填充、能写字的形状；只有没填充的才按“线箭头”读（本软件早期版本这样写过箭头）。
                    if (prst == "rightArrow" && !string.IsNullOrEmpty(obj.FillColor)) obj.Geometry = ShapeGeometry.Rectangle;
                    // 四种基本形状之外的预设形状：按矩形编辑，显示与保存沿用原来的形状名。
                    if (obj.Geometry == ShapeGeometry.Rectangle && !string.IsNullOrEmpty(prst) && prst != "rect") obj.PresetShape = prst;
                }
                else if (Child(spPr, "custGeom", A) is XmlElement cust)
                {
                    obj.CustomOutline = CustomGeometry.Read(cust, obj.Bounds.Cx, obj.Bounds.Cy);
                }
                // 直线两端任一端带箭头即按“箭头”读入。
                if (obj.Geometry == ShapeGeometry.Line && ln != null
                    && (HasArrowEnd(Child(ln, "tailEnd", A)) || HasArrowEnd(Child(ln, "headEnd", A))))
                    obj.Geometry = ShapeGeometry.Arrow;
                var xfrm = Child(spPr, "xfrm", A);
                if (xfrm != null)
                {
                    obj.FlipH = xfrm.GetAttribute("flipH") == "1" || xfrm.GetAttribute("flipH") == "true";
                    obj.FlipV = xfrm.GetAttribute("flipV") == "1" || xfrm.GetAttribute("flipV") == "true";
                    // 旋转角以 1/60000 度为单位，顺时针为正。
                    if (long.TryParse(xfrm.GetAttribute("rot"), out var rot) && rot != 0) obj.RotationDeg = rot / 60000.0;
                }
            }

            // 占位符的几何按“页 → 版式 → 母版”逐级继承（ECMA-376 Part 1 §19.3.1.36）：
            // PowerPoint 写出的页内占位符常常是空的 <p:spPr/>，位置只在版式或母版里给出。
            // 不补这一步，页内占位符会被读成零尺寸，打开后整页空白（实测 PowerPoint 2021 的文件如此）。
            // 一个版式里可以有多个同类占位符（如“两栏内容”有两个正文），它们靠 idx 区分：先按 idx 找，找不到再按类型。
            if (obj.Bounds.IsEmpty && obj.Kind == SlideObjectKind.Placeholder)
            {
                var idx = ph.GetAttribute("idx");
                if (!string.IsNullOrEmpty(idx) && inheritedByIdx != null && inheritedByIdx.TryGetValue(idx, out var byIdx))
                    obj.Bounds = byIdx;
                else if (inherited != null && inherited.TryGetValue(obj.Placeholder, out var fallback))
                    obj.Bounds = fallback;
            }

            var txBody = Child(sp, "txBody", P);
            if (txBody != null) ReadParagraphs(txBody, obj.Paragraphs);
            // 形状样式规定的文字色（常见：深色填充配白字）：段落自己没写颜色时用它。
            if (obj.Kind == SlideObjectKind.Shape)
            {
                var fontColor = StyleColor(Child(sp, "style", P), "fontRef");
                if (fontColor != null)
                    foreach (var para in obj.Paragraphs)
                    {
                        if (para.RunFormat != null) para.RunFormat.DefaultColor = fontColor;
                        if (para.Color != null) continue;
                        para.Color = fontColor;
                        if (para.RunFormat != null) para.RunFormat.BaseColor = fontColor;
                    }
            }
            return obj;
        }

        private static bool HasArrowEnd(XmlElement end)
        {
            if (end == null) return false;
            var type = end.GetAttribute("type");
            return !string.IsNullOrEmpty(type) && type != "none";
        }

        private static SlideObject ReadPicture(XmlElement pic, IReadOnlyDictionary<string, string> relTargets)
        {
            var obj = new SlideObject(Guid.NewGuid(), SlideObjectKind.Picture);
            var blipFill = Child(pic, "blipFill", P);
            var blip = blipFill == null ? null : Child(blipFill, "blip", A);
            var embedId = blip == null ? null : blip.GetAttribute("embed", R);
            if (!string.IsNullOrEmpty(embedId))
            {
                // r:embed 是关系 Id，必须经关系部件解析成 /ppt/media/... 的部件名。
                obj.MediaPartName = relTargets != null && relTargets.TryGetValue(embedId, out var target)
                    ? target
                    : embedId;
            }
            var spPr = Child(pic, "spPr", P);
            if (spPr != null)
            {
                obj.Bounds = ReadBounds(spPr);
                var picXfrm = Child(spPr, "xfrm", A);
                if (picXfrm != null && long.TryParse(picXfrm.GetAttribute("rot"), out var picRot) && picRot != 0) obj.RotationDeg = picRot / 60000.0;
                var ln = Child(spPr, "ln", A);
                if (ln != null)
                {
                    if (HasFill(ln)) obj.LineColor = ReadFillColor(ln);
                }
            }
            return obj;
        }

        private static void ReadParagraphs(XmlElement txBody, List<TextParagraph> sink)
        {
            foreach (XmlNode node in txBody.ChildNodes)
            {
                var p = node as XmlElement;
                if (p == null || p.LocalName != "p" || p.NamespaceURI != P && p.NamespaceURI != A) continue;

                var pPr = Child(p, "pPr", A);
                var level = 1;
                var bullet = false;
                var alignment = Model.ParagraphAlignment.Left;
                if (pPr != null)
                {
                    var lvl = pPr.GetAttribute("lvl");
                    if (!string.IsNullOrEmpty(lvl) && int.TryParse(lvl, out var lvlVal) && lvlVal >= 1) level = Math.Min(lvlVal + 1, 5);
                    bullet = Child(pPr, "buChar", A) != null;
                    // 对齐：左对齐是默认值，文件里省略；居中 / 右对齐显式读出。
                    var algn = pPr.GetAttribute("algn");
                    if (algn == "ctr") alignment = Model.ParagraphAlignment.Center;
                    else if (algn == "r") alignment = Model.ParagraphAlignment.Right;
                }
                var lineSpacing = ReadLineSpacing(pPr);

                var text = new System.Text.StringBuilder();
                // 段内字体的读法：按段内所有文字 run 取“一致的取值”。全部 run 都加粗才算加粗（倾斜、下划线同理）；
                // 字号与颜色取首个带该属性的 run（PowerPoint 的常见写法是整段同格式，混排时按首 run）。
                var bold = false;
                var italic = false;
                var underline = false;
                var strike = false;
                string font = null;
                var sawRun = false;
                double sizePt = 0;
                string color = null;
                var spans = new List<TextSpan>();
                foreach (XmlNode run in p.ChildNodes)
                {
                    var el = run as XmlElement;
                    if (el == null || el.NamespaceURI != A) continue;
                    if (el.LocalName == "r")
                    {
                        var rPr = Child(el, "rPr", A);
                        var b = rPr != null && IsOn(rPr.GetAttribute("b"));
                        var it = rPr != null && IsOn(rPr.GetAttribute("i"));
                        var u = rPr != null && !string.IsNullOrEmpty(rPr.GetAttribute("u")) && rPr.GetAttribute("u") != "none";
                        var rf = ReadRunFormat(rPr);
                        if (!sawRun) { bold = b; italic = it; underline = u; strike = rf.Strike; font = rf.Font; }
                        else { bold &= b; italic &= it; underline &= u; strike &= rf.Strike; }
                        sawRun = true;
                        if (sizePt <= 0 && rPr != null)
                        {
                            var sz = rPr.GetAttribute("sz");
                            if (int.TryParse(sz, out var hundredth) && hundredth > 0) sizePt = hundredth / 100.0;
                        }
                        if (color == null && rPr != null)
                        {
                            var rgb = HasFill(rPr) ? ReadFillColor(rPr) : null;
                            if (!string.IsNullOrEmpty(rgb) && rgb.Length == 6) color = rgb;
                        }
                        var t = Child(el, "t", A);
                        var runText = t == null ? string.Empty : t.InnerText;
                        if (runText.Length > 0)
                        {
                            var runRgb = rPr != null && HasFill(rPr) ? ReadFillColor(rPr) : null;
                            spans.Add(new TextSpan(text.Length, runText.Length, b, it, u, runRgb != null && runRgb.Length == 6 ? runRgb : null, rf.Strike, rf.SizePt, rf.Font));
                        }
                        text.Append(runText);
                    }
                    else if (el.LocalName == "br")
                    {
                        // 换行符并入前一段文字。
                        if (spans.Count > 0)
                        {
                            var last = spans[spans.Count - 1];
                            spans[spans.Count - 1] = last.Resized(last.Start, last.Length + 1);
                        }
                        else spans.Add(new TextSpan(text.Length, 1, false, false, false, null));
                        text.Append('\n');
                    }
                    else if (el.LocalName == "endParaRPr" && !sawRun && sizePt <= 0)
                    {
                        var sz = el.GetAttribute("sz");
                        if (int.TryParse(sz, out var hundredth) && hundredth > 0) sizePt = hundredth / 100.0;
                    }
                }
                var paragraph = new TextParagraph(text.ToString(), level, bullet, bold, sizePt, alignment)
                {
                    Italic = italic, Underline = underline, Color = color, Strike = strike, Font = font, LineSpacing = lineSpacing,
                };
                // 段内格式不一致时才记分段格式：各段一样的段落按整段取值显示即可。
                var mixed = false;
                for (var si = 1; si < spans.Count && !mixed; si++)
                    mixed = spans[si].Bold != spans[0].Bold || spans[si].Italic != spans[0].Italic || spans[si].Underline != spans[0].Underline
                        || !string.Equals(spans[si].Color, spans[0].Color, StringComparison.Ordinal)
                        || spans[si].Strike != spans[0].Strike || spans[si].SizePt != spans[0].SizePt
                        || !string.Equals(spans[si].Font, spans[0].Font, StringComparison.OrdinalIgnoreCase);
                if (mixed)
                    paragraph.RunFormat = new TextRunFormat(paragraph.Text, spans.ToArray(), bold, italic, underline, color)
                    {
                        BaseStrike = strike, BaseSizePt = sizePt, BaseFont = font,
                    };
                sink.Add(paragraph);
            }
            // 空行是内容的一部分（段与段之间的空行要留住）；但整个文本块都没有文字时视为“没有内容”，
            // 占位符据此显示提示语。末尾的空段落同样不留（PowerPoint 写出的文本块常以一个空段落收尾）。
            while (sink.Count > 0 && sink[sink.Count - 1].Text.Length == 0) sink.RemoveAt(sink.Count - 1);
        }

        private static bool IsOn(string value) => value == "1" || value == "true";

        /// <summary>
        /// 一个文字段（a:rPr）的格式读法。读文件与“保存时判断这一段要不要改”用同一个函数，
        /// 所以没变的文字段保存时一个字节都不动。rPr 为 null 时各项都是默认值。
        /// </summary>
        internal static CharFormat ReadRunFormat(XmlElement rPr)
        {
            var f = new CharFormat();
            if (rPr == null) return f;
            f.Bold = IsOn(rPr.GetAttribute("b"));
            f.Italic = IsOn(rPr.GetAttribute("i"));
            var u = rPr.GetAttribute("u");
            f.Underline = !string.IsNullOrEmpty(u) && u != "none";
            var strike = rPr.GetAttribute("strike");
            f.Strike = strike == "sngStrike" || strike == "dblStrike";
            if (int.TryParse(rPr.GetAttribute("sz"), out var hundredth) && hundredth > 0) f.SizePt = hundredth / 100.0;
            var rgb = HasFill(rPr) ? ReadFillColor(rPr) : null;
            f.Color = rgb != null && rgb.Length == 6 ? rgb : null;
            f.Font = LiteralTypeface(Child(rPr, "latin", A)) ?? LiteralTypeface(Child(rPr, "ea", A));
            return f;
        }

        /// <summary>写明了字体名的才算；“+mn-lt”这类是“跟随主题字体”的引用。</summary>
        private static string LiteralTypeface(XmlElement el)
        {
            var name = el?.GetAttribute("typeface");
            return string.IsNullOrWhiteSpace(name) || name[0] == '+' ? null : name.Trim();
        }

        /// <summary>行距：只认“按倍数”的写法（a:lnSpc/a:spcPct），返回倍数；固定磅值或没写返回 0。</summary>
        internal static double ReadLineSpacing(XmlElement pPr)
        {
            var pct = Child(Child(pPr, "lnSpc", A), "spcPct", A);
            if (pct == null) return 0;
            var raw = pct.GetAttribute("val");
            double value;
            if (raw.EndsWith("%", StringComparison.Ordinal))
            {
                if (!double.TryParse(raw.TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)) return 0;
                value /= 100.0;
            }
            else
            {
                if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)) return 0;
                value /= 100000.0;
            }
            return value >= 0.5 && value <= 10 ? Math.Round(value, 2) : 0;
        }

        private static SlideRect ReadBounds(XmlElement spPr)
        {
            var xfrm = Child(spPr, "xfrm", A);
            if (xfrm == null) return default;
            long x = 0, y = 0, cx = 0, cy = 0;
            var off = Child(xfrm, "off", A);
            var ext = Child(xfrm, "ext", A);
            if (off != null)
            {
                long.TryParse(off.GetAttribute("x"), out x);
                long.TryParse(off.GetAttribute("y"), out y);
            }
            if (ext != null)
            {
                long.TryParse(ext.GetAttribute("cx"), out cx);
                long.TryParse(ext.GetAttribute("cy"), out cy);
            }
            return new SlideRect(x, y, cx, cy);
        }

        private static readonly string[] FillKinds = { "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill" };

        private static bool HasFill(XmlElement owner)
        {
            foreach (XmlNode node in owner.ChildNodes)
                if (node is XmlElement el && el.NamespaceURI == A && Array.IndexOf(FillKinds, el.LocalName) >= 0) return true;
            return false;
        }

        /// <summary>读 owner 下的填充色：纯色直接取；渐变取第一个色标；图案取前景色；无填充 / 图片填充返回 null。</summary>
        /// <summary>给图表等其它部件用：按指定的主题颜色表读一个元素上的填充色。</summary>
        internal static string FillColorOf(XmlElement owner, ThemeColors colors)
        {
            var saved = _colors;
            _colors = colors;
            try { return ReadFillColor(owner); }
            finally { _colors = saved; }
        }

        private static string ReadFillColor(XmlElement owner)
        {
            foreach (XmlNode node in owner.ChildNodes)
            {
                if (!(node is XmlElement el) || el.NamespaceURI != A) continue;
                switch (el.LocalName)
                {
                    case "solidFill": return ReadSrgb(el);
                    case "gradFill":
                    {
                        var first = Child(Child(el, "gsLst", A), "gs", A);
                        return first == null ? null : ReadSrgb(first);
                    }
                    case "pattFill": return ReadSrgb(Child(el, "fgClr", A));
                    case "noFill": case "blipFill": case "grpFill": return null;
                }
            }
            return null;
        }

        /// <summary>形状样式（p:style）里某个引用的颜色；引用序号为 0（表示“不用”）或没有样式时返回 null。</summary>
        private static string StyleColor(XmlElement style, string refName)
        {
            var reference = Child(style, refName, A);
            if (reference == null) return null;
            var idx = reference.GetAttribute("idx");
            if (idx == "0" || idx == "none") return null;
            return ReadSrgb(reference);
        }

        /// <summary>
        /// 读一个“装着颜色”的元素（a:solidFill、a:gs、a:lnRef……）的颜色，返回 6 位十六进制。
        /// 支持 RGB、系统色、预设色与主题色（经配色映射），以及亮度 / 色调 / 阴影修饰；读不出返回 null。
        /// </summary>
        private static string ReadSrgb(XmlElement holder)
        {
            if (holder == null) return null;
            foreach (XmlNode node in holder.ChildNodes)
            {
                if (!(node is XmlElement clr) || clr.NamespaceURI != A) continue;
                string rgb = null;
                switch (clr.LocalName)
                {
                    case "srgbClr": rgb = clr.GetAttribute("val"); break;
                    case "sysClr": rgb = clr.GetAttribute("lastClr"); break;
                    case "schemeClr": rgb = _colors?.Resolve(clr.GetAttribute("val")); break;
                    case "prstClr": rgb = ThemeColors.Preset(clr.GetAttribute("val")); break;
                    default: continue;
                }
                if (string.IsNullOrEmpty(rgb) || rgb.Length != 6) return null;
                return ThemeColors.ApplyModifiers(rgb.ToUpperInvariant(), clr);
            }
            return null;
        }

        // ------------------------------------------------------------------ 只读显示项

        /// <summary>组合的坐标换算：子对象坐标（组合内坐标系）→ 页面坐标。</summary>
        private readonly struct GroupMap
        {
            public static readonly GroupMap Identity = new GroupMap(1, 1, 0, 0);
            private readonly double _sx, _sy, _tx, _ty;
            public GroupMap(double sx, double sy, double tx, double ty) { _sx = sx; _sy = sy; _tx = tx; _ty = ty; }
            public SlideRect Map(SlideRect r) => new SlideRect((long)Math.Round(_tx + r.X * _sx), (long)Math.Round(_ty + r.Y * _sy),
                (long)Math.Round(r.Cx * _sx), (long)Math.Round(r.Cy * _sy));
            /// <summary>再套一层组合：off/ext 是组合在外层的位置，chOff/chExt 是组合内坐标系。</summary>
            public GroupMap Nest(SlideRect outer, SlideRect inner)
            {
                var sx = inner.Cx > 0 ? (double)outer.Cx / inner.Cx : 1;
                var sy = inner.Cy > 0 ? (double)outer.Cy / inner.Cy : 1;
                return new GroupMap(_sx * sx, _sy * sy, _tx + (outer.X - inner.X * sx) * _sx, _ty + (outer.Y - inner.Y * sy) * _sy);
            }
        }

        private static bool IsOff(string value) => value == "0" || value == "false";

        /// <summary>读 p:cSld 下的背景（p:bg）：纯色 / 渐变首色 / 图案前景色 / 图片 / 主题背景引用。没有背景元素时返回 null。</summary>
        private static SlideBackdrop ReadBackground(XmlElement cSld, IReadOnlyDictionary<string, string> relTargets)
        {
            var bg = cSld == null ? null : Child(cSld, "bg", P);
            if (bg == null) return null;
            var result = new SlideBackdrop();
            var bgPr = Child(bg, "bgPr", P);
            if (bgPr != null)
            {
                var blip = Child(Child(bgPr, "blipFill", A), "blip", A);
                var embed = blip == null ? null : blip.GetAttribute("embed", R);
                if (!string.IsNullOrEmpty(embed) && relTargets != null && relTargets.TryGetValue(embed, out var target)) result.MediaPartName = target;
                var rgb = HasFill(bgPr) ? ReadFillColor(bgPr) : null;
                if (rgb != null && rgb.Length == 6) result.Color = rgb;
            }
            else
            {
                var bgRef = Child(bg, "bgRef", P);
                var rgb = bgRef == null ? null : ReadSrgb(bgRef);
                if (rgb != null && rgb.Length == 6) result.Color = rgb;
            }
            return result.Color == null && result.MediaPartName == null ? null : result;
        }

        /// <summary>母版或版式部件的衬底层：背景、不是占位符的图形、以及版式是否显示母版上的图形。</summary>
        internal sealed class BackdropLayer
        {
            public SlideBackdrop Background;
            public List<SlideVisual> Decor = new List<SlideVisual>();
            public bool ShowMasterShapes = true;
            /// <summary>版式的类型名（p:sldLayout@type）；母版为空。</summary>
            public string LayoutType = string.Empty;
        }

        internal static BackdropLayer ReadBackdropLayer(byte[] xml, IReadOnlyDictionary<string, string> relTargets, ThemeColors colors)
        {
            var layer = new BackdropLayer();
            _colors = colors;
            try
            {
                var root = Load(xml).DocumentElement;
                if (root == null) return layer;
                layer.ShowMasterShapes = !IsOff(root.GetAttribute("showMasterSp"));
                layer.LayoutType = root.GetAttribute("type");
                var cSld = Child(root, "cSld", P);
                layer.Background = ReadBackground(cSld, relTargets);
                var tree = cSld == null ? null : Child(cSld, "spTree", P);
                if (tree == null) return layer;
                foreach (XmlNode node in tree.ChildNodes)
                {
                    if (!(node is XmlElement el) || IsPlaceholderElement(el)) continue;
                    ReadVisual(el, GroupMap.Identity, 0, layer.Decor, relTargets, 0);
                }
            }
            catch (XmlException) { }
            catch (FormatException) { }
            finally { _colors = null; }
            return layer;
        }

        /// <summary>是不是占位符（p:sp / p:pic / p:graphicFrame 的 nvPr 下有 p:ph）：占位符在母版上只是位置与提示文字，不当装饰画。</summary>
        private static bool IsPlaceholderElement(XmlElement el)
        {
            foreach (XmlNode node in el.ChildNodes)
            {
                if (!(node is XmlElement nv) || !nv.LocalName.StartsWith("nv", StringComparison.Ordinal)) continue;
                var nvPr = Child(nv, "nvPr", P);
                return nvPr != null && Child(nvPr, "ph", P) != null;
            }
            return false;
        }

        private static void ReadVisual(XmlElement el, GroupMap map, int order, List<SlideVisual> sink,
            IReadOnlyDictionary<string, string> relTargets, int depth)
        {
            if (depth > 16) return;
            if (el.LocalName == "AlternateContent")
            {
                // 兼容性包装：有回退内容（通常是一张图片）就显示回退，否则显示首选内容。
                XmlElement choice = null, fallback = null;
                foreach (XmlNode node in el.ChildNodes)
                {
                    if (!(node is XmlElement branch)) continue;
                    if (branch.LocalName == "Fallback") fallback = branch;
                    else if (branch.LocalName == "Choice" && choice == null) choice = branch;
                }
                var chosen = fallback ?? choice;
                if (chosen == null) return;
                foreach (XmlNode node in chosen.ChildNodes)
                    if (node is XmlElement inner) ReadVisual(inner, map, order, sink, relTargets, depth + 1);
                return;
            }
            if (el.NamespaceURI != P) return;
            switch (el.LocalName)
            {
                case "sp":
                case "cxnSp":
                {
                    var shape = ReadShape(el, null, el.LocalName == "sp" ? "nvSpPr" : "nvCxnSpPr");
                    shape.Bounds = map.Map(shape.Bounds);
                    sink.Add(new SlideVisual { Order = order, Bounds = shape.Bounds, Shape = shape });
                    break;
                }
                case "pic":
                {
                    var pic = ReadPicture(el, relTargets);
                    pic.Bounds = map.Map(pic.Bounds);
                    sink.Add(new SlideVisual { Order = order, Bounds = pic.Bounds, Shape = pic });
                    break;
                }
                case "grpSp":
                {
                    var xfrm = Child(Child(el, "grpSpPr", P), "xfrm", A);
                    var nested = map;
                    if (xfrm != null)
                    {
                        var outer = ReadOffExt(xfrm, "off", "ext");
                        var inner = ReadOffExt(xfrm, "chOff", "chExt");
                        if (!outer.IsEmpty && !inner.IsEmpty) nested = map.Nest(outer, inner);
                    }
                    foreach (XmlNode node in el.ChildNodes)
                        if (node is XmlElement child && child.LocalName != "nvGrpSpPr" && child.LocalName != "grpSpPr")
                            ReadVisual(child, nested, order, sink, relTargets, depth + 1);
                    break;
                }
                case "graphicFrame":
                {
                    var xfrm = Child(el, "xfrm", P);
                    var bounds = xfrm == null ? default : map.Map(ReadOffExt(xfrm, "off", "ext"));
                    if (bounds.IsEmpty) break;
                    var data = Child(Child(el, "graphic", A), "graphicData", A);
                    var uri = data == null ? string.Empty : data.GetAttribute("uri");
                    var tbl = Child(data, "tbl", A);
                    if (tbl != null) sink.Add(new SlideVisual { Order = order, Bounds = bounds, Table = ReadTable(tbl) });
                    else
                    {
                        var frame = new SlideVisual { Order = order, Bounds = bounds, Label = FrameLabel(uri) };
                        // 图表：记下图表部件名，由打开流程去读缓存的数据。
                        if (data != null && uri.EndsWith("/chart", StringComparison.Ordinal))
                            foreach (XmlNode cn in data.ChildNodes)
                                if (cn is XmlElement ce && ce.LocalName == "chart")
                                {
                                    var chartRel = ce.GetAttribute("id", R);
                                    if (!string.IsNullOrEmpty(chartRel) && relTargets != null && relTargets.TryGetValue(chartRel, out var chartPart)) frame.ChartPartName = chartPart;
                                }
                        sink.Add(frame);
                    }
                    break;
                }
                case "contentPart":
                    break;
            }
        }

        private static string FrameLabel(string uri)
        {
            if (uri.EndsWith("/chart", StringComparison.Ordinal) || uri.Contains("chartex")) return "图表";
            if (uri.EndsWith("/diagram", StringComparison.Ordinal)) return "SmartArt 图形";
            if (uri.EndsWith("/ole", StringComparison.Ordinal)) return "嵌入对象";
            return "对象";
        }

        private static SlideRect ReadOffExt(XmlElement xfrm, string offName, string extName)
        {
            long x = 0, y = 0, cx = 0, cy = 0;
            var off = Child(xfrm, offName, A);
            var ext = Child(xfrm, extName, A);
            if (off != null) { long.TryParse(off.GetAttribute("x"), out x); long.TryParse(off.GetAttribute("y"), out y); }
            if (ext != null) { long.TryParse(ext.GetAttribute("cx"), out cx); long.TryParse(ext.GetAttribute("cy"), out cy); }
            return new SlideRect(x, y, cx, cy);
        }

        /// <summary>图形框里的表格元素（a:graphic/a:graphicData/a:tbl）；不是表格时为 null。</summary>
        internal static XmlElement TableElement(XmlElement frame) =>
            Child(Child(Child(frame, "graphic", A), "graphicData", A), "tbl", A);

        /// <summary>
        /// 是否“可编辑的表格框”：p:graphicFrame，里面是表格，有位置尺寸，至少一行一列。
        /// 读取与保存补丁用同一个判定——两边对“第几个可编辑元素”的编号必须一致。
        /// </summary>
        internal static bool IsTableFrame(XmlElement el)
        {
            if (el == null || el.LocalName != "graphicFrame" || el.NamespaceURI != P) return false;
            var tbl = TableElement(el);
            if (tbl == null) return false;
            var xfrm = Child(el, "xfrm", P);
            if (xfrm == null || ReadOffExt(xfrm, "off", "ext").IsEmpty) return false;
            var grid = Child(tbl, "tblGrid", A);
            return grid != null && Child(grid, "gridCol", A) != null && Child(tbl, "tr", A) != null;
        }

        private static SlideObject ReadTableObject(XmlElement frame) =>
            new SlideObject(Guid.NewGuid(), SlideObjectKind.Table)
            {
                Bounds = ReadOffExt(Child(frame, "xfrm", P), "off", "ext"),
                Table = ReadTable(TableElement(frame)),
            };

        private static TableVisual ReadTable(XmlElement tbl)
        {
            var table = new TableVisual();
            var pr = Child(tbl, "tblPr", A);
            if (pr != null)
            {
                table.HeaderRow = IsOn(pr.GetAttribute("firstRow"));
                table.BandedRows = IsOn(pr.GetAttribute("bandRow"));
            }
            var grid = Child(tbl, "tblGrid", A);
            if (grid != null)
                foreach (XmlNode node in grid.ChildNodes)
                    if (node is XmlElement col && col.LocalName == "gridCol")
                        table.ColumnWidths.Add(long.TryParse(col.GetAttribute("w"), out var w) ? w : 0);
            foreach (XmlNode node in tbl.ChildNodes)
            {
                if (!(node is XmlElement tr) || tr.LocalName != "tr" || tr.NamespaceURI != A) continue;
                var row = new TableRowVisual { Height = long.TryParse(tr.GetAttribute("h"), out var h) ? h : 0 };
                foreach (XmlNode cn in tr.ChildNodes)
                {
                    if (!(cn is XmlElement tc) || tc.LocalName != "tc" || tc.NamespaceURI != A) continue;
                    var cell = new TableCellVisual
                    {
                        GridSpan = int.TryParse(tc.GetAttribute("gridSpan"), out var gs) && gs > 1 ? gs : 1,
                        RowSpan = int.TryParse(tc.GetAttribute("rowSpan"), out var rs) && rs > 1 ? rs : 1,
                        Merged = IsOn(tc.GetAttribute("hMerge")) || IsOn(tc.GetAttribute("vMerge")),
                    };
                    var body = Child(tc, "txBody", A);
                    if (body != null) ReadParagraphs(body, cell.Paragraphs);
                    var tcPr = Child(tc, "tcPr", A);
                    if (tcPr != null && HasFill(tcPr)) cell.FillColor = ReadFillColor(tcPr);
                    row.Cells.Add(cell);
                }
                table.Rows.Add(row);
            }
            return table;
        }

        private static PlaceholderCapability ParsePlaceholder(string type) => type switch
        {
            "title" => PlaceholderCapability.Title,
            "ctrTitle" => PlaceholderCapability.Title,
            "subTitle" => PlaceholderCapability.SubTitle,
            "body" => PlaceholderCapability.Body,
            null => PlaceholderCapability.Body,
            "" => PlaceholderCapability.Body,
            _ => PlaceholderCapability.Body,
        };

        public static PlaceholderCapability ParseLayoutPlaceholder(string type) => ParsePlaceholder(type);

        private static ShapeGeometry ParseGeometry(string prst) => prst switch
        {
            "ellipse" => ShapeGeometry.Ellipse,
            "line" => ShapeGeometry.Line,
            "straightConnector1" => ShapeGeometry.Line,
            "rightArrow" => ShapeGeometry.Arrow,
            _ => ShapeGeometry.Rectangle,
        };

        public static SlideLayoutKind ParseLayoutType(string type) => type switch
        {
            "title" => SlideLayoutKind.TitleLayout,
            "obj" => SlideLayoutKind.TitleAndContent,
            "titleOnly" => SlideLayoutKind.TitleOnly,
            "blank" => SlideLayoutKind.Blank,
            _ => SlideLayoutKind.TitleAndContent,
        };

        /// <summary>读取版式部件里声明的占位符类型集合（用于占位符对账的真实文件驱动）。</summary>
        public static List<PlaceholderCapability> ReadLayoutPlaceholders(byte[] xml)
        {
            var result = new List<PlaceholderCapability>(2);
            var doc = Load(xml);
            var nodes = doc.GetElementsByTagName("ph", P);
            foreach (XmlNode n in nodes)
            {
                var el = (XmlElement)n;
                result.Add(ParsePlaceholder(el.GetAttribute("type")));
            }
            return result;
        }

        /// <summary>
        /// 读部件里各占位符的显式几何（没有 xfrm 的占位符不进结果，交给上一级继承）。
        /// 版式与母版都用它：页内缺几何的占位符按“版式优先、母版兜底”取位置。
        /// </summary>
        public static Dictionary<PlaceholderCapability, SlideRect> ReadPlaceholderBounds(byte[] xml)
        {
            var result = new Dictionary<PlaceholderCapability, SlideRect>();
            if (xml == null || xml.Length == 0) return result;
            var doc = Load(xml);
            var root = doc.DocumentElement;
            if (root == null) return result;
            var cSld = Child(root, "cSld", P);
            var tree = cSld == null ? null : Child(cSld, "spTree", P);
            if (tree == null) return result;
            foreach (XmlNode node in tree.ChildNodes)
            {
                var el = node as XmlElement;
                if (el == null || el.LocalName != "sp" || el.NamespaceURI != P) continue;
                var nv = Child(el, "nvSpPr", P);
                var nvPr = nv == null ? null : Child(nv, "nvPr", P);
                var ph = nvPr == null ? null : Child(nvPr, "ph", P);
                if (ph == null) continue;
                var spPr = Child(el, "spPr", P);
                var bounds = spPr == null ? default : ReadBounds(spPr);
                if (bounds.IsEmpty) continue;
                var cap = ParsePlaceholder(ph.GetAttribute("type"));
                // 同类占位符以先出现的为准（版式内一个类型只有一个主占位符）。
                if (!result.ContainsKey(cap)) result[cap] = bounds;
            }
            return result;
        }

        /// <summary>读部件里带 idx 的占位符的显式几何（idx → 位置）：页内占位符按 idx 对到版式里的同号占位符。</summary>
        public static Dictionary<string, SlideRect> ReadPlaceholderBoundsByIdx(byte[] xml)
        {
            var result = new Dictionary<string, SlideRect>(StringComparer.Ordinal);
            if (xml == null || xml.Length == 0) return result;
            var doc = Load(xml);
            foreach (XmlNode node in doc.GetElementsByTagName("ph", P))
            {
                if (!(node is XmlElement ph)) continue;
                var idx = ph.GetAttribute("idx");
                if (string.IsNullOrEmpty(idx) || result.ContainsKey(idx)) continue;
                var sp = ph.ParentNode?.ParentNode?.ParentNode as XmlElement;
                var spPr = sp == null ? null : Child(sp, "spPr", P);
                var bounds = spPr == null ? default : ReadBounds(spPr);
                if (!bounds.IsEmpty) result[idx] = bounds;
            }
            return result;
        }

        public static SlideLayoutKind ReadLayoutKind(byte[] xml)
        {
            var doc = Load(xml);
            return ParseLayoutType(doc.DocumentElement?.GetAttribute("type"));
        }

        /// <summary>
        /// 备注页部件 → 备注全文：取 body 占位符内全部段落文本，按行拼接。部件结构不可识别时抛 <see cref="FormatException"/>。
        /// </summary>
        public static string ReadNotes(byte[] xml)
        {
            if (xml == null || xml.Length == 0) return string.Empty;
            var doc = Load(xml);
            var root = doc.DocumentElement;
            if (root == null || root.LocalName != "notes" || root.NamespaceURI != P)
                throw new FormatException("notes part root element is not p:notes");
            var cSld = Child(root, "cSld", P);
            var tree = cSld == null ? null : Child(cSld, "spTree", P);
            if (tree == null) return string.Empty;
            var lines = new List<string>();
            foreach (XmlNode node in tree.ChildNodes)
            {
                var el = node as XmlElement;
                if (el == null || el.LocalName != "sp" || el.NamespaceURI != P) continue;
                var nv = Child(el, "nvSpPr", P);
                var nvPr = nv == null ? null : Child(nv, "nvPr", P);
                var ph = nvPr == null ? null : Child(nvPr, "ph", P);
                if (ph == null || ph.GetAttribute("type") != "body") continue;
                var body = Child(el, "txBody", P);
                if (body == null) continue;
                foreach (XmlNode pn in body.ChildNodes)
                {
                    var pe = pn as XmlElement;
                    if (pe == null || pe.LocalName != "p" || pe.NamespaceURI != A) continue;
                    var line = new System.Text.StringBuilder();
                    foreach (XmlNode tn in pe.GetElementsByTagName("t", A)) line.Append(tn.InnerText);
                    lines.Add(line.ToString());
                }
            }
            return string.Join("\n", lines);
        }

        private static XmlDocument Load(byte[] xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var ms = new System.IO.MemoryStream(xml))
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (var reader = XmlReader.Create(ms, settings)) doc.Load(reader);
            }
            return doc;
        }

        private static XmlElement Child(XmlElement parent, string local, string ns)
        {
            if (parent == null) return null;
            foreach (XmlNode node in parent.ChildNodes)
            {
                var el = node as XmlElement;
                if (el != null && el.LocalName == local && el.NamespaceURI == ns) return el;
            }
            return null;
        }
    }
}