using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 在原页 XML 上打补丁：拿“读入时的页模型”和“当前页模型”逐项比对，只改变了的属性。
    /// 模型不认识的内容——动画（p:timing）、表格与图表（p:graphicFrame）、组合、形状效果、超链接、
    /// 段内各段文字各自的格式、扩展列表——一律留在原位不动。
    /// </summary>
    internal static class SlideXmlPatcher
    {
        private const string A = Dom.A;
        private const string P = Dom.P;
        private const string R = Dom.R;

        private static readonly string[] FillNames = { "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill" };
        // CT_ShapeProperties 里排在填充之后 / 线条之后的元素（用来确定插入位置）。
        private static readonly string[] AfterFill = { "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst" };
        private static readonly string[] AfterLine = { "effectLst", "effectDag", "scene3d", "sp3d", "extLst" };
        private static readonly string[] AfterGeometry = { "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst" };
        private static readonly string[] AfterXfrm = { "custGeom", "prstGeom", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "ln", "effectLst", "effectDag", "scene3d", "sp3d", "extLst" };
        // CT_TextCharacterProperties 里排在填充之后的元素。
        private static readonly string[] AfterRunFill = { "effectLst", "effectDag", "highlight", "uLnTx", "uLn", "uFillTx", "uFill", "latin", "ea", "cs", "sym", "hlinkClick", "hlinkMouseOver", "rtl", "extLst" };
        // CT_TextParagraphProperties 里排在项目符号之后的元素。
        private static readonly string[] AfterBullet = { "tabLst", "defRPr", "extLst" };
        private static readonly string[] AfterBulletFont = { "buNone", "buAutoNum", "buChar", "buBlip", "tabLst", "defRPr", "extLst" };

        /// <summary>两页在“模型看得见的内容”上是否相同（备注另算）：相同则页 XML 逐字节写回。</summary>
        public static bool SameContent(Slide a, Slide b)
        {
            if (!string.Equals(a.Transition ?? string.Empty, b.Transition ?? string.Empty, StringComparison.Ordinal)) return false;
            if (a.Hidden != b.Hidden || !SameBackground(a.OwnBackground, b.OwnBackground)) return false;
            if (a.Objects.Count != b.Objects.Count) return false;
            for (var i = 0; i < a.Objects.Count; i++)
            {
                var x = a.Objects[i];
                var y = b.Objects[i];
                if (!string.Equals(x.SourceKey, y.SourceKey, StringComparison.OrdinalIgnoreCase)) return false;
                if (!SameObject(x, y)) return false;
            }
            return true;
        }

        private static bool SameBackground(SlideBackdrop a, SlideBackdrop b) =>
            SameColor(a?.Color, b?.Color)
            && string.Equals(a?.MediaPartName ?? string.Empty, b?.MediaPartName ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        private static bool SameObject(SlideObject x, SlideObject y) =>
            x.Kind == y.Kind && x.Placeholder == y.Placeholder && x.Geometry == y.Geometry
            && x.Bounds.X == y.Bounds.X && x.Bounds.Y == y.Bounds.Y && x.Bounds.Cx == y.Bounds.Cx && x.Bounds.Cy == y.Bounds.Cy
            && x.FlipH == y.FlipH && x.FlipV == y.FlipV && x.RotationDeg == y.RotationDeg
            && SameColor(x.FillColor, y.FillColor) && SameColor(x.LineColor, y.LineColor)
            && (x.LineWidthEmu == y.LineWidthEmu || string.IsNullOrEmpty(x.LineColor) && string.IsNullOrEmpty(y.LineColor))
            && string.Equals(x.MediaPartName ?? string.Empty, y.MediaPartName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && SameParagraphs(x.Paragraphs, y.Paragraphs)
            && (x.Table == null) == (y.Table == null) && (x.Table == null || x.Table.SameContent(y.Table));

        private static bool SameColor(string a, string b) =>
            string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        private static bool SameParagraphs(List<TextParagraph> a, List<TextParagraph> b)
        {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!a[i].StructurallyEquals(b[i])) return false;
            return true;
        }

        /// <param name="sourcePart">原页部件名：对象的来源标识属于它才算“原有对象”。</param>
        /// <param name="relIdFor">媒体部件名 → 本页关系 Id（没有关系时由调用方新建）。</param>
        public static byte[] Patch(byte[] sourceXml, Slide source, Slide current, string sourcePart, Theme theme, Func<string, string> relIdFor)
        {
            var doc = Dom.Load(sourceXml);
            var root = doc.DocumentElement;
            var cSld = Dom.Child(root, "cSld", P);
            var tree = Dom.Child(cSld, "spTree", P);
            if (tree == null) throw new FormatException("页部件缺少形状树（p:spTree）");

            // 与读取一致的枚举：形状树的直接子元素里的 p:sp / p:cxnSp / p:pic，按出现次序编号。
            var modeled = new List<XmlElement>();
            foreach (var el in Dom.Elements(tree))
                if ((el.NamespaceURI == P && (el.LocalName == "sp" || el.LocalName == "cxnSp" || el.LocalName == "pic")) || SlidePartReader.IsTableFrame(el)) modeled.Add(el);

            var claimed = new bool[modeled.Count];
            var final = new List<XmlElement>(current.Objects.Count);
            long nextId = MaxShapeId(doc) + 1;
            foreach (var obj in current.Objects)
            {
                var index = PackageSource.IndexOf(obj.SourceKey, sourcePart);
                if (index >= 0 && index < modeled.Count && index < source.Objects.Count && !claimed[index]
                    && CanPatch(modeled[index], source.Objects[index], obj))
                {
                    claimed[index] = true;
                    PatchObject(modeled[index], source.Objects[index], obj, theme, relIdFor);
                    final.Add(modeled[index]);
                }
                else
                {
                    var sb = new StringBuilder(512);
                    SlidePartWriter.WriteObject(sb, obj, ref nextId, theme, relIdFor);
                    final.Add(Dom.Import(doc, sb.ToString())[0]);
                }
            }

            // 重排：原有对象各自的位置是“槽”，按当前叠放次序依次填槽；多出来的排在最后一个槽之后。
            // 模型不认识的元素（表格、组合等）不占槽，留在原位。
            var markers = new List<XmlNode>();
            for (var i = 0; i < modeled.Count; i++)
            {
                if (claimed[i])
                {
                    var marker = doc.CreateComment("slot");
                    tree.InsertBefore(marker, modeled[i]);
                    markers.Add(marker);
                }
                tree.RemoveChild(modeled[i]);
            }
            XmlNode last = null;
            for (var i = 0; i < final.Count; i++)
            {
                if (i < markers.Count) tree.InsertBefore(final[i], markers[i]);
                else if (last != null) tree.InsertAfter(final[i], last);
                else Dom.InsertBeforeAny(tree, final[i], "extLst");
                last = final[i];
            }
            foreach (var marker in markers) tree.RemoveChild(marker);

            if (!string.Equals(source.Transition ?? string.Empty, current.Transition ?? string.Empty, StringComparison.Ordinal))
                PatchTransition(root, current.Transition);

            if (source.Hidden != current.Hidden)
            {
                if (current.Hidden) root.SetAttribute("show", "0");
                else root.RemoveAttribute("show");
            }

            if (!SameBackground(source.OwnBackground, current.OwnBackground))
            {
                // 页的背景是 p:cSld 的第一个子元素：先拿掉原有的，再按当前取值写（没有就不写，回到版式 / 母版的背景）。
                Dom.RemoveChildren(cSld, "bg");
                var xml = SlidePartWriter.BackgroundXml(current.OwnBackground, relIdFor);
                if (xml.Length > 0) Dom.InsertFirst(cSld, Dom.Import(doc, xml)[0]);
            }

            return Dom.Save(doc);
        }

        /// <summary>对象种类没有跨“图片 / 非图片”变化时才在原元素上改；否则按新对象重新生成。</summary>
        private static bool CanPatch(XmlElement el, SlideObject source, SlideObject current)
        {
            var isTable = el.LocalName == "graphicFrame";
            if (isTable || current.Kind == SlideObjectKind.Table || source.Kind == SlideObjectKind.Table)
                return isTable && current.Kind == SlideObjectKind.Table && source.Kind == SlideObjectKind.Table && current.Table != null && source.Table != null;
            var isPic = el.LocalName == "pic";
            return isPic == (current.Kind == SlideObjectKind.Picture) && isPic == (source.Kind == SlideObjectKind.Picture);
        }

        private static long MaxShapeId(XmlDocument doc)
        {
            long max = 1;
            foreach (XmlNode node in doc.GetElementsByTagName("cNvPr", P))
                if (node is XmlElement el && long.TryParse(el.GetAttribute("id"), out var id) && id > max) max = id;
            return max;
        }

        // ------------------------------------------------------------------ 对象

        /// <summary>
        /// 表格：位置尺寸改 p:xfrm；行列数没变时只改列宽、行高与文字有变化的单元格（单元格的边框、边距、字体等原样保留）；
        /// 增删过行列时保留表格属性（样式引用），列定义与各行按当前内容重写。
        /// </summary>
        private static void PatchTable(XmlElement frame, SlideObject s, SlideObject c, Theme theme)
        {
            var inv = CultureInfo.InvariantCulture;
            if (s.Bounds.X != c.Bounds.X || s.Bounds.Y != c.Bounds.Y || s.Bounds.Cx != c.Bounds.Cx || s.Bounds.Cy != c.Bounds.Cy)
            {
                var xfrm = Dom.Child(frame, "xfrm", P);
                var off = Dom.Ensure(xfrm, "a", "off", A, "ext");
                var ext = Dom.Ensure(xfrm, "a", "ext", A);
                off.SetAttribute("x", c.Bounds.X.ToString(inv));
                off.SetAttribute("y", c.Bounds.Y.ToString(inv));
                ext.SetAttribute("cx", c.Bounds.Cx.ToString(inv));
                ext.SetAttribute("cy", c.Bounds.Cy.ToString(inv));
            }
            var tbl = SlidePartReader.TableElement(frame);
            var sizeChanged = s.Bounds.Cx != c.Bounds.Cx || s.Bounds.Cy != c.Bounds.Cy;
            if (!sizeChanged && s.Table.SameContent(c.Table)) return;

            var grid = Dom.Child(tbl, "tblGrid", A);
            var cols = grid == null ? new List<XmlElement>() : Dom.Children(grid, "gridCol", A);
            var rows = Dom.Children(tbl, "tr", A);
            var sameShape = cols.Count == c.Table.ColumnWidths.Count && rows.Count == c.Table.Rows.Count
                && s.Table.ColumnWidths.Count == c.Table.ColumnWidths.Count && s.Table.Rows.Count == c.Table.Rows.Count;
            for (var r = 0; sameShape && r < rows.Count; r++)
                sameShape = Dom.Children(rows[r], "tc", A).Count == c.Table.Rows[r].Cells.Count && s.Table.Rows[r].Cells.Count == c.Table.Rows[r].Cells.Count;

            if (!sameShape)
            {
                if (grid != null) tbl.RemoveChild(grid);
                foreach (var row in rows) tbl.RemoveChild(row);
                var sb = new StringBuilder(1024);
                SlidePartWriter.WriteTableGridAndRows(sb, c, theme);
                XmlNode after = Dom.Child(tbl, "tblPr", A);
                foreach (var created in Dom.Import(tbl.OwnerDocument, sb.ToString()))
                {
                    if (after == null) Dom.InsertFirst(tbl, created);
                    else tbl.InsertAfter(created, after);
                    after = created;
                }
                return;
            }

            // 行列数没变：列宽 / 行高只在尺寸确实变了的时候改写。
            var widthsChanged = s.Bounds.Cx != c.Bounds.Cx;
            for (var i = 0; !widthsChanged && i < cols.Count; i++) widthsChanged = s.Table.ColumnWidths[i] != c.Table.ColumnWidths[i];
            if (widthsChanged)
            {
                var widths = SlidePartWriter.ScaleTo(c.Table.ColumnWidths, c.Bounds.Cx);
                for (var i = 0; i < cols.Count; i++) cols[i].SetAttribute("w", widths[i].ToString(inv));
            }
            var heightsChanged = s.Bounds.Cy != c.Bounds.Cy;
            for (var i = 0; !heightsChanged && i < rows.Count; i++) heightsChanged = s.Table.Rows[i].Height != c.Table.Rows[i].Height;
            if (heightsChanged)
            {
                var list = new List<long>(rows.Count);
                foreach (var row in c.Table.Rows) list.Add(row.Height);
                var heights = SlidePartWriter.ScaleTo(list, c.Bounds.Cy);
                for (var i = 0; i < rows.Count; i++) rows[i].SetAttribute("h", heights[i].ToString(inv));
            }
            var asText = new SlideObject(Guid.Empty, SlideObjectKind.TextBox);
            for (var r = 0; r < rows.Count; r++)
            {
                var cells = Dom.Children(rows[r], "tc", A);
                for (var k = 0; k < cells.Count; k++)
                {
                    var before = s.Table.Rows[r].Cells[k];
                    var now = c.Table.Rows[r].Cells[k];
                    if (SameParagraphs(before.Paragraphs, now.Paragraphs)) continue;
                    var txBody = Dom.Child(cells[k], "txBody", A);
                    if (txBody == null)
                    {
                        txBody = Dom.Import(tbl.OwnerDocument, "<a:txBody><a:bodyPr/><a:lstStyle/></a:txBody>")[0];
                        Dom.InsertFirst(cells[k], txBody);
                    }
                    PatchTextBody(txBody, before.Paragraphs, now.Paragraphs, asText, theme);
                    // 原来是空单元格（文件里只有一个空段落）：填了字以后把多出来的空段落去掉，否则单元格末尾多一个空行。
                    var ps = Dom.Children(txBody, "p", A);
                    for (var i = ps.Count - 1; i >= Math.Max(1, now.Paragraphs.Count); i--)
                    {
                        if (Dom.Child(ps[i], "r", A) != null || Dom.Child(ps[i], "fld", A) != null || Dom.Child(ps[i], "br", A) != null) break;
                        txBody.RemoveChild(ps[i]);
                    }
                }
            }
        }

        private static void PatchObject(XmlElement el, SlideObject s, SlideObject c, Theme theme, Func<string, string> relIdFor)
        {
            if (el.LocalName == "graphicFrame") { PatchTable(el, s, c, theme); return; }
            var isPic = el.LocalName == "pic";
            var placeholderDropped = false;
            if (!isPic && (s.Kind != c.Kind || s.Placeholder != c.Placeholder))
                placeholderDropped = PatchKind(el, s, c);

            var boundsChanged = s.Bounds.X != c.Bounds.X || s.Bounds.Y != c.Bounds.Y || s.Bounds.Cx != c.Bounds.Cx || s.Bounds.Cy != c.Bounds.Cy;
            if (boundsChanged || s.FlipH != c.FlipH || s.FlipV != c.FlipV || s.RotationDeg != c.RotationDeg || placeholderDropped)
            {
                // 只改位置、尺寸、翻转与旋转角；其余属性保持原样。
                var xfrm = Dom.Ensure(EnsureSpPr(el), "a", "xfrm", A, AfterXfrm);
                var off = Dom.Ensure(xfrm, "a", "off", A, "ext", "chOff", "chExt");
                var ext = Dom.Ensure(xfrm, "a", "ext", A, "chOff", "chExt");
                off.SetAttribute("x", c.Bounds.X.ToString(CultureInfo.InvariantCulture));
                off.SetAttribute("y", c.Bounds.Y.ToString(CultureInfo.InvariantCulture));
                ext.SetAttribute("cx", c.Bounds.Cx.ToString(CultureInfo.InvariantCulture));
                ext.SetAttribute("cy", c.Bounds.Cy.ToString(CultureInfo.InvariantCulture));
                if (s.FlipH != c.FlipH) Dom.SetAttr(xfrm, "flipH", c.FlipH ? "1" : null);
                if (s.FlipV != c.FlipV) Dom.SetAttr(xfrm, "flipV", c.FlipV ? "1" : null);
                if (s.RotationDeg != c.RotationDeg)
                {
                    var rot = (long)Math.Round(c.RotationDeg * 60000);
                    Dom.SetAttr(xfrm, "rot", rot == 0 ? null : rot.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (!isPic && s.Geometry != c.Geometry && c.Geometry != null)
            {
                var spPr = EnsureSpPr(el);
                Dom.RemoveChildren(spPr, "custGeom");
                var geom = Dom.Ensure(spPr, "a", "prstGeom", A, AfterGeometry);
                geom.SetAttribute("prst", SlidePartWriter.PrstGeometry(c.Geometry));
                if (Dom.Child(geom, "avLst", A) == null) geom.AppendChild(Dom.Create(geom, "a", "avLst", A));
                var ln = Dom.Child(spPr, "ln", A);
                if (c.Geometry == ShapeGeometry.Arrow)
                {
                    ln = ln ?? Dom.Ensure(spPr, "a", "ln", A, AfterLine);
                    Dom.RemoveChildren(ln, "headEnd", "tailEnd");
                    var tail = Dom.Create(ln, "a", "tailEnd", A);
                    tail.SetAttribute("type", "triangle");
                    Dom.InsertBeforeAny(ln, tail, "extLst");
                }
                else if (ln != null && s.Geometry == ShapeGeometry.Arrow) Dom.RemoveChildren(ln, "headEnd", "tailEnd");
            }

            if (!isPic && !SameColor(s.FillColor, c.FillColor))
            {
                var spPr = EnsureSpPr(el);
                Dom.RemoveChildren(spPr, FillNames);
                Dom.InsertBeforeAny(spPr, string.IsNullOrEmpty(c.FillColor) ? Dom.Create(spPr, "a", "noFill", A) : SolidFill(spPr, c.FillColor), AfterFill);
            }

            var lineChanged = !SameColor(s.LineColor, c.LineColor)
                || (s.LineWidthEmu != c.LineWidthEmu && !string.IsNullOrEmpty(c.LineColor));
            if (lineChanged)
            {
                var spPr = EnsureSpPr(el);
                var ln = Dom.Ensure(spPr, "a", "ln", A, AfterLine);
                if (!SameColor(s.LineColor, c.LineColor))
                {
                    Dom.RemoveChildren(ln, FillNames);
                    Dom.InsertFirst(ln, string.IsNullOrEmpty(c.LineColor) ? Dom.Create(ln, "a", "noFill", A) : SolidFill(ln, c.LineColor));
                }
                if (!string.IsNullOrEmpty(c.LineColor) && (s.LineWidthEmu != c.LineWidthEmu || string.IsNullOrEmpty(s.LineColor)))
                    ln.SetAttribute("w", c.LineWidthEmu.ToString(CultureInfo.InvariantCulture));
            }

            if (isPic && !string.Equals(s.MediaPartName ?? string.Empty, c.MediaPartName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(c.MediaPartName))
            {
                var blip = Dom.Child(Dom.Child(el, "blipFill", P), "blip", A);
                if (blip != null)
                {
                    var prefix = blip.GetPrefixOfNamespace(R);
                    var attr = blip.GetAttributeNode("embed", R)
                        ?? blip.OwnerDocument.CreateAttribute(string.IsNullOrEmpty(prefix) ? "r" : prefix, "embed", R);
                    attr.Value = relIdFor(c.MediaPartName);
                    blip.SetAttributeNode(attr);
                }
            }

            if (!isPic && el.LocalName == "sp" && !SameParagraphs(s.Paragraphs, c.Paragraphs))
                PatchText(el, s, c, theme);
        }

        /// <summary>占位符 ↔ 文本框 / 形状的身份变化（切换版式时发生）。返回是否去掉了占位符标记。</summary>
        private static bool PatchKind(XmlElement el, SlideObject s, SlideObject c)
        {
            var nv = Dom.Child(el, "nvSpPr", P);
            if (nv == null) return false;
            var nvPr = Dom.Ensure(nv, "p", "nvPr", P);
            var ph = Dom.Child(nvPr, "ph", P);
            var cNv = Dom.Child(nv, "cNvSpPr", P);
            if (c.Kind == SlideObjectKind.Placeholder)
            {
                if (ph == null)
                {
                    ph = Dom.Create(nvPr, "p", "ph", P);
                    Dom.InsertFirst(nvPr, ph);
                }
                if (s.Placeholder != c.Placeholder || s.Kind != SlideObjectKind.Placeholder)
                    ph.SetAttribute("type", SlidePartWriter.PlaceholderTypeName(c.Placeholder));
                return false;
            }
            var dropped = ph != null;
            if (ph != null) nvPr.RemoveChild(ph);
            if (cNv != null) Dom.SetAttr(cNv, "txBox", c.Kind == SlideObjectKind.TextBox ? "1" : null);
            return dropped;
        }

        private static XmlElement EnsureSpPr(XmlElement el)
        {
            var spPr = Dom.Child(el, "spPr", P);
            if (spPr != null) return spPr;
            spPr = Dom.Create(el, "p", "spPr", P);
            Dom.InsertBeforeAny(el, spPr, "style", "txBody", "extLst");
            return spPr;
        }

        private static XmlElement SolidFill(XmlElement context, string rgb)
        {
            var fill = Dom.Create(context, "a", "solidFill", A);
            var clr = Dom.Create(context, "a", "srgbClr", A);
            clr.SetAttribute("val", rgb.ToUpperInvariant());
            fill.AppendChild(clr);
            return fill;
        }

        // ------------------------------------------------------------------ 文本

        private static void PatchText(XmlElement sp, SlideObject s, SlideObject c, Theme theme)
        {
            var txBody = Dom.Child(sp, "txBody", P);
            if (txBody == null)
            {
                if (c.Paragraphs.Count == 0) return;
                txBody = Dom.Import(sp.OwnerDocument, "<p:txBody><a:bodyPr/><a:lstStyle/></p:txBody>")[0];
                Dom.InsertBeforeAny(sp, txBody, "extLst");
            }
            PatchTextBody(txBody, s.Paragraphs, c.Paragraphs, c, theme);
        }

        /// <summary>在一个文本块（形状的 p:txBody 或单元格的 a:txBody）里按新旧段落的差异改写。c 只用来取默认字号与字体。</summary>
        private static void PatchTextBody(XmlElement txBody, List<TextParagraph> olds, List<TextParagraph> news, SlideObject c, Theme theme)
        {
            var sp = txBody;
            var srcPs = Dom.Children(txBody, "p", A);
            // 读入时去掉了末尾的空段落，所以模型段落数 ≤ 文件段落数；第 i 个模型段落对应第 i 个 a:p。
            var mapped = Math.Min(olds.Count, srcPs.Count);

            var prefix = 0;
            while (prefix < mapped && prefix < news.Count && olds[prefix].StructurallyEquals(news[prefix])) prefix++;
            var suffix = 0;
            while (suffix < mapped - prefix && suffix < news.Count - prefix
                && olds[mapped - 1 - suffix].StructurallyEquals(news[news.Count - 1 - suffix])) suffix++;

            var oldMid = mapped - prefix - suffix;
            var newMid = news.Count - prefix - suffix;
            var paired = Math.Min(oldMid, newMid);

            Func<TextParagraph, int> defaultSize = p => (int)Math.Round((theme ?? FallbackTheme).DefaultPoints(c.Kind, c.Placeholder, p.Level) * 100);

            XmlElement anchor = prefix > 0 ? srcPs[prefix - 1] : null;   // 新段落插在它后面
            TextParagraph anchorModel = prefix > 0 ? olds[prefix - 1] : null;
            for (var k = 0; k < paired; k++)
            {
                var pEl = srcPs[prefix + k];
                PatchParagraph(pEl, olds[prefix + k], news[prefix + k], defaultSize(news[prefix + k]));
                anchor = pEl;
                anchorModel = news[prefix + k];
            }
            for (var k = paired; k < oldMid; k++) txBody.RemoveChild(srcPs[prefix + k]);
            for (var k = paired; k < newMid; k++)
            {
                var model = news[prefix + k];
                XmlElement created;
                // 新段落以相邻段落为模板：继承它的段落属性与文字格式，再套上与模板不同的部分。
                var template = anchor ?? (prefix + oldMid < srcPs.Count ? srcPs[prefix + oldMid] : null);
                var templateModel = anchor != null ? anchorModel : (prefix + oldMid < mapped ? olds[prefix + oldMid] : null);
                if (template != null)
                {
                    created = (XmlElement)template.CloneNode(true);
                    SetParagraphText(created, model.Text);
                    ApplyFormat(created, templateModel ?? new TextParagraph(string.Empty), model, defaultSize(model));
                    if (model.RunFormat != null && model.RunFormat.Authored) ApplyRunFormats(created, model);
                }
                else
                {
                    var sb = new StringBuilder(256);
                    SlidePartWriter.WriteParagraph(sb, model, c, theme);
                    created = Dom.Import(sp.OwnerDocument, sb.ToString())[0];
                }
                if (anchor != null) txBody.InsertAfter(created, anchor);
                else
                {
                    var first = Dom.Child(txBody, "p", A);
                    if (first != null) txBody.InsertBefore(created, first);
                    else txBody.AppendChild(created);
                }
                anchor = created;
                anchorModel = model;
            }
            // 文本块里至少要有一个段落。
            if (Dom.Child(txBody, "p", A) == null) txBody.AppendChild(Dom.Create(txBody, "a", "p", A));
        }

        private static readonly Theme FallbackTheme = new Theme();

        private static void PatchParagraph(XmlElement pEl, TextParagraph o, TextParagraph n, int defaultSizeHundredths)
        {
            if (!string.Equals(o.Text, n.Text, StringComparison.Ordinal)) PatchRunsText(pEl, o.Text, n.Text);
            ApplyFormat(pEl, o, n, defaultSizeHundredths);
            if (n.RunFormat != null && n.RunFormat.Authored) ApplyRunFormats(pEl, n);
        }

        // CT_TextCharacterProperties 里排在 latin / ea 之后的元素。
        private static readonly string[] AfterLatin = { "ea", "cs", "sym", "hlinkClick", "hlinkMouseOver", "rtl", "extLst" };
        private static readonly string[] AfterEa = { "cs", "sym", "hlinkClick", "hlinkMouseOver", "rtl", "extLst" };

        /// <summary>
        /// 把段内逐字格式落到文字段上：一个 a:r 里格式不一样的地方拆成几个 a:r（各自带着原来那一段的全部属性），
        /// 再把每一段与目标不一致的那几项改掉。格式本来就对的文字段一个字节都不动。
        /// </summary>
        private static void ApplyRunFormats(XmlElement pEl, TextParagraph n)
        {
            var formats = TextRuns.Resolve(n);
            var offset = 0;
            foreach (var el in Dom.Elements(pEl))
            {
                if (el.NamespaceURI != A) continue;
                if (el.LocalName == "br") { offset++; continue; }
                if (el.LocalName != "r") continue;
                var t = Dom.Child(el, "t", A);
                var text = t == null ? string.Empty : t.InnerText;
                if (text.Length == 0) continue;
                if (offset + text.Length > formats.Length) return;   // 与模型对不上：不动，保持原样
                var cuts = new List<int> { 0 };
                for (var i = 1; i < text.Length; i++)
                    if (!formats[offset + i].Equals(formats[offset + i - 1])) cuts.Add(i);
                cuts.Add(text.Length);
                XmlNode last = el;
                for (var k = 1; k < cuts.Count - 1; k++)
                {
                    var piece = (XmlElement)el.CloneNode(true);
                    SetRunText(piece, text.Substring(cuts[k], cuts[k + 1] - cuts[k]));
                    SetRunFormat(piece, formats[offset + cuts[k]]);
                    pEl.InsertAfter(piece, last);
                    last = piece;
                }
                if (cuts.Count > 2) SetRunText(el, text.Substring(0, cuts[1]));
                SetRunFormat(el, formats[offset]);
                offset += text.Length;
            }
        }

        private static void SetRunFormat(XmlElement run, CharFormat f)
        {
            var rPr = Dom.Child(run, "rPr", A);
            var cur = SlidePartReader.ReadRunFormat(rPr);
            if (cur.Equals(f)) return;
            if (rPr == null)
            {
                rPr = Dom.Create(run, "a", "rPr", A);
                Dom.InsertFirst(run, rPr);
            }
            if (cur.Bold != f.Bold) rPr.SetAttribute("b", f.Bold ? "1" : "0");
            if (cur.Italic != f.Italic) rPr.SetAttribute("i", f.Italic ? "1" : "0");
            if (cur.Underline != f.Underline) rPr.SetAttribute("u", f.Underline ? "sng" : "none");
            if (cur.Strike != f.Strike) rPr.SetAttribute("strike", f.Strike ? "sngStrike" : "noStrike");
            if (cur.SizePt != f.SizePt) Dom.SetAttr(rPr, "sz", f.SizePt > 0 ? ((int)Math.Round(f.SizePt * 100)).ToString(CultureInfo.InvariantCulture) : null);
            if (!SameColor(cur.Color, f.Color))
            {
                Dom.RemoveChildren(rPr, FillNames);
                if (!string.IsNullOrEmpty(f.Color)) Dom.InsertBeforeAny(rPr, SolidFill(rPr, f.Color), AfterRunFill);
            }
            if (!string.Equals(cur.Font ?? string.Empty, f.Font ?? string.Empty, StringComparison.OrdinalIgnoreCase)) SetRunFont(rPr, f.Font);
        }

        private static void SetRunFont(XmlElement rPr, string font)
        {
            Dom.RemoveChildren(rPr, "latin", "ea", "cs");
            if (string.IsNullOrEmpty(font)) return;
            var latin = Dom.Create(rPr, "a", "latin", A);
            latin.SetAttribute("typeface", font);
            Dom.InsertBeforeAny(rPr, latin, AfterLatin);
            var ea = Dom.Create(rPr, "a", "ea", A);
            ea.SetAttribute("typeface", font);
            Dom.InsertBeforeAny(rPr, ea, AfterEa);
        }

        private sealed class Segment
        {
            public XmlElement Node;
            public bool IsBreak;
            public string Text;
            public int Start;
        }

        /// <summary>
        /// 把文字改动落到原有的文字段（a:r）上：只动“前后公共部分”之间的那一段，
        /// 没被改到的文字段连同它各自的格式（加粗、颜色、超链接……）原样保留；新键入的文字并入光标前那一段。
        /// </summary>
        private static void PatchRunsText(XmlElement pEl, string oldText, string newText)
        {
            var segments = new List<Segment>();
            var sb = new StringBuilder();
            foreach (var el in Dom.Elements(pEl))
            {
                if (el.NamespaceURI != A) continue;
                if (el.LocalName == "r")
                {
                    var t = Dom.Child(el, "t", A);
                    var text = t == null ? string.Empty : t.InnerText;
                    segments.Add(new Segment { Node = el, Text = text, Start = sb.Length });
                    sb.Append(text);
                }
                else if (el.LocalName == "br")
                {
                    segments.Add(new Segment { Node = el, IsBreak = true, Text = "\n", Start = sb.Length });
                    sb.Append('\n');
                }
            }
            if (!string.Equals(sb.ToString(), oldText, StringComparison.Ordinal))
            {
                // 文件内容与读入的模型对不上（不应发生）：退回整段重写，保住文字。
                SetParagraphText(pEl, newText);
                return;
            }

            var prefix = 0;
            var max = Math.Min(oldText.Length, newText.Length);
            while (prefix < max && oldText[prefix] == newText[prefix]) prefix++;
            var suffix = 0;
            while (suffix < max - prefix && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;
            // 不把代理对（表情符号等）从中间劈开。
            if (prefix > 0 && char.IsHighSurrogate(oldText[prefix - 1])) prefix--;
            if (suffix > 0 && char.IsLowSurrogate(oldText[oldText.Length - suffix])) suffix--;
            var removeStart = prefix;
            var removeEnd = oldText.Length - suffix;
            var inserted = newText.Substring(prefix, newText.Length - suffix - prefix);
            if (inserted.IndexOf('\n') >= 0)
            {
                SetParagraphText(pEl, newText);
                return;
            }

            // 新文字并入哪一段：优先光标前一个字符所在的文字段（与键入时沿用前一个字符格式的习惯一致），否则光标后那一段。
            Segment target = null;
            var targetOffset = 0;
            foreach (var seg in segments)
            {
                if (seg.IsBreak) continue;
                if (prefix > seg.Start && prefix <= seg.Start + seg.Text.Length) { target = seg; targetOffset = prefix - seg.Start; break; }
            }
            if (target == null)
                foreach (var seg in segments)
                {
                    if (seg.IsBreak || seg.Start < prefix) continue;
                    target = seg; targetOffset = 0; break;
                }

            XmlElement lastRemovedRun = null;
            foreach (var seg in segments)
            {
                var segEnd = seg.Start + seg.Text.Length;
                var from = Math.Max(removeStart, seg.Start);
                var to = Math.Min(removeEnd, segEnd);
                var text = seg.Text;
                if (to > from)
                {
                    if (seg.IsBreak) { pEl.RemoveChild(seg.Node); continue; }
                    text = text.Remove(from - seg.Start, to - from);
                }
                if (seg.IsBreak) continue;
                if (seg == target && inserted.Length > 0) text = text.Insert(Math.Min(targetOffset, text.Length), inserted);
                if (text.Length == 0)
                {
                    lastRemovedRun = seg.Node;
                    pEl.RemoveChild(seg.Node);
                    continue;
                }
                if (!string.Equals(text, seg.Text, StringComparison.Ordinal)) SetRunText(seg.Node, text);
            }

            if (target == null && inserted.Length > 0)
            {
                // 段落原本没有文字段：新建一个，格式取段尾属性（a:endParaRPr）。
                var run = NewRun(pEl, null);
                SetRunText(run, inserted);
            }
            else if (lastRemovedRun != null && Dom.Child(pEl, "r", A) == null && Dom.Child(pEl, "endParaRPr", A) == null)
            {
                // 文字删光了：把最后一段的格式留在段尾属性上，之后再键入仍是原来的字号与颜色。
                var rPr = Dom.Child(lastRemovedRun, "rPr", A);
                if (rPr != null)
                {
                    var end = Dom.Create(pEl, "a", "endParaRPr", A);
                    foreach (XmlAttribute attr in rPr.Attributes) end.SetAttribute(attr.Name, attr.Value);
                    foreach (XmlNode child in rPr.ChildNodes) end.AppendChild(child.CloneNode(true));
                    pEl.AppendChild(end);
                }
            }
        }

        private static void SetRunText(XmlElement run, string text)
        {
            var t = Dom.Child(run, "t", A);
            if (t == null)
            {
                t = Dom.Create(run, "a", "t", A);
                run.AppendChild(t);
            }
            t.InnerText = SlidePartWriter.Clean(text);
        }

        /// <summary>新建一个文字段：格式取模板文字段，没有模板时取段尾属性；插在段尾属性之前。</summary>
        private static XmlElement NewRun(XmlElement pEl, XmlElement templateRun)
        {
            var run = Dom.Create(pEl, "a", "r", A);
            var templateRPr = templateRun != null ? Dom.Child(templateRun, "rPr", A) : null;
            var end = Dom.Child(pEl, "endParaRPr", A);
            var from = templateRPr ?? end;
            if (from != null)
            {
                var rPr = Dom.Create(pEl, "a", "rPr", A);
                foreach (XmlAttribute attr in from.Attributes) rPr.SetAttribute(attr.Name, attr.Value);
                foreach (XmlNode child in from.ChildNodes) rPr.AppendChild(child.CloneNode(true));
                run.AppendChild(rPr);
            }
            run.AppendChild(Dom.Create(pEl, "a", "t", A));
            if (end != null) pEl.InsertBefore(run, end);
            else pEl.AppendChild(run);
            return run;
        }

        /// <summary>整段重写文字：保留段落属性与第一段文字的格式，段内换行写成 a:br。</summary>
        private static void SetParagraphText(XmlElement pEl, string text)
        {
            XmlElement firstRun = null;
            foreach (var el in Dom.Elements(pEl))
            {
                if (el.NamespaceURI != A) continue;
                if (el.LocalName == "r" && firstRun == null) { firstRun = el; continue; }
                if (el.LocalName == "r" || el.LocalName == "br" || el.LocalName == "fld") pEl.RemoveChild(el);
            }
            if (string.IsNullOrEmpty(text))
            {
                if (firstRun == null) return;
                if (Dom.Child(pEl, "endParaRPr", A) == null)
                {
                    var rPr = Dom.Child(firstRun, "rPr", A);
                    if (rPr != null)
                    {
                        var end = Dom.Create(pEl, "a", "endParaRPr", A);
                        foreach (XmlAttribute attr in rPr.Attributes) end.SetAttribute(attr.Name, attr.Value);
                        foreach (XmlNode child in rPr.ChildNodes) end.AppendChild(child.CloneNode(true));
                        pEl.AppendChild(end);
                    }
                }
                pEl.RemoveChild(firstRun);
                return;
            }
            var lines = text.Split('\n');
            if (firstRun == null) firstRun = NewRun(pEl, null);
            SetRunText(firstRun, lines[0]);
            XmlNode last = firstRun;
            for (var i = 1; i < lines.Length; i++)
            {
                var br = Dom.Create(pEl, "a", "br", A);
                pEl.InsertAfter(br, last);
                last = br;
                if (lines[i].Length == 0) continue;
                var run = (XmlElement)firstRun.CloneNode(true);
                SetRunText(run, lines[i]);
                pEl.InsertAfter(run, last);
                last = run;
            }
        }

        /// <summary>只把变了的段落格式写回：级别 / 对齐 / 项目符号写在段落属性上，加粗等写在每个文字段上。</summary>
        private static void ApplyFormat(XmlElement pEl, TextParagraph o, TextParagraph n, int defaultSizeHundredths)
        {
            if (o.Level != n.Level || o.Alignment != n.Alignment || o.Bullet != n.Bullet || o.LineSpacing != n.LineSpacing)
            {
                var pPr = Dom.Child(pEl, "pPr", A);
                if (pPr == null)
                {
                    pPr = Dom.Create(pEl, "a", "pPr", A);
                    Dom.InsertFirst(pEl, pPr);
                }
                if (o.LineSpacing != n.LineSpacing)
                {
                    // 行距是段落属性的第一个子元素。
                    Dom.RemoveChildren(pPr, "lnSpc");
                    if (n.LineSpacing > 0)
                    {
                        var lnSpc = Dom.Create(pPr, "a", "lnSpc", A);
                        var pct = Dom.Create(pPr, "a", "spcPct", A);
                        pct.SetAttribute("val", ((int)Math.Round(n.LineSpacing * 100000)).ToString(CultureInfo.InvariantCulture));
                        lnSpc.AppendChild(pct);
                        Dom.InsertFirst(pPr, lnSpc);
                    }
                }
                if (o.Level != n.Level) Dom.SetAttr(pPr, "lvl", n.Level > 1 ? (n.Level - 1).ToString(CultureInfo.InvariantCulture) : null);
                if (o.Alignment != n.Alignment)
                    pPr.SetAttribute("algn", n.Alignment == ParagraphAlignment.Center ? "ctr" : n.Alignment == ParagraphAlignment.Right ? "r" : "l");
                if (o.Bullet != n.Bullet)
                {
                    Dom.RemoveChildren(pPr, "buNone", "buAutoNum", "buChar", "buBlip");
                    if (n.Bullet)
                    {
                        if (Dom.Child(pPr, "buFont", A) == null && Dom.Child(pPr, "buFontTx", A) == null)
                        {
                            var font = Dom.Create(pPr, "a", "buFont", A);
                            font.SetAttribute("typeface", "Arial");
                            Dom.InsertBeforeAny(pPr, font, AfterBulletFont);
                        }
                        var bu = Dom.Create(pPr, "a", "buChar", A);
                        bu.SetAttribute("char", "•");
                        Dom.InsertBeforeAny(pPr, bu, AfterBullet);
                    }
                    else
                    {
                        Dom.RemoveChildren(pPr, "buFont", "buFontTx");
                        Dom.InsertBeforeAny(pPr, Dom.Create(pPr, "a", "buNone", A), AfterBullet);
                    }
                }
                if (o.Level != n.Level || o.Bullet != n.Bullet)
                {
                    // 缩进与画布排版用同一组数值，PowerPoint 打开后的缩进与本软件里看到的一致。
                    pPr.SetAttribute("marL", TextMetrics.MarginLeftEmu(n.Level, n.Bullet).ToString(CultureInfo.InvariantCulture));
                    pPr.SetAttribute("indent", (n.Bullet ? -TextMetrics.BulletHangEmu : 0).ToString(CultureInfo.InvariantCulture));
                }
            }

            var colorChanged = !SameColor(o.Color, n.Color);
            var fontChanged = !string.Equals(o.Font ?? string.Empty, n.Font ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            if (o.Bold == n.Bold && o.Italic == n.Italic && o.Underline == n.Underline && o.SizePt == n.SizePt && !colorChanged
                && o.Strike == n.Strike && !fontChanged) return;

            var targets = new List<XmlElement>();
            foreach (var run in Dom.Children(pEl, "r", A))
            {
                var rPr = Dom.Child(run, "rPr", A);
                if (rPr == null)
                {
                    rPr = Dom.Create(run, "a", "rPr", A);
                    Dom.InsertFirst(run, rPr);
                }
                targets.Add(rPr);
            }
            var end = Dom.Child(pEl, "endParaRPr", A);
            if (end == null && targets.Count == 0)
            {
                end = Dom.Create(pEl, "a", "endParaRPr", A);
                pEl.AppendChild(end);
            }
            if (end != null) targets.Add(end);

            foreach (var rPr in targets)
            {
                if (o.Bold != n.Bold) rPr.SetAttribute("b", n.Bold ? "1" : "0");
                if (o.Italic != n.Italic) rPr.SetAttribute("i", n.Italic ? "1" : "0");
                if (o.Underline != n.Underline) rPr.SetAttribute("u", n.Underline ? "sng" : "none");
                if (o.Strike != n.Strike) rPr.SetAttribute("strike", n.Strike ? "sngStrike" : "noStrike");
                if (fontChanged) SetRunFont(rPr, n.Font);
                if (o.SizePt != n.SizePt)
                    rPr.SetAttribute("sz", (n.SizePt > 0 ? (int)Math.Round(n.SizePt * 100) : defaultSizeHundredths).ToString(CultureInfo.InvariantCulture));
                if (colorChanged)
                {
                    Dom.RemoveChildren(rPr, FillNames);
                    if (!string.IsNullOrEmpty(n.Color)) Dom.InsertBeforeAny(rPr, SolidFill(rPr, n.Color), AfterRunFill);
                }
            }
        }

        // ------------------------------------------------------------------ 切换效果

        /// <summary>换掉本页的切换效果：原有的 p:transition（含 mc:AlternateContent 包着的扩展效果）整体让位于新值。</summary>
        private static void PatchTransition(XmlElement root, string transition)
        {
            foreach (var el in Dom.Elements(root))
            {
                var isTransition = el.LocalName == "transition" && el.NamespaceURI == P;
                var isWrapped = el.LocalName == "AlternateContent" && el.GetElementsByTagName("transition", P).Count > 0;
                if (isTransition || isWrapped) root.RemoveChild(el);
            }
            var inner = SlidePartWriter.TransitionElement(transition);
            if (inner == null) return;
            var created = Dom.Import(root.OwnerDocument, "<p:transition spd=\"med\">" + inner + "</p:transition>")[0];
            // p:sld 的次序：cSld → clrMapOvr → transition → timing → extLst。
            Dom.InsertBeforeAny(root, created, "timing", "extLst");
        }
    }
}
