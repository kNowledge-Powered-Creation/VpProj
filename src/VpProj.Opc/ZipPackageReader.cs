using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §10.1 包读取：把 ZIP 容器还原为 Package（部件 + 关系 + 内容类型）。
    /// 读取端校验（反向信任边界）：
    /// ① 首个条目必须为 [Content_Types].xml（§10.1.1.9 / ISO 29500 快速失败策略）；
    /// ② 条目名去前导 '/' 后必须满足规范部件名；重复条目/条目名非法立即失败；
    /// ③ 关系部件须能定位其唯一源部件；包级关系部件固定 "/_rels/.rels"。
    /// </summary>
    public static class ZipPackageReader
    {
        public static Package Open(Stream zipStream, bool requireContentTypesFirst = true)
        {
            if (zipStream == null) throw new ArgumentNullException(nameof(zipStream));
            var stream = zipStream is MemoryStream ? zipStream : CopyToMemory(zipStream);
            if (stream.CanSeek) stream.Position = 0;

            ZipArchive archive;
            try { archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
            catch (InvalidDataException ex)
            {
                throw new PackagingException(PackagingError.ZipError, "not a valid ZIP container: " + ex.Message, ex);
            }

            var package = new Package(bytes => new MemoryStream(bytes));
            var relsStreams = new List<KeyValuePair<string, byte[]>>();
            byte[] contentTypesBytes = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var first = true;

            foreach (var entry in archive.Entries)
            {
                var rawName = entry.FullName;
                if (rawName.Length == 0) continue;
                if (rawName.EndsWith("/", StringComparison.Ordinal))
                    continue; // 目录条目不是部件

                var partName = "/" + rawName.Replace('\\', '/').TrimStart('/');
                if (partName.EndsWith("/.", StringComparison.Ordinal) || partName.Contains("/./") || partName.Contains("/../"))
                    throw new PackagingException(PackagingError.InvalidPartName, "illegal package part name: " + partName);
                if (string.Equals(partName, Package.ContentTypesPartName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!first && requireContentTypesFirst)
                        throw new PackagingException(PackagingError.PackageCorrupt,
                            "[Content_Types].xml must be the first entry in the package");
                    contentTypesBytes = ReadAll(entry);
                    first = false;
                    continue;
                }
                first = false;

                if (!PackUri.IsCanonicalPartName(partName))
                    throw new PackagingException(PackagingError.InvalidPartName, "illegal package part name: " + partName);
                if (!seen.Add(partName))
                    throw new PackagingException(PackagingError.DuplicatePart, "part appears twice in package: " + partName);

                if (PackUri.IsRelationshipPart(partName))
                {
                    relsStreams.Add(new KeyValuePair<string, byte[]>(partName, ReadAll(entry)));
                }
                else
                {
                    var part = package.CreatePartWithResolvedContentType(partName);
                    package.AttachBytes(part, ReadAll(entry));
                }
            }

            if (contentTypesBytes == null)
                throw new PackagingException(PackagingError.MissingContentType, "package has no [Content_Types].xml");

            using (var ctStream = new MemoryStream(contentTypesBytes))
            {
                var map = ContentTypesXml.Parse(ctStream);
                foreach (var d in map.Defaults) package.ContentTypes.AddDefault(d.Extension, d.ContentType);
                foreach (var o in map.Overrides) package.ContentTypes.SetOverride(o.PartName, o.ContentType, canonicalize: false);
            }

            // 内容类型补全：无 Override 但有 Default 时以 Default 决定部件内容类型。
            foreach (var part in package.Parts)
            {
                var ct = package.ContentTypes.Resolve(part.Name);
                if (ct != null) part.ContentType = ct;
            }

            foreach (var kv in relsStreams)
            {
                var source = PackUri.SourceOfRelationshipPart(kv.Key);
                PackageRelationshipCollection target;
                if (source == null) target = package.Relationships;
                else if (package.TryGetPart(source, out var sourcePart)) target = sourcePart.Relationships;
                else
                    throw new PackagingException(PackagingError.PackageCorrupt,
                        "relationship part '" + kv.Key + "' has no source part '" + source + "'");

                using (var rs = new MemoryStream(kv.Value))
                {
                    var parsed = RelationshipsXml.Parse(rs, source);
                    foreach (var rel in parsed.Items) target.Add(rel);
                }
            }

            return package;
        }

        private static byte[] ReadAll(ZipArchiveEntry entry)
        {
            using (var s = entry.Open())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        private static MemoryStream CopyToMemory(Stream source)
        {
            var ms = new MemoryStream();
            source.CopyTo(ms);
            ms.Position = 0;
            return ms;
        }
    }
}