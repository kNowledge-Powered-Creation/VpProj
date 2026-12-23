using System;
using System.Collections.Generic;
using VpProj.Ui.Core;

namespace VpProj.Ui.Rendering
{
    /// <summary>
    /// 常见预设形状的轮廓（多边形）。尺寸参数取 PowerPoint 的默认值——文件里调过的“黄色控制点”不读，
    /// 所以圆角大小、箭头粗细等是默认的样子。不认识的形状返回 null，由调用方按矩形画。
    /// </summary>
    public static class PresetShapes
    {
        public static List<(double X, double Y)> Outline(string preset, Rect r)
        {
            if (string.IsNullOrEmpty(preset) || r.W <= 0 || r.H <= 0) return null;
            double w = r.W, h = r.H, m = Math.Min(w, h);
            switch (preset)
            {
                case "roundRect": case "flowChartAlternateProcess": return RoundRect(r, m * 0.16667);
                case "flowChartTerminator": return RoundRect(r, m * 0.5);
                case "flowChartConnector": return Ellipse(r);
                case "triangle": case "flowChartExtract": return At(r, (0.5, 0), (1, 1), (0, 1));
                case "flowChartMerge": return At(r, (0, 0), (1, 0), (0.5, 1));
                case "rtTriangle": return At(r, (0, 0), (1, 1), (0, 1));
                case "diamond": case "flowChartDecision": return At(r, (0.5, 0), (1, 0.5), (0.5, 1), (0, 0.5));
                case "parallelogram": case "flowChartInputOutput": { var a = m * 0.25; return Px(r, (a, 0), (w, 0), (w - a, h), (0, h)); }
                case "trapezoid": { var a = m * 0.25; return Px(r, (a, 0), (w - a, 0), (w, h), (0, h)); }
                case "pentagon": return At(r, (0.5, 0), (1, 0.382), (0.809, 1), (0.191, 1), (0, 0.382));
                case "hexagon": case "flowChartPreparation": { var a = Math.Min(m * 0.25, w / 2); return Px(r, (a, 0), (w - a, 0), (w, h / 2), (w - a, h), (a, h), (0, h / 2)); }
                case "octagon": { var a = m * 0.29289; return Px(r, (a, 0), (w - a, 0), (w, a), (w, h - a), (w - a, h), (a, h), (0, h - a), (0, a)); }
                case "homePlate": { var a = Math.Min(m * 0.5, w); return Px(r, (0, 0), (w - a, 0), (w, h / 2), (w - a, h), (0, h)); }
                case "chevron": { var a = Math.Min(m * 0.5, w); return Px(r, (0, 0), (w - a, 0), (w, h / 2), (w - a, h), (0, h), (a, h / 2)); }
                case "rightArrow": { var a = Math.Min(m * 0.5, w); return Px(r, (0, h * 0.25), (w - a, h * 0.25), (w - a, 0), (w, h / 2), (w - a, h), (w - a, h * 0.75), (0, h * 0.75)); }
                case "leftArrow": { var a = Math.Min(m * 0.5, w); return Px(r, (w, h * 0.25), (a, h * 0.25), (a, 0), (0, h / 2), (a, h), (a, h * 0.75), (w, h * 0.75)); }
                case "downArrow": { var a = Math.Min(m * 0.5, h); return Px(r, (w * 0.25, 0), (w * 0.75, 0), (w * 0.75, h - a), (w, h - a), (w / 2, h), (0, h - a), (w * 0.25, h - a)); }
                case "upArrow": { var a = Math.Min(m * 0.5, h); return Px(r, (w * 0.25, h), (w * 0.75, h), (w * 0.75, a), (w, a), (w / 2, 0), (0, a), (w * 0.25, a)); }
                case "leftRightArrow":
                {
                    var a = Math.Min(m * 0.5, w / 2);
                    return Px(r, (0, h / 2), (a, 0), (a, h * 0.25), (w - a, h * 0.25), (w - a, 0), (w, h / 2), (w - a, h), (w - a, h * 0.75), (a, h * 0.75), (a, h));
                }
                case "upDownArrow":
                {
                    var a = Math.Min(m * 0.5, h / 2);
                    return Px(r, (w / 2, 0), (w, a), (w * 0.75, a), (w * 0.75, h - a), (w, h - a), (w / 2, h), (0, h - a), (w * 0.25, h - a), (w * 0.25, a), (0, a));
                }
                case "plus": { var a = m * 0.25; return Px(r, (a, 0), (w - a, 0), (w - a, a), (w, a), (w, h - a), (w - a, h - a), (w - a, h), (a, h), (a, h - a), (0, h - a), (0, a), (a, a)); }
                case "star4": return Star(r, 4, 0.25);
                case "star5": return Star(r, 5, 0.382);
                case "star6": return Star(r, 6, 0.577);
                case "star8": return Star(r, 8, 0.75);
                default: return null;
            }
        }

        public static List<(double X, double Y)> Rectangle(Rect r) =>
            new List<(double X, double Y)> { (r.X, r.Y), (r.Right, r.Y), (r.Right, r.Bottom), (r.X, r.Bottom) };

        public static List<(double X, double Y)> Ellipse(Rect r)
        {
            var n = (int)Math.Max(24, Math.Min(96, (r.W + r.H) / 4));
            var list = new List<(double X, double Y)>(n);
            for (var i = 0; i < n; i++)
            {
                var a = Math.PI * 2 * i / n;
                list.Add((r.X + r.W / 2 + Math.Cos(a) * r.W / 2, r.Y + r.H / 2 + Math.Sin(a) * r.H / 2));
            }
            return list;
        }

        /// <summary>左右 / 上下翻转（在形状自己的框内镜像）。</summary>
        public static void Flip(List<(double X, double Y)> points, Rect r, bool horizontal, bool vertical)
        {
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                points[i] = (horizontal ? r.X + r.Right - p.X : p.X, vertical ? r.Y + r.Bottom - p.Y : p.Y);
            }
        }

        /// <summary>绕框的中心顺时针旋转（屏幕坐标 y 向下，所以正角度就是顺时针）。</summary>
        public static void Rotate(List<(double X, double Y)> points, Rect r, double degrees)
        {
            var a = degrees * Math.PI / 180;
            double cos = Math.Cos(a), sin = Math.Sin(a);
            double cx = r.X + r.W / 2, cy = r.Y + r.H / 2;
            for (var i = 0; i < points.Count; i++)
            {
                double dx = points[i].X - cx, dy = points[i].Y - cy;
                points[i] = (cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
            }
        }

        private static List<(double X, double Y)> At(Rect r, params (double X, double Y)[] unit)
        {
            var list = new List<(double X, double Y)>(unit.Length);
            foreach (var p in unit) list.Add((r.X + p.X * r.W, r.Y + p.Y * r.H));
            return list;
        }

        private static List<(double X, double Y)> Px(Rect r, params (double X, double Y)[] local)
        {
            var list = new List<(double X, double Y)>(local.Length);
            foreach (var p in local) list.Add((r.X + p.X, r.Y + p.Y));
            return list;
        }

        private static List<(double X, double Y)> RoundRect(Rect r, double radius)
        {
            radius = Math.Max(0, Math.Min(radius, Math.Min(r.W, r.H) / 2));
            var steps = (int)Math.Max(3, Math.Min(16, radius / 2));
            var list = new List<(double X, double Y)>(steps * 4 + 4);
            void Corner(double cx, double cy, double start)
            {
                for (var i = 0; i <= steps; i++)
                {
                    var a = start + Math.PI / 2 * i / steps;
                    list.Add((cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius));
                }
            }
            Corner(r.Right - radius, r.Y + radius, -Math.PI / 2);
            Corner(r.Right - radius, r.Bottom - radius, 0);
            Corner(r.X + radius, r.Bottom - radius, Math.PI / 2);
            Corner(r.X + radius, r.Y + radius, Math.PI);
            return list;
        }

        private static List<(double X, double Y)> Star(Rect r, int points, double inner)
        {
            var list = new List<(double X, double Y)>(points * 2);
            for (var i = 0; i < points * 2; i++)
            {
                var a = -Math.PI / 2 + Math.PI * i / points;
                var k = i % 2 == 0 ? 1.0 : inner;
                list.Add((r.X + r.W / 2 + Math.Cos(a) * r.W / 2 * k, r.Y + r.H / 2 + Math.Sin(a) * r.H / 2 * k));
            }
            return list;
        }
    }
}
