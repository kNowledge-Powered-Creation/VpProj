using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VpProj.Opc.Xml
{
    /// <summary>
    /// ECMA-376 Part 2 §5 / XML 1.0 §2.4 / XML Namespaces §3：字符串到 XML 文本的转义与规范化。
    /// 硬约束：输出必须是“字符是否被转义”意义上的确定性映射，因此 utf16 代理对与非法码位须被处理。
    /// </summary>
    public static class XmlText
    {
        private static readonly Regex IllegalCharPattern = new Regex(
            "[\\x00-\\x08\\x0B\\x0C\\x0E-\\x1F\\uFFFE\\uFFFF]",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>元素体文本：转义 '&', '&lt;', '&gt;'；保留 \r 为字符引用，避免 XML 行尾规范化吞掉。</summary>
        public static string EscapeText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (NeedsEscape(value))
            {
                var sb = new StringBuilder(value.Length + 16);
                foreach (var ch in StripIllegal(value))
                {
                    switch (ch)
                    {
                        case '&': sb.Append("&amp;"); break;
                        case '<': sb.Append("&lt;"); break;
                        case '>': sb.Append("&gt;"); break;
                        case '\r': sb.Append("&#13;"); break;
                        default: sb.Append(ch); break;
                    }
                }
                return sb.ToString();
            }
            return StripIllegal(value);
        }

        /// <summary>属性值（双引号包裹）：额外转义 '"'，并把制表/换行/回车写成字符引用以保留原值。</summary>
        public static string EscapeAttribute(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length + 16);
            foreach (var ch in StripIllegal(value))
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\t': sb.Append("&#9;"); break;
                    case '\n': sb.Append("&#10;"); break;
                    case '\r': sb.Append("&#13;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 属性值在解析器读出时会被做行尾规范化（\r\n→\n、\r→\n）与属性值空白规范化（tab/换行→空格）。
        /// 写回时若文本含这些字符，必须用字符引用保证往返等价。返回 true 表示需要引用式编码。
        /// </summary>
        public static bool AttributeNeedsCharRefs(string value) =>
            value != null && (value.IndexOf('\t') >= 0 || value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0);

        private static bool NeedsEscape(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '&' || c == '<' || c == '>' || c == '\r' || IsIllegal(c))
                    return true;
            }
            return false;
        }

        private static bool IsIllegal(char c) => c < 0x20 && c != '\t' && c != '\n' && c != '\r' || c == '\uFFFE' || c == '\uFFFF';

        private static string StripIllegal(string value)
        {
            if (!IllegalCharPattern.IsMatch(value)) return value;
            // 非法码位在 XML 1.0 中无任何合法表示，只能丢弃（调用方应通过 RemovedIllegalChars 感知）。
            return IllegalCharPattern.Replace(value, string.Empty);
        }

        /// <summary>返回被移除的非法字符数，用于告警而非静默吞掉。</summary>
        public static int CountIllegalChars(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            return IllegalCharPattern.Matches(value).Count;
        }

        /// <summary>把 CLR double 写成 xsd:double 允许的 XML Schema 词法形式；NaN/INF 使用 "NaN"/"INF"/"-INF"。</summary>
        public static string FormatDouble(double value)
        {
            if (double.IsNaN(value)) return "NaN";
            if (double.IsPositiveInfinity(value)) return "INF";
            if (double.IsNegativeInfinity(value)) return "-INF";
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15)
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>把 CLR decimal/int 写成 xsd:long 等整型词法形式（不带千位分隔符、不科学计数）。</summary>
        public static string FormatInteger(long value) => value.ToString(CultureInfo.InvariantCulture);

        /// <summary>解析 xsd:double 词法（含 INF/NaN 与科学计数）。失败抛 FormatException。</summary>
        public static double ParseDouble(string lexical, string context)
        {
            if (lexical == null) throw new FormatException("missing value for " + context);
            switch (lexical)
            {
                case "INF": return double.PositiveInfinity;
                case "-INF": return double.NegativeInfinity;
                case "NaN": return double.NaN;
            }
            if (!double.TryParse(lexical, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                throw new FormatException("invalid xsd:double '" + lexical + "' for " + context);
            return v;
        }
    }
}