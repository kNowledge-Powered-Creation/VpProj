using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §10.1.2.2：关系标识符 xsd:ID（NCName），长度 ≤ 1024（maxLength）。
    /// </summary>
    public static class RelationshipId
    {
        private static readonly Regex XmlIdPattern = new Regex(
            @"^[A-Za-z_\u00C0-\u02FF\u0370-\u037D\u037F-\u1FFF\u200C\u200D\u2070-\u218F\u2C00-\u2FEF\u3001-\uD7FF\uF900-\uFDCF\uFDF0-\uFFFD][A-Za-z0-9_\-.·\u00B7\u00C0-\u02FF\u0370-\u037D\u037F-\u1FFF\u200C\u200D\u203F\u2040\u2070-\u218F\u2C00-\u2FEF\u3001-\uD7FF\uF900-\uFDCF\uFDF0-\uFFFD]*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public const int MaxLength = 1024;

        public static bool IsValid(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxLength) return false;
            return XmlIdPattern.IsMatch(id);
        }

        /// <summary>
        /// 在给定集合中生成下一个未被占用的 "rIdN"。idSet 为已用 Id 集合（区分大小写）。
        /// 扫描采用游标 + 跳号探测，插入 N 个关系为 O(N) 均摊。
        /// </summary>
        public static string NextFree(ICollection<string> idSet, int startHint = 1)
        {
            if (idSet == null) throw new ArgumentNullException(nameof(idSet));
            var n = startHint < 1 ? 1 : startHint;
            while (true)
            {
                var candidate = "rId" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!idSet.Contains(candidate)) return candidate;
                n++;
            }
        }
    }
}