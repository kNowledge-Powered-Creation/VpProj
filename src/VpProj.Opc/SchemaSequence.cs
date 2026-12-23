using System;
using System.Collections.Generic;

namespace VpProj.Opc.Xml
{
    /// <summary>
    /// ECMA-376 Part 1 关键部件的子元素序列约束（xsd:sequence 顺序）。
    /// 只收录“顺序错误即导致 PowerPoint 判包损坏”的元素集合；不在集合中的元素不参与判定
    /// （即未知扩展通过 mc:Ignorable 机制合法存在，不能因不认识就报错）。
    /// </summary>
    public static class SchemaSequence
    {
        private static readonly Dictionary<string, string[]> Sequences =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["presentation"] = new[]
                {
                    "sldMasterIdLst", "notesMasterIdLst", "handoutMasterIdLst", "sldIdLst", "sldSz", "notesSz",
                    "embeddedFontLst", "custShowLst", "photoAlbum", "custDataLst", "kinsoku", "defaultTextStyle",
                    "modifyVerifier", "extLst",
                },
                ["sld"] = new[] { "cSld", "clrMapOvr", "transition", "timing", "extLst" },
                ["sldLayout"] = new[] { "cSld", "clrMapOvr", "transition", "timing", "hf", "extLst" },
                ["sldMaster"] = new[] { "cSld", "clrMap", "sldLayoutIdLst", "transition", "timing", "hf", "txStyles", "extLst" },
                ["presentationPr"] = new[] { "server", "sldRsz", "extLst" },
                ["viewPr"] = new[]
                {
                    "normalViewPr", "slideViewPr", "outlineViewPr", "notesTextViewPr", "sorterViewPr", "gridSpacing", "extLst",
                },
                ["clrMap"] = Array.Empty<string>(),
            };

        /// <summary>返回第一个违反序列约束的子元素名；合法返回 null。</summary>
        public static string FirstViolation(string rootLocalName, IReadOnlyList<string> childLocalNames)
        {
            if (!Sequences.TryGetValue(rootLocalName, out var order)) return null;
            var index = new Dictionary<string, int>(order.Length, StringComparer.Ordinal);
            for (var i = 0; i < order.Length; i++) index[order[i]] = i;

            var last = -1;
            foreach (var child in childLocalNames)
            {
                if (!index.TryGetValue(child, out var idx)) continue;
                if (idx < last) return child;
                last = idx;
            }
            return null;
        }

        /// <summary>集合内的“必需/至多一次”元素重复出现也属 schema 违反。</summary>
        public static string FirstDuplicate(string rootLocalName, IReadOnlyList<string> childLocalNames)
        {
            if (!Sequences.ContainsKey(rootLocalName)) return null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var child in childLocalNames)
                if (!seen.Add(child)) return child;
            return null;
        }
    }
}