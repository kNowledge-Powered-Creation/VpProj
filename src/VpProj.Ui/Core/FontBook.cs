using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VpProj.Ui.Core
{
    /// <summary>
    /// 按字体名找系统里装着的字体。只收 TrueType 轮廓（含 glyf 表）的字面——本软件自带的字形栅格器只认这一种；
    /// 找不到、或字体里没有某个字时，一律退回随产物携带的默认字体，所以不会出现缺字方块。
    /// 字体目录在第一次用到“非默认字体”时才扫一遍，只读每个文件的表目录和 name 表。
    /// </summary>
    public static class FontBook
    {
        private sealed class Face
        {
            public string Path;
            public int Offset;
            public int Score;
        }

        private static readonly object Gate = new object();
        private static Dictionary<string, Face> _index;
        private static readonly Dictionary<string, CjkFont> Loaded = new Dictionary<string, CjkFont>(StringComparer.OrdinalIgnoreCase);
        private static string _lastName;
        private static CjkFont _lastFont;

        /// <summary>测试 / 诊断用：额外的字体目录（在系统目录之前扫）。改动后索引重建。</summary>
        public static void UseDirectories(IEnumerable<string> directories)
        {
            lock (Gate)
            {
                _extra = directories == null ? null : new List<string>(directories);
                _index = null;
                Loaded.Clear();
                _lastName = null;
                _lastFont = null;
            }
        }

        private static List<string> _extra;

        /// <summary>这个名字的字体装了没有（且是本软件画得出来的那一类）。</summary>
        public static bool IsInstalled(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return false;
            lock (Gate) return Index().ContainsKey(family.Trim());
        }

        /// <summary>取字体；没装、读不了或名字为空时返回 null（调用方用默认字体）。</summary>
        public static CjkFont Find(string family)
        {
            if (string.IsNullOrEmpty(family)) return null;
            lock (Gate)
            {
                if (ReferenceEquals(family, _lastName) || string.Equals(family, _lastName, StringComparison.Ordinal)) return _lastFont;
                var key = family.Trim();
                if (!Loaded.TryGetValue(key, out var font))
                {
                    font = null;
                    if (Index().TryGetValue(key, out var face))
                    {
                        try { font = CjkFont.FromFile(face.Path, face.Offset); }
                        catch (Exception ex) { Console.Error.WriteLine("[font] " + face.Path + " → " + ex.GetType().Name + ": " + ex.Message); }
                    }
                    Loaded[key] = font;
                }
                _lastName = family;
                _lastFont = font;
                return font;
            }
        }

        private static Dictionary<string, Face> Index()
        {
            if (_index != null) return _index;
            var index = new Dictionary<string, Face>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Directories())
            {
                IEnumerable<string> files;
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    files = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories);
                }
                catch (Exception) { continue; }
                try
                {
                    foreach (var file in files)
                    {
                        var ext = System.IO.Path.GetExtension(file);
                        if (!string.Equals(ext, ".ttf", StringComparison.OrdinalIgnoreCase) && !string.Equals(ext, ".ttc", StringComparison.OrdinalIgnoreCase)) continue;
                        try { Scan(file, index); }
                        catch (Exception) { /* 单个字体文件读不了不影响其它 */ }
                    }
                }
                catch (Exception) { /* 目录中途不可读：已扫到的照用 */ }
            }
            _index = index;
            return index;
        }

        private static IEnumerable<string> Directories()
        {
            if (_extra != null) foreach (var d in _extra) yield return d;
            var windir = Environment.GetEnvironmentVariable("WINDIR");
            if (!string.IsNullOrEmpty(windir)) yield return System.IO.Path.Combine(windir, "Fonts");
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local)) yield return System.IO.Path.Combine(local, "Microsoft", "Windows", "Fonts");
            if (System.IO.Path.DirectorySeparatorChar == '/')
            {
                yield return "/usr/share/fonts";
                yield return "/usr/local/share/fonts";
                var home = Environment.GetEnvironmentVariable("HOME");
                if (!string.IsNullOrEmpty(home))
                {
                    yield return System.IO.Path.Combine(home, ".fonts");
                    yield return System.IO.Path.Combine(home, ".local", "share", "fonts");
                }
            }
        }

        private static void Scan(string file, Dictionary<string, Face> index)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var head = Read(fs, 0, 12);
                if (head == null) return;
                var offsets = new List<int>();
                if (head[0] == 't' && head[1] == 't' && head[2] == 'c' && head[3] == 'f')
                {
                    var count = (int)U32(head, 8);
                    if (count <= 0 || count > 64) return;
                    var table = Read(fs, 12, count * 4);
                    if (table == null) return;
                    for (var i = 0; i < count; i++) offsets.Add((int)U32(table, i * 4));
                }
                else offsets.Add(0);

                foreach (var offset in offsets)
                {
                    var dirHead = Read(fs, offset, 12);
                    if (dirHead == null) continue;
                    var numTables = U16(dirHead, 4);
                    if (numTables <= 0 || numTables > 200) continue;
                    var records = Read(fs, offset + 12, numTables * 16);
                    if (records == null) continue;
                    var hasGlyf = false;
                    int nameOffset = -1, nameLength = 0;
                    for (var i = 0; i < numTables; i++)
                    {
                        var tag = Encoding.ASCII.GetString(records, i * 16, 4);
                        if (tag == "glyf") hasGlyf = true;
                        else if (tag == "name") { nameOffset = (int)U32(records, i * 16 + 8); nameLength = (int)U32(records, i * 16 + 12); }
                    }
                    if (!hasGlyf || nameOffset < 0 || nameLength <= 6 || nameLength > 4 * 1024 * 1024) continue;
                    var name = Read(fs, nameOffset, nameLength);
                    if (name == null) continue;
                    ReadNames(name, out var families, out var subfamily);
                    var sub = (subfamily ?? string.Empty).Trim().ToLowerInvariant();
                    var score = sub.Length == 0 || sub == "regular" || sub == "normal" || sub == "book" || sub == "roman" || sub == "常规" ? 3
                        : sub.Contains("bold") || sub.Contains("italic") || sub.Contains("oblique") || sub.Contains("light") || sub.Contains("thin") || sub.Contains("black") ? 1 : 2;
                    foreach (var family in families)
                    {
                        if (index.TryGetValue(family, out var existing) && existing.Score >= score) continue;
                        index[family] = new Face { Path = file, Offset = offset, Score = score };
                    }
                }
            }
        }

        private static void ReadNames(byte[] name, out List<string> families, out string subfamily)
        {
            families = new List<string>(2);
            subfamily = null;
            var count = U16(name, 2);
            var strings = U16(name, 4);
            for (var i = 0; i < count; i++)
            {
                var rec = 6 + i * 12;
                if (rec + 12 > name.Length) break;
                var platform = U16(name, rec);
                var language = U16(name, rec + 4);
                var id = U16(name, rec + 6);
                var length = U16(name, rec + 8);
                var start = strings + U16(name, rec + 10);
                if (id != 1 && id != 2 && id != 16) continue;
                if (length <= 0 || start < 0 || start + length > name.Length) continue;
                string value;
                if (platform == 3 || platform == 0) value = Encoding.BigEndianUnicode.GetString(name, start, length);
                else if (platform == 1) value = Encoding.ASCII.GetString(name, start, length);
                else continue;
                value = value.Trim().Trim('\0');
                if (value.Length == 0) continue;
                if (id == 2)
                {
                    // 子族名取英文那一条（判断是不是常规体）。
                    if (subfamily == null || (platform == 3 && language == 0x409)) subfamily = value;
                }
                else if (!families.Contains(value)) families.Add(value);
            }
        }

        private static byte[] Read(FileStream fs, long offset, int length)
        {
            if (offset < 0 || length <= 0 || offset + length > fs.Length) return null;
            var buffer = new byte[length];
            fs.Seek(offset, SeekOrigin.Begin);
            var got = 0;
            while (got < length)
            {
                var n = fs.Read(buffer, got, length - got);
                if (n <= 0) return null;
                got += n;
            }
            return buffer;
        }

        private static int U16(byte[] d, int o) => o + 1 < d.Length ? (d[o] << 8) | d[o + 1] : 0;
        private static uint U32(byte[] d, int o) => o + 3 < d.Length ? ((uint)d[o] << 24) | ((uint)d[o + 1] << 16) | ((uint)d[o + 2] << 8) | d[o + 3] : 0;
    }
}
