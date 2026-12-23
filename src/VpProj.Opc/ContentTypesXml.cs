using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §8.2 内容类型部件 [Content_Types].xml 的写出与解析。
    /// 写出顺序按 XSD 序列（Default* 后 Override*），排序保证结果确定（便于比较与去抖）。
    /// </summary>
    public static class ContentTypesXml
    {
        private const string Ns = "http://schemas.openxmlformats.org/package/2006/content-types";

        public static byte[] Write(ContentTypeMap map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));

            using (var ms = new MemoryStream(4096))
            using (var w = XmlWriter.Create(ms, new XmlWriterSettings
                   {
                       Encoding = new UTF8Encoding(false),
                       Indent = true,
                       IndentChars = "  ",
                       NewLineChars = "\n",
                       NewLineHandling = NewLineHandling.Entitize,
                       OmitXmlDeclaration = false,
                       CheckCharacters = true,
                   }))
            {
                w.WriteStartDocument(true);
                w.WriteStartElement("Types", Ns);

                // 关系部件与 OOXML 部件的常见扩展名固定写为 Default 条目（Part 2 §8.2.2 推荐的包结构形态）。
                EnsureStandardDefaults(map);

                var defaults = new List<ContentTypeEntry>(map.Defaults);
                defaults.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                foreach (var d in defaults)
                {
                    w.WriteStartElement("Default", Ns);
                    w.WriteAttributeString("Extension", d.Key);
                    w.WriteAttributeString("ContentType", d.ContentType);
                    w.WriteEndElement();
                }

                var overrides = new List<ContentTypeEntry>(map.Overrides);
                overrides.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                foreach (var o in overrides)
                {
                    w.WriteStartElement("Override", Ns);
                    w.WriteAttributeString("PartName", o.PartName);
                    w.WriteAttributeString("ContentType", o.ContentType);
                    w.WriteEndElement();
                }

                w.WriteEndElement();
                w.WriteEndDocument();
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>
        /// 补齐关系部件内容类型 Default 条目：Part 2 §8.2.2 要求关系部件使用
        /// application/vnd.openxmlformats-package.relationships+xml。采用 Default 而非逐条 Override，
        /// 可保证新增 *.rels 不需要额外登记。
        /// </summary>
        public static void EnsureStandardDefaults(ContentTypeMap map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            map.AddDefault("rels", MediaTypes.Rels);
        }

        public static ContentTypeMap Parse(Stream input)
        {
            var map = new ContentTypeMap();
            using (var reader = XmlReader.Create(input, new XmlReaderSettings
                   {
                       DtdProcessing = DtdProcessing.Prohibit,
                       XmlResolver = null,
                       CheckCharacters = true,
                   }))
            {
                reader.MoveToContent();
                if (reader.LocalName != "Types" || reader.NamespaceURI != Ns)
                    throw new PackagingException(PackagingError.InvalidContentType,
                        "root of content types part must be <Types> in " + Ns + ", found <" + reader.LocalName + "> in " + reader.NamespaceURI);

                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    var ext = reader.GetAttribute("Extension");
                    var ct = reader.GetAttribute("ContentType");
                    switch (reader.LocalName)
                    {
                        case "Default":
                            if (ext == null || ct == null)
                                throw new PackagingException(PackagingError.InvalidContentType, "Default requires Extension and ContentType");
                            map.AddDefault(ext, ct);
                            break;
                        case "Override":
                            var pn = reader.GetAttribute("PartName");
                            if (pn == null || ct == null)
                                throw new PackagingException(PackagingError.InvalidContentType, "Override requires PartName and ContentType");
                            if (pn.Length == 0 || pn[0] != '/')
                                throw new PackagingException(PackagingError.InvalidPartName, "Override PartName must be absolute: " + pn);
                            map.SetOverride(pn, ct, canonicalize: false);
                            break;
                        default:
                            throw new PackagingException(PackagingError.InvalidContentType, "unexpected element in content types part: " + reader.LocalName);
                    }
                }
            }
            return map;
        }

        /// <summary>常用内容类型常量：避免调用点拼错导致“规范但错配”的非法包。</summary>
        public static class MediaTypes
        {
            public const string Rels = "application/vnd.openxmlformats-package.relationships+xml";
            public const string Xml = "application/xml";
            public const string Presentation = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
            public const string SlideMaster = "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml";
            public const string SlideLayout = "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";
            public const string Slide = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
            public const string NotesMaster = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
            public const string NotesSlide = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
            public const string HandoutMaster = "application/vnd.openxmlformats-officedocument.presentationml.handoutMaster+xml";
            public const string Theme = "application/vnd.openxmlformats-officedocument.theme+xml";
            public const string PresProps = "application/vnd.openxmlformats-officedocument.presentationml.presProps+xml";
            public const string ViewProps = "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml";
            public const string TableStyles = "application/vnd.openxmlformats-officedocument.presentationml.tableStyles+xml";
            public const string CoreProperties = "application/vnd.openxmlformats-package.core-properties+xml";
            public const string ExtendedProperties = "application/vnd.openxmlformats-officedocument.extended-properties+xml";

            public static string ForPartKind(string partName)
            {
                var n = partName.ToLowerInvariant();
                if (n.EndsWith("/presentation.xml", StringComparison.Ordinal)) return Presentation;
                if (n.Contains("/slidemasters/slideMaster")) return SlideMaster;
                if (n.Contains("/slidelayouts/slideLayout")) return SlideLayout;
                if (n.Contains("/slides/slide")) return Slide;
                if (n.Contains("/notesslides/notesSlide")) return NotesSlide;
                if (n.Contains("/notesmasters/notesMaster")) return NotesMaster;
                if (n.Contains("/handoutmasters/handoutMaster")) return HandoutMaster;
                if (n.Contains("/theme/theme")) return Theme;
                if (n.EndsWith("/presProps.xml", StringComparison.Ordinal)) return PresProps;
                if (n.EndsWith("/viewProps.xml", StringComparison.Ordinal)) return ViewProps;
                if (n.EndsWith("/tableStyles.xml", StringComparison.Ordinal)) return TableStyles;
                if (n == "/docprops/core.xml") return CoreProperties;
                if (n == "/docprops/app.xml") return ExtendedProperties;
                if (n.EndsWith(".xml", StringComparison.Ordinal)) return Xml;
                return "application/octet-stream";
            }
        }
    }
}