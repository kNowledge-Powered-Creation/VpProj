using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §13 包级“一致性/合规性”检查器（写前与写后均可运行）。
    /// 与 Package.Validate 的分工：Validate 只依赖内存模型（快速、无 I/O），本类面向序列化后的字节（严格、可判缺陷）。
    /// 检查项：
    ///  P1 [Content_Types].xml 存在、树结构合法（Default/Override 唯一且非空）；
    ///  P2 每个部件均有内容类型（Override 或扩展名 Default）；
    ///  P3 每个 Override 指向已存在部件（反向悬空 Override 属结构非法）；
    ///  P4 关系部件位置合法、Id 唯一且为 NCName；
    ///  P5 Internal 关系目标存在（相对路径按源部件解析）；
    ///  P6 包级关系存在且指向 Office 文档主部件（PPTX 须有一条 officeDocument 关系）；
    ///  P7 ZIP 中无重复条目、[Content_Types].xml 为第一个条目；
    ///  P8 声明为 XML 的部件可被解析且根元素命名空间与内容类型相符（main/theme 等）。
    /// </summary>
    public sealed class PackageComplianceChecker
    {
        public sealed class Finding
        {
            public Finding(string code, string message, string partName = null)
            {
                Code = code;
                Message = message;
                PartName = partName;
            }

            public string Code { get; }
            public string Message { get; }
            public string PartName { get; }

            public override string ToString() =>
                Code + (PartName == null ? "" : " [" + PartName + "]") + ": " + Message;
        }

        public IReadOnlyList<Finding> Check(byte[] packageBytes)
        {
            var findings = new List<Finding>();
            if (packageBytes == null || packageBytes.Length == 0)
            {
                findings.Add(new Finding("P0", "package is empty"));
                return findings;
            }

            var zipEntries = new List<ZipEntryInfo>();
            try { zipEntries = ReadZipDirectory(packageBytes); }
            catch (Exception ex)
            {
                findings.Add(new Finding("P7", "ZIP container unreadable: " + ex.Message));
                return findings;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zipEntries)
            {
                var normalized = "/" + e.Name.Replace('\\', '/').TrimStart('/');
                if (!seen.Add(normalized))
                    findings.Add(new Finding("P7", "duplicate zip entry", normalized));
                if (e.Name.IndexOf('\\') >= 0)
                    findings.Add(new Finding("P7", "zip entry uses backslash separators", normalized));
                if (!PackUri.IsCanonicalPartName(normalized))
                    findings.Add(new Finding("P7", "zip entry is not a canonical part name", normalized));
            }
            if (zipEntries.Count == 0 || !string.Equals(zipEntries[0].Name, "[Content_Types].xml", StringComparison.Ordinal))
                findings.Add(new Finding("P7", "[Content_Types].xml is not the first zip entry"));

            Package package;
            try { package = ZipPackageReader.Open(new MemoryStream(packageBytes), requireContentTypesFirst: true); }
            catch (PackagingException ex)
            {
                findings.Add(new Finding(MapError(ex.Code), ex.Message));
                return findings;
            }

            // P2/P3：内容类型覆盖与悬空 Override
            try
            {
            foreach (var part in package.Parts)
            {
                if (package.ContentTypes.Resolve(part.Name) == null)
                    findings.Add(new Finding("P2", "no content type (no Override and no matching Default extension)", part.Name));
            }
            foreach (var ov in package.ContentTypes.Overrides)
            {
                if (!package.ContainsPart(ov.PartName))
                    findings.Add(new Finding("P3", "Override points to a part that is not in the package", ov.PartName));
            }
            }
            catch (PackagingException ex)
            {
                findings.Add(new Finding(MapError(ex.Code), ex.Message));
            }

            // P4/P5：关系合法性与目标存在性
            foreach (var part in package.Parts)
            {
                CheckRelationships(part.Name, part.Relationships, findings, package);
            }
            CheckRelationships(null, package.Relationships, findings, package);

            // P6：包级 officeDocument 关系（PPTX 必需）
            var officeDocRels = package.Relationships.Items
                .Where(r => !r.IsExternal && r.Type.EndsWith("/officeDocument", StringComparison.Ordinal))
                .ToList();
            if (officeDocRels.Count == 0)
                findings.Add(new Finding("P6", "package has no officeDocument relationship"));
            else if (officeDocRels.Count > 1)
                findings.Add(new Finding("P6", "package has multiple officeDocument relationships"));
            else
            {
                var main = officeDocRels[0].ResolveTargetPartName(null);
                var ct = package.ContentTypes.Resolve(main);
                if (ct != null && !ct.Contains(".presentation.main+xml"))
                    findings.Add(new Finding("P6", "officeDocument target is not a presentation main part: " + ct, main));
            }

            // P8：XML 部件可解析 + 根元素命名空间匹配
            foreach (var part in package.Parts)
            {
                var ct = package.ContentTypes.Resolve(part.Name) ?? string.Empty;
                if (!ct.EndsWith("+xml", StringComparison.Ordinal) && !ct.EndsWith("/xml", StringComparison.Ordinal)) continue;
                var bytes = part.ReadAllBytes();
                XmlDocument doc;
                try
                {
                    doc = new XmlDocument { XmlResolver = null };
                    using (var ms = new MemoryStream(bytes))
                    using (var reader = XmlReader.Create(ms, new XmlReaderSettings
                           {
                               DtdProcessing = DtdProcessing.Prohibit,
                               XmlResolver = null,
                               CheckCharacters = true,
                           }))
                    {
                        doc.Load(reader);
                    }
                }
                catch (Exception ex)
                {
                    findings.Add(new Finding("P8", "part is not well-formed XML: " + ex.Message, part.Name));
                    continue;
                }

                var actualNs = doc.DocumentElement?.NamespaceURI;
                if (string.IsNullOrEmpty(actualNs) || !Uri.IsWellFormedUriString(actualNs, UriKind.Absolute))
                {
                    findings.Add(new Finding("P8", "root element is not in an absolute URI namespace: " + (actualNs ?? "<none>"), part.Name));
                    continue;
                }
                var expectedNs = ExpectedRootNamespace(ct);
                // 扩展（非标准）内容类型的根命名空间不可推知，只要求已绑定到绝对 URI 命名空间。
                if (expectedNs != null && !string.Equals(expectedNs, actualNs, StringComparison.Ordinal))
                    findings.Add(new Finding("P8",
                        "root element namespace " + actualNs + " does not match content type " + ct, part.Name));
                // 元素名带前缀必须已声明：XmlDocument 解析成功即保证；此处补查保留前缀的非法使用。
                CheckReservedPrefixes(doc, part.Name, findings);

                // Part 1 xsd:sequence 顺序：presentation/sld 等关键部件的子元素必须按 schema 顺序出现。
                var localName = doc.DocumentElement.LocalName;
                var childNames = new List<string>(doc.DocumentElement.ChildNodes.Count);
                foreach (XmlNode node in doc.DocumentElement.ChildNodes)
                {
                    if (node is XmlElement el && el.NamespaceURI == expectedNs) childNames.Add(el.LocalName);
                }
                var outOfOrder = Xml.SchemaSequence.FirstViolation(localName, childNames);
                if (outOfOrder != null)
                    findings.Add(new Finding("P8", "<" + outOfOrder + "> is out of the ECMA-376 sequence order of <" + localName + ">", part.Name));
                var duplicate = Xml.SchemaSequence.FirstDuplicate(localName, childNames);
                if (duplicate != null)
                    findings.Add(new Finding("P8", "<" + duplicate + "> appears more than once under <" + localName + ">", part.Name));
                if (doc.DocumentElement != null && doc.DocumentElement.HasAttribute("xmlns:xmlns"))
                    findings.Add(new Finding("P8", "element declares the reserved prefix 'xmlns'", part.Name));
            }

            return findings;
        }

        /// <summary>xmlns / xml 为保留前缀：不得作为普通前缀绑定到非保留命名空间（Part 2 §9.2 / Namespaces §3）。</summary>
        private static void CheckReservedPrefixes(XmlDocument doc, string partName, List<Finding> findings)
        {
            foreach (XmlElement el in doc.GetElementsByTagName("*"))
            {
                for (var i = 0; i < el.Attributes.Count; i++)
                {
                    var attr = el.Attributes[i];
                    if (attr == null) continue;
                    if (attr.Prefix == "xmlns" && string.Equals(attr.LocalName, "xml", StringComparison.Ordinal))
                    {
                        findings.Add(new Finding("P8", "reserved prefix 'xml' is re-declared", partName));
                        return;
                    }
                }
            }
        }

        private static string MapError(PackagingError code)
        {
            switch (code)
            {
                case PackagingError.MissingContentType: return "P1";
                case PackagingError.DuplicateContentType: return "P1";
                case PackagingError.InvalidContentType: return "P1";
                case PackagingError.InvalidPartName: return "P7";
                case PackagingError.DuplicatePart: return "P7";
                case PackagingError.ZipError: return "P7";
                case PackagingError.InvalidRelationshipId: return "P4";
                case PackagingError.DuplicateRelationshipId: return "P4";
                case PackagingError.InvalidRelationshipMode: return "P4";
                case PackagingError.InvalidRelationshipType: return "P4";
                case PackagingError.InvalidRelationshipTarget: return "P5";
                case PackagingError.PartNotFound: return "P5";
                default: return "P9";
            }
        }

        private static void CheckRelationships(string sourcePartName, PackageRelationshipCollection rels,
            List<Finding> findings, Package package)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rel in rels.Items)
            {
                if (!RelationshipId.IsValid(rel.Id))
                    findings.Add(new Finding("P4", "relationship Id is not a valid xsd:ID: '" + rel.Id + "'", sourcePartName));
                if (!ids.Add(rel.Id))
                    findings.Add(new Finding("P4", "duplicate relationship Id: " + rel.Id, sourcePartName));
                if (!Uri.IsWellFormedUriString(rel.Type, UriKind.Absolute))
                    findings.Add(new Finding("P4", "relationship Type is not an absolute URI: " + rel.Type, sourcePartName));
                if (rel.IsExternal) continue;
                string target;
                try { target = rel.ResolveTargetPartName(sourcePartName); }
                catch (PackagingException ex)
                {
                    findings.Add(new Finding("P5", "invalid target '" + rel.Target + "': " + ex.Message, sourcePartName));
                    continue;
                }
                if (!package.ContainsPart(target))
                    findings.Add(new Finding("P5", "internal relationship target does not exist: " + rel.Target, sourcePartName));
            }
        }

        private static string ExpectedRootNamespace(string contentType)
        {
            if (contentType.Contains(".presentation.main+xml") || contentType.Contains(".slideMaster+xml") ||
                contentType.Contains(".slideLayout+xml") || contentType.Contains(".slide+xml") ||
                contentType.Contains(".notesSlide+xml") || contentType.Contains(".notesMaster+xml") ||
                contentType.Contains(".presProps+xml") || contentType.Contains(".viewProps+xml"))
                return Xml.Naming.MainNs;
            // theme 与 tableStyles 的根元素属 DrawingML（a:theme / a:tblStyleLst）。
            if (contentType.Contains(".theme+xml") || contentType.Contains(".tableStyles+xml"))
                return "http://schemas.openxmlformats.org/drawingml/2006/main";
            if (contentType.Contains("core-properties+xml")) return "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
            if (contentType.Contains("extended-properties+xml")) return "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
            return null;
        }

        private sealed class ZipEntryInfo
        {
            public string Name;
            public long Size;
        }

        private static List<ZipEntryInfo> ReadZipDirectory(byte[] bytes)
        {
            var list = new List<ZipEntryInfo>();
            using (var ms = new MemoryStream(bytes, writable: false))
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read))
            {
                foreach (var e in zip.Entries)
                    list.Add(new ZipEntryInfo { Name = e.FullName, Size = e.Length });
            }
            return list;
        }
    }
}