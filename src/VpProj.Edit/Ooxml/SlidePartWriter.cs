using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 幻灯片部件的 OOXML 写出。只输出编辑模块负责的部件：幻灯片（p:sld）、单母版、四类版式、主题。
    /// 属于文件读写模块职责的部分（presentation.xml / rels / [Content_Types].xml / ZIP 封装）不在此处生成，
    /// 一律经 <see cref="VpProj.Edit.IPresentationStore"/> 交由其落盘。
    /// </summary>
    internal static class SlidePartWriter
    {
        public const string MainNs = "http://schemas.openxmlformats.org/presentationml/2006/main";
        public const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        public const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        public const string PictureNs = "http://schemas.openxmlformats.org/drawingml/2006/picture";

        public const string SlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
        public const string MasterContentType = "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml";
        public const string LayoutContentType = "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";
        public const string ThemeContentType = "application/vnd.openxmlformats-officedocument.theme+xml";

        /// <summary>
        /// 本期预置版式数（标题幻灯片 / 标题和内容 / 仅标题 / 空白）。
        /// 母版的 sldLayoutIdLst 与母版关系部件里的版式关系都按这个数生成，两处必须同源。
        /// </summary>
        public const int LayoutCount = 4;

        /// <summary>schema 顺序要求 p:sp/p:pic 内 cNvPr/@id 唯一且 ≥1；保存期统一从 2 开始分配。</summary>
        public static byte[] WriteSlide(Model.Slide slide, Model.Theme theme = null, Func<string, string> relIdFor = null)
        {
            if (relIdFor == null)
            {
                var ids = MediaRelIds(slide);
                relIdFor = name => ids.TryGetValue(name ?? string.Empty, out var id) ? id : "rId10";
            }
            var sb = new StringBuilder(2048);
            DataEscaper.WriteRoot(sb, "p:sld", "a", DrawingNs, "r", RelNs, "p", MainNs);
            // 隐藏页：根元素上的 show="0"。
            if (slide.Hidden)
            {
                var head = sb.ToString();
                var at = head.LastIndexOf('>');
                if (at > 0) { sb.Clear(); sb.Append(head, 0, at).Append(" show=\"0\"").Append(head, at, head.Length - at); }
            }
            sb.Append("<p:cSld>");
            sb.Append(BackgroundXml(slide.OwnBackground, relIdFor));
            sb.Append("<p:spTree>").Append(SpTreePreamble);
            long nextId = 2;
            foreach (var obj in slide.Objects) WriteObject(sb, obj, ref nextId, theme, relIdFor);
            sb.Append("</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>");
            // sld 子元素 schema 顺序：cSld → clrMapOvr → transition → timing。
            // 切换效果按页内存的值逐个写实（ECMA-376 Part 1 §19.3：p:transition 内含一个效果元素）。
            // 不认识的取值不落盘（也不改写成别的效果）；打开的文件里原有的未知效果由“原 XML 补丁”路径原样保留。
            var transition = TransitionElement(slide.Transition);
            if (transition != null)
                sb.Append("<p:transition spd=\"med\">").Append(transition).Append("</p:transition>");
            sb.Append("</p:sld>");
            return Utf8(sb);
        }

        /// <summary>
        /// 备注页部件（p:notes）。按 ECMA-376 Part 1 §19.3 的最小合法结构输出：
        /// 一个备注页含“幻灯片图像占位符”与“正文占位符（type=body）”，备注全文写在正文占位符内，
        /// 每行一个段落，与 PowerPoint 的备注页读写口径一致。
        /// </summary>
        public static byte[] WriteNotes(string notes)
        {
            var sb = new StringBuilder(1024);
            DataEscaper.WriteRoot(sb, "p:notes", "a", DrawingNs, "r", RelNs, "p", MainNs);
            sb.Append("<p:cSld><p:spTree>").Append(SpTreePreamble);
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"幻灯片图像占位符 1\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr>")
                .Append("<p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr>")
                .Append("<p:spPr/></p:sp>");
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"备注占位符 2\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr>")
                .Append("<p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>")
                .Append("<p:spPr><a:xfrm><a:off x=\"685800\" y=\"4343400\"/><a:ext cx=\"5486400\" cy=\"4114800\"/></a:xfrm>")
                .Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>")
                .Append("<p:txBody><a:bodyPr/><a:lstStyle/>");
            var lines = string.IsNullOrEmpty(notes) ? new[] { string.Empty } : notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (var line in lines) sb.Append("<a:p><a:r><a:rPr lang=\"zh-CN\" dirty=\"0\"/><a:t>")
                .Append(DataEscaper.Text(line)).Append("</a:t></a:r></a:p>");
            sb.Append("</p:txBody></p:sp>");
            sb.Append("</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>");
            return Utf8(sb);
        }

        /// <summary>备注页母版部件（p:notesMaster）：备注页与讲者视图共用，内容只是一组占位符。</summary>
        public static byte[] WriteNotesMaster()
        {
            var sb = new StringBuilder(1024);
            DataEscaper.WriteRoot(sb, "p:notesMaster", "a", DrawingNs, "r", RelNs, "p", MainNs);
            sb.Append("<p:cSld><p:spTree>").Append(SpTreePreamble);
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"幻灯片图像占位符 1\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr>")
                .Append("<p:nvPr><p:ph type=\"sldImg\" idx=\"1\" sz=\"quarter\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>");
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"备注占位符 2\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr>")
                .Append("<p:nvPr><p:ph type=\"body\" sz=\"quarter\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>");
            sb.Append("</p:spTree></p:cSld>");
            sb.Append("<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\"")
                .Append(" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\"")
                .Append(" hlink=\"hlink\" folHlink=\"folHlink\"/>");
            sb.Append("</p:notesMaster>");
            return Utf8(sb);
        }

        internal static void WriteObject(StringBuilder sb, Model.SlideObject obj, ref long nextId, Model.Theme theme = null, Func<string, string> relIdFor = null)
        {
            var bounds = obj.Bounds;
            if (obj.Kind == Model.SlideObjectKind.Table && obj.Table != null)
            {
                var tid = nextId++;
                sb.Append("<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"").Append(tid).Append("\" name=\"表格 ").Append(tid)
                    .Append("\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x=\"")
                    .Append(bounds.X).Append("\" y=\"").Append(bounds.Y).Append("\"/><a:ext cx=\"").Append(bounds.Cx).Append("\" cy=\"").Append(bounds.Cy)
                    .Append("\"/></p:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl>");
                WriteTableProperties(sb, obj.Table);
                WriteTableGridAndRows(sb, obj, theme);
                sb.Append("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>");
                return;
            }
            if (obj.Kind == Model.SlideObjectKind.Picture)
            {
                var id = nextId++;
                sb.Append("<p:pic><p:nvPicPr><p:cNvPr id=\"").Append(id).Append("\" name=\"图片 ")
                    .Append(id).Append("\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr>")
                    .Append("<p:nvPr/></p:nvPicPr><p:blipFill>")
                    .Append("<a:blip r:embed=\"").Append(relIdFor != null ? relIdFor(obj.MediaPartName) : MediaRelId(obj.MediaPartName)).Append("\"/>")
                    .Append("<a:stretch><a:fillRect/></a:stretch></p:blipFill>");
                // CT_ShapeProperties 次序：xfrm → prstGeom → ln。
                sb.Append("<p:spPr>");
                WriteXfrm(sb, obj.Bounds, false, false, obj.RotationDeg);
                sb.Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>");
                if (!string.IsNullOrEmpty(obj.LineColor))
                    sb.Append("<a:ln w=\"").Append(obj.LineWidthEmu).Append("\"><a:solidFill><a:srgbClr val=\"")
                        .Append(obj.LineColor).Append("\"/></a:solidFill></a:ln>");
                sb.Append("</p:spPr>");
                sb.Append("</p:pic>");
                return;
            }

            var sid = nextId++;
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"").Append(sid).Append("\" name=\"")
                .Append(obj.Kind == Model.SlideObjectKind.Placeholder ? "占位符 " : obj.Kind == Model.SlideObjectKind.TextBox ? "文本框 " : "形状 ")
                .Append(sid).Append(obj.Kind == Model.SlideObjectKind.TextBox ? "\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr>" : "\"/><p:cNvSpPr/><p:nvPr>");
            if (obj.Kind == Model.SlideObjectKind.Placeholder && obj.Placeholder != Model.PlaceholderCapability.None)
                sb.Append("<p:ph type=\"").Append(PlaceholderTypeName(obj.Placeholder)).Append("\"/>");
            sb.Append("</p:nvPr></p:nvSpPr>");
            WriteShapeProperties(sb, obj, withFill: true);
            // 文本框按宽度换行；形状内文字垂直居中（与界面渲染一致，也是 PowerPoint 的默认值）。
            sb.Append(obj.Kind == Model.SlideObjectKind.TextBox ? "<p:txBody><a:bodyPr wrap=\"square\" rtlCol=\"0\"/><a:lstStyle/>"
                : obj.Kind == Model.SlideObjectKind.Shape ? "<p:txBody><a:bodyPr rtlCol=\"0\" anchor=\"ctr\"/><a:lstStyle/>"
                : "<p:txBody><a:bodyPr/><a:lstStyle/>");
            // 空文本块不写空 a:t（提示语只存在于界面层）；无段落时写空段落 a:p。
            foreach (var p in obj.Paragraphs) WriteParagraph(sb, p, obj, theme);
            if (obj.Paragraphs.Count == 0) sb.Append("<a:p/>");
            sb.Append("</p:txBody>");
            sb.Append("</p:sp>");
        }

        /// <summary>
        /// 段落字号（百分点）：与界面层渲染同一张字号表。
        /// 应用里画出来的字号必须与 PowerPoint 打开后的字号一致——
        /// 占位符若不显式给出字号，PowerPoint 会按母版继承，母版标题样式是 44pt，
        /// 结果副标题与正文在 PowerPoint 里都成了 44pt（实测），与应用内 32/28pt 不符。
        /// </summary>
        private static int ParagraphSizeHundredthPt(Model.SlideObject obj, Model.TextParagraph p, Model.Theme theme)
        {
            var t = theme ?? DefaultTheme;
            return (int)Math.Round(t.DefaultPoints(obj.Kind, obj.Placeholder, p.Level) * 100);
        }

        private static readonly Model.Theme DefaultTheme = new Model.Theme();

        /// <summary>对象用哪一套主题字体：占位符与标题用主字体，其余用次字体。</summary>
        private static string FontFor(Model.SlideObject obj, Model.Theme theme)
        {
            if (theme == null) return null;
            var major = obj.Kind == Model.SlideObjectKind.Placeholder && obj.Placeholder == Model.PlaceholderCapability.Title;
            return major ? theme.MajorFont : theme.MinorFont;
        }

        private static void WriteShapeProperties(StringBuilder sb, Model.SlideObject obj, bool withFill)
        {
            // CT_ShapeProperties 次序：xfrm → prstGeom → fill → ln（ECMA-376 Part 1 §20.1.2.2.35）。
            // 次序颠倒的包 PowerPoint 能“打开并修复”，但第三方校验器直接报错，且部分工具会丢格式。
            sb.Append("<p:spPr>");
            WriteXfrm(sb, obj.Bounds, obj.FlipH, obj.FlipV, obj.RotationDeg);
            // 读入时记下的预设形状名（三角形、圆角矩形……）原样写回：复制粘贴出来的副本保存后仍是那个形状。
            var prst = obj.Geometry == Model.ShapeGeometry.Rectangle && IsPresetName(obj.PresetShape) ? obj.PresetShape : PrstGeometry(obj.Geometry);
            if (obj.Geometry == Model.ShapeGeometry.Rectangle && obj.CustomOutline != null) CustomGeometry.Write(sb, obj.CustomOutline);
            else sb.Append("<a:prstGeom prst=\"").Append(prst).Append("\"><a:avLst/></a:prstGeom>");
            if (withFill)
            {
                var isLine = obj.Geometry == Model.ShapeGeometry.Line || obj.Geometry == Model.ShapeGeometry.Arrow;
                if (!string.IsNullOrEmpty(obj.FillColor) && !isLine)
                    sb.Append("<a:solidFill><a:srgbClr val=\"").Append(obj.FillColor).Append("\"/></a:solidFill>");
                else if (obj.Kind == Model.SlideObjectKind.Shape && !isLine)
                    sb.Append("<a:noFill/>");
                if (!string.IsNullOrEmpty(obj.LineColor))
                {
                    sb.Append("<a:ln w=\"").Append(obj.LineWidthEmu).Append("\"><a:solidFill><a:srgbClr val=\"")
                        .Append(obj.LineColor).Append("\"/></a:solidFill>");
                    // 箭头 = 直线 + 末端三角箭头（与 PowerPoint “线条 › 箭头”同一写法）。
                    if (obj.Geometry == Model.ShapeGeometry.Arrow) sb.Append("<a:tailEnd type=\"triangle\"/>");
                    sb.Append("</a:ln>");
                }
                else if (obj.Kind == Model.SlideObjectKind.Shape)
                    sb.Append("<a:ln><a:noFill/></a:ln>");
            }
            sb.Append("</p:spPr>");
        }

        /// <summary>
        /// 形状树固定前导：p:spTree 必须先有 nvGrpSpPr 与 grpSpPr，再放形状（ECMA-376 Part 1 §19.3.1.20，schema 次序要求）。
        /// 缺这两个元素时 PowerPoint 会以“修复”方式打开，第三方校验器报 spTree 内容不完整。
        /// </summary>
        private const string SpTreePreamble =
            "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
            "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/>"
            + "<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";

        /// <summary>预设形状名只由字母和数字组成（如 roundRect、star5）；别的一律不写进文件。</summary>
        private static bool IsPresetName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 40) return false;
            foreach (var ch in name)
                if (!(ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9')) return false;
            return true;
        }

        /// <summary>PowerPoint 内置表格样式“中度样式 2 - 强调 1”的标识：新建表格的默认样式。</summary>
        internal const string DefaultTableStyleId = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";

        public const string TableStylesPart = "/ppt/tableStyles.xml";
        public const string TableStylesContentType = "application/vnd.openxmlformats-officedocument.presentationml.tableStyles+xml";
        public const string TableStylesRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tableStyles";

        /// <summary>
        /// “中度样式 2 - 强调 1”的完整定义。PowerPoint 认得这个内置编号，但别的软件只看包里的 tableStyles.xml：
        /// 不把定义写进去，新建的表格在那些软件里就是没有边框也没有底色的空白。
        /// </summary>
        internal static string DefaultTableStyleXml()
        {
            const string white = "<a:schemeClr val=\"lt1\"/>";
            const string accent = "<a:schemeClr val=\"accent1\"/>";
            string Line(string name, int w) => "<a:" + name + "><a:ln w=\"" + w + "\" cmpd=\"sng\"><a:solidFill>" + white + "</a:solidFill></a:ln></a:" + name + ">";
            string Tint(int t) => "<a:fill><a:solidFill><a:schemeClr val=\"accent1\"><a:tint val=\"" + t + "\"/></a:schemeClr></a:solidFill></a:fill>";
            string Strong(string name, string border) =>
                "<a:" + name + "><a:tcTxStyle b=\"on\"><a:fontRef idx=\"minor\"><a:prstClr val=\"black\"/></a:fontRef>" + white + "</a:tcTxStyle>"
                + "<a:tcStyle><a:tcBdr>" + border + "</a:tcBdr><a:fill><a:solidFill>" + accent + "</a:solidFill></a:fill></a:tcStyle></a:" + name + ">";
            var sb = new StringBuilder(2048);
            sb.Append("<a:tblStyle styleId=\"").Append(DefaultTableStyleId).Append("\" styleName=\"Medium Style 2 - Accent 1\">");
            sb.Append("<a:wholeTbl><a:tcTxStyle><a:fontRef idx=\"minor\"><a:prstClr val=\"black\"/></a:fontRef><a:schemeClr val=\"dk1\"/></a:tcTxStyle><a:tcStyle><a:tcBdr>")
              .Append(Line("left", 12700)).Append(Line("right", 12700)).Append(Line("top", 12700)).Append(Line("bottom", 12700))
              .Append(Line("insideH", 12700)).Append(Line("insideV", 12700)).Append("</a:tcBdr>").Append(Tint(20000)).Append("</a:tcStyle></a:wholeTbl>");
            sb.Append("<a:band1H><a:tcStyle><a:tcBdr/>").Append(Tint(40000)).Append("</a:tcStyle></a:band1H><a:band2H><a:tcStyle><a:tcBdr/></a:tcStyle></a:band2H>");
            sb.Append("<a:band1V><a:tcStyle><a:tcBdr/>").Append(Tint(40000)).Append("</a:tcStyle></a:band1V><a:band2V><a:tcStyle><a:tcBdr/></a:tcStyle></a:band2V>");
            sb.Append(Strong("lastCol", "")).Append(Strong("firstCol", ""));
            sb.Append(Strong("lastRow", Line("top", 38100))).Append(Strong("firstRow", Line("bottom", 38100)));
            sb.Append("</a:tblStyle>");
            return sb.ToString();
        }

        /// <summary>整个 tableStyles.xml 部件（只含默认样式）。</summary>
        public static byte[] WriteTableStyles() => Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><a:tblStyleLst xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" def=\""
            + DefaultTableStyleId + "\">" + DefaultTableStyleXml() + "</a:tblStyleLst>");

        /// <summary>文稿里有没有“对象级”的表格（新建或可编辑的表格）。</summary>
        public static bool HasTables(Model.SlideDeck deck)
        {
            foreach (var slide in deck.Slides)
                foreach (var obj in slide.Objects)
                    if (obj.Kind == Model.SlideObjectKind.Table) return true;
            return false;
        }

        internal static void WriteTableProperties(StringBuilder sb, Model.TableVisual table)
        {
            sb.Append("<a:tblPr");
            if (table.HeaderRow) sb.Append(" firstRow=\"1\"");
            if (table.BandedRows) sb.Append(" bandRow=\"1\"");
            sb.Append("><a:tableStyleId>").Append(DefaultTableStyleId).Append("</a:tableStyleId></a:tblPr>");
        }

        /// <summary>把一组尺寸按比例换算成“加起来正好等于 total”的整数（余数给最后一个）。</summary>
        internal static long[] ScaleTo(IReadOnlyList<long> values, long total)
        {
            var result = new long[values.Count];
            long sum = 0;
            foreach (var v in values) sum += Math.Max(0, v);
            long used = 0;
            for (var i = 0; i < values.Count; i++)
            {
                var v = i == values.Count - 1 ? total - used
                    : sum <= 0 ? total / values.Count : (long)Math.Round((double)total * Math.Max(0, values[i]) / sum);
                result[i] = Math.Max(1, v);
                used += result[i];
            }
            return result;
        }

        /// <summary>表格的列定义与各行：列宽、行高按对象框换算；单元格文字按文本框的默认字号写。</summary>
        internal static void WriteTableGridAndRows(StringBuilder sb, Model.SlideObject obj, Model.Theme theme)
        {
            var table = obj.Table;
            var widths = ScaleTo(table.ColumnWidths, obj.Bounds.Cx);
            var rowHeights = new List<long>(table.Rows.Count);
            foreach (var row in table.Rows) rowHeights.Add(row.Height);
            var heights = ScaleTo(rowHeights, obj.Bounds.Cy);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.Append("<a:tblGrid>");
            foreach (var w in widths) sb.Append("<a:gridCol w=\"").Append(w.ToString(inv)).Append("\"/>");
            sb.Append("</a:tblGrid>");
            var asText = new Model.SlideObject(Guid.Empty, Model.SlideObjectKind.TextBox);
            for (var r = 0; r < table.Rows.Count; r++)
            {
                sb.Append("<a:tr h=\"").Append(heights[r].ToString(inv)).Append("\">");
                var spanLeft = 0;   // 当前格还处在左边某个跨列单元格的范围里
                foreach (var cell in table.Rows[r].Cells)
                {
                    sb.Append("<a:tc");
                    if (cell.GridSpan > 1) sb.Append(" gridSpan=\"").Append(cell.GridSpan).Append('"');
                    if (cell.RowSpan > 1) sb.Append(" rowSpan=\"").Append(cell.RowSpan).Append('"');
                    if (cell.Merged) sb.Append(spanLeft > 0 ? " hMerge=\"1\"" : " vMerge=\"1\"");
                    sb.Append("><a:txBody><a:bodyPr/><a:lstStyle/>");
                    if (cell.Paragraphs.Count == 0) sb.Append("<a:p><a:endParaRPr lang=\"zh-CN\"/></a:p>");
                    else foreach (var p in cell.Paragraphs) WriteParagraph(sb, p, asText, theme);
                    sb.Append("</a:txBody><a:tcPr>");
                    if (!string.IsNullOrEmpty(cell.FillColor)) sb.Append("<a:solidFill><a:srgbClr val=\"").Append(cell.FillColor).Append("\"/></a:solidFill>");
                    sb.Append("</a:tcPr></a:tc>");
                    if (spanLeft > 0) spanLeft--;
                    if (!cell.Merged && cell.GridSpan > 1) spanLeft = cell.GridSpan - 1;
                }
                sb.Append("</a:tr>");
            }
        }

        private static void WriteXfrm(StringBuilder sb, Model.SlideRect r, bool flipH = false, bool flipV = false, double rotationDeg = 0)
        {
            sb.Append("<a:xfrm");
            var rot = (long)Math.Round(rotationDeg * 60000);
            if (rot != 0) sb.Append(" rot=\"").Append(rot.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('"');
            if (flipH) sb.Append(" flipH=\"1\"");
            if (flipV) sb.Append(" flipV=\"1\"");
            sb.Append("><a:off x=\"").Append(r.X).Append("\" y=\"").Append(r.Y)
                .Append("\"/><a:ext cx=\"").Append(r.Cx).Append("\" cy=\"").Append(r.Cy).Append("\"/></a:xfrm>");
        }

        internal static void WriteParagraph(StringBuilder sb, Model.TextParagraph p, Model.SlideObject obj = null, Model.Theme theme = null)
        {
            sb.Append("<a:p>");
            // 一级段落省略 lvl（默认 0），二级及以下显式 1—4（对应对外 2—5 级）。
            // 对齐写在段落属性上（a:pPr@algn：ctr / r；左对齐为默认值，省略）。
            var align = p.Alignment == Model.ParagraphAlignment.Center ? "ctr"
                : p.Alignment == Model.ParagraphAlignment.Right ? "r" : null;
            if (p.Level > 1 || p.Bullet || align != null || obj != null || p.LineSpacing > 0)
            {
                // 缩进显式写在段落上（不依赖母版继承）：每级缩进 0.5 英寸；带项目符号的段落再加 0.375 英寸悬挂缩进，
                // 画布上的排版用同一组数值（Model.TextMetrics），PowerPoint 打开后的缩进与本软件里看到的一致。
                var marL = Model.TextMetrics.MarginLeftEmu(p.Level, p.Bullet);
                sb.Append("<a:pPr");
                if (obj != null) sb.Append(" marL=\"").Append(marL).Append("\" indent=\"").Append(p.Bullet ? -Model.TextMetrics.BulletHangEmu : 0).Append('"');
                if (p.Level > 1) sb.Append(" lvl=\"").Append(p.Level - 1).Append('"');
                if (align != null) sb.Append(" algn=\"").Append(align).Append('"');
                sb.Append('>');
                // 行距排在段落属性的最前面（CT_TextParagraphProperties 的元素次序）。
                if (p.LineSpacing > 0)
                    sb.Append("<a:lnSpc><a:spcPct val=\"").Append((int)Math.Round(p.LineSpacing * 100000)).Append("\"/></a:lnSpc>");
                if (p.Bullet) sb.Append("<a:buFont typeface=\"Arial\"/><a:buChar char=\"&#8226;\"/>");
                else if (obj != null) sb.Append("<a:buNone/>");
                sb.Append("</a:pPr>");
            }
            // 字号与字体显式写在 run 上：不让 PowerPoint 自行按母版继承，
            // 否则“应用里看到的字号/字体”与“PowerPoint 打开后的字号/字体”不一致。
            // 用户在本软件里给段落单独设了字号时以该字号为准。
            var size = obj == null ? 0 : (p.SizePt > 0 ? (int)Math.Round(p.SizePt * 100) : ParagraphSizeHundredthPt(obj, p, theme));
            var font = obj == null ? null : FontFor(obj, theme);
            // 空段落（空行）：不写文字 run，只用 endParaRPr 记下字号，重新打开后空行仍在。
            if (string.IsNullOrEmpty(p.Text))
            {
                sb.Append("<a:endParaRPr lang=\"zh-CN\" dirty=\"0\"");
                if (size > 0) sb.Append(" sz=\"").Append(size).Append('"');
                sb.Append("/></a:p>");
                return;
            }
            // 段内各段文字各写一个 a:r；整段一种格式时就是一个。段内换行写成 a:br。
            var text = p.Text;
            var formats = Model.TextRuns.Resolve(p);
            var defaultSize = obj == null ? 0 : ParagraphSizeHundredthPt(obj, new Model.TextParagraph(string.Empty, p.Level, p.Bullet), theme);
            var from = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                var atBreak = i < text.Length && text[i] == '\n';
                if (i < text.Length && !atBreak && (i == from || formats[i].Equals(formats[from]))) continue;
                if (i > from) WriteRun(sb, text.Substring(from, i - from), formats[from], defaultSize, font);
                if (atBreak) { sb.Append("<a:br/>"); from = i + 1; }
                else from = i;
            }
            sb.Append("</a:p>");
        }

        /// <summary>一个文字段。defaultSize 是没给字号时用的默认字号（百分之一磅，0 表示不写）；themeFont 是没指定字体时写的主题字体。</summary>
        private static void WriteRun(StringBuilder sb, string text, Model.CharFormat f, int defaultSize, string themeFont)
        {
            var size = f.SizePt > 0 ? (int)Math.Round(f.SizePt * 100) : defaultSize;
            var font = !string.IsNullOrEmpty(f.Font) ? f.Font : themeFont;
            sb.Append("<a:r><a:rPr lang=\"zh-CN\" dirty=\"0\"");
            if (f.Bold) sb.Append(" b=\"1\"");
            if (f.Italic) sb.Append(" i=\"1\"");
            if (f.Underline) sb.Append(" u=\"sng\"");
            if (f.Strike) sb.Append(" strike=\"sngStrike\"");
            if (size > 0) sb.Append(" sz=\"").Append(size).Append('"');
            sb.Append('>');
            if (!string.IsNullOrEmpty(f.Color))
                sb.Append("<a:solidFill><a:srgbClr val=\"").Append(f.Color.ToUpperInvariant()).Append("\"/></a:solidFill>");
            if (!string.IsNullOrEmpty(font))
                sb.Append("<a:latin typeface=\"").Append(DataEscaper.Attribute(font)).Append("\"/>")
                  .Append("<a:ea typeface=\"").Append(DataEscaper.Attribute(font)).Append("\"/>");
            sb.Append("</a:rPr><a:t>").Append(DataEscaper.Text(text)).Append("</a:t></a:r>");
        }

        public static string PlaceholderTypeName(Model.PlaceholderCapability cap) => cap switch
        {
            Model.PlaceholderCapability.Title => "title",
            Model.PlaceholderCapability.SubTitle => "subTitle",
            Model.PlaceholderCapability.Body => "body",
            _ => "title",
        };

        public static string PrstGeometry(Model.ShapeGeometry? geometry) => geometry switch
        {
            Model.ShapeGeometry.Ellipse => "ellipse",
            Model.ShapeGeometry.Line => "line",
            Model.ShapeGeometry.Arrow => "line",
            _ => "rect",
        };

        /// <summary>图片关系的稳定 rId：同一媒体部件在所有页上取同一个 id，便于跨页复用图片关系。</summary>
        internal static string MediaRelId(string mediaPartName)
        {
            if (string.IsNullOrEmpty(mediaPartName)) return "rId1";
            var digits = 0;
            foreach (var ch in mediaPartName)
                if (ch >= '0' && ch <= '9') digits = digits * 10 + (ch - '0');
            return "rId1" + digits.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 一页内“媒体部件 → 关系 Id”的分配：按图片首次出现的次序取 rId10、rId11……
        /// 同一张图在同一页出现多次时共用一个关系（关系部件里 Id 不重复），不同的图一定是不同的 Id。
        /// 页 XML 与页关系部件都从这里取，二者必然一致。
        /// </summary>
        /// <summary>页自己的背景（p:bg）：图片优先，其次纯色；没有背景时返回空串。p:bg 是 p:cSld 的第一个子元素。</summary>
        internal static string BackgroundXml(Model.SlideBackdrop background, Func<string, string> relIdFor)
        {
            if (background == null) return string.Empty;
            if (!string.IsNullOrEmpty(background.MediaPartName) && relIdFor != null)
                return "<p:bg><p:bgPr><a:blipFill dpi=\"0\" rotWithShape=\"1\"><a:blip r:embed=\"" + DataEscaper.Attribute(relIdFor(background.MediaPartName))
                    + "\"/><a:srcRect/><a:stretch><a:fillRect/></a:stretch></a:blipFill><a:effectLst/></p:bgPr></p:bg>";
            if (IsHexColor(background.Color))
                return "<p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"" + background.Color.ToUpperInvariant() + "\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>";
            return string.Empty;
        }

        private static bool IsHexColor(string value)
        {
            if (value == null || value.Length != 6) return false;
            foreach (var ch in value)
                if (!(ch >= '0' && ch <= '9' || ch >= 'a' && ch <= 'f' || ch >= 'A' && ch <= 'F')) return false;
            return true;
        }

        internal static Dictionary<string, string> MediaRelIds(Model.Slide slide)
        {
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var bg = slide.OwnBackground?.MediaPartName;
            if (!string.IsNullOrEmpty(bg)) ids[bg] = "rId" + (10 + ids.Count).ToString(CultureInfo.InvariantCulture);
            foreach (var obj in slide.Objects)
            {
                if (obj.Kind != Model.SlideObjectKind.Picture || string.IsNullOrEmpty(obj.MediaPartName)) continue;
                if (!ids.ContainsKey(obj.MediaPartName)) ids[obj.MediaPartName] = "rId" + (10 + ids.Count).ToString(CultureInfo.InvariantCulture);
            }
            return ids;
        }

        /// <summary>去掉 XML 1.0 不允许的控制字符（不做转义，供 DOM 赋值用）。</summary>
        internal static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
                if (ch >= 0x20 || ch == '\t' || ch == '\n' || ch == '\r') sb.Append(ch);
            return sb.ToString();
        }

        /// <summary>图片扩展名 → 内容类型（[Content_Types].xml 的 Default 条目）；不认识的扩展名返回 null。</summary>
        internal static string ImageContentType(string extension)
        {
            switch ((extension ?? string.Empty).TrimStart('.').ToLowerInvariant())
            {
                case "png": return "image/png";
                case "jpg": case "jpeg": case "jpe": return "image/jpeg";
                case "gif": return "image/gif";
                case "bmp": return "image/bmp";
                case "svg": return "image/svg+xml";
                case "emf": return "image/x-emf";
                case "wmf": return "image/x-wmf";
                case "tif": case "tiff": return "image/tiff";
                default: return null;
            }
        }

        /// <summary>版式部件：按版式类型列出占位符（ECMA-376 标准枚举），供占位符对账与 UI 预览。</summary>
        public static byte[] WriteLayout(Model.SlideLayoutKind kind, string masterPartName)
        {
            var sb = new StringBuilder(768);
            // type 是版式语义唯一键（title/obj/titleOnly/blank），必须出现在根元素上。
            sb.Append("<p:sldLayout");
            DataEscaper.WriteNamespaces(sb, DrawingNs, RelNs, MainNs);
            sb.Append(" type=\"").Append(LayoutTypeName(kind)).Append('"').Append('>');
            sb.Append("<p:cSld name=\"").Append(DataEscaper.Attribute(LayoutDisplayName(kind))).Append("\">");
            var phs = LayoutPlaceholders(kind);
            sb.Append("<p:spTree>").Append(SpTreePreamble);
            if (phs.Count > 0)
            {
                long id = 2;
                foreach (var ph in phs)
                {
                    sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"").Append(id++).Append("\" name=\"")
                        .Append(PlaceholderTypeName(ph)).Append(" 占位符\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr>")
                        .Append("<p:nvPr><p:ph type=\"").Append(PlaceholderTypeName(ph)).Append("\"/></p:nvPr></p:nvSpPr>");
                    sb.Append("<p:spPr>");
                    WriteXfrm(sb, LayoutBounds(kind, ph));
                    sb.Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>");
                    sb.Append("<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody></p:sp>");
                }
            }
            sb.Append("</p:spTree>");
            sb.Append("</p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            return Utf8(sb);
        }

        public static string LayoutTypeName(Model.SlideLayoutKind kind) => kind switch
        {
            Model.SlideLayoutKind.TitleLayout => "title",
            Model.SlideLayoutKind.TitleAndContent => "obj",
            Model.SlideLayoutKind.TitleOnly => "titleOnly",
            _ => "blank",
        };

        public static string LayoutDisplayName(Model.SlideLayoutKind kind) => kind switch
        {
            Model.SlideLayoutKind.TitleLayout => "标题幻灯片",
            Model.SlideLayoutKind.TitleAndContent => "标题和内容",
            Model.SlideLayoutKind.TitleOnly => "仅标题",
            _ => "空白",
        };

        public static IReadOnlyList<Model.PlaceholderCapability> LayoutPlaceholders(Model.SlideLayoutKind kind) => kind switch
        {
            Model.SlideLayoutKind.TitleLayout => new[] { Model.PlaceholderCapability.Title, Model.PlaceholderCapability.SubTitle },
            Model.SlideLayoutKind.TitleAndContent => new[] { Model.PlaceholderCapability.Title, Model.PlaceholderCapability.Body },
            Model.SlideLayoutKind.TitleOnly => new[] { Model.PlaceholderCapability.Title },
            _ => Array.Empty<Model.PlaceholderCapability>(),
        };

        private static Model.SlideRect LayoutBounds(Model.SlideLayoutKind kind, Model.PlaceholderCapability ph) => ph switch
        {
            Model.PlaceholderCapability.SubTitle => new Model.SlideRect(1524000, 3429000, 9144000, 1655762),
            Model.PlaceholderCapability.Title => kind == Model.SlideLayoutKind.TitleLayout
                ? new Model.SlideRect(1524000, 1739900, 9144000, 1470025)
                : new Model.SlideRect(838200, 365125, 10515600, 1325563),
            _ => new Model.SlideRect(838200, 1825625, 10515600, 4351338),
        };

        /// <summary>母版：定义 clrMap 与 txStyles（标题/正文样式字号按 1—5 级），主题色修改须同步到此。</summary>
        public static byte[] WriteMaster(Model.Theme theme, string themePartName)
        {
            var sb = new StringBuilder(2048);
            DataEscaper.WriteRoot(sb, "p:sldMaster", "a", DrawingNs, "r", RelNs, "p", MainNs);
            theme ??= DefaultTheme;
            // 背景引用配色映射的 bg1：母版改了配色映射（浅色 / 深色），PowerPoint 里背景与文字一起跟着变。
            sb.Append("<p:cSld name=\"VP Proj 母版\"><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>").Append(SpTreePreamble);
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"标题占位符 1\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr>")
                .Append("<p:spPr><a:xfrm><a:off x=\"838200\" y=\"365125\"/><a:ext cx=\"10515600\" cy=\"1325563\"/></a:xfrm>")
                .Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>")
                .Append("<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody></p:sp>");
            sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"正文占位符 2\"/>")
                .Append("<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>")
                .Append("<p:spPr><a:xfrm><a:off x=\"838200\" y=\"1825625\"/><a:ext cx=\"10515600\" cy=\"4351338\"/></a:xfrm>")
                .Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>")
                .Append("<p:txBody><a:bodyPr/><a:lstStyle/><a:p/></p:txBody></p:sp>");
            sb.Append("</p:spTree></p:cSld>");
            sb.Append(theme.DarkBackground
                    ? "<p:clrMap bg1=\"dk1\" tx1=\"lt1\" bg2=\"dk2\" tx2=\"lt2\" accent1=\"accent1\" accent2=\"accent2\""
                    : "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\"")
                .Append(" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\"")
                .Append(" hlink=\"hlink\" folHlink=\"folHlink\"/>");
            // 母版必须把它的全部版式登记进 sldLayoutIdLst（ECMA-376 Part 1 §19.3.1.36），
            // 且每个 r:id 与母版关系部件里的版式关系一一对应。此前只登记了 rId1，
            // 关系部件里却建了四条版式关系，页面引用版式 2—4 时 PowerPoint 直接拒绝打开整份文件
            // （实测：补齐四项后 PowerPoint 2021 正常打开 4 页；只留一项则报“无法打开”）。
            sb.Append("<p:sldLayoutIdLst>");
            for (var i = 0; i < LayoutCount; i++)
            {
                sb.Append("<p:sldLayoutId id=\"").Append(2147483649L + i).Append("\" r:id=\"rId").Append(i + 1).Append("\"/>");
            }
            sb.Append("</p:sldLayoutIdLst>");
            // p:titleStyle / p:bodyStyle 的类型本身就是 a:lstStyle：级别样式是它们的直接子元素，逐级给出 lvl1—lvl9。
            sb.Append("<p:txStyles><p:titleStyle>");
            var title = (int)Math.Round(theme.MasterTitleSizePt * 100);
            for (var i = 0; i < 9; i++) sb.Append(LevelStyle(Math.Max(800, title - Math.Min(i, 3) * 400), i));
            sb.Append("</p:titleStyle><p:bodyStyle>");
            for (var i = 0; i < 9; i++) sb.Append(LevelStyle((int)Math.Round(theme.BodyLevelPoints(i + 1) * 100), i));
            sb.Append("</p:bodyStyle></p:txStyles></p:sldMaster>");
            return Utf8(sb);
        }

        private static string LevelStyle(int sizeHundredthPt, int indentLevel) =>
            "<a:lvl" + (indentLevel + 1) + "pPr marL=\"342900\" indent=\"-342900\"><a:defRPr sz=\"" + sizeHundredthPt
            + "\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill></a:defRPr></a:lvl"
            + (indentLevel + 1) + "pPr>";

        /// <summary>主题部件：clrScheme 取编辑模块的主题状态，fontScheme 取主/次字体。</summary>
        public static byte[] WriteTheme(Model.Theme theme)
        {
            var sb = new StringBuilder(2048);
            sb.Append("<a:theme xmlns:a=\"").Append(DrawingNs).Append("\" name=\"VP Proj\">");
            sb.Append("<a:themeElements><a:clrScheme name=\"VP Proj\">");
            sb.Append("<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1>");
            sb.Append("<a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>");
            sb.Append("<a:dk2><a:srgbClr val=\"").Append(theme.Dk2).Append("\"/></a:dk2>");
            sb.Append("<a:lt2><a:srgbClr val=\"").Append(theme.Lt2).Append("\"/></a:lt2>");
            sb.Append("<a:accent1><a:srgbClr val=\"").Append(theme.Accent1).Append("\"/></a:accent1>");
            sb.Append("<a:accent2><a:srgbClr val=\"").Append(theme.Accent2).Append("\"/></a:accent2>");
            sb.Append("<a:accent3><a:srgbClr val=\"").Append(theme.Accent3).Append("\"/></a:accent3>");
            sb.Append("<a:accent4><a:srgbClr val=\"2563EB\"/></a:accent4>");
            sb.Append("<a:accent5><a:srgbClr val=\"16A34A\"/></a:accent5>");
            sb.Append("<a:accent6><a:srgbClr val=\"F59E0B\"/></a:accent6>");
            sb.Append("<a:hlink><a:srgbClr val=\"").Append(theme.Hlink).Append("\"/></a:hlink>");
            sb.Append("<a:folHlink><a:srgbClr val=\"6F3F95\"/></a:folHlink>");
            sb.Append("</a:clrScheme>");
            sb.Append("<a:fontScheme name=\"VP Proj\"><a:majorFont><a:latin typeface=\"").Append(theme.MajorFont)
                .Append("\"/><a:ea typeface=\"").Append(theme.MajorFont).Append("\"/><a:cs typeface=\"\"/></a:majorFont>");
            sb.Append("<a:minorFont><a:latin typeface=\"").Append(theme.MinorFont)
                .Append("\"/><a:ea typeface=\"").Append(theme.MinorFont).Append("\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>");
            sb.Append("<a:fmtScheme name=\"VP Proj\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>")
                .Append("<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:fillStyleLst>")
                .Append("<a:lnStyleLst><a:ln w=\"9525\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>")
                .Append("<a:ln w=\"25400\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>")
                .Append("<a:ln w=\"38100\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst>")
                .Append("<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle>")
                .Append("<a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>")
                .Append("<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>")
                .Append("<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:bgFillStyleLst>")
                .Append("</a:fmtScheme></a:themeElements></a:theme>");
            return Utf8(sb);
        }

        /// <summary>
        /// 把编辑模块输出的部件装成包：包结构、关系与内容类型由本模块声明，ZIP 封装由文件读写模块完成。
        /// </summary>
        public static byte[] WritePartBundle(Model.SlideDeck deck, IReadOnlyDictionary<string, byte[]> media)
        {
            var parts = new List<KeyValuePair<string, byte[]>>();
            var layouts = new Dictionary<Model.SlideLayoutKind, string>();
            var layoutKinds = new List<Model.SlideLayoutKind>
            {
                Model.SlideLayoutKind.TitleLayout, Model.SlideLayoutKind.TitleAndContent,
                Model.SlideLayoutKind.TitleOnly, Model.SlideLayoutKind.Blank,
            };
            for (var i = 0; i < layoutKinds.Count; i++)
            {
                layouts[layoutKinds[i]] = "/ppt/slideLayouts/slideLayout" + (i + 1) + ".xml";
                parts.Add(new KeyValuePair<string, byte[]>(layouts[layoutKinds[i]],
                    WriteLayout(layoutKinds[i], deck.MasterPartName)));
            }
            parts.Add(new KeyValuePair<string, byte[]>("/ppt/slideMasters/slideMaster1.xml", WriteMaster(deck.Theme, "/ppt/theme/theme1.xml")));
            parts.Add(new KeyValuePair<string, byte[]>("/ppt/theme/theme1.xml", WriteTheme(deck.Theme)));
            for (var i = 0; i < deck.Slides.Count; i++)
                parts.Add(new KeyValuePair<string, byte[]>("/ppt/slides/slide" + (i + 1) + ".xml", WriteSlide(deck.Slides[i], deck.Theme)));
            foreach (var kv in media)
                parts.Add(new KeyValuePair<string, byte[]>(kv.Key, kv.Value));

            var sb = new StringBuilder(1024);
            sb.Append("<bundle xmlns=\"").Append(BundleNs).Append("\">");
            foreach (var kv in parts)
            {
                sb.Append("<part name=\"").Append(DataEscaper.Attribute(kv.Key)).Append("\" type=\"")
                    .Append(TypeOf(kv.Key)).Append("\" length=\"").Append(kv.Value.Length).Append("\"/>");
            }
            sb.Append("</bundle>");
            return Utf8(sb);
        }

        public const string BundleNs = "urn:vp-proj:edit:parts";

        private static string TypeOf(string partName)
        {
            if (partName.EndsWith(".xml", StringComparison.Ordinal))
            {
                if (partName.Contains("/slides/slide")) return SlideContentType;
                if (partName.Contains("/slideMasters/")) return MasterContentType;
                if (partName.Contains("/slideLayouts/")) return LayoutContentType;
                if (partName.Contains("/theme/")) return ThemeContentType;
                return "application/xml";
            }
            return partName.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
                : partName.EndsWith(".jpg", StringComparison.Ordinal) || partName.EndsWith(".jpeg", StringComparison.Ordinal) ? "image/jpeg"
                : partName.EndsWith(".gif", StringComparison.Ordinal) ? "image/gif"
                : ImageContentType(partName.Substring(partName.LastIndexOf('.') + 1)) ?? "application/octet-stream";
        }

        private static byte[] Utf8(StringBuilder sb) => new UTF8Encoding(false).GetBytes(sb.ToString());

        /// <summary>
        /// 页内切换效果 → ECMA-376 Part 1 §19.3 的过渡元素（p:transition 的子元素）。
        /// 本软件能设置的只有 19.3 的六种基础效果；不在表内的取值返回 null，调用方据此不写切换节点。
        /// （此前这里抛异常，打开一份带“百叶窗”等效果的文件后就再也存不了。）
        /// </summary>
        internal static string TransitionElement(string transition)
        {
            switch (transition)
            {
                case "fade": return "<p:fade/>";
                case "push": return "<p:push dir=\"u\"/>";
                case "wipe": return "<p:wipe dir=\"l\"/>";
                case "split": return "<p:split orient=\"horz\" dir=\"out\"/>";
                case "cover": return "<p:cover dir=\"u\"/>";
                case "zoom": return "<p:zoom dir=\"in\"/>";
                default: return null;
            }
        }

        public static void WriteZip(IReadOnlyDictionary<string, byte[]> parts, Stream output)
        {
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var kv in parts)
                {
                    var entry = zip.CreateEntry(kv.Key, CompressionLevel.Optimal);
                    using (var s = entry.Open()) s.Write(kv.Value, 0, kv.Value.Length);
                }
            }
        }
    }

    internal static class DataEscaper
    {
        /// <summary>
        /// 根元素开标签：p 前缀同时绑定为默认命名空间（p:xxx 与未加前缀的 PresentationML 元素解析结果一致），
        /// a/r 前缀显式声明。前缀声明只出现在根元素，符合 ECMA-376 Part 1 的部件写法。
        /// </summary>
        public static void WriteRoot(StringBuilder sb, string root, string p1, string ns1, string p2, string ns2, string rootPrefix, string rootNs)
        {
            sb.Append('<').Append(root).Append(" xmlns=\"").Append(rootNs).Append("\" xmlns:")
                .Append(rootPrefix).Append("=\"").Append(rootNs).Append("\" xmlns:")
                .Append(p1).Append("=\"").Append(ns1).Append("\" xmlns:")
                .Append(p2).Append("=\"").Append(ns2).Append('"');
            sb.Append('>');
        }

        /// <summary>根元素命名空间声明（不含收尾 '>'）：供需要在根元素上追加 schema 属性（如 p:sldLayout/@type）的调用方使用。</summary>
        public static void WriteNamespaces(StringBuilder sb, string drawingNs, string relNs, string mainNs)
        {
            sb.Append(" xmlns=\"").Append(mainNs).Append("\" xmlns:p=\"").Append(mainNs).Append("\" xmlns:a=\"")
                .Append(drawingNs).Append("\" xmlns:r=\"").Append(relNs).Append('"');
        }

        public static string Text(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length + 8);
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    default:
                        // XML 1.0 非法控制字符直接丢弃，避免产出不可解析部件。
                        if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') break;
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Attribute(string value) => Text(value).Replace("\"", "&quot;");
    }
}