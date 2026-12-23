using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 读图表部件（/ppt/charts/chartN.xml）里缓存的数据：标题、分类、各系列的名字 / 数值 / 颜色。
    /// 只用于显示——图表部件本身在保存时原样保留。认得柱形、条形、折线、面积、饼图、圆环、散点（按折线画）；
    /// 其余类型（雷达、气泡、股价、曲面……）返回 null，界面仍显示占位框。
    /// </summary>
    internal static class ChartReader
    {
        private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        private const string A = SlidePartWriter.DrawingNs;
        private static readonly string[] DefaultPalette = { "4472C4", "ED7D31", "A5A5A5", "FFC000", "5B9BD5", "70AD47" };
        private const int MaxPoints = 2000;

        public static ChartVisual Read(byte[] xml, ThemeColors colors)
        {
            XmlDocument doc;
            try
            {
                doc = new XmlDocument { XmlResolver = null };
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (var stream = new System.IO.MemoryStream(xml))
                using (var reader = XmlReader.Create(stream, settings)) doc.Load(reader);
            }
            catch (XmlException)
            {
                return null;
            }
            var chart = Child(doc.DocumentElement, "chart");
            var plotArea = Child(chart, "plotArea");
            if (plotArea == null) return null;

            XmlElement group = null;
            var kind = ChartKind.Column;
            foreach (XmlNode node in plotArea.ChildNodes)
            {
                if (!(node is XmlElement el) || el.NamespaceURI != C) continue;
                ChartKind? k = null;
                switch (el.LocalName)
                {
                    case "barChart": case "bar3DChart":
                        k = Val(Child(el, "barDir")) == "bar" ? ChartKind.Bar : ChartKind.Column; break;
                    case "lineChart": case "line3DChart": case "scatterChart": k = ChartKind.Line; break;
                    case "areaChart": case "area3DChart": k = ChartKind.Area; break;
                    case "pieChart": case "pie3DChart": case "ofPieChart": k = ChartKind.Pie; break;
                    case "doughnutChart": k = ChartKind.Doughnut; break;
                }
                if (k.HasValue) { group = el; kind = k.Value; break; }
            }
            if (group == null) return null;

            var result = new ChartVisual { Kind = kind };
            var grouping = Val(Child(group, "grouping"));
            result.Stacked = grouping == "stacked" || grouping == "percentStacked";
            result.Percent = grouping == "percentStacked";
            result.Title = TitleText(Child(chart, "title"));
            result.HasLegend = Child(chart, "legend") != null;

            var palette = new string[6];
            for (var i = 0; i < 6; i++) palette[i] = colors?.Resolve("accent" + (i + 1)) ?? DefaultPalette[i];

            var index = 0;
            foreach (XmlNode node in group.ChildNodes)
            {
                if (!(node is XmlElement ser) || ser.LocalName != "ser" || ser.NamespaceURI != C) continue;
                var series = new ChartSeries { Name = SeriesName(Child(ser, "tx")) ?? "系列 " + (index + 1) };
                var cats = Child(ser, "cat") ?? Child(ser, "xVal");
                var vals = Child(ser, "val") ?? Child(ser, "yVal");
                var labels = CachedPoints(cats);
                if (labels != null && labels.Count > result.Categories.Count)
                {
                    result.Categories.Clear();
                    result.Categories.AddRange(labels);
                }
                var numbers = CachedPoints(vals);
                if (numbers != null)
                    foreach (var text in numbers)
                        series.Values.Add(double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : (double?)null);
                var spPr = Child(ser, "spPr");
                series.Color = FillOf(spPr, colors, kind == ChartKind.Line) ?? palette[index % 6];
                // 饼图、圆环：每个扇区一个颜色（dPt 里单独写了的按写的，其余按主题强调色轮流）。
                if (kind == ChartKind.Pie || kind == ChartKind.Doughnut)
                {
                    for (var i = 0; i < series.Values.Count; i++) series.PointColors.Add(palette[i % 6]);
                    foreach (XmlNode pn in ser.ChildNodes)
                    {
                        if (!(pn is XmlElement dPt) || dPt.LocalName != "dPt") continue;
                        if (!int.TryParse(Val(Child(dPt, "idx")), out var at) || at < 0 || at >= series.PointColors.Count) continue;
                        var own = FillOf(Child(dPt, "spPr"), colors, false);
                        if (own != null) series.PointColors[at] = own;
                    }
                }
                result.Series.Add(series);
                index++;
                if (index >= 64) break;
            }
            if (result.Series.Count == 0) return null;
            var longest = 0;
            foreach (var s in result.Series) longest = Math.Max(longest, s.Values.Count);
            if (longest == 0) return null;
            while (result.Categories.Count < longest) result.Categories.Add((result.Categories.Count + 1).ToString(CultureInfo.InvariantCulture));
            return result;
        }

        private static string FillOf(XmlElement spPr, ThemeColors colors, bool preferLine)
        {
            if (spPr == null) return null;
            if (preferLine)
            {
                var ln = Child(spPr, "ln", A);
                var fromLine = ln == null ? null : SlidePartReader.FillColorOf(ln, colors);
                if (fromLine != null) return fromLine;
            }
            return SlidePartReader.FillColorOf(spPr, colors);
        }

        /// <summary>引用缓存（strCache / numCache）或直接写的字面值（strLit / numLit）里的各点，按 idx 排好，缺的补空。</summary>
        private static List<string> CachedPoints(XmlElement owner)
        {
            if (owner == null) return null;
            XmlElement cache = null;
            foreach (XmlNode node in owner.ChildNodes)
            {
                if (!(node is XmlElement el)) continue;
                if (el.LocalName == "strLit" || el.LocalName == "numLit") { cache = el; break; }
                if (el.LocalName == "multiLvlStrRef")
                {
                    // 多级分类：取最里面一级。
                    cache = Child(Child(el, "multiLvlStrCache"), "lvl");
                    break;
                }
                cache = Child(el, "strCache") ?? Child(el, "numCache");
                if (cache != null) break;
            }
            if (cache == null) return null;
            var list = new List<string>();
            foreach (XmlNode node in cache.ChildNodes)
            {
                if (!(node is XmlElement pt) || pt.LocalName != "pt") continue;
                if (!int.TryParse(pt.GetAttribute("idx"), out var idx) || idx < 0 || idx >= MaxPoints) continue;
                while (list.Count <= idx) list.Add(null);
                list[idx] = Child(pt, "v")?.InnerText;
            }
            return list;
        }

        private static string SeriesName(XmlElement tx)
        {
            if (tx == null) return null;
            var direct = Child(tx, "v");
            if (direct != null) return direct.InnerText;
            var pts = CachedPoints(tx);
            return pts != null && pts.Count > 0 ? pts[0] : null;
        }

        private static string TitleText(XmlElement title)
        {
            var rich = Child(Child(title, "tx"), "rich");
            if (rich == null) return null;
            var sb = new System.Text.StringBuilder();
            foreach (XmlNode t in rich.GetElementsByTagName("t", A)) sb.Append(t.InnerText);
            return sb.Length == 0 ? null : sb.ToString();
        }

        private static string Val(XmlElement el) => el?.GetAttribute("val");

        private static XmlElement Child(XmlElement parent, string name, string ns = C)
        {
            if (parent == null) return null;
            foreach (XmlNode node in parent.ChildNodes)
                if (node is XmlElement el && el.LocalName == name && el.NamespaceURI == ns) return el;
            return null;
        }
    }
}
