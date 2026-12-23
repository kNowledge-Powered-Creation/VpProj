using System;
using System.Collections.Generic;

namespace VpProj.Opc.Xml
{
    /// <summary>
    /// ECMA-376 Part 1 命名空间前缀约定（属“约定”而非 schema 约束：任何合法前缀均可，但互操作实现依赖稳定前缀）。
    /// </summary>
    public static class Naming
    {
        public const string MainNs = "http://schemas.openxmlformats.org/presentationml/2006/main";
        public const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        public const string RelationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        public const string MarkupCompatNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";

        public const string ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
        public const string PackageRelationshipsNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static readonly IReadOnlyDictionary<string, string> Prefixes =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { MainNs, "p" },
                { DrawingNs, "a" },
                { RelationshipNs, "r" },
                { MarkupCompatNs, "mc" },
                { "http://schemas.openxmlformats.org/drawingml/2006/chart", "c" },
                { "http://schemas.openxmlformats.org/drawingml/2006/diagram", "dgm" },
                { "http://schemas.openxmlformats.org/drawingml/2006/picture", "pic" },
                { "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", "xdr" },
                { "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing", "wp" },
                { "http://schemas.openxmlformats.org/officeDocument/2006/math", "m" },
                { "http://schemas.microsoft.com/office/powerpoint/2010/main", "p14" },
                { "http://schemas.microsoft.com/office/powerpoint/2012/main", "p15" },
                { "http://schemas.microsoft.com/office/drawing/2010/main", "a14" },
            };

        public static string PrefixFor(string namespaceUri) =>
            Prefixes.TryGetValue(namespaceUri, out var p) ? p : "ns";
    }
}