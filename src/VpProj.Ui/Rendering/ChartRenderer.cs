using System;
using System.Collections.Generic;
using System.Globalization;
using VpProj.Edit.Model;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Ui.Rendering
{
    /// <summary>
    /// 图表的只读显示：按图表部件里缓存的数据画柱形 / 条形 / 折线 / 面积 / 饼图 / 圆环。
    /// 版式按 PowerPoint 默认图表的样子：上方标题、下方图例、浅灰网格线、数值轴在左（条形图在下）。
    /// </summary>
    public static class ChartRenderer
    {
        private static readonly Argb TextColor = Tokens.Parse("595959");
        private static readonly Argb GridColor = Tokens.Parse("D9D9D9");

        public static void Draw(Surface s, Rect r, ChartVisual chart, double pxPerEmu)
        {
            if (chart == null || r.W < 8 || r.H < 8) return;
            // 字号按图表框大小取（默认图表里约 12 磅 / 标题 18 磅），太小的缩略图里不画字。
            var pt = 12700 * pxPerEmu;
            var labelSize = Math.Max(0, Math.Min(12 * pt, Math.Min(r.H, r.W) * 0.06));
            var titleSize = Math.Min(18 * pt, r.H * 0.1);
            var showText = labelSize >= 4;
            var label = TextStyle.ForSlide(Math.Max(1, labelSize), false).WithColor(TextColor);
            var pad = Math.Min(r.W, r.H) * 0.04;
            var area = new Rect(r.X + pad, r.Y + pad, r.W - pad * 2, r.H - pad * 2);

            if (!string.IsNullOrEmpty(chart.Title) && titleSize >= 4)
            {
                var style = TextStyle.ForSlide(titleSize, false).WithColor(TextColor);
                var text = Fit(chart.Title, style, area.W);
                var w = TextMeasure.Width(text, style);
                s.TextLine(text, area.X + (area.W - w) / 2, area.Y, w + titleSize, style);
                var used = titleSize * style.LineHeight + pad * 0.5;
                area = new Rect(area.X, area.Y + used, area.W, area.H - used);
            }

            var pie = chart.Kind == ChartKind.Pie || chart.Kind == ChartKind.Doughnut;
            if (chart.HasLegend && showText)
            {
                // 图例：饼图列各分类，其它图表列各系列；一行排不下时只排能放下的。
                var names = new List<(string Name, Argb Color)>();
                if (pie)
                {
                    var first = chart.Series[0];
                    for (var i = 0; i < first.Values.Count; i++)
                        names.Add((i < chart.Categories.Count ? chart.Categories[i] ?? string.Empty : string.Empty, Color(i < first.PointColors.Count ? first.PointColors[i] : first.Color)));
                }
                else foreach (var series in chart.Series) names.Add((series.Name ?? string.Empty, Color(series.Color)));
                var box = labelSize * 0.7; var gap = labelSize * 1.2;
                double total = 0; var shown = 0;
                foreach (var n in names)
                {
                    var w = box + labelSize * 0.4 + TextMeasure.Width(n.Name, label) + gap;
                    if (total + w - gap > area.W && shown > 0) break;
                    total += w; shown++;
                }
                total -= gap;
                var rowH = labelSize * label.LineHeight;
                var x = area.X + Math.Max(0, (area.W - total) / 2); var y = area.Bottom - rowH;
                for (var i = 0; i < shown; i++)
                {
                    s.Fill(new Rect(x, y + (rowH - box) / 2, box, box), names[i].Color);
                    x += box + labelSize * 0.4;
                    var text = Fit(names[i].Name, label, area.Right - x);
                    var w = TextMeasure.Width(text, label);
                    s.TextLine(text, x, y, w + labelSize, label);
                    x += w + gap;
                }
                area = new Rect(area.X, area.Y, area.W, area.H - rowH - pad * 0.5);
            }
            if (area.W < 6 || area.H < 6) return;
            if (pie) DrawPie(s, area, chart);
            else DrawAxes(s, area, chart, label, showText, pxPerEmu);
        }

        // ------------------------------------------------------------ 饼图 / 圆环

        private static void DrawPie(Surface s, Rect area, ChartVisual chart)
        {
            var series = chart.Series[0];
            double sum = 0;
            foreach (var v in series.Values) if (v.HasValue && v.Value > 0) sum += v.Value;
            if (sum <= 0) return;
            double cx = area.X + area.W / 2, cy = area.Y + area.H / 2, radius = Math.Min(area.W, area.H) / 2;
            var inner = chart.Kind == ChartKind.Doughnut ? radius * 0.55 : 0;
            // 从 12 点方向开始，顺时针。
            var angle = -Math.PI / 2;
            for (var i = 0; i < series.Values.Count; i++)
            {
                var v = series.Values[i];
                if (!v.HasValue || v.Value <= 0) continue;
                var sweep = v.Value / sum * Math.PI * 2;
                var steps = Math.Max(2, (int)Math.Ceiling(sweep / (Math.PI / 36)));
                var pts = new List<(double X, double Y)>(steps * 2 + 3);
                for (var k = 0; k <= steps; k++)
                {
                    var a = angle + sweep * k / steps;
                    pts.Add((cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius));
                }
                if (inner > 0)
                    for (var k = steps; k >= 0; k--)
                    {
                        var a = angle + sweep * k / steps;
                        pts.Add((cx + Math.Cos(a) * inner, cy + Math.Sin(a) * inner));
                    }
                else pts.Add((cx, cy));
                s.Polygon(pts, Color(i < series.PointColors.Count ? series.PointColors[i] : series.Color));
                // 扇区之间留一道白缝（与 PowerPoint 默认样式一致）。
                if (radius >= 12) s.Path(pts, Argb.FromHex("#FFFFFF"), Math.Max(1, radius * 0.012), true);
                angle += sweep;
            }
        }

        // ------------------------------------------------------------ 带坐标轴的图表

        private static void DrawAxes(Surface s, Rect area, ChartVisual chart, TextStyle label, bool showText, double pxPerEmu)
        {
            var count = chart.Categories.Count;
            if (count == 0) return;
            var horizontal = chart.Kind == ChartKind.Bar;
            var stacked = chart.Stacked && chart.Kind != ChartKind.Line;

            // 数值范围：堆积时按每个分类上正、负各自累加。
            double min = 0, max = 0;
            for (var c = 0; c < count; c++)
            {
                double pos = 0, neg = 0, total = 0;
                foreach (var series in chart.Series)
                {
                    var v = c < series.Values.Count ? series.Values[c] ?? 0 : 0;
                    if (stacked) { if (v >= 0) pos += v; else neg += v; total += Math.Abs(v); }
                    else { max = Math.Max(max, v); min = Math.Min(min, v); }
                }
                if (stacked && chart.Percent) { if (total > 0) { max = Math.Max(max, pos / total * 100); min = Math.Min(min, neg / total * 100); } }
                else if (stacked) { max = Math.Max(max, pos); min = Math.Min(min, neg); }
            }
            if (max <= min) max = min + 1;
            var step = NiceStep((max - min) / 5);
            var top = Math.Ceiling(max / step - 1e-9) * step;
            var bottom = Math.Floor(min / step + 1e-9) * step;
            if (chart.Percent && stacked) top = Math.Min(top, 100);
            var ticks = new List<double>();
            for (var v = bottom; v <= top + step * 1e-6 && ticks.Count < 40; v += step) ticks.Add(Math.Abs(v) < step * 1e-9 ? 0 : v);

            var size = label.Size;
            var rowH = size * label.LineHeight;
            // 留出数值标签与分类标签的位置。
            double valueLabelW = 0, catLabelW = 0;
            if (showText)
            {
                foreach (var t in ticks) valueLabelW = Math.Max(valueLabelW, TextMeasure.Width(Number(t, chart.Percent && stacked), label));
                foreach (var name in chart.Categories) catLabelW = Math.Max(catLabelW, TextMeasure.Width(name ?? string.Empty, label));
                catLabelW = Math.Min(catLabelW, area.W * 0.3);
            }
            Rect plot;
            if (horizontal)
                plot = new Rect(area.X + (showText ? catLabelW + size * 0.5 : 0), area.Y, area.W - (showText ? catLabelW + size * 0.5 + valueLabelW / 2 : 0), area.H - (showText ? rowH + size * 0.2 : 0));
            else
                plot = new Rect(area.X + (showText ? valueLabelW + size * 0.5 : 0), area.Y + (showText ? rowH / 2 : 0), area.W - (showText ? valueLabelW + size * 0.5 : 0), area.H - (showText ? rowH * 1.5 + size * 0.2 : 0));
            if (plot.W < 4 || plot.H < 4) return;

            double Along(double value) => (value - bottom) / (top - bottom);   // 0..1 沿数值轴
            var hair = Math.Max(1, 9525 * pxPerEmu);

            // 网格线与数值标签。
            foreach (var t in ticks)
            {
                var f = Along(t);
                if (horizontal)
                {
                    var x = plot.X + plot.W * f;
                    s.Fill(new Rect(x - hair / 2, plot.Y, hair, plot.H), GridColor);
                    if (showText)
                    {
                        var text = Number(t, chart.Percent && stacked);
                        var w = TextMeasure.Width(text, label);
                        s.TextLine(text, x - w / 2, plot.Bottom + size * 0.2, w + size, label);
                    }
                }
                else
                {
                    var y = plot.Bottom - plot.H * f;
                    s.Fill(new Rect(plot.X, y - hair / 2, plot.W, hair), GridColor);
                    if (showText)
                    {
                        var text = Number(t, chart.Percent && stacked);
                        var w = TextMeasure.Width(text, label);
                        s.TextLine(text, plot.X - size * 0.5 - w, y - rowH / 2, w + size, label);
                    }
                }
            }

            // 分类标签：放不下时隔几个显示一个。
            var slot = (horizontal ? plot.H : plot.W) / count;
            if (showText)
            {
                var every = 1;
                if (!horizontal)
                {
                    double widest = 0;
                    foreach (var name in chart.Categories) widest = Math.Max(widest, TextMeasure.Width(name ?? string.Empty, label));
                    every = Math.Max(1, (int)Math.Ceiling((Math.Min(widest, slot * 3) + size * 0.5) / slot));
                }
                else every = Math.Max(1, (int)Math.Ceiling(rowH / slot));
                for (var c = 0; c < count; c += every)
                {
                    var name = chart.Categories[c] ?? string.Empty;
                    if (horizontal)
                    {
                        // 条形图的分类从上往下排（与 PowerPoint 默认从下往上相反的地方：这里按阅读顺序）。
                        var text = Fit(name, label, catLabelW);
                        var w = TextMeasure.Width(text, label);
                        var cy = plot.Bottom - slot * (c + 0.5);
                        s.TextLine(text, plot.X - size * 0.5 - w, cy - rowH / 2, w + size, label);
                    }
                    else
                    {
                        var text = Fit(name, label, slot * every - size * 0.3);
                        var w = TextMeasure.Width(text, label);
                        s.TextLine(text, plot.X + slot * (c + 0.5) - w / 2, plot.Bottom + size * 0.2, w + size, label);
                    }
                }
            }

            var zero = Along(Math.Max(bottom, Math.Min(top, 0)));
            if (chart.Kind == ChartKind.Column || chart.Kind == ChartKind.Bar)
            {
                var n = chart.Series.Count;
                var groupW = slot * 0.68;
                var barW = stacked ? groupW : groupW / n;
                for (var c = 0; c < count; c++)
                {
                    double pos = 0, neg = 0, total = 0;
                    if (chart.Percent && stacked)
                        foreach (var series in chart.Series) total += Math.Abs(c < series.Values.Count ? series.Values[c] ?? 0 : 0);
                    for (var i = 0; i < n; i++)
                    {
                        var series = chart.Series[i];
                        var raw = c < series.Values.Count ? series.Values[c] : null;
                        if (!raw.HasValue) continue;
                        var v = chart.Percent && stacked ? (total > 0 ? raw.Value / total * 100 : 0) : raw.Value;
                        double from, to;
                        if (stacked) { if (v >= 0) { from = pos; pos += v; to = pos; } else { from = neg; neg += v; to = neg; } }
                        else { from = 0; to = v; }
                        double f0 = Along(Math.Max(bottom, Math.Min(top, from))), f1 = Along(Math.Max(bottom, Math.Min(top, to)));
                        if (!stacked) f0 = zero;
                        var lo = Math.Min(f0, f1); var hi = Math.Max(f0, f1);
                        var offset = slot * c + (slot - groupW) / 2 + (stacked ? 0 : barW * i);
                        var bar = horizontal
                            ? new Rect(plot.X + plot.W * lo, plot.Bottom - offset - barW, plot.W * (hi - lo), barW)
                            : new Rect(plot.X + offset, plot.Bottom - plot.H * hi, barW, plot.H * (hi - lo));
                        if (bar.W > 0 && bar.H > 0) s.Fill(bar, Color(series.Color));
                    }
                }
            }
            else
            {
                // 折线 / 面积：点落在各分类格的中间。
                var running = new double[count];
                for (var i = 0; i < chart.Series.Count; i++)
                {
                    var series = chart.Series[i];
                    var color = Color(series.Color);
                    var line = new List<(double X, double Y)>();
                    var baseLine = new List<(double X, double Y)>();
                    void Flush()
                    {
                        if (line.Count == 0) return;
                        if (chart.Kind == ChartKind.Area && line.Count >= 2)
                        {
                            var poly = new List<(double X, double Y)>(line);
                            for (var k = baseLine.Count - 1; k >= 0; k--) poly.Add(baseLine[k]);
                            s.Polygon(poly, stacked ? color : Argb.WithAlpha(color, 0.75));
                        }
                        else if (line.Count >= 2) s.Path(line, color, Math.Max(1.5, 28575 * pxPerEmu));
                        if (chart.Kind == ChartKind.Line)
                        {
                            var dot = Math.Max(3, 63500 * pxPerEmu);
                            if (slot >= dot * 1.5) foreach (var p in line) s.Ellipse(new Rect(p.X - dot / 2, p.Y - dot / 2, dot, dot), color);
                        }
                        line.Clear(); baseLine.Clear();
                    }
                    for (var c = 0; c < count; c++)
                    {
                        var raw = c < series.Values.Count ? series.Values[c] : null;
                        if (!raw.HasValue) { Flush(); continue; }   // 缺值处断开
                        var from = stacked ? running[c] : 0;
                        var to = from + raw.Value;
                        if (stacked) running[c] = to;
                        var x = plot.X + slot * (c + 0.5);
                        line.Add((x, plot.Bottom - plot.H * Along(Math.Max(bottom, Math.Min(top, to)))));
                        baseLine.Add((x, plot.Bottom - plot.H * Along(Math.Max(bottom, Math.Min(top, from)))));
                    }
                    Flush();
                }
            }

            // 分类轴（压在图形之上，位于数值 0 处）。
            var axis = Tokens.Parse("BFBFBF");
            if (horizontal) s.Fill(new Rect(plot.X + plot.W * zero - hair / 2, plot.Y, hair, plot.H), axis);
            else s.Fill(new Rect(plot.X, plot.Bottom - plot.H * zero - hair / 2, plot.W, hair), axis);
        }

        /// <summary>刻度间隔取 1、2、5 乘以 10 的整数次幂。</summary>
        public static double NiceStep(double rough)
        {
            if (rough <= 0 || double.IsNaN(rough) || double.IsInfinity(rough)) return 1;
            var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
            var f = rough / power;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * power;
        }

        private static string Number(double v, bool percent)
        {
            var text = Math.Abs(v) >= 10000 ? v.ToString("#,0.##", CultureInfo.InvariantCulture) : v.ToString("0.####", CultureInfo.InvariantCulture);
            return percent ? text + "%" : text;
        }

        private static string Fit(string text, TextStyle style, double width)
        {
            text ??= string.Empty;
            if (TextMeasure.Width(text, style) <= width || text.Length <= 1) return text;
            var n = text.Length;
            while (n > 1 && TextMeasure.Width(text.Substring(0, n) + "…", style) > width) n--;
            return text.Substring(0, n) + "…";
        }

        private static Argb Color(string hex) => SlideRenderer.ParseColor(hex) ?? Tokens.Parse("4472C4");
    }
}
