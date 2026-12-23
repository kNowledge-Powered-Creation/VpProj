using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §9.3 关系部件（*.rels）的写出与解析。
    /// 源部件为包时，关系部件固定为 "/_rels/.rels"，其 Target 为包内绝对部件名；
    /// 源部件为普通部件时，Target 一律写相对路径（避免绝对路径在不同实现间被重写）。
    /// </summary>
    public static class RelationshipsXml
    {
        private const string Ns = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static string RelationshipPartNameFor(string sourcePartName)
        {
            if (string.IsNullOrEmpty(sourcePartName) || sourcePartName == "/")
                return Package.RootRelationshipsPartName;
            return PackUri.RelationshipPartName(sourcePartName);
        }

        public static byte[] Write(PackageRelationshipCollection relationships, string sourcePartName)
        {
            if (relationships == null) throw new ArgumentNullException(nameof(relationships));
            var isPackageLevel = string.IsNullOrEmpty(sourcePartName) || sourcePartName == "/";

            var ordered = new List<PackageRelationship>(relationships.Items);
            ordered.Sort((a, b) => CompareIds(a.Id, b.Id));

            using (var ms = new MemoryStream(2048))
            using (var w = XmlWriter.Create(ms, new XmlWriterSettings
                   {
                       Encoding = new UTF8Encoding(false),
                       Indent = true,
                       IndentChars = "  ",
                       NewLineChars = "\n",
                       NewLineHandling = NewLineHandling.Entitize,
                       CheckCharacters = true,
                   }))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("Relationships", Ns);
                foreach (var rel in ordered)
                {
                    if (!RelationshipId.IsValid(rel.Id))
                        throw new PackagingException(PackagingError.InvalidRelationshipId, "illegal relationship id: " + rel.Id);

                    w.WriteStartElement("Relationship", Ns);
                    w.WriteAttributeString("Id", rel.Id);
                    w.WriteAttributeString("Type", rel.Type);
                    string target;
                    if (rel.IsExternal)
                    {
                        target = rel.Target;
                    }
                    else
                    {
                        var resolved = rel.ResolveTargetPartName(sourcePartName);
                        target = isPackageLevel ? resolved : PackUri.MakeRelative(sourcePartName, resolved);
                    }
                    w.WriteAttributeString("Target", target);
                    if (rel.IsExternal) w.WriteAttributeString("TargetMode", PackageRelationship.ExternalModeToken);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndDocument();
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>按 Id 的自然序（rId2 先于 rId10）排序，使输出稳定。</summary>
        private static int CompareIds(string a, string b)
        {
            var na = NumericSuffix(a);
            var nb = NumericSuffix(b);
            if (na.HasValue && nb.HasValue && a.StartsWith("rId", StringComparison.Ordinal) && b.StartsWith("rId", StringComparison.Ordinal))
            {
                var c = na.Value.CompareTo(nb.Value);
                if (c != 0) return c;
            }
            return string.CompareOrdinal(a, b);
        }

        private static int? NumericSuffix(string s)
        {
            if (s == null || !s.StartsWith("rId", StringComparison.Ordinal)) return null;
            var digits = s.Substring(3);
            if (digits.Length == 0 || digits.Length > 9) return null;
            foreach (var ch in digits) if (ch < '0' || ch > '9') return null;
            return int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        }

        public static PackageRelationshipCollection Parse(Stream input, string sourcePartName)
        {
            var collection = new PackageRelationshipCollection();
            var isPackageLevel = string.IsNullOrEmpty(sourcePartName) || sourcePartName == "/";

            using (var reader = XmlReader.Create(input, new XmlReaderSettings
                   {
                       DtdProcessing = DtdProcessing.Prohibit,
                       XmlResolver = null,
                       CheckCharacters = true,
                   }))
            {
                reader.MoveToContent();
                if (reader.LocalName != "Relationships" || reader.NamespaceURI != Ns)
                    throw new PackagingException(PackagingError.PackageCorrupt,
                        "root of relationships part must be <Relationships>, found <" + reader.LocalName + ">");

                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship") continue;
                    var id = reader.GetAttribute("Id");
                    var type = reader.GetAttribute("Type");
                    var target = reader.GetAttribute("Target");
                    var modeText = reader.GetAttribute("TargetMode");
                    if (id == null || type == null || target == null)
                        throw new PackagingException(PackagingError.PackageCorrupt, "Relationship requires Id, Type and Target");

                    var mode = TargetMode.Internal;
                    if (!string.IsNullOrEmpty(modeText))
                    {
                        if (string.Equals(modeText, PackageRelationship.ExternalModeToken, StringComparison.OrdinalIgnoreCase))
                            mode = TargetMode.External;
                        else if (!string.Equals(modeText, PackageRelationship.InternalModeToken, StringComparison.OrdinalIgnoreCase))
                            throw new PackagingException(PackagingError.InvalidRelationshipMode, "invalid TargetMode: " + modeText);
                    }

                    if (mode == TargetMode.Internal && (target.Length == 0 || target[0] != '/' || !isPackageLevel))
                    {
                        // 部件级关系允许相对目标：保存时原样保留以保证互操作（解析态不强行改写）。
                        collection.Add(id, type, target, mode);
                    }
                    else
                    {
                        collection.Add(id, type, target, mode);
                    }
                }
            }
            return collection;
        }
    }
}