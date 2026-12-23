using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 自由路径（a:custGeom）的读写：读入时把直线、贝塞尔曲线、圆弧都折成线段并归一到对象框；
    /// 写出时（只用于复制出来的副本和新文件）按折线写回。坐标用了公式名（gdLst 里的引导线）的路径不解析，按矩形显示。
    /// </summary>
    internal static class CustomGeometry
    {
        private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const int CurveSteps = 12;
        private const int MaxPoints = 20000;

        public static ShapeOutline Read(XmlElement custGeom, long extCx, long extCy)
        {
            XmlElement pathLst = null;
            foreach (XmlNode n in custGeom.ChildNodes)
                if (n is XmlElement e && e.LocalName == "pathLst" && e.NamespaceURI == A) pathLst = e;
            if (pathLst == null) return null;
            var paths = new List<OutlinePath>();
            var total = 0;
            foreach (XmlNode n in pathLst.ChildNodes)
            {
                if (!(n is XmlElement path) || path.LocalName != "path") continue;
                double w = Number(path.GetAttribute("w"), extCx), h = Number(path.GetAttribute("h"), extCy);
                if (w <= 0) w = extCx; if (h <= 0) h = extCy;
                if (w <= 0 || h <= 0) return null;
                var fill = path.GetAttribute("fill") != "none";
                var stroke = !(path.GetAttribute("stroke") == "0" || path.GetAttribute("stroke") == "false");
                List<(double X, double Y)> cur = null;
                var closed = false;
                void Flush()
                {
                    if (cur != null && cur.Count >= 2)
                    {
                        var pts = new (double X, double Y)[cur.Count];
                        for (var i = 0; i < pts.Length; i++) pts[i] = (cur[i].X / w, cur[i].Y / h);
                        paths.Add(new OutlinePath(pts, closed, fill, stroke));
                    }
                    cur = null; closed = false;
                }
                foreach (XmlNode c in path.ChildNodes)
                {
                    if (!(c is XmlElement cmd)) continue;
                    var pts = Points(cmd);
                    if (pts == null) return null;
                    switch (cmd.LocalName)
                    {
                        case "moveTo":
                            if (pts.Count != 1) return null;
                            Flush();
                            cur = new List<(double X, double Y)> { pts[0] };
                            break;
                        case "lnTo":
                            if (pts.Count != 1 || cur == null) return null;
                            cur.Add(pts[0]);
                            break;
                        case "quadBezTo":
                        {
                            if (pts.Count != 2 || cur == null) return null;
                            var p0 = cur[cur.Count - 1];
                            for (var i = 1; i <= CurveSteps; i++)
                            {
                                double t = i / (double)CurveSteps, u = 1 - t;
                                cur.Add((u * u * p0.X + 2 * u * t * pts[0].X + t * t * pts[1].X, u * u * p0.Y + 2 * u * t * pts[0].Y + t * t * pts[1].Y));
                            }
                            break;
                        }
                        case "cubicBezTo":
                        {
                            if (pts.Count != 3 || cur == null) return null;
                            var p0 = cur[cur.Count - 1];
                            for (var i = 1; i <= CurveSteps; i++)
                            {
                                double t = i / (double)CurveSteps, u = 1 - t;
                                double a = u * u * u, b = 3 * u * u * t, cc = 3 * u * t * t, d = t * t * t;
                                cur.Add((a * p0.X + b * pts[0].X + cc * pts[1].X + d * pts[2].X, a * p0.Y + b * pts[0].Y + cc * pts[1].Y + d * pts[2].Y));
                            }
                            break;
                        }
                        case "arcTo":
                        {
                            if (cur == null) return null;
                            if (!Num(cmd.GetAttribute("wR"), out var wR) || !Num(cmd.GetAttribute("hR"), out var hR)
                                || !Num(cmd.GetAttribute("stAng"), out var st) || !Num(cmd.GetAttribute("swAng"), out var sw)) return null;
                            if (wR <= 0 || hR <= 0) break;
                            // 角度单位 1/60000 度；文件里的是“看上去的角度”，换成椭圆参数角再走。
                            double stRad = st / 60000.0 * Math.PI / 180, swRad = sw / 60000.0 * Math.PI / 180;
                            double Param(double ang) => Math.Atan2(wR * Math.Sin(ang), hR * Math.Cos(ang));
                            var t0 = Param(stRad);
                            var t1 = Param(stRad + swRad);
                            var sweep = t1 - t0;
                            while (swRad > 0 && sweep <= 1e-9) sweep += 2 * Math.PI;
                            while (swRad < 0 && sweep >= -1e-9) sweep -= 2 * Math.PI;
                            if (Math.Abs(swRad) >= 2 * Math.PI - 1e-9) sweep = swRad > 0 ? 2 * Math.PI : -2 * Math.PI;
                            var start = cur[cur.Count - 1];
                            double cx = start.X - wR * Math.Cos(t0), cy = start.Y - hR * Math.Sin(t0);
                            var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 18)));
                            for (var i = 1; i <= steps; i++)
                            {
                                var t = t0 + sweep * i / steps;
                                cur.Add((cx + wR * Math.Cos(t), cy + hR * Math.Sin(t)));
                            }
                            break;
                        }
                        case "close":
                            if (cur != null) { closed = true; var first = cur[0]; Flush(); cur = new List<(double X, double Y)> { first }; }
                            break;
                    }
                    if (cur != null && (total += 1) + cur.Count > MaxPoints) return null;
                }
                Flush();
            }
            return paths.Count == 0 ? null : new ShapeOutline(paths);
        }

        private static List<(double X, double Y)> Points(XmlElement cmd)
        {
            var list = new List<(double X, double Y)>();
            foreach (XmlNode n in cmd.ChildNodes)
            {
                if (!(n is XmlElement pt) || pt.LocalName != "pt") continue;
                if (!Num(pt.GetAttribute("x"), out var x) || !Num(pt.GetAttribute("y"), out var y)) return null;
                list.Add((x, y));
            }
            return list;
        }

        private static bool Num(string text, out double value) =>
            double.TryParse(text, NumberStyles.Integer | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

        private static double Number(string text, double fallback) => Num(text, out var v) ? v : fallback;

        /// <summary>按折线写出 custGeom（坐标空间 100000×100000）。</summary>
        public static void Write(StringBuilder sb, ShapeOutline outline)
        {
            sb.Append("<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/><a:pathLst>");
            foreach (var p in outline.Paths)
            {
                sb.Append("<a:path w=\"100000\" h=\"100000\"");
                if (!p.Fill) sb.Append(" fill=\"none\"");
                if (!p.Stroke) sb.Append(" stroke=\"0\"");
                sb.Append('>');
                for (var i = 0; i < p.Points.Count; i++)
                {
                    sb.Append(i == 0 ? "<a:moveTo>" : "<a:lnTo>");
                    sb.Append("<a:pt x=\"").Append(((long)Math.Round(p.Points[i].X * 100000)).ToString(CultureInfo.InvariantCulture))
                      .Append("\" y=\"").Append(((long)Math.Round(p.Points[i].Y * 100000)).ToString(CultureInfo.InvariantCulture)).Append("\"/>");
                    sb.Append(i == 0 ? "</a:moveTo>" : "</a:lnTo>");
                }
                if (p.Closed) sb.Append("<a:close/>");
                sb.Append("</a:path>");
            }
            sb.Append("</a:pathLst></a:custGeom>");
        }
    }
}
