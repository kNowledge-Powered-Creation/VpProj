using System;
using System.Collections.Generic;
using VpProj.Ui.Design;

namespace VpProj.Ui.Core
{
    /// <summary>8×8 位图字形（ASCII 32—126），用于离屏渲染的文字落像素。</summary>
    internal static class Glyphs
    {
        private static readonly Dictionary<char, byte[]> Map = new Dictionary<char, byte[]>
        {
            [' '] = new byte[8],
            ['!'] = new byte[] { 0x18, 0x18, 0x18, 0x18, 0x18, 0x00, 0x18, 0x00 },
            ['"'] = new byte[] { 0x36, 0x36, 0x24, 0x00, 0x00, 0x00, 0x00, 0x00 },
            ['#'] = new byte[] { 0x36, 0x36, 0x7F, 0x36, 0x7F, 0x36, 0x36, 0x00 },
            ['$'] = new byte[] { 0x0C, 0x3E, 0x03, 0x1E, 0x30, 0x1F, 0x0C, 0x00 },
            ['%'] = new byte[] { 0x63, 0x33, 0x18, 0x0C, 0x66, 0x63, 0x00, 0x00 },
            ['&'] = new byte[] { 0x1C, 0x36, 0x1C, 0x6E, 0x3B, 0x33, 0x6E, 0x00 },
            ['\''] = new byte[] { 0x06, 0x06, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00 },
            ['('] = new byte[] { 0x18, 0x0C, 0x06, 0x06, 0x06, 0x0C, 0x18, 0x00 },
            [')'] = new byte[] { 0x06, 0x0C, 0x18, 0x18, 0x18, 0x0C, 0x06, 0x00 },
            ['*'] = new byte[] { 0x66, 0x3C, 0xFF, 0x3C, 0x66, 0x00, 0x00, 0x00 },
            ['+'] = new byte[] { 0x0C, 0x0C, 0x3F, 0x0C, 0x0C, 0x00, 0x00, 0x00 },
            [','] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C, 0x06, 0x00 },
            ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x3F, 0x00, 0x00, 0x00, 0x00 },
            ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C, 0x00, 0x00 },
            ['/'] = new byte[] { 0x60, 0x30, 0x18, 0x0C, 0x06, 0x03, 0x00, 0x00 },
            ['0'] = new byte[] { 0x3E, 0x63, 0x73, 0x7B, 0x6F, 0x67, 0x3E, 0x00 },
            ['1'] = new byte[] { 0x0C, 0x0E, 0x0C, 0x0C, 0x0C, 0x0C, 0x3F, 0x00 },
            ['2'] = new byte[] { 0x1E, 0x33, 0x30, 0x18, 0x0C, 0x06, 0x3F, 0x00 },
            ['3'] = new byte[] { 0x1E, 0x33, 0x30, 0x1C, 0x30, 0x33, 0x1E, 0x00 },
            ['4'] = new byte[] { 0x38, 0x3C, 0x36, 0x33, 0x7F, 0x30, 0x78, 0x00 },
            ['5'] = new byte[] { 0x3F, 0x03, 0x1F, 0x30, 0x30, 0x33, 0x1E, 0x00 },
            ['6'] = new byte[] { 0x1C, 0x0E, 0x07, 0x1F, 0x33, 0x33, 0x1E, 0x00 },
            ['7'] = new byte[] { 0x3F, 0x33, 0x30, 0x18, 0x0C, 0x0C, 0x0C, 0x00 },
            ['8'] = new byte[] { 0x1E, 0x33, 0x33, 0x1E, 0x33, 0x33, 0x1E, 0x00 },
            ['9'] = new byte[] { 0x1E, 0x33, 0x33, 0x3E, 0x30, 0x18, 0x0E, 0x00 },
            [':'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00, 0x00 },
            [';'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x06, 0x00 },
            ['<'] = new byte[] { 0x18, 0x0C, 0x06, 0x03, 0x06, 0x0C, 0x18, 0x00 },
            ['='] = new byte[] { 0x00, 0x00, 0x3F, 0x00, 0x3F, 0x00, 0x00, 0x00 },
            ['>'] = new byte[] { 0x06, 0x0C, 0x18, 0x30, 0x18, 0x0C, 0x06, 0x00 },
            ['?'] = new byte[] { 0x1E, 0x33, 0x30, 0x18, 0x0C, 0x00, 0x0C, 0x00 },
            ['@'] = new byte[] { 0x3E, 0x63, 0x7B, 0x7B, 0x03, 0x3E, 0x00, 0x00 },
            ['A'] = new byte[] { 0x0C, 0x1E, 0x33, 0x33, 0x3F, 0x33, 0x33, 0x00 },
            ['B'] = new byte[] { 0x1F, 0x33, 0x33, 0x1F, 0x33, 0x33, 0x1F, 0x00 },
            ['C'] = new byte[] { 0x3E, 0x63, 0x03, 0x03, 0x03, 0x63, 0x3E, 0x00 },
            ['D'] = new byte[] { 0x1F, 0x33, 0x63, 0x63, 0x63, 0x33, 0x1F, 0x00 },
            ['E'] = new byte[] { 0x3F, 0x03, 0x03, 0x1F, 0x03, 0x03, 0x3F, 0x00 },
            ['F'] = new byte[] { 0x3F, 0x03, 0x03, 0x1F, 0x03, 0x03, 0x03, 0x00 },
            ['G'] = new byte[] { 0x3E, 0x63, 0x03, 0x7B, 0x63, 0x63, 0x7E, 0x00 },
            ['H'] = new byte[] { 0x33, 0x33, 0x33, 0x3F, 0x33, 0x33, 0x33, 0x00 },
            ['I'] = new byte[] { 0x1E, 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x1E, 0x00 },
            ['J'] = new byte[] { 0x78, 0x30, 0x30, 0x30, 0x33, 0x33, 0x1E, 0x00 },
            ['K'] = new byte[] { 0x33, 0x33, 0x1B, 0x0F, 0x1B, 0x33, 0x33, 0x00 },
            ['L'] = new byte[] { 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x3F, 0x00 },
            ['M'] = new byte[] { 0x63, 0x77, 0x7F, 0x7F, 0x6B, 0x63, 0x63, 0x00 },
            ['N'] = new byte[] { 0x63, 0x67, 0x6F, 0x7B, 0x73, 0x63, 0x63, 0x00 },
            ['O'] = new byte[] { 0x1C, 0x36, 0x63, 0x63, 0x63, 0x36, 0x1C, 0x00 },
            ['P'] = new byte[] { 0x1F, 0x33, 0x33, 0x1F, 0x03, 0x03, 0x03, 0x00 },
            ['Q'] = new byte[] { 0x1C, 0x36, 0x63, 0x63, 0x6B, 0x36, 0x5C, 0x00 },
            ['R'] = new byte[] { 0x1F, 0x33, 0x33, 0x1F, 0x1B, 0x33, 0x33, 0x00 },
            ['S'] = new byte[] { 0x3E, 0x63, 0x03, 0x1E, 0x30, 0x63, 0x3E, 0x00 },
            ['T'] = new byte[] { 0x3F, 0x2D, 0x0C, 0x0C, 0x0C, 0x0C, 0x1E, 0x00 },
            ['U'] = new byte[] { 0x33, 0x33, 0x33, 0x33, 0x33, 0x33, 0x1E, 0x00 },
            ['V'] = new byte[] { 0x33, 0x33, 0x33, 0x33, 0x33, 0x1E, 0x0C, 0x00 },
            ['W'] = new byte[] { 0x63, 0x63, 0x63, 0x6B, 0x7F, 0x77, 0x63, 0x00 },
            ['X'] = new byte[] { 0x63, 0x63, 0x36, 0x1C, 0x36, 0x63, 0x63, 0x00 },
            ['Y'] = new byte[] { 0x33, 0x33, 0x33, 0x1E, 0x0C, 0x0C, 0x1E, 0x00 },
            ['Z'] = new byte[] { 0x3F, 0x63, 0x33, 0x18, 0x0C, 0x66, 0x3F, 0x00 },
            ['['] = new byte[] { 0x1E, 0x06, 0x06, 0x06, 0x06, 0x06, 0x1E, 0x00 },
            ['\\'] = new byte[] { 0x03, 0x06, 0x0C, 0x18, 0x30, 0x60, 0x00, 0x00 },
            [']'] = new byte[] { 0x1E, 0x18, 0x18, 0x18, 0x18, 0x18, 0x1E, 0x00 },
            ['^'] = new byte[] { 0x08, 0x1C, 0x36, 0x63, 0x00, 0x00, 0x00, 0x00 },
            ['_'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFF, 0x00 },
            ['`'] = new byte[] { 0x0C, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
            ['a'] = new byte[] { 0x00, 0x00, 0x1E, 0x30, 0x3E, 0x33, 0x6E, 0x00 },
            ['b'] = new byte[] { 0x03, 0x03, 0x3B, 0x67, 0x33, 0x33, 0x1F, 0x00 },
            ['c'] = new byte[] { 0x00, 0x00, 0x1E, 0x33, 0x03, 0x33, 0x1E, 0x00 },
            ['d'] = new byte[] { 0x30, 0x30, 0x3E, 0x33, 0x33, 0x33, 0x6E, 0x00 },
            ['e'] = new byte[] { 0x00, 0x00, 0x1E, 0x33, 0x3F, 0x03, 0x1E, 0x00 },
            ['f'] = new byte[] { 0x1C, 0x36, 0x06, 0x0F, 0x06, 0x06, 0x0F, 0x00 },
            ['g'] = new byte[] { 0x00, 0x00, 0x6E, 0x33, 0x33, 0x3E, 0x30, 0x1E },
            ['h'] = new byte[] { 0x03, 0x03, 0x3B, 0x67, 0x33, 0x33, 0x33, 0x00 },
            ['i'] = new byte[] { 0x0C, 0x00, 0x0E, 0x0C, 0x0C, 0x0C, 0x1E, 0x00 },
            ['j'] = new byte[] { 0x30, 0x00, 0x30, 0x30, 0x30, 0x33, 0x33, 0x1E },
            ['k'] = new byte[] { 0x03, 0x03, 0x33, 0x1B, 0x0F, 0x1B, 0x33, 0x00 },
            ['l'] = new byte[] { 0x0E, 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x1E, 0x00 },
            ['m'] = new byte[] { 0x00, 0x00, 0x6B, 0x7F, 0x6B, 0x6B, 0x6B, 0x00 },
            ['n'] = new byte[] { 0x00, 0x00, 0x3B, 0x67, 0x33, 0x33, 0x33, 0x00 },
            ['o'] = new byte[] { 0x00, 0x00, 0x1E, 0x33, 0x33, 0x33, 0x1E, 0x00 },
            ['p'] = new byte[] { 0x00, 0x00, 0x1F, 0x33, 0x33, 0x1F, 0x03, 0x03 },
            ['q'] = new byte[] { 0x00, 0x00, 0x6E, 0x33, 0x33, 0x3E, 0x30, 0x30 },
            ['r'] = new byte[] { 0x00, 0x00, 0x3B, 0x67, 0x03, 0x03, 0x0F, 0x00 },
            ['s'] = new byte[] { 0x00, 0x00, 0x3E, 0x03, 0x1E, 0x30, 0x1F, 0x00 },
            ['t'] = new byte[] { 0x06, 0x06, 0x1F, 0x06, 0x06, 0x36, 0x1C, 0x00 },
            ['u'] = new byte[] { 0x00, 0x00, 0x33, 0x33, 0x33, 0x33, 0x6E, 0x00 },
            ['v'] = new byte[] { 0x00, 0x00, 0x33, 0x33, 0x33, 0x1E, 0x0C, 0x00 },
            ['w'] = new byte[] { 0x00, 0x00, 0x63, 0x6B, 0x6B, 0x7F, 0x36, 0x00 },
            ['x'] = new byte[] { 0x00, 0x00, 0x33, 0x1E, 0x0C, 0x1E, 0x33, 0x00 },
            ['y'] = new byte[] { 0x00, 0x00, 0x33, 0x33, 0x3E, 0x30, 0x1E, 0x00 },
            ['z'] = new byte[] { 0x00, 0x00, 0x3F, 0x18, 0x0C, 0x06, 0x3F, 0x00 },
            ['{'] = new byte[] { 0x18, 0x0C, 0x0C, 0x06, 0x0C, 0x0C, 0x18, 0x00 },
            ['|'] = new byte[] { 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x00 },
            ['}'] = new byte[] { 0x06, 0x0C, 0x0C, 0x18, 0x0C, 0x0C, 0x06, 0x00 },
            ['~'] = new byte[] { 0x00, 0x00, 0x6E, 0x3B, 0x00, 0x00, 0x00, 0x00 },
        };

        /// <summary>取字形；非 ASCII 按全宽方块（CJK 占位块，宽度由 <see cref="TextMeasure"/> 决定）。</summary>
        public static byte[] Get(char ch) => Map.TryGetValue(ch, out var g) ? g : null;
    }

    /// <summary>
    /// 软件光栅器：把 <see cref="Surface"/> 的指令流渲染成像素缓冲。
    /// ① 给无 GPU 的离屏环境（走查快照、像素一致性比对）出图；② 作为两端“同一指令流出同一像素”的对照实现。
    /// 抗锯齿采用 4×4 子采样，文字用 8×8 位图字形并按字号缩放。
    /// </summary>
    public sealed class Rasterizer
    {
        private readonly int _w;
        private readonly int _h;
        private readonly byte[] _pixels; // BGRA, 预乘不透明
        private readonly Stack<Rect> _clip = new Stack<Rect>();
        private readonly double _scale;

        /// <summary>旋转层用的小画布：底色可指定，原点对齐到整幅画面的 (originX, originY) 设备像素。</summary>
        private Rasterizer(int width, int height, double scale, byte background, int originX, int originY) : this(width, height, scale)
        {
            if (background != 0xFF) Array.Fill(_pixels, background);
            _regionOffsetX = originX; _regionOffsetY = originY;
        }

        /// <summary>单层旋转内容的像素上限（约 4K 画面一屏）：再大就不旋转，按原样画出，避免一次分配过大的缓冲。</summary>
        private const long MaxLayerPixels = 3840L * 2160L;

        /// <summary>
        /// 旋转组：子指令先按未旋转的样子画两遍（白底、黑底各一遍，由两遍之差反推每个像素的不透明度），
        /// 再把这一层绕轴心旋转、双线性取样后混合到画面。层的原点对齐到整幅画面的整像素，
        /// 所以无论整帧重画还是局部重画，落到同一像素上的结果相同。
        /// </summary>
        private void RenderRotated(DrawCommand cmd)
        {
            var kids = cmd.Children;
            if (kids == null || kids.Count == 0) return;
            var absX = cmd.Rect.X * _scale; var absY = cmd.Rect.Y * _scale;
            int lx = (int)Math.Floor(absX) - 2, ly = (int)Math.Floor(absY) - 2;
            int lw = (int)Math.Ceiling(absX + cmd.Rect.W * _scale) + 2 - lx, lh = (int)Math.Ceiling(absY + cmd.Rect.H * _scale) + 2 - ly;
            if (lw <= 0 || lh <= 0) return;
            if ((long)lw * lh > MaxLayerPixels) { foreach (var k in kids) RenderCommand(k); return; }
            var pivot = cmd.Points.Count > 0 ? cmd.Points[0] : (cmd.Rect.X + cmd.Rect.W / 2, cmd.Rect.Y + cmd.Rect.H / 2);
            var aabb = FrameDiff.RotatedBounds(new Rect((lx) / _scale, (ly) / _scale, lw / _scale, lh / _scale), pivot, cmd.Angle);
            if (!PixelBounds(Device(aabb), out var x0, out var y0, out var x1, out var y1)) return;

            var layerRect = new Rect(lx / _scale, ly / _scale, lw / _scale, lh / _scale);
            var white = new Rasterizer(lw, lh, _scale, 0xFF, lx, ly);
            var black = new Rasterizer(lw, lh, _scale, 0x00, lx, ly);
            foreach (var layer in new[] { white, black })
            {
                layer._clip.Push(layerRect);
                foreach (var k in kids) layer.RenderCommand(k);
            }
            // 预乘色 = 黑底结果；不透明度 = 255 −（白底 − 黑底）。
            var pm = black._pixels; var wp = white._pixels;
            for (var i = 0; i < pm.Length; i += 4)
            {
                var d = Math.Max(wp[i] - pm[i], Math.Max(wp[i + 1] - pm[i + 1], wp[i + 2] - pm[i + 2]));
                pm[i + 3] = (byte)(255 - Math.Max(0, Math.Min(255, d)));
            }
            var rad = cmd.Angle * Math.PI / 180; double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double pvx = pivot.Item1 * _scale, pvy = pivot.Item2 * _scale;
            for (var y = y0; y < y1; y++)
            {
                var ay = y + 0.5 + _regionOffsetY - pvy;
                for (var x = x0; x < x1; x++)
                {
                    var ax = x + 0.5 + _regionOffsetX - pvx;
                    // 逆旋转回到层内坐标（像素中心对像素中心）。
                    var u = pvx + ax * cos + ay * sin - lx - 0.5;
                    var v = pvy - ax * sin + ay * cos - ly - 0.5;
                    if (u <= -1 || v <= -1 || u >= lw || v >= lh) continue;
                    int iu = (int)Math.Floor(u), iv = (int)Math.Floor(v);
                    double tu = u - iu, tv = v - iv;
                    double sb = 0, sg = 0, sr = 0, sa = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        int qx = iu + (k & 1), qy = iv + (k >> 1);
                        if (qx < 0 || qy < 0 || qx >= lw || qy >= lh) continue;
                        var wgt = ((k & 1) == 0 ? 1 - tu : tu) * ((k >> 1) == 0 ? 1 - tv : tv);
                        if (wgt <= 0) continue;
                        var q = (qy * lw + qx) * 4;
                        sb += pm[q] * wgt; sg += pm[q + 1] * wgt; sr += pm[q + 2] * wgt; sa += pm[q + 3] * wgt;
                    }
                    if (sa < 0.5) continue;
                    var o = (y * _w + x) * 4;
                    var keep = 1 - sa / 255.0;
                    _pixels[o] = (byte)Math.Min(255, (int)(sb + _pixels[o] * keep + 0.5));
                    _pixels[o + 1] = (byte)Math.Min(255, (int)(sg + _pixels[o + 1] * keep + 0.5));
                    _pixels[o + 2] = (byte)Math.Min(255, (int)(sr + _pixels[o + 2] * keep + 0.5));
                }
            }
        }

        public Rasterizer(int width, int height, double scale = 1.0)
        {
            _w = Math.Max(1, width);
            _h = Math.Max(1, height);
            _scale = scale <= 0 ? 1.0 : scale;
            _pixels = new byte[_w * _h * 4];
            Array.Fill(_pixels, (byte)0xFF);
        }

        /// <summary>缩放系数（设计单位 → 设备像素）。</summary>
        public double Scale => _scale;

        /// <summary>诊断：打开后按指令种类累计光栅化耗时（毫秒），供性能日志使用。</summary>
        public static bool Profile;
        public static readonly double[] KindMs = new double[16];

        public int Width => _w;
        public int Height => _h;
        public byte[] Pixels => _pixels;

        public void Render(Surface surface)
        {
            if (surface == null) return;
            _clip.Clear();
            _clip.Push(new Rect(0, 0, _w / _scale, _h / _scale));
            RenderAll(surface.Commands);
        }

        private void RenderAll(IReadOnlyList<DrawCommand> commands)
        {
            if (!Profile)
            {
                for (var i = 0; i < commands.Count; i++) RenderCommand(commands[i]);
                return;
            }
            var sw = new System.Diagnostics.Stopwatch();
            for (var i = 0; i < commands.Count; i++)
            {
                sw.Restart();
                RenderCommand(commands[i]);
                KindMs[(int)commands[i].Kind & 15] += sw.Elapsed.TotalMilliseconds;
            }
        }

        /// <summary>
        /// 局部重画：只把 <paramref name="deviceRegion"/>（设备像素，整数边界）范围内的像素清成底色并重放指令。
        /// 每个图元的逐像素结果与裁剪区无关，所以局部重画后的画面与整帧重画逐像素相同。
        /// </summary>
        public void RenderDirty(IReadOnlyList<DrawCommand> commands, int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(_w, x1); y1 = Math.Min(_h, y1);
            if (x1 <= x0 || y1 <= y0 || commands == null) return;
            for (var y = y0; y < y1; y++) Array.Fill(_pixels, (byte)0xFF, (y * _w + x0) * 4, (x1 - x0) * 4);
            _clip.Clear();
            _clip.Push(new Rect(x0 / _scale, y0 / _scale, (x1 - x0) / _scale, (y1 - y0) / _scale));
            _dirty = new Rect(x0 / _scale, y0 / _scale, (x1 - x0) / _scale, (y1 - y0) / _scale);
            _dirtyActive = true;
            try { RenderAll(commands); }
            finally { _dirtyActive = false; _clip.Clear(); }
        }

        private bool _dirtyActive;
        private Rect _dirty;

        private void RenderCommand(DrawCommand cmd)
        {
            switch (cmd.Kind)
            {
                case CommandKind.ClipPush:
                    _clip.Push(Intersect(_clip.Peek(), cmd.Rect));
                    return;
                case CommandKind.ClipPop:
                    if (_clip.Count > 1) _clip.Pop();
                    return;
            }
            // 局部重画时，与脏区不相交的指令直接跳过。
            if (_dirtyActive && Intersect(FrameDiff.Bounds(cmd), _dirty).IsEmpty) return;
            switch (cmd.Kind)
            {
                case CommandKind.Fill:
                    if (cmd.StrokeWidth < 0) RenderGradient(cmd.Rect, cmd.Fill, cmd.Stroke, cmd.Radius, -cmd.StrokeWidth);
                    else FillRect(cmd.Rect, cmd.Fill, cmd.Radius);
                    return;
                case CommandKind.Shadow: SoftShadow(cmd.Rect, cmd.Shadow, cmd.Radius); return;
                case CommandKind.Stroke: StrokeRect(cmd.Rect, cmd.Stroke, cmd.StrokeWidth, cmd.Radius); return;
                case CommandKind.Path: StrokePath(cmd.Points, cmd.Stroke, cmd.StrokeWidth); return;
                case CommandKind.Text: RenderText(cmd); return;
                case CommandKind.Ellipse: FillEllipse(cmd.Rect, cmd.Fill); return;
                case CommandKind.Polygon: FillPolygon(cmd.Points, cmd.Fill); return;
                case CommandKind.Image: DrawImage(cmd.Rect, cmd.Image, cmd.Opacity); return;
                case CommandKind.Rotated: RenderRotated(cmd); return;
            }
        }

        private static Rect Intersect(Rect a, Rect b) => new Rect(
            Math.Max(a.X, b.X), Math.Max(a.Y, b.Y),
            Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X),
            Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

        /// <summary>
        /// 当前裁剪区（设备像素）。入参 <paramref name="deviceRect"/> 必须是已换算到设备像素的矩形：
        /// 裁剪栈里存的是设计单位（页面按设计单位登记裁剪区），必须先换算再求交。
        /// 此前直接拿设计单位去交设备像素矩形，缩放为 1 时两者数值相同、看不出问题，
        /// 一旦系统缩放不为 1（如 125%），画面在 设计宽高 处被整片裁掉——右侧窗格与底部状态栏全部消失。
        /// </summary>
        private Rect Visible(Rect deviceRect) => Intersect(deviceRect, ClipInDevicePixels());

        /// <summary>当前裁剪区换算到设备像素（按当前缩放与区域偏移）。</summary>
        private Rect ClipInDevicePixels()
        {
            var clip = _clip.Count > 0
                ? _clip.Peek()
                : new Rect(_regionOffsetX / _scale, _regionOffsetY / _scale, _w / _scale, _h / _scale);
            return new Rect(clip.X * _scale - _regionOffsetX, clip.Y * _scale - _regionOffsetY,
                clip.W * _scale, clip.H * _scale);
        }

        /// <summary>整幅画面按页面坐标裁剪后再渲染（用于只比对某个区域）。</summary>
        public void RenderRegion(Surface surface, Rect region)
        {
            if (surface == null) return;
            _clip.Clear();
            _clip.Push(region);
            // 设备像素与页面坐标的换算：区域左上角映射到缓冲左上角
            _regionOffsetX = region.X * _scale;
            _regionOffsetY = region.Y * _scale;
            foreach (var cmd in surface.Commands) RenderCommand(cmd);
            _regionOffsetX = 0;
            _regionOffsetY = 0;
            _clip.Clear();
        }

        private double _regionOffsetX;
        private double _regionOffsetY;

        private void Blend(int px, int py, Argb color, double alpha)
        {
            if (alpha <= 0 || px < 0 || py < 0 || px >= _w || py >= _h) return;
            var a = (int)(Math.Min(1.0, alpha) * color.A + 0.5);
            if (a <= 0) return;
            var i = (py * _w + px) * 4;
            if (a >= 255) { _pixels[i] = color.B; _pixels[i + 1] = color.G; _pixels[i + 2] = color.R; return; }
            var ia = 255 - a;
            _pixels[i + 0] = (byte)((color.B * a + _pixels[i + 0] * ia + 127) / 255);
            _pixels[i + 1] = (byte)((color.G * a + _pixels[i + 1] * ia + 127) / 255);
            _pixels[i + 2] = (byte)((color.R * a + _pixels[i + 2] * ia + 127) / 255);
        }

        /// <summary>一行内连续像素按同一覆盖率填色（内部区域的快速路径）。</summary>
        private void FillSpan(int y, int xa, int xb, Argb color)
        {
            if (xb <= xa) return;
            var i = (y * _w + xa) * 4;
            var end = (y * _w + xb) * 4;
            if (color.A == 255)
            {
                byte cb = color.B, cg = color.G, cr = color.R;
                for (; i < end; i += 4) { _pixels[i] = cb; _pixels[i + 1] = cg; _pixels[i + 2] = cr; }
                return;
            }
            int a = color.A, ia = 255 - a;
            int pb = color.B * a + 127, pg = color.G * a + 127, pr = color.R * a + 127;
            for (; i < end; i += 4)
            {
                _pixels[i] = (byte)((pb + _pixels[i] * ia) / 255);
                _pixels[i + 1] = (byte)((pg + _pixels[i + 1] * ia) / 255);
                _pixels[i + 2] = (byte)((pr + _pixels[i + 2] * ia) / 255);
            }
        }

        /// <summary>内部按设备像素计算：组件给出的设计单位乘以缩放系数。</summary>
        private Rect Device(Rect r) => new Rect(r.X * _scale - _regionOffsetX, r.Y * _scale - _regionOffsetY, r.W * _scale, r.H * _scale);

        /// <summary>
        /// 图元的像素循环范围：图形自身的外接范围与当前裁剪区求交后取整。
        /// 裁剪边界四舍五入到整像素——图形的形状（圆角、描边、覆盖率）始终按图形自己的矩形计算，裁剪只决定“哪些像素参与”，
        /// 因此同一图元在任意裁剪区下落到同一像素上的结果相同（局部重画与整帧重画一致的前提）。
        /// </summary>
        private bool PixelBounds(Rect shape, out int x0, out int y0, out int x1, out int y1)
        {
            var clip = ClipInDevicePixels();
            x0 = Math.Max(Math.Max(0, (int)Math.Round(clip.X)), (int)Math.Floor(shape.X));
            y0 = Math.Max(Math.Max(0, (int)Math.Round(clip.Y)), (int)Math.Floor(shape.Y));
            x1 = Math.Min(Math.Min(_w, (int)Math.Round(clip.Right)), (int)Math.Ceiling(shape.Right));
            y1 = Math.Min(Math.Min(_h, (int)Math.Round(clip.Bottom)), (int)Math.Ceiling(shape.Bottom));
            return x1 > x0 && y1 > y0;
        }

        /// <summary>
        /// 该行上“整像素完全落在圆角矩形内”的列范围 [a, b)：这一段覆盖率恒为 1，可整段填充；
        /// 两侧剩下的边缘像素才需要子采样。没有这样的列时 a ≥ b。
        /// </summary>
        private static void SolidColumns(int y, Rect r, double rr, out int a, out int b)
        {
            a = 0; b = 0;
            if (y < r.Y || y + 1 > r.Bottom) return;
            var inset = rr > 0 && (y < r.Y + rr || y + 1 > r.Bottom - rr) ? rr : 0;
            a = (int)Math.Ceiling(r.X + inset);
            b = (int)Math.Floor(r.Right - inset);
        }

        private void FillRect(Rect rect, Argb color, double radius)
        {
            var d = Device(rect);
            if (d.IsEmpty || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            var rr = radius * _scale;
            for (var y = y0; y < y1; y++)
            {
                SolidColumns(y, d, rr, out var sa, out var sb);
                sa = Math.Max(sa, x0); sb = Math.Min(sb, x1);
                if (sb <= sa) { sa = x1; sb = x1; }
                for (var x = x0; x < sa; x++)
                {
                    var cov = RoundedCoverage(x, y, d, rr);
                    if (cov > 0) Blend(x, y, color, cov);
                }
                FillSpan(y, sa, sb, color);
                for (var x = sb; x < x1; x++)
                {
                    var cov = RoundedCoverage(x, y, d, rr);
                    if (cov > 0) Blend(x, y, color, cov);
                }
            }
        }

        private void FillEllipse(Rect rect, Argb color)
        {
            var d = Device(rect);
            if (d.IsEmpty || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            double cx = d.X + d.W / 2, cy = d.Y + d.H / 2, a = d.W / 2, b = d.H / 2;
            if (a <= 0 || b <= 0) return;
            var margin = 1.5 / Math.Min(a, b);
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    // 离边界远的像素直接判定（全覆盖 / 不覆盖），只有边界附近做子采样。
                    var nx = (x + 0.5 - cx) / a; var ny = (y + 0.5 - cy) / b;
                    var q = Math.Sqrt(nx * nx + ny * ny);
                    if (q > 1 + margin) continue;
                    if (q < 1 - margin) { Blend(x, y, color, 1); continue; }
                    var hits = 0;
                    for (var sy = 0; sy < Subsamples; sy++)
                        for (var sx = 0; sx < Subsamples; sx++)
                        {
                            var px = (x + (sx + 0.5) / Subsamples - cx) / a;
                            var py = (y + (sy + 0.5) / Subsamples - cy) / b;
                            if (px * px + py * py <= 1) hits++;
                        }
                    if (hits > 0) Blend(x, y, color, hits / (double)(Subsamples * Subsamples));
                }
        }

        /// <summary>实心多边形：逐扫描线求交（奇偶规则），纵向 4 条子扫描线、横向按覆盖跨度取小数。</summary>
        private void FillPolygon(List<(double X, double Y)> points, Argb color)
        {
            if (points == null || points.Count < 3) return;
            var n = points.Count;
            var xs = new double[n]; var ys = new double[n];
            double minY = double.MaxValue, maxY = double.MinValue;
            for (var i = 0; i < n; i++)
            {
                xs[i] = points[i].X * _scale - _regionOffsetX;
                ys[i] = points[i].Y * _scale - _regionOffsetY;
                minY = Math.Min(minY, ys[i]); maxY = Math.Max(maxY, ys[i]);
            }
            double minX = double.MaxValue, maxX = double.MinValue;
            for (var i = 0; i < n; i++) { minX = Math.Min(minX, xs[i]); maxX = Math.Max(maxX, xs[i]); }
            if (!PixelBounds(new Rect(minX, minY, maxX - minX, maxY - minY), out var bx0, out var y0, out var bx1, out var y1)) return;
            var cross = new List<double>(8);
            var row = new double[bx1 - bx0];
            for (var y = y0; y < y1; y++)
            {
                Array.Clear(row, 0, row.Length);
                var any = false;
                for (var sub = 0; sub < Subsamples; sub++)
                {
                    var sy = y + (sub + 0.5) / Subsamples;
                    cross.Clear();
                    for (var i = 0; i < n; i++)
                    {
                        var j = (i + 1) % n;
                        double ya = ys[i], yb = ys[j];
                        if ((ya <= sy && yb > sy) || (yb <= sy && ya > sy))
                            cross.Add(xs[i] + (sy - ya) / (yb - ya) * (xs[j] - xs[i]));
                    }
                    cross.Sort();
                    for (var k = 0; k + 1 < cross.Count; k += 2)
                    {
                        double xa = cross[k], xb = cross[k + 1];
                        if (xb <= xa) continue;
                        int px0 = Math.Max(bx0, (int)Math.Floor(xa)), px1 = Math.Min(bx1 - 1, (int)Math.Floor(xb));
                        for (var px = px0; px <= px1; px++)
                        {
                            row[px - bx0] += Math.Max(0, Math.Min(xb, px + 1) - Math.Max(xa, px)) / Subsamples;
                            any = true;
                        }
                    }
                }
                if (!any) continue;
                for (var x = bx0; x < bx1; x++)
                    if (row[x - bx0] > 0.003) Blend(x, y, color, Math.Min(1, row[x - bx0]));
            }
        }

        /// <summary>位图：缩小时按源区域取平均，放大时双线性插值；带透明通道的图按像素透明度混合。</summary>
        private void DrawImage(Rect rect, ImageBitmap img, double opacity)
        {
            if (img == null || img.Width <= 0 || img.Height <= 0 || opacity <= 0) return;
            var d = Device(rect);
            if (d.W <= 0 || d.H <= 0 || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            var sxStep = img.Width / d.W; var syStep = img.Height / d.H;
            var src = img.Bgra;
            if (Math.Abs(sxStep - 1) < 1e-3 && Math.Abs(syStep - 1) < 1e-3)
            {
                // 原尺寸贴图（放映切换时的整页快照）：对齐到整像素后逐像素直接拷贝或按整数混合，不做插值。
                int ox = (int)Math.Round(d.X), oy = (int)Math.Round(d.Y);
                var a8 = (int)(Math.Min(1.0, opacity) * 255 + 0.5);
                int fx0 = Math.Max(x0, ox), fx1 = Math.Min(x1, ox + img.Width);
                for (var y = Math.Max(y0, oy); y < Math.Min(y1, oy + img.Height); y++)
                {
                    var si = ((y - oy) * img.Width + (fx0 - ox)) * 4;
                    var di = (y * _w + fx0) * 4;
                    for (var x = fx0; x < fx1; x++, si += 4, di += 4)
                    {
                        var a = (src[si + 3] * a8 + 127) / 255;
                        if (a <= 0) continue;
                        if (a >= 255) { _pixels[di] = src[si]; _pixels[di + 1] = src[si + 1]; _pixels[di + 2] = src[si + 2]; continue; }
                        var ia = 255 - a;
                        _pixels[di] = (byte)((src[si] * a + _pixels[di] * ia + 127) / 255);
                        _pixels[di + 1] = (byte)((src[si + 1] * a + _pixels[di + 1] * ia + 127) / 255);
                        _pixels[di + 2] = (byte)((src[si + 2] * a + _pixels[di + 2] * ia + 127) / 255);
                    }
                }
                return;
            }
            var minify = sxStep > 1.5 || syStep > 1.5;
            for (var y = y0; y < y1; y++)
            {
                var v0 = (y - d.Y) * syStep; var v1 = (y + 1 - d.Y) * syStep;
                for (var x = x0; x < x1; x++)
                {
                    var u0 = (x - d.X) * sxStep; var u1 = (x + 1 - d.X) * sxStep;
                    double cb, cg, cr, ca;
                    if (minify)
                    {
                        int ax = Math.Max(0, Math.Min(img.Width - 1, (int)Math.Floor(u0))), bx = Math.Min(img.Width, Math.Max(ax + 1, (int)Math.Ceiling(u1)));
                        int ay = Math.Max(0, Math.Min(img.Height - 1, (int)Math.Floor(v0))), by = Math.Min(img.Height, Math.Max(ay + 1, (int)Math.Ceiling(v1)));
                        // 采样点上限约 4×4：再大的缩小比也只取均匀分布的点，避免大图缩略时逐像素求和过慢。
                        int stepX = Math.Max(1, (bx - ax) / 4), stepY = Math.Max(1, (by - ay) / 4);
                        double sb = 0, sg = 0, sr = 0, sa = 0; var cnt = 0;
                        for (var yy = ay; yy < by; yy += stepY)
                            for (var xx = ax; xx < bx; xx += stepX)
                            {
                                var i = (yy * img.Width + xx) * 4;
                                var al = src[i + 3] / 255.0;
                                sb += src[i] * al; sg += src[i + 1] * al; sr += src[i + 2] * al; sa += al; cnt++;
                            }
                        if (cnt == 0 || sa <= 0) continue;
                        cb = sb / sa; cg = sg / sa; cr = sr / sa; ca = sa / cnt;
                    }
                    else
                    {
                        var fu = Math.Max(0, Math.Min(img.Width - 1, (u0 + u1) / 2 - 0.5));
                        var fv = Math.Max(0, Math.Min(img.Height - 1, (v0 + v1) / 2 - 0.5));
                        int ix = (int)fu, iy = (int)fv;
                        int ix2 = Math.Min(img.Width - 1, ix + 1), iy2 = Math.Min(img.Height - 1, iy + 1);
                        double tx = fu - ix, ty = fv - iy;
                        int i00 = (iy * img.Width + ix) * 4, i10 = (iy * img.Width + ix2) * 4, i01 = (iy2 * img.Width + ix) * 4, i11 = (iy2 * img.Width + ix2) * 4;
                        double w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                        double a00 = src[i00 + 3] / 255.0 * w00, a10 = src[i10 + 3] / 255.0 * w10, a01 = src[i01 + 3] / 255.0 * w01, a11 = src[i11 + 3] / 255.0 * w11;
                        ca = a00 + a10 + a01 + a11;
                        if (ca <= 0) continue;
                        cb = (src[i00] * a00 + src[i10] * a10 + src[i01] * a01 + src[i11] * a11) / ca;
                        cg = (src[i00 + 1] * a00 + src[i10 + 1] * a10 + src[i01 + 1] * a01 + src[i11 + 1] * a11) / ca;
                        cr = (src[i00 + 2] * a00 + src[i10 + 2] * a10 + src[i01 + 2] * a01 + src[i11 + 2] * a11) / ca;
                    }
                    // 边缘像素按覆盖面积淡出，图片边界不出锯齿。
                    var cov = Math.Max(0, Math.Min(x + 1, d.Right) - Math.Max(x, d.X)) * Math.Max(0, Math.Min(y + 1, d.Bottom) - Math.Max(y, d.Y));
                    var alpha = Math.Min(1, ca) * opacity * Math.Min(1, cov);
                    if (alpha <= 0) continue;
                    var o = (y * _w + x) * 4;
                    if (alpha >= 0.999)
                    {
                        _pixels[o] = (byte)(cb + 0.5); _pixels[o + 1] = (byte)(cg + 0.5); _pixels[o + 2] = (byte)(cr + 0.5);
                    }
                    else
                    {
                        _pixels[o] = (byte)Math.Round(cb * alpha + _pixels[o] * (1 - alpha));
                        _pixels[o + 1] = (byte)Math.Round(cg * alpha + _pixels[o + 1] * (1 - alpha));
                        _pixels[o + 2] = (byte)Math.Round(cr * alpha + _pixels[o + 2] * (1 - alpha));
                    }
                }
            }
        }

        /// <summary>渐变填充：水平从左色到右色，整体透明度单独给出（设计规范：底色透明度 30%）。</summary>
        private void RenderGradient(Rect rect, Argb from, Argb to, double radius, double alpha)
        {
            var d = Device(rect);
            if (d.IsEmpty || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            var rr = radius * _scale;
            var span = Math.Max(1, d.W);
            for (var y = y0; y < y1; y++)
            {
                SolidColumns(y, d, rr, out var sa, out var sb);
                for (var x = x0; x < x1; x++)
                {
                    var cov = x >= sa && x < sb ? 1.0 : RoundedCoverage(x, y, d, rr);
                    if (cov <= 0) continue;
                    var t = Math.Min(1.0, Math.Max(0.0, (x + 0.5 - d.X) / span));
                    var c = new Argb(255,
                        (byte)Math.Round(from.R + (to.R - from.R) * t),
                        (byte)Math.Round(from.G + (to.G - from.G) * t),
                        (byte)Math.Round(from.B + (to.B - from.B) * t));
                    Blend(x, y, c, cov * alpha);
                }
            }
        }

        private void StrokeRect(Rect rect, Argb color, double width, double radius)
        {
            var d = Device(rect);
            if (d.IsEmpty || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            var w = Math.Max(1.0, width * _scale);
            var rr = radius * _scale;
            var inner = new Rect(d.X + w, d.Y + w, d.W - 2 * w, d.H - 2 * w);
            var innerRr = Math.Max(0, rr - w);
            for (var y = y0; y < y1; y++)
            {
                // 描边只落在外框与内框之间：整像素完全在内框里的那一段覆盖率为 0，整段跳过。
                int ha = x1, hb = x1;
                if (!inner.IsEmpty)
                {
                    SolidColumns(y, inner, innerRr, out ha, out hb);
                    ha = Math.Max(ha, x0); hb = Math.Min(hb, x1);
                    if (hb <= ha) { ha = x1; hb = x1; }
                }
                for (var x = x0; x < x1; x++)
                {
                    if (x == ha) { x = hb - 1; continue; }
                    var outer = RoundedCoverage(x, y, d, rr);
                    if (outer <= 0) continue;
                    var inside = inner.IsEmpty ? 0.0 : RoundedCoverage(x, y, inner, innerRr);
                    var cov = Math.Max(0, outer - inside);
                    if (cov > 0) Blend(x, y, color, cov);
                }
            }
        }

        private void StrokePath(List<(double X, double Y)> points, Argb color, double width)
        {
            if (points == null || points.Count < 2) return;
            var w = Math.Max(1.0, width * _scale);
            var clipDev = ClipInDevicePixels();
            for (var i = 0; i < points.Count - 1; i++)
            {
                var x1 = points[i].X * _scale - _regionOffsetX; var y1 = points[i].Y * _scale - _regionOffsetY;
                var x2 = points[i + 1].X * _scale - _regionOffsetX; var y2 = points[i + 1].Y * _scale - _regionOffsetY;
                var minX = (int)Math.Floor(Math.Min(x1, x2) - w);
                var maxX = (int)Math.Ceiling(Math.Max(x1, x2) + w);
                var minY = (int)Math.Floor(Math.Min(y1, y2) - w);
                var maxY = (int)Math.Ceiling(Math.Max(y1, y2) + w);
                minX = Math.Max(minX, Math.Max(0, (int)Math.Round(clipDev.X))); maxX = Math.Min(maxX, Math.Min(_w, (int)Math.Round(clipDev.Right)));
                minY = Math.Max(minY, Math.Max(0, (int)Math.Round(clipDev.Y))); maxY = Math.Min(maxY, Math.Min(_h, (int)Math.Round(clipDev.Bottom)));
                var dx = x2 - x1; var dy = y2 - y1;
                var len2 = dx * dx + dy * dy;
                var reach = w / 2 + 1;
                for (var py = minY; py < maxY; py++)
                {
                    // 斜线的外接框大部分像素离线段很远：每行只扫线段在这一行附近的那一小段。
                    int ra = minX, rb = maxX;
                    if (Math.Abs(dy) > 1e-6)
                    {
                        var ta = (py - reach - y1) / dy; var tb = (py + 1 + reach - y1) / dy;
                        var xa = x1 + dx * Math.Max(0, Math.Min(1, Math.Min(ta, tb)));
                        var xb = x1 + dx * Math.Max(0, Math.Min(1, Math.Max(ta, tb)));
                        ra = Math.Max(minX, (int)Math.Floor(Math.Min(xa, xb) - reach));
                        rb = Math.Min(maxX, (int)Math.Ceiling(Math.Max(xa, xb) + reach));
                    }
                    for (var px = ra; px < rb; px++)
                    {
                        var cov = SegmentCoverage(px + 0.5, py + 0.5, x1, y1, dx, dy, len2, w / 2);
                        if (cov > 0) Blend(px, py, color, cov);
                    }
                }
            }
        }

        private const int Subsamples = 4;

        private static double RoundedCoverage(int px, int py, Rect r, double radius)
        {
            var hits = 0;
            for (var sy = 0; sy < Subsamples; sy++)
                for (var sx = 0; sx < Subsamples; sx++)
                {
                    var x = px + (sx + 0.5) / Subsamples;
                    var y = py + (sy + 0.5) / Subsamples;
                    if (InsideRounded(x, y, r, radius)) hits++;
                }
            return hits / (double)(Subsamples * Subsamples);
        }

        private static bool InsideRounded(double x, double y, Rect r, double radius)
        {
            if (x < r.X || x > r.Right || y < r.Y || y > r.Bottom) return false;
            if (radius <= 0) return true;
            var cx = Math.Min(Math.Max(x, r.X + radius), r.Right - radius);
            var cy = Math.Min(Math.Max(y, r.Y + radius), r.Bottom - radius);
            var dx = x - cx; var dy = y - cy;
            return dx * dx + dy * dy <= radius * radius;
        }

        private static double SegmentCoverage(double px, double py, double x1, double y1, double dx, double dy, double len2, double halfWidth)
        {
            double t = 0;
            if (len2 > 1e-9) t = Math.Max(0, Math.Min(1, ((px - x1) * dx + (py - y1) * dy) / len2));
            var cx = x1 + dx * t; var cy = y1 + dy * t;
            var dist = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
            var edge = halfWidth;
            if (dist <= edge - 0.5) return 1;
            if (dist >= edge + 0.5) return 0;
            return edge + 0.5 - dist;
        }

        private void SoftShadow(Rect rect, Shadow shadow, double radius)
        {
            if (shadow.Blur <= 0) return;
            var d = Device(rect.Offset(shadow.OffsetX, shadow.OffsetY));
            if (d.IsEmpty || !PixelBounds(d, out var x0, out var y0, out var x1, out var y1)) return;
            var blur = Math.Max(1.0, shadow.Blur * _scale);
            var rr = radius * _scale;
            var color = new Argb(0, 0, 0, 0);
            if (color.A == 0) return;   // 阴影色的不透明度为 0 时整块不落像素，不必逐像素计算
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    // 以矩形边缘向内衰减近似高斯模糊：离边缘超过模糊半径的像素贡献为 0，直接跳过
                    var edge = EdgeDistance(x + 0.5, y + 0.5, d, rr);
                    if (edge >= blur) continue;
                    var cov = RoundedCoverage(x, y, d, rr);
                    if (cov <= 0) continue;
                    Blend(x, y, color, cov * shadow.Opacity * (1 - edge / blur) * 0.9);
                }
        }

        private static double EdgeDistance(double x, double y, Rect r, double radius)
        {
            var d = Math.Min(Math.Min(x - r.X, r.Right - x), Math.Min(y - r.Y, r.Bottom - y));
            if (radius <= 0) return Math.Max(0, d);
            var cx = Math.Min(Math.Max(x, r.X + radius), r.Right - radius);
            var cy = Math.Min(Math.Max(y, r.Y + radius), r.Bottom - radius);
            if (cx > r.X + radius - 0.001 && cx < r.Right - radius + 0.001 &&
                cy > r.Y + radius - 0.001 && cy < r.Bottom - radius + 0.001) return Math.Max(0, d);
            var dx = x - cx; var dy = y - cy;
            return Math.Max(0, radius - Math.Sqrt(dx * dx + dy * dy));
        }

        private void RenderText(DrawCommand cmd)
        {
            var clip = Visible(Device(cmd.Rect));
            if (clip.IsEmpty || string.IsNullOrEmpty(cmd.Text)) return;
            var style = cmd.Style;
            var px = style.Size * _scale;
            // 小于 4 设备像素的字形无法辨认，直接跳过落像素（缩略图或被极度压缩的页面）
            if (px < 4) return;
            var lines = cmd.LineHeight > 0
                ? TextMeasure.Wrap(cmd.Text, style, cmd.Rect.W)
                : new List<string> { cmd.Text };
            var lineH = (cmd.LineHeight > 0 ? cmd.LineHeight : style.Size * style.LineHeight) * _scale;
            var total = lines.Count * lineH;
            var top = cmd.Rect.Y * _scale;
            if (cmd.VAlign == TextVerticalAlign.Middle) top = (cmd.Rect.Y + cmd.Rect.H / 2) * _scale - total / 2;
            else if (cmd.VAlign == TextVerticalAlign.Bottom) top = cmd.Rect.Bottom * _scale - total;
            top -= _regionOffsetY;

            for (var li = 0; li < lines.Count; li++)
            {
                var text = lines[li];
                var w = TextMeasure.Width(text, style) * _scale;
                var x0 = cmd.Rect.X * _scale;
                if (cmd.Align == TextAlign.Center) x0 = cmd.Rect.X * _scale + (cmd.Rect.W * _scale - w) / 2;
                else if (cmd.Align == TextAlign.Right) x0 = cmd.Rect.Right * _scale - w;
                x0 -= _regionOffsetX;
                var y0 = top + li * lineH + (lineH - px) / 2;
                DrawString(text, x0, y0, px, cmd.Fill, clip, style.Weight, cmd.Italic, style.Family);
            }
        }

        /// <summary>
        /// 画一段文字：逐字取字体轮廓的覆盖率并混合到画面。
        /// 字体缺失或该字无字形时退化为占位方块——可见且不乱码，不会静默丢字。
        /// 粗体没有单独的粗体字体，用横向加宽的粗体字形（见 <see cref="CjkFont.BoldMask"/>）。
        /// </summary>
        private void DrawString(string text, double x0, double y0, double px, Argb color, Rect clip, int weight = 400, bool italic = false, string family = null)
        {
            var fallback = CjkFont.Default;
            var chosen = family == null ? null : FontBook.Find(family);
            var cx = x0;
            var size = (int)Math.Round(px);
            var bold = weight >= Tokens.WeightSemibold;
            int clipX0 = Math.Max(0, (int)Math.Ceiling(clip.X)), clipX1 = Math.Min(_w, (int)Math.Ceiling(clip.Right));
            int clipY0 = Math.Max(0, (int)Math.Ceiling(clip.Y)), clipY1 = Math.Min(_h, (int)Math.Ceiling(clip.Bottom));
            int cb = color.B, cg = color.G, cr = color.R, ca = color.A;
            foreach (var ch in text)
            {
                var w = TextMeasure.Advance(ch, px / _scale, 400, family) * _scale;
                // 指定的字体里有这个字就用它，否则用默认字体（中文字体里没有的符号、西文字体里没有的汉字）。
                var font = chosen != null && chosen.Has(ch) ? chosen : fallback;
                var hasGlyph = font != null && font.Has(ch);
                var mask = hasGlyph ? (bold ? font.BoldMask(ch, size) : font.Mask(ch, size)) : null;
                if (mask != null && mask.Width > 0 && mask.Height > 0)
                {
                    // 基线取行顶下方 0.88 个字号：汉字方框居中，字母的上下伸部仍在行内。
                    var baseline = y0 + px * 0.88;
                    var ox = (int)Math.Floor(cx) + mask.Left;
                    var oy = (int)Math.Floor(baseline) + mask.Top;
                    var cov = mask.Coverage;
                    for (var my = 0; my < mask.Height; my++)
                    {
                        var py = oy + my;
                        if (py < clipY0 || py >= clipY1) continue;
                        // 斜体：没有单独的斜体字形，按离基线的高度做水平错切（约 11°）。
                        var rowX = ox + (italic ? (int)Math.Round((baseline - py) * 0.2) : 0);
                        int m0 = Math.Max(0, clipX0 - rowX), m1 = Math.Min(mask.Width, clipX1 - rowX);
                        var src = my * mask.Width + m0;
                        var dst = (py * _w + rowX + m0) * 4;
                        for (var mx = m0; mx < m1; mx++, src++, dst += 4)
                        {
                            int c = cov[src];
                            if (c == 0) continue;
                            var a = (c * ca + 127) / 255;
                            if (a >= 255) { _pixels[dst] = (byte)cb; _pixels[dst + 1] = (byte)cg; _pixels[dst + 2] = (byte)cr; continue; }
                            var ia = 255 - a;
                            _pixels[dst] = (byte)((cb * a + _pixels[dst] * ia + 127) / 255);
                            _pixels[dst + 1] = (byte)((cg * a + _pixels[dst + 1] * ia + 127) / 255);
                            _pixels[dst + 2] = (byte)((cr * a + _pixels[dst + 2] * ia + 127) / 255);
                        }
                    }
                    cx += w;
                    continue;
                }
                if (hasGlyph)
                {
                    // 空白字符（空格、不换行空格等）在字体里有字形但没有轮廓：只推进光标，不画任何东西。
                    cx += w;
                    continue;
                }
                var block = Intersect(new Rect(cx + 1, y0 + px * 0.2, Math.Max(2, w - 2), px * 0.62), clip);
                if (!block.IsEmpty)
                    for (var y = (int)Math.Floor(block.Y); y < (int)Math.Ceiling(block.Bottom); y++)
                        for (var x = (int)Math.Floor(block.X); x < (int)Math.Ceiling(block.Right); x++)
                            Blend(x, y, color, 0.7);
                cx += w;
            }
        }

        /// <summary>
        /// 导出 PNG（真彩色 8 位、无交错）：每行前置过滤字节 0，数据经 zlib 压缩。
        /// 走查截图与设计稿核对都用这一种格式，任何图像工具可直接打开。
        /// </summary>
        public byte[] ToPng()
        {
            using var ms = new System.IO.MemoryStream(_w * _h);
            void U32(uint v) { ms.WriteByte((byte)(v >> 24)); ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            ms.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A });

            var ihdr = new byte[13];
            ihdr[0] = (byte)(_w >> 24); ihdr[1] = (byte)(_w >> 16); ihdr[2] = (byte)(_w >> 8); ihdr[3] = (byte)_w;
            ihdr[4] = (byte)(_h >> 24); ihdr[5] = (byte)(_h >> 16); ihdr[6] = (byte)(_h >> 8); ihdr[7] = (byte)_h;
            ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
            WritePngChunk(ms, "IHDR", ihdr, U32);

            var raw = new byte[_h * (1 + _w * 3)];
            for (var y = 0; y < _h; y++)
            {
                var row = y * (1 + _w * 3);
                raw[row] = 0;
                for (var x = 0; x < _w; x++)
                {
                    var i = (y * _w + x) * 4;
                    raw[row + 1 + x * 3] = _pixels[i + 2];
                    raw[row + 2 + x * 3] = _pixels[i + 1];
                    raw[row + 3 + x * 3] = _pixels[i];
                }
            }
            WritePngChunk(ms, "IDAT", ZlibDeflate(raw), U32);
            WritePngChunk(ms, "IEND", Array.Empty<byte>(), U32);
            return ms.ToArray();
        }

        private static void WritePngChunk(System.IO.MemoryStream ms, string type, byte[] data, Action<uint> u32)
        {
            u32((uint)data.Length);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            ms.Write(t, 0, 4);
            ms.Write(data, 0, data.Length);
            var crc = Crc32(t, data);
            u32(crc);
        }

        /// <summary>zlib 流（RFC 1950 + 存储型 deflate 块）：无需压缩库，任何 PNG 阅读器都可解。</summary>
        private static byte[] ZlibDeflate(byte[] raw)
        {
            var output = new System.IO.MemoryStream(raw.Length + raw.Length / 8192 + 16);
            output.WriteByte(0x78);
            output.WriteByte(0x01);
            var offset = 0;
            while (offset < raw.Length)
            {
                var n = Math.Min(65535, raw.Length - offset);
                output.WriteByte((byte)(offset + n >= raw.Length ? 1 : 0));
                output.WriteByte((byte)(n & 0xFF));
                output.WriteByte((byte)(n >> 8));
                output.WriteByte((byte)(~n & 0xFF));
                output.WriteByte((byte)((~n >> 8) & 0xFF));
                output.Write(raw, offset, n);
                offset += n;
            }
            uint a = 1, b = 0;
            foreach (var v in raw)
            {
                a = (a + v) % 65521;
                b = (b + a) % 65521;
            }
            // Adler-32 为 4 字节大端：高 16 位是 b，低 16 位是 a（RFC 1950 §9）
            output.WriteByte((byte)(b >> 8));
            output.WriteByte((byte)b);
            output.WriteByte((byte)(a >> 8));
            output.WriteByte((byte)a);
            return output.ToArray();
        }

        private static uint Crc32(byte[] type, byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in type) crc = CrcStep(crc, b);
            foreach (var b in data) crc = CrcStep(crc, b);
            return crc ^ 0xFFFFFFFFu;
        }

        private static uint CrcStep(uint crc, byte b)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            return crc;
        }

        /// <summary>两个同尺寸栅格的像素相似度（0—1，1 表示完全一致）。</summary>
        public static double Similarity(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 0;
            var diff = 0L;
            var n = 0L;
            for (var i = 0; i < a.Length; i += 4)
            {
                diff += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
                n += 3 * 255;
            }
            return 1.0 - diff / (double)n;
        }
    }
}