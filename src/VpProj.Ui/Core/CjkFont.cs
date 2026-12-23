using System;
using System.Collections.Generic;
using System.IO;

namespace VpProj.Ui.Core
{
    /// <summary>
    /// 中文字形：从 TrueType 轮廓（glyf/loca/cmap/hmtx）取出字形点阵，按字号栅格化为覆盖率。
    /// 只实现界面层用得到的部分——二次曲线轮廓、复合字形、水平度量；不做排版整形（Kashida 之类不在此处）。
    /// 字体随产物携带（VpProjCJK-Regular.ttf）；缺失时退回系统字体目录里的同族字体，再缺失则由调用方绘制占位块。
    /// </summary>
    public sealed class CjkFont
    {
        private static readonly Lazy<CjkFont> LazyDefault = new Lazy<CjkFont>(() => LoadDefault());

        public static CjkFont Default => LazyDefault.Value;

        private readonly Dictionary<int, int> _cmap = new Dictionary<int, int>(8192);
        private readonly Dictionary<int, byte[]> _outlines;      // 字形号 → 轮廓指令（缓存）
        private readonly Dictionary<long, GlyphMask> _masks;     // (字形号, 像素高) → 覆盖率位图
        private readonly int[] _locaArray;
        private readonly int _numGlyphs;
        private readonly int _unitsPerEm;
        private readonly int _numHMetrics;
        private readonly double _ascent;
        private readonly double _descent;

        private static class ContourDebug
        {
            public static int Count;
        }

        /// <summary>从字体文件读一个字面；faceOffset 是字面的表目录在文件里的位置（单字面文件为 0，集合文件取自其目录）。没有 TrueType 轮廓时返回 null。</summary>
        public static CjkFont FromFile(string path, int faceOffset)
        {
            var font = new CjkFont(File.ReadAllBytes(path), faceOffset);
            return font._cmap.Count > 0 && font.Tables.ContainsKey("glyf") ? font : null;
        }

        private CjkFont(byte[] font, int faceOffset = -1)
        {
            Data = font;
            _outlines = new Dictionary<int, byte[]>(4096);
            _masks = new Dictionary<long, GlyphMask>(4096);
            var tables = ReadTableDirectory(font, faceOffset);
            foreach (var kv in tables) Tables[kv.Key] = kv.Value;
            foreach (var needed in new[] { "head", "hhea", "maxp", "cmap", "loca", "glyf", "hmtx" })
                if (!Tables.ContainsKey(needed)) throw new InvalidDataException("字体缺少 " + needed + " 表");
            _unitsPerEm = ReadInt16(Tables["head"], 18);
            _ascent = ReadInt16(Tables["hhea"], 4);
            _descent = ReadInt16(Tables["hhea"], 6);
            _numGlyphs = ReadInt16(Tables["maxp"], 4);
            _numHMetrics = ReadUInt16(Tables["hhea"], 34);
            BuildCmap(Tables["cmap"]);
            _locaArray = BuildLoca(Tables["head"], Tables["loca"], Tables["glyf"].Length);
        }

        /// <summary>字体原始字节（用于嵌入加载失败的诊断）。</summary>
        private byte[] Data { get; }

        private Dictionary<string, byte[]> Tables { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        /// <summary>字面名称（来自 name 表第 1 号记录，缺失时为空）。</summary>
        public string FamilyName { get; private set; } = string.Empty;

        /// <summary>字符是否有真实轮廓。</summary>
        public bool Has(char ch) => _cmap.ContainsKey(ch);

        /// <summary>字符前进量（设计单位转像素：em 的千分比 × 字号）。</summary>
        public double Advance(char ch, double pixelSize)
        {
            var gid = GlyphFor(ch);
            if (gid < 0) return pixelSize;
            // hmtx：前 numberOfHMetrics 个字形各有 advance+lsb，其后的字形共用最后一个 advance。
            var hmtx = Tables["hmtx"];
            var index = Math.Min(gid, Math.Max(0, _numHMetrics - 1));
            if (index * 4 + 1 >= hmtx.Length) return pixelSize;
            var advance = ReadUInt16(hmtx, index * 4);
            return advance * pixelSize / _unitsPerEm;
        }

        /// <summary>
        /// 取该字在该像素高的覆盖率位图：位图为 Width×Height，值 0—255。
        /// 返回 Position（相对基线左上角）告诉调用方从哪一笔开始贴。
        /// </summary>
        public GlyphMask Mask(char ch, int pixelHeight)
        {
            var gid = GlyphFor(ch);
            if (gid < 0) return null;
            var key = ((long)gid << 32) | (uint)pixelHeight;
            lock (_masks)
            {
                if (_masks.TryGetValue(key, out var cached)) return cached;
                var mask = Rasterize(gid, pixelHeight);
                if (Environment.GetEnvironmentVariable("VP_FONT_DEBUG") == "1")
                    Console.Error.WriteLine($"[font] {ch} gid={gid} contours={ContourDebug.Count} mask={mask.Width}x{mask.Height} nz={CountNonZero(mask)}");
                _masks[key] = mask;
                return mask;
            }
        }

        /// <summary>单行文本宽度（像素）。</summary>
        public double Measure(string text, double pixelSize)
        {
            var w = 0.0;
            foreach (var ch in text) w += Advance(ch, pixelSize);
            return w;
        }

        /// <summary>字形外包高度（像素），用于给一段文字留出行高。</summary>
        public double LineHeight(double pixelSize) => (_ascent - _descent) * pixelSize / _unitsPerEm;

        /// <summary>基线上方高度（像素）。</summary>
        public double Ascent(double pixelSize) => _ascent * pixelSize / _unitsPerEm;

        private int GlyphFor(char ch)
        {
            if (_cmap.TryGetValue(ch, out var gid)) return gid;
            if (ch >= 0xFF01 && ch <= 0xFF5E) return -1; // 全角标点没有单独字形时由调用方退化处理
            return -1;
        }

        // ---------------------------------------------------------------- 加载

        /// <summary>按“随产物携带 → 系统字体”的顺序找一份可用的中文字面。</summary>
        public static CjkFont LoadDefault()
        {
            foreach (var path in Candidates())
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var font = new CjkFont(File.ReadAllBytes(path));
                    if (font._cmap.Count > 0 && font.Tables.ContainsKey("glyf")) return font;
                }
                catch (Exception ex)
                {
                    // 单个候选不可用不影响其它候选：字体只是呈现资源，缺失时退化为占位块。
                    Console.Error.WriteLine("[font] " + path + " → " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            return null;
        }

        private static IEnumerable<string> Candidates()
        {
            var home = AppContext.BaseDirectory;
            yield return Path.Combine(home, "fonts", "VpProjCJK-Regular.ttf");
            yield return Path.Combine(home, "VpProjCJK-Regular.ttf");
            // 系统字体兜底：两端各取自己系统里常见的中文字面。
            yield return "/System/Library/Fonts/PingFang.ttc";
            yield return "/System/Library/Fonts/STHeiti Light.ttc";
            yield return @"C:\Windows\Fonts\msyh.ttc";
            yield return @"C:\Windows\Fonts\simhei.ttf";
            yield return "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc";
            yield return "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc";
        }

        private static Dictionary<string, byte[]> ReadTableDirectory(byte[] font, int faceOffset = -1)
        {
            // TrueType 集合（.ttc）首 4 字节为 'ttcf'：取第一个字面（简体中文系统字面都在首位或由调用方另行选择）。
            var offset = 0;
            if (font.Length > 12 && font[0] == 't' && font[1] == 't' && font[2] == 'c' && font[3] == 'f')
                offset = (int)ReadUInt32(font, 12);
            if (faceOffset >= 0 && faceOffset + 12 <= font.Length) offset = faceOffset;
            var numTables = ReadUInt16(font, offset + 4);
            var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (var i = 0; i < numTables; i++)
            {
                var rec = offset + 12 + i * 16;
                var tag = new string(new[] { (char)font[rec], (char)font[rec + 1], (char)font[rec + 2], (char)font[rec + 3] });
                var tableOffset = (int)ReadUInt32(font, rec + 8);
                var length = (int)ReadUInt32(font, rec + 12);
                if (tableOffset < 0 || length < 0 || tableOffset + length > font.Length) continue;
                var bytes = new byte[length];
                Buffer.BlockCopy(font, tableOffset, bytes, 0, length);
                tables[tag] = bytes;
            }
            return tables;
        }

        private void BuildCmap(byte[] cmap)
        {
            var count = ReadUInt16(cmap, 2);
            var best = -1;
            var bestScore = -1;
            for (var i = 0; i < count; i++)
            {
                var rec = 4 + i * 8;
                var platform = ReadUInt16(cmap, rec);
                var encoding = ReadUInt16(cmap, rec + 2);
                var offset = (int)ReadUInt32(cmap, rec + 4);
                var format = ReadUInt16(cmap, offset);
                // 优先 Unicode BMP / UCS-4 子表；format 12 覆盖 BMP 以外，format 4 覆盖 BMP。
                var score = (platform == 3 && (encoding == 1 || encoding == 10)) ? 100 : (platform == 0 ? 80 : 10);
                score += format == 12 ? 20 : format == 4 ? 10 : 0;
                if (score > bestScore && (format == 4 || format == 12))
                {
                    best = offset; bestScore = score;
                }
            }
            if (best < 0) return;
            var format12 = ReadUInt16(cmap, best) == 12;
            if (format12)
            {
                var groups = (int)ReadUInt32(cmap, best + 12);
                for (var g = 0; g < groups; g++)
                {
                    var rec = best + 16 + g * 12;
                    var start = (int)ReadUInt32(cmap, rec);
                    var end = (int)ReadUInt32(cmap, rec + 4);
                    var gid = (int)ReadUInt32(cmap, rec + 8);
                    for (var c = start; c <= end && c <= 0xFFFF; c++) _cmap[c] = gid + (c - start);
                }
                return;
            }
            var segCount = ReadUInt16(cmap, best + 6) / 2;
            var endCodes = best + 14;
            var startCodes = endCodes + segCount * 2 + 2;
            var idDeltas = startCodes + segCount * 2;
            var idRangeOffsets = idDeltas + segCount * 2;
            for (var s = 0; s < segCount; s++)
            {
                var end = ReadUInt16(cmap, endCodes + s * 2);
                var start = ReadUInt16(cmap, startCodes + s * 2);
                var delta = (short)ReadUInt16(cmap, idDeltas + s * 2);
                var rangeOffset = ReadUInt16(cmap, idRangeOffsets + s * 2);
                for (var c = start; c <= end && c != 0xFFFF; c++)
                {
                    int gid;
                    if (rangeOffset == 0) gid = (c + delta) & 0xFFFF;
                    else
                    {
                        var index = idRangeOffsets + s * 2 + rangeOffset + (c - start) * 2;
                        if (index + 1 >= cmap.Length) continue;
                        gid = ReadUInt16(cmap, index);
                        if (gid != 0) gid = (gid + delta) & 0xFFFF;
                    }
                    if (gid != 0) _cmap[c] = gid;
                }
            }
        }

        private static int CountNonZero(GlyphMask m)
        {
            var n = 0;
            foreach (var b in m.Coverage) if (b > 0) n++;
            return n;
        }

        private int[] BuildLoca(byte[] head, byte[] loca, int glyfLength)
        {
            var longFormat = ReadInt16(head, 50) == 1;
            var locaArray = new int[_numGlyphs + 1];
            for (var i = 0; i <= _numGlyphs; i++)
                locaArray[i] = longFormat ? (int)ReadUInt32(loca, i * 4) : ReadUInt16(loca, i * 2) * 2;
            if (locaArray[_numGlyphs] > glyfLength) locaArray[_numGlyphs] = glyfLength;
            return locaArray;
        }

        // ---------------------------------------------------------------- 轮廓

        /// <summary>取字形轮廓（二次曲线按原样保留，栅格化时再细分）。</summary>
        private List<Contour> Outline(int gid, int depth = 0)
        {
            var contours = new List<Contour>(8);
            var glyf = Tables["glyf"] ?? throw new InvalidOperationException("字体缺少 glyf 表");
            if (gid < 0 || gid >= _numGlyphs || depth > 8) return contours;
            var start = _locaArray[gid];
            var end = _locaArray[gid + 1];
            if (Environment.GetEnvironmentVariable("VP_FONT_DEBUG") == "1")
                Console.Error.WriteLine($"[outline] gid={gid} depth={depth} start={start} end={end} len={glyf.Length} hdr={(start + 10 <= glyf.Length ? ReadInt16(glyf, start).ToString() : "oob")}");
            if (start < 0 || start + 10 > glyf.Length || start > end) return contours;
            if (end > glyf.Length) end = glyf.Length;
            if (end == start) return contours;
            var numberOfContours = ReadInt16(glyf, start);
            if (numberOfContours >= 0)
            {
                var p = start + 10;
                var endPts = new int[numberOfContours];
                for (var i = 0; i < numberOfContours; i++) { endPts[i] = ReadUInt16(glyf, p); p += 2; }
                var instructionLength = ReadUInt16(glyf, p); p += 2 + instructionLength;
                var pointCount = numberOfContours == 0 ? 0 : endPts[numberOfContours - 1] + 1;
                var flags = new byte[pointCount];
                for (var i = 0; i < pointCount;)
                {
                    if (p >= glyf.Length) break;
                    var flag = glyf[p++];
                    flags[i++] = flag;
                    if ((flag & 8) != 0)
                    {
                        if (p >= glyf.Length) break;
                        var repeat = glyf[p++];
                        for (var r = 0; r < repeat && i < pointCount; r++) flags[i++] = flag;
                    }
                }
                var xs = new int[pointCount];
                var ys = new int[pointCount];
                var x = 0;
                for (var i = 0; i < pointCount; i++)
                {
                    var flag = flags[i];
                    if ((flag & 2) != 0) { if (p >= glyf.Length) break; x += (flag & 16) != 0 ? glyf[p] : -glyf[p]; p++; }
                    else if ((flag & 16) == 0) { if (p + 1 >= glyf.Length) break; x += ReadInt16(glyf, p); p += 2; }
                    xs[i] = x;
                }
                var y = 0;
                for (var i = 0; i < pointCount; i++)
                {
                    var flag = flags[i];
                    if ((flag & 4) != 0) { if (p >= glyf.Length) break; y += (flag & 32) != 0 ? glyf[p] : -glyf[p]; p++; }
                    else if ((flag & 32) == 0) { if (p + 1 >= glyf.Length) break; y += ReadInt16(glyf, p); p += 2; }
                    ys[i] = y;
                }
                var first = 0;
                foreach (var last in endPts)
                {
                    var contour = new Contour();
                    for (var i = first; i <= last && i < pointCount; i++)
                        contour.Points.Add(new GlyphPoint(xs[i], ys[i], (flags[i] & 1) != 0));
                    if (contour.Points.Count >= 2) contours.Add(contour);
                    first = last + 1;
                }
                return contours;
            }

            // 复合字形：按组件依次递归取轮廓，按变换矩阵与偏移拼接。
            var q = start + 10;
            while (q + 4 <= end)
            {
                var flags = ReadUInt16(glyf, q); q += 2;
                var componentGid = ReadUInt16(glyf, q); q += 2;
                double dx, dy;
                if ((flags & 1) != 0)
                {
                    if (q + 3 > end) break;
                    dx = ReadInt16(glyf, q); dy = ReadInt16(glyf, q + 2); q += 4;
                }
                else
                {
                    if (q + 1 > end) break;
                    dx = (sbyte)glyf[q]; dy = (sbyte)glyf[q + 1]; q += 2;
                }
                double a = 1, b = 0, c = 0, d = 1;
                if ((flags & 8) != 0) { if (q + 1 >= end) break; a = d = ReadInt16(glyf, q) / 16384.0; q += 2; }
                else if ((flags & 0x40) != 0) { if (q + 3 >= end) break; a = ReadInt16(glyf, q) / 16384.0; d = ReadInt16(glyf, q + 2) / 16384.0; q += 4; }
                else if ((flags & 0x80) != 0)
                {
                    if (q + 7 >= end) break;
                    a = ReadInt16(glyf, q) / 16384.0; b = ReadInt16(glyf, q + 2) / 16384.0;
                    c = ReadInt16(glyf, q + 4) / 16384.0; d = ReadInt16(glyf, q + 6) / 16384.0; q += 8;
                }
                foreach (var child in Outline(componentGid, depth + 1))
                {
                    var moved = new Contour();
                    foreach (var pt in child.Points)
                        moved.Points.Add(new GlyphPoint(a * pt.X + c * pt.Y + dx, b * pt.X + d * pt.Y + dy, pt.OnCurve));
                    contours.Add(moved);
                }
                if ((flags & 0x20) == 0) break; // 无 MORE_COMPONENTS 位则组件结束
            }
            return contours;
        }

        // ---------------------------------------------------------------- 栅格化

        /// <summary>
        /// 粗体字形：没有单独的粗体字体，把常规字形的每一笔向右加宽约 1/22 字号（16px 字约 0.7 像素，44px 字约 2 像素）。
        /// 只做横向加宽——横笔画的上下边缘保持原样清晰，不会像“整体偏移再叠一遍”那样把字涂糊。
        /// </summary>
        public GlyphMask BoldMask(char ch, int pixelHeight)
        {
            var gid = GlyphFor(ch);
            if (gid < 0) return null;
            var key = ((long)gid << 32) | (uint)pixelHeight | 0x40000000u;
            lock (_masks)
            {
                if (_masks.TryGetValue(key, out var cached)) return cached;
            }
            var regular = Mask(ch, pixelHeight);
            GlyphMask bold = regular;
            if (regular != null && regular.Width > 0 && regular.Height > 0)
            {
                var extra = Math.Max(0.6, pixelHeight / 22.0);
                var whole = (int)Math.Floor(extra);
                var frac = extra - whole;
                var grow = whole + (frac > 0 ? 1 : 0);
                var w = regular.Width + grow;
                var cov = new byte[w * regular.Height];
                for (var y = 0; y < regular.Height; y++)
                    for (var x = 0; x < w; x++)
                    {
                        var best = 0.0;
                        for (var k = 0; k <= whole; k++)
                        {
                            var sx = x - k;
                            if (sx >= 0 && sx < regular.Width) best = Math.Max(best, regular.Coverage[y * regular.Width + sx]);
                        }
                        var fx = x - whole - 1;
                        if (frac > 0 && fx >= 0 && fx < regular.Width)
                        {
                            // 小数部分：最右边那一列按比例叠加到相邻像素上
                            var near = x - whole >= 0 && x - whole < regular.Width ? regular.Coverage[y * regular.Width + x - whole] : 0;
                            best = Math.Max(best, Math.Min(255.0, near + regular.Coverage[y * regular.Width + fx] * frac));
                        }
                        cov[y * w + x] = (byte)best;
                    }
                bold = new GlyphMask(regular.Left - grow / 2, regular.Top, w, regular.Height, cov);
            }
            lock (_masks) { _masks[key] = bold; }
            return bold;
        }

        /// <summary>
        /// 字形光栅化：逐像素行取若干条子扫描线，每条扫描线按非零绕数求出“在字形内”的区间，
        /// 再把区间与各像素的重叠长度累加成覆盖率。横向是精确面积、纵向是多重采样，
        /// 边缘比逐点采样更锐利，也不需要事后再做平滑（事后平滑会把字涂糊）。
        /// </summary>
        private GlyphMask Rasterize(int gid, int pixelHeight)
        {
            var contours = Outline(gid);
            ContourDebug.Count = contours.Count;
            if (contours.Count == 0) return new GlyphMask(0, 0, 0, 0, Array.Empty<byte>());
            var scale = pixelHeight / (double)_unitsPerEm;
            var polys = new List<List<PointF>>(contours.Count);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            var edgeCount = 0;
            foreach (var contour in contours)
            {
                var pts = Flatten(contour);
                if (pts.Count < 3) continue;
                foreach (var pt in pts)
                {
                    minX = Math.Min(minX, pt.X); maxX = Math.Max(maxX, pt.X);
                    minY = Math.Min(minY, pt.Y); maxY = Math.Max(maxY, pt.Y);
                }
                polys.Add(pts);
                edgeCount += pts.Count;
            }
            if (polys.Count == 0) return new GlyphMask(0, 0, 0, 0, Array.Empty<byte>());

            var left = (int)Math.Floor(minX * scale) - 1;
            var right = (int)Math.Ceiling(maxX * scale) + 1;
            var top = (int)Math.Floor(-maxY * scale) - 1;
            var bottom = (int)Math.Ceiling(-minY * scale) + 1;
            var w = Math.Max(1, right - left);
            var h = Math.Max(1, bottom - top);
            var coverage = new byte[w * h];

            // 边换算到位图坐标（x 向右、y 向下，原点为位图左上角），只保留非水平边。
            var ex0 = new double[edgeCount]; var ey0 = new double[edgeCount];
            var ex1 = new double[edgeCount]; var ey1 = new double[edgeCount];
            var dir = new int[edgeCount];
            var ne = 0;
            foreach (var pts in polys)
                for (var i = 0; i < pts.Count; i++)
                {
                    var p = pts[i]; var q = pts[(i + 1) % pts.Count];
                    double px = p.X * scale - left, py = -p.Y * scale - top, qx = q.X * scale - left, qy = -q.Y * scale - top;
                    if (py == qy) continue;
                    if (py < qy) { ex0[ne] = px; ey0[ne] = py; ex1[ne] = qx; ey1[ne] = qy; dir[ne] = 1; }
                    else { ex0[ne] = qx; ey0[ne] = qy; ex1[ne] = px; ey1[ne] = py; dir[ne] = -1; }
                    ne++;
                }

            // 小字号笔画只有 1—2 像素宽，纵向采样要更密才不丢横笔画。
            var steps = pixelHeight >= 40 ? 5 : pixelHeight >= 20 ? 8 : 15;
            var acc = new double[w];
            var xs = new double[ne]; var ds = new int[ne];
            for (var row = 0; row < h; row++)
            {
                Array.Clear(acc, 0, w);
                var any = false;
                for (var s = 0; s < steps; s++)
                {
                    var sy = row + (s + 0.5) / steps;
                    var nc = 0;
                    for (var e = 0; e < ne; e++)
                    {
                        // 上闭下开：扫描线恰好经过顶点时每条边只算一次。
                        if (ey0[e] <= sy && ey1[e] > sy)
                        {
                            xs[nc] = ex0[e] + (sy - ey0[e]) / (ey1[e] - ey0[e]) * (ex1[e] - ex0[e]);
                            ds[nc] = dir[e];
                            nc++;
                        }
                    }
                    if (nc < 2) continue;
                    // 交点很少（十几个以内），插入排序足够。
                    for (var a = 1; a < nc; a++)
                    {
                        var xv = xs[a]; var dv = ds[a]; var b = a - 1;
                        while (b >= 0 && xs[b] > xv) { xs[b + 1] = xs[b]; ds[b + 1] = ds[b]; b--; }
                        xs[b + 1] = xv; ds[b + 1] = dv;
                    }
                    var winding = 0;
                    for (var c = 0; c < nc - 1; c++)
                    {
                        winding += ds[c];
                        if (winding == 0) continue;
                        double xa = Math.Max(0, xs[c]), xb = Math.Min(w, xs[c + 1]);
                        if (xb <= xa) continue;
                        any = true;
                        int p0 = (int)xa, p1 = Math.Min(w - 1, (int)xb);
                        if (p0 == p1) acc[p0] += xb - xa;
                        else
                        {
                            acc[p0] += p0 + 1 - xa;
                            for (var px = p0 + 1; px < p1; px++) acc[px] += 1;
                            acc[p1] += xb - p1;
                        }
                    }
                }
                if (!any) continue;
                for (var x = 0; x < w; x++)
                {
                    var v = acc[x] / steps;
                    if (v <= 0) continue;
                    if (v > 1) v = 1;
                    // 小字号不做字形微调（hinting），细笔画常常只占半个像素、显得发灰；略微提高中间调让笔画更实。
                    if (pixelHeight < 20) v = Math.Pow(v, 0.8);
                    coverage[row * w + x] = (byte)(v * 255 + 0.5);
                }
            }
            return new GlyphMask(left, top, w, h, coverage);
        }

        /// <summary>
        /// 非零绕数判定。水平线与顶点重合时按“左闭右开”处理并放宽一个极小容差，
        /// 否则汉字的水平笔画（大量顶点正好落在同一 y）会被整段漏掉。
        /// </summary>
        /// <summary>挑出跨过纵坐标 y 的边（与采样点同一行才可能影响绕数）。</summary>
        private static List<(PointF a, PointF b)> RowEdges(List<List<PointF>> polys, double y)
        {
            var row = new List<(PointF, PointF)>(16);
            foreach (var poly in polys)
            {
                for (var i = 0; i < poly.Count; i++)
                {
                    var a = poly[i];
                    var b = poly[(i + 1) % poly.Count];
                    // 与 WindingNumber 的判定条件完全一致：a 在行上方且 b 在行下方，或反之
                    if ((a.Y <= y + Epsilon && b.Y > y + Epsilon) || (a.Y > y + Epsilon && b.Y <= y + Epsilon)) row.Add((a, b));
                }
            }
            return row;
        }

        private static int RowWinding(List<(PointF a, PointF b)> row, double x, double y)
        {
            var winding = 0;
            foreach (var (a, b) in row)
            {
                if (a.Y <= y + Epsilon)
                {
                    if (Cross(a, b, x, y) > 0) winding++;
                }
                else if (Cross(a, b, x, y) < 0) winding--;
            }
            return winding;
        }

        private const double Epsilon = 1e-9;

        private static double Cross(PointF a, PointF b, double x, double y) =>
            (b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y);

        /// <summary>
        /// 展平一条轮廓：TrueType 二次曲线（离点即控制点，两离点之间取中点作为端点）。
        /// 起点取第一个在线点；全部为离点时取首两点中点。
        /// </summary>
        private static List<PointF> Flatten(Contour contour)
        {
            var pts = new List<PointF>(contour.Points.Count * 6);
            var src = contour.Points;
            var n = src.Count;
            if (n == 0) return pts;
            var firstOn = -1;
            for (var i = 0; i < n; i++) if (src[i].OnCurve) { firstOn = i; break; }
            var startPoint = firstOn >= 0
                ? new PointF(src[firstOn].X, src[firstOn].Y)
                : new PointF((src[0].X + src[1 % n].X) / 2, (src[0].Y + src[1 % n].Y) / 2);
            pts.Add(startPoint);
            var cur = startPoint;
            var hasPending = false;
            double px = 0, py = 0;
            for (var k = 1; k <= n; k++)
            {
                var idx = firstOn >= 0 ? (firstOn + k) % n : (k) % n;
                var pt = src[idx];
                if (pt.OnCurve)
                {
                    if (hasPending)
                    {
                        Quad(cur, new PointF(px, py), new PointF(pt.X, pt.Y), 10, pts);
                        hasPending = false;
                    }
                    cur = new PointF(pt.X, pt.Y);
                    pts.Add(cur);
                }
                else
                {
                    var cp = new PointF(pt.X, pt.Y);
                    if (hasPending)
                    {
                        var mid = new PointF((px + cp.X) / 2, (py + cp.Y) / 2);
                        Quad(cur, new PointF(px, py), mid, 10, pts);
                        cur = mid;
                    }
                    px = cp.X; py = cp.Y;
                    hasPending = true;
                }
            }
            if (hasPending) Quad(cur, new PointF(px, py), startPoint, 10, pts);
            return pts;
        }

        private static void Quad(PointF p0, PointF p1, PointF p2, int steps, List<PointF> into)
        {
            for (var i = 1; i <= steps; i++)
            {
                var t = i / (double)steps;
                var u = 1 - t;
                into.Add(new PointF(u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X,
                    u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y));
            }
        }

        // ---------------------------------------------------------------- 读取

        private static int ReadUInt16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

        private static int ReadInt16(byte[] data, int offset) => (short)((data[offset] << 8) | data[offset + 1]);

        private static uint ReadUInt32(byte[] data, int offset) =>
            ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

        private struct GlyphPoint
        {
            public GlyphPoint(double x, double y, bool onCurve) { X = x; Y = y; OnCurve = onCurve; }
            public double X { get; }
            public double Y { get; }
            public bool OnCurve { get; }
        }

        private struct PointF
        {
            public PointF(double x, double y) { X = x; Y = y; }
            public double X { get; }
            public double Y { get; }
        }

        private sealed class Contour
        {
            public List<GlyphPoint> Points { get; } = new List<GlyphPoint>(64);
        }
    }

    /// <summary>一个字的覆盖率位图：Left/Top 为相对基线左上角的偏移（像素，y 向下）。</summary>
    public sealed class GlyphMask
    {
        public GlyphMask(int left, int top, int width, int height, byte[] coverage)
        {
            Left = left; Top = top; Width = width; Height = height; Coverage = coverage;
        }

        public int Left { get; }
        public int Top { get; }
        public int Width { get; }
        public int Height { get; }
        public byte[] Coverage { get; }
    }
}