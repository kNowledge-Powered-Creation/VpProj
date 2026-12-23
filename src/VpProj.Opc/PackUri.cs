using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VpProj.Opc.Packaging
{
    /// <summary>ECMA-376 Part 2 第 9 章：IRI（RFC 3987）值空间与段级保留字符处理。</summary>
    public static class PackUri
    {
        /// <summary>段内必须百分号编码的字符（保留字符 + 非 URI 字符），依据 §9.2.2。</summary>
        // RFC 3986 sub-delims '!' '$' '&' '\'' '(' ')' '*' '+' ',' ';' '=' 在中段名中允许出现且无需编码。
        // 索引即 ASCII 码值：true = 该字符在段内必须百分号编码（§9.2.2 保留字符 + 非 URI 字符）。
        // 每行 16 个 0x0–0xF 槽位；未列入的 ASCII（0x80 以上）一律编码。
        private static readonly bool[] MustEscapeTable =
        {
            // 0x00-0x0F
            true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true,
            // 0x10-0x1F
            true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true,
            // 0x20-0x2F : spc ! " # $ % & ' ( ) * + , - . /
            true, false, true, true, false, true, false, false, false, false, false, false, false, false, false, false,
            // 0x30-0x3F : 0 1 2 3 4 5 6 7 8 9 : ; < = > ?
            false, false, false, false, false, false, false, false, false, false, true, true, true, true, true, true,
            // 0x40-0x4F : @ A B C D E F G H I J K L M N O
            true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false,
            // 0x50-0x5F : P Q R S T U V W X Y Z [ \ ] ^ _
            false, false, false, false, false, false, false, false, false, false, false, true, true, true, true, false,
            // 0x60-0x6F : ` a b c d e f g h i j k l m n o
            true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false,
            // 0x70-0x7F : p q r s t u v w x y z { | } ~ DEL
            false, false, false, false, false, false, false, false, false, false, false, true, true, true, false, true,
        };

        private static bool MustEscape(byte b) => b < 0x80 && MustEscapeTable[b];

        /// <summary>把一个相对部件路径规范化为包内绝对部件名 "/a/b.xml"。</summary>
        /// <remarks>接受 "ppt/slides/slide1.xml"、"/ppt/slides/slide1.xml"；拒绝 '..' 归一化越界。</remarks>
        public static string ToPartName(string relativeOrAbsolute)
        {
            if (relativeOrAbsolute == null) throw new ArgumentNullException(nameof(relativeOrAbsolute));
            var s = relativeOrAbsolute.Trim();
            if (s.Length == 0) throw new PackagingException(PackagingError.InvalidPartName, "empty part name");
            if (s.IndexOf('\\') >= 0) throw new PackagingException(PackagingError.InvalidPartName, "backslash in part name: " + s);
            if (s.IndexOf('#') >= 0) throw new PackagingException(PackagingError.InvalidPartName, "'#' in part name: " + s);

            var segments = new List<string>();
            foreach (var raw in s.Split('/'))
            {
                if (raw.Length == 0) continue;
                var decoded = PercentDecode(raw);
                if (decoded == "." )
                    throw new PackagingException(PackagingError.InvalidPartName, "'.' segment in part name: " + s);
                if (decoded == "..")
                {
                    if (segments.Count == 0)
                        throw new PackagingException(PackagingError.InvalidPartName, "'..' escapes package root: " + s);
                    segments.RemoveAt(segments.Count - 1);
                    continue;
                }
                segments.Add(EncodeSegment(decoded));
            }
            if (segments.Count == 0) throw new PackagingException(PackagingError.InvalidPartName, "no part name segments");
            var sb = new StringBuilder();
            foreach (var seg in segments) sb.Append('/').Append(seg);
            return sb.ToString();
        }

        /// <summary>按 §9.2.1 规则对段进行百分号编码（UTF-8 字节）。</summary>
        public static string EncodeSegment(string decoded)
        {
            var bytes = Encoding.UTF8.GetBytes(decoded);
            var sb = new StringBuilder(bytes.Length + 8);
            foreach (var b in bytes)
            {
                if (b < 0x80 && !MustEscape(b)) sb.Append((char)b);
                else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>把已编码的段还原为解码文本；非法转义抛 InvalidPartName。</summary>
        public static string PercentDecode(string encoded)
        {
            if (encoded.IndexOf('%') < 0) return encoded;
            var bytes = new List<byte>(encoded.Length);
            for (var i = 0; i < encoded.Length; i++)
            {
                var c = encoded[i];
                if (c == '%')
                {
                    if (i + 2 >= encoded.Length) throw new PackagingException(PackagingError.InvalidPartName, "truncated escape in " + encoded);
                    var hi = HexVal(encoded[i + 1]);
                    var lo = HexVal(encoded[i + 2]);
                    if (hi < 0 || lo < 0) throw new PackagingException(PackagingError.InvalidPartName, "bad escape in " + encoded);
                    bytes.Add((byte)((hi << 4) | lo));
                    i += 2;
                }
                else
                {
                    if (c > 0x7F) throw new PackagingException(PackagingError.InvalidPartName, "raw non-ASCII char in encoded segment: " + encoded);
                    bytes.Add((byte)c);
                }
            }
            try { return new UTF8Encoding(false, true).GetString(bytes.ToArray()); }
            catch (DecoderFallbackException) { throw new PackagingException(PackagingError.InvalidPartName, "invalid UTF-8 escape sequence in " + encoded); }
        }

        private static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }

        /// <summary>部件名是否合法（规范形式）：以 '/' 开头、每段等值于其编码形式、不含控制字符。</summary>
        public static bool IsCanonicalPartName(string partName)
        {
            // [Content_Types].xml 是包保留名：方括号按规范生写（见 Part 2 §8.2），不走段编码规则。
            if (string.Equals(partName, "/[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(partName) || partName[0] != '/' || partName.Length < 2) return false;
            if (partName.IndexOf('\\') >= 0) return false;
            var segs = partName.Substring(1).Split('/');
            foreach (var seg in segs)
            {
                if (seg.Length == 0) return false;
                string decoded;
                try { decoded = PercentDecode(seg); }
                catch (PackagingException) { return false; }
                if (decoded == "." || decoded == "..") return false;
                if (EncodeSegment(decoded) != seg) return false;
            }
            var last = segs[segs.Length - 1];
            if (last.EndsWith(".", StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>给定源部件名，求其关系部件名 "/ppt/slides/_rels/slide1.xml.rels"（§9.3.1）。</summary>
        public static string RelationshipPartName(string sourcePartName)
        {
            var canonical = ToPartName(sourcePartName);
            var idx = canonical.LastIndexOf('/');
            return canonical.Substring(0, idx) + "/_rels" + canonical.Substring(idx) + ".rels";
        }

        public static bool IsRelationshipPart(string partName) =>
            partName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) &&
            partName.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>关系部件对应的源部件名；包级关系部件 "/_rels/.rels" 返回 null。</summary>
        public static string SourceOfRelationshipPart(string relationshipPartName)
        {
            var canon = ToPartName(relationshipPartName);
            if (!IsRelationshipPart(canon)) throw new PackagingException(PackagingError.InvalidPartName, "not a relationship part: " + canon);
            if (string.Equals(canon, Package.RootRelationshipsPartName, StringComparison.OrdinalIgnoreCase)) return null;
            var marker = canon.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase);
            var dir = canon.Substring(0, marker);
            var file = canon.Substring(marker + 7);
            if (file.Length <= 5) throw new PackagingException(PackagingError.InvalidPartName, "empty rels source: " + canon);
            return dir + "/" + file.Substring(0, file.Length - 5);
        }

        /// <summary>解析目标引用：以 '/' 开头为绝对；否则相对源部件所在目录（§9.3.2）。</summary>
        public static string ResolveRelative(string sourcePartName, string target)
        {
            if (target == null) throw new PackagingException(PackagingError.InvalidRelationshipTarget, "null target");
            if (target.Length == 0) throw new PackagingException(PackagingError.InvalidRelationshipTarget, "empty target");
            if (target.IndexOf('#') >= 0) throw new PackagingException(PackagingError.InvalidRelationshipTarget, "fragment in target: " + target);
            if (target[0] == '/') return ToPartName(target);
            if (sourcePartName == null)
            {
                // 包级关系的相对目标以包根为基准（"ppt/presentation.xml" == "/ppt/presentation.xml"）。
                return ToPartName("/" + target);
            }
            var source = ToPartName(sourcePartName);
            var idx = source.LastIndexOf('/');
            var baseDir = source.Substring(0, idx + 1);
            return ToPartName(baseDir + target);
        }

        /// <summary>从源部件写出的相对目标路径（首选形式，§9.3 允许绝对或相对）。</summary>
        public static string MakeRelative(string sourcePartName, string targetPartName)
        {
            var source = ToPartName(sourcePartName);
            var target = ToPartName(targetPartName);
            var srcDir = source.Substring(0, source.LastIndexOf('/') + 1).Trim('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var tgt = target.Trim('/').Split('/');
            var common = 0;
            while (common < srcDir.Length && common < tgt.Length - 1 &&
                   string.Equals(srcDir[common], tgt[common], StringComparison.OrdinalIgnoreCase))
                common++;
            var sb = new StringBuilder();
            for (var i = common; i < srcDir.Length; i++) sb.Append("../");
            for (var i = common; i < tgt.Length; i++)
            {
                if (i > common) sb.Append('/');
                sb.Append(tgt[i]);
            }
            return sb.ToString();
        }
    }
}