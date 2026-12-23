using System;
using System.Collections.Generic;

namespace VpProj.Ui.Core
{
    /// <summary>两帧绘制指令的差异：找出画面上真正变化的区域，供窗口层只重画这些区域。</summary>
    public static class FrameDiff
    {
        private const int Lookahead = 48;

        /// <summary>指令在画面上可能落像素的范围（设计单位，略放大以覆盖抗锯齿边缘）。</summary>
        public static Rect Bounds(DrawCommand c)
        {
            switch (c.Kind)
            {
                case CommandKind.Rotated:
                    return RotatedBounds(c.Rect, c.Points.Count > 0 ? c.Points[0] : (c.Rect.X + c.Rect.W / 2, c.Rect.Y + c.Rect.H / 2), c.Angle).Inflate(2);
                case CommandKind.Path:
                case CommandKind.Polygon:
                    if (c.Points.Count == 0) return new Rect(0, 0, 0, 0);
                    double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var (x, y) in c.Points)
                    {
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                    var pad = Math.Max(1, c.StrokeWidth) + 2;
                    return new Rect(minX - pad, minY - pad, maxX - minX + 2 * pad, maxY - minY + 2 * pad);
                case CommandKind.Shadow:
                    return c.Rect.Offset(c.Shadow.OffsetX, c.Shadow.OffsetY).Inflate(1);
                default:
                    return c.Rect.Inflate(1);
            }
        }

        /// <summary>矩形绕 pivot 顺时针旋转 deg 度后的外接矩形。</summary>
        public static Rect RotatedBounds(Rect r, (double X, double Y) pivot, double deg)
        {
            var rad = deg * Math.PI / 180; double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (x, y) in new[] { (r.X, r.Y), (r.Right, r.Y), (r.Right, r.Bottom), (r.X, r.Bottom) })
            {
                double dx = x - pivot.X, dy = y - pivot.Y;
                double nx = pivot.X + dx * cos - dy * sin, ny = pivot.Y + dx * sin + dy * cos;
                if (nx < minX) minX = nx; if (nx > maxX) maxX = nx;
                if (ny < minY) minY = ny; if (ny > maxY) maxY = ny;
            }
            return new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        public static bool Same(DrawCommand a, DrawCommand b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a.Kind == CommandKind.Rotated || b.Kind == CommandKind.Rotated)
            {
                if (a.Kind != b.Kind || a.Angle != b.Angle || a.Rect.X != b.Rect.X || a.Rect.Y != b.Rect.Y || a.Rect.W != b.Rect.W || a.Rect.H != b.Rect.H) return false;
                if (a.Points.Count != b.Points.Count || (a.Points.Count > 0 && (a.Points[0].X != b.Points[0].X || a.Points[0].Y != b.Points[0].Y))) return false;
                var ca = a.Children; var cb = b.Children;
                if (ca == null || cb == null || ca.Count != cb.Count) return false;
                for (var k = 0; k < ca.Count; k++) if (!Same(ca[k], cb[k])) return false;
                return true;
            }
            if (a.Kind != b.Kind || a.Rect.X != b.Rect.X || a.Rect.Y != b.Rect.Y || a.Rect.W != b.Rect.W || a.Rect.H != b.Rect.H) return false;
            if (!a.Fill.Equals(b.Fill) || !a.Stroke.Equals(b.Stroke) || a.StrokeWidth != b.StrokeWidth || a.Radius != b.Radius) return false;
            if (!string.Equals(a.Text, b.Text, StringComparison.Ordinal)) return false;
            if (a.Text != null && (a.Style.Size != b.Style.Size || a.Style.Weight != b.Style.Weight || a.Style.LineHeight != b.Style.LineHeight
                || a.Align != b.Align || a.VAlign != b.VAlign || a.LineHeight != b.LineHeight || a.Italic != b.Italic
                || !string.Equals(a.Style.Family, b.Style.Family, StringComparison.Ordinal))) return false;
            if (a.Closed != b.Closed || a.Opacity != b.Opacity || !ReferenceEquals(a.Image, b.Image)) return false;
            if (a.Shadow.OffsetX != b.Shadow.OffsetX || a.Shadow.OffsetY != b.Shadow.OffsetY || a.Shadow.Blur != b.Shadow.Blur || a.Shadow.Alpha != b.Shadow.Alpha) return false;
            if (a.Points.Count != b.Points.Count) return false;
            for (var i = 0; i < a.Points.Count; i++)
                if (a.Points[i].X != b.Points[i].X || a.Points[i].Y != b.Points[i].Y) return false;
            return true;
        }

        /// <summary>
        /// 比较前后两帧，返回变化区域（设计单位）。返回 null 表示需要整帧重画
        /// （裁剪结构变了，后续指令的可见范围随之变化，无法局部判断）；返回空表表示画面没有变化。
        /// </summary>
        public static List<Rect> Changed(IReadOnlyList<DrawCommand> before, IReadOnlyList<DrawCommand> after)
        {
            if (before == null || after == null) return null;
            var dirty = new List<Rect>();
            var full = false;
            void Mark(DrawCommand c)
            {
                if (c.Kind == CommandKind.ClipPush || c.Kind == CommandKind.ClipPop) { full = true; return; }
                var b = Bounds(c);
                if (!b.IsEmpty) dirty.Add(b);
            }
            int i = 0, j = 0, n = before.Count, m = after.Count;
            while (i < n && j < m && !full)
            {
                if (Same(before[i], after[j])) { i++; j++; continue; }
                // 一侧多出若干条指令（悬浮底色、光标、提示）：向前找最近的重新对齐点。
                var skipBefore = -1; var skipAfter = -1;
                for (var k = 1; k <= Lookahead; k++)
                {
                    if (j + k < m && Same(before[i], after[j + k])) { skipAfter = k; break; }
                    if (i + k < n && Same(before[i + k], after[j])) { skipBefore = k; break; }
                }
                if (skipAfter > 0) { for (var k = 0; k < skipAfter; k++) Mark(after[j + k]); j += skipAfter; }
                else if (skipBefore > 0) { for (var k = 0; k < skipBefore; k++) Mark(before[i + k]); i += skipBefore; }
                else { Mark(before[i]); Mark(after[j]); i++; j++; }
            }
            for (; i < n && !full; i++) Mark(before[i]);
            for (; j < m && !full; j++) Mark(after[j]);
            return full ? null : dirty;
        }
    }

    /// <summary>
    /// 帧合成：保留上一帧的像素与绘制指令，新一帧只重画发生变化的区域。
    /// 鼠标悬浮、光标闪烁、打字这类小改动不再整窗重画；画面与整帧重画逐像素一致。
    /// </summary>
    public sealed class FrameCompositor
    {
        private Rasterizer _raster;
        private IReadOnlyList<DrawCommand> _previous;

        /// <summary>最近一帧的重画方式：full（整帧）、partial（局部）、none（无变化）。</summary>
        public string LastMode { get; private set; } = "full";

        /// <summary>最近一帧实际重画的像素数。</summary>
        public long LastPixels { get; private set; }

        /// <summary>关闭后每帧都整帧重画（对照与排障用）。</summary>
        public bool Incremental { get; set; } = true;

        /// <summary>最近一帧重画的设备像素矩形（左、上、右、下）；null 表示整帧都重画了，空表表示没有变化。</summary>
        public IReadOnlyList<(int X0, int Y0, int X1, int Y1)> LastRegions { get; private set; }

        public Rasterizer Render(Surface surface, int width, int height, double scale)
        {
            var commands = surface.Commands;
            var reusable = _raster != null && _raster.Width == width && _raster.Height == height && _raster.Scale == scale;
            var changed = reusable && Incremental ? FrameDiff.Changed(_previous, commands) : null;
            var regions = changed == null ? null : Merge(changed, width, height, scale);
            if (regions == null)
            {
                _raster = new Rasterizer(width, height, scale);
                _raster.Render(surface);
                LastMode = "full"; LastPixels = (long)width * height;
                LastRegions = null;
            }
            else
            {
                long px = 0;
                foreach (var (x0, y0, x1, y1) in regions)
                {
                    _raster.RenderDirty(commands, x0, y0, x1, y1);
                    px += (long)(x1 - x0) * (y1 - y0);
                }
                LastMode = regions.Count == 0 ? "none" : "partial"; LastPixels = px;
                LastRegions = regions;
            }
            _previous = commands;
            return _raster;
        }

        /// <summary>丢掉上一帧（窗口尺寸或缩放变化、需要强制整帧重画时）。</summary>
        public void Reset() { _raster = null; _previous = null; }

        /// <summary>把变化区域换成整数设备像素矩形并合并相交的；变化面积过大时返回 null（整帧重画更划算）。</summary>
        private static List<(int X0, int Y0, int X1, int Y1)> Merge(List<Rect> rects, int width, int height, double scale)
        {
            var list = new List<(int X0, int Y0, int X1, int Y1)>(rects.Count);
            foreach (var r in rects)
            {
                var x0 = Math.Max(0, (int)Math.Floor(r.X * scale) - 1); var y0 = Math.Max(0, (int)Math.Floor(r.Y * scale) - 1);
                var x1 = Math.Min(width, (int)Math.Ceiling(r.Right * scale) + 1); var y1 = Math.Min(height, (int)Math.Ceiling(r.Bottom * scale) + 1);
                if (x1 > x0 && y1 > y0) list.Add((x0, y0, x1, y1));
            }
            // 相交或相邻的矩形并成一个：重画区域互不重叠，同一像素不会被清两次。
            var merged = true;
            while (merged)
            {
                merged = false;
                for (var a = 0; a < list.Count && !merged; a++)
                    for (var b = a + 1; b < list.Count && !merged; b++)
                    {
                        var p = list[a]; var q = list[b];
                        if (p.X0 > q.X1 || q.X0 > p.X1 || p.Y0 > q.Y1 || q.Y0 > p.Y1) continue;
                        list[a] = (Math.Min(p.X0, q.X0), Math.Min(p.Y0, q.Y0), Math.Max(p.X1, q.X1), Math.Max(p.Y1, q.Y1));
                        list.RemoveAt(b);
                        merged = true;
                    }
            }
            long area = 0;
            foreach (var r in list) area += (long)(r.X1 - r.X0) * (r.Y1 - r.Y0);
            if (area > (long)width * height * 6 / 10 || list.Count > 24) return null;
            var result = new List<(int X0, int Y0, int X1, int Y1)>(list.Count);
            foreach (var r in list) result.Add((r.X0, r.Y0, r.X1, r.Y1));
            return result;
        }
    }
}
