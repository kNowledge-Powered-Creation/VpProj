using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §10.1 / ISO/IEC 29500 包容器写出约束（决定 PowerPoint 能否直接打开、是否触发修复提示）：
    /// ① [Content_Types].xml 必须是 ZIP 中的第一个条目，且每个非关系部件都必须能被它覆盖；
    /// ② 条目名即部件名去掉前导 '/'，使用 '/' 分隔，不得出现 '\'、'..' 或重复条目；
    /// ③ 不写目录条目（部分实现会把目录当部件，导致“包结构异常”）；
    /// ④ 时间戳取固定值，输出确定、可复现（同一模型两次保存字节一致）。
    /// </summary>
    public static class ZipPackageWriter
    {
        private static readonly DateTimeOffset FixedTimestamp = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public static string ToEntryName(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            return canonical.Substring(1);
        }

        /// <summary>
        /// 把已归一化的 Package 写成 ZIP 容器。generatedParts 中的字节优先于部件自身的 StreamFactory；
        /// 关系部件与 [Content_Types].xml 始终由当前内存模型重新生成（保证与关系集合/内容类型表一致）。
        /// </summary>
        public static void Write(Stream output, Package package, IReadOnlyDictionary<string, byte[]> generatedParts = null,
            bool compress = true)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (package == null) throw new ArgumentNullException(nameof(package));

            var errors = package.Validate();
            if (errors.Count > 0)
                throw new PackagingException(PackagingError.PackageCorrupt,
                    "package failed pre-write validation: " + string.Join("; ", errors));

            var resolved = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in package.Parts)
            {
                byte[] bytes = null;
                if (generatedParts != null && generatedParts.TryGetValue(part.Name, out var g)) bytes = g;
                if (bytes == null && part.StreamFactory != null)
                {
                    using (var s = part.StreamFactory())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        bytes = ms.ToArray();
                    }
                }
                if (bytes == null) bytes = Array.Empty<byte>();
                resolved[part.Name] = bytes;
            }

            foreach (var part in package.Parts)
            {
                if (part.Relationships.Count == 0) continue;
                resolved[RelationshipsXml.RelationshipPartNameFor(part.Name)] =
                    RelationshipsXml.Write(part.Relationships, part.Name);
            }
            if (package.Relationships.Count > 0)
                resolved[Package.RootRelationshipsPartName] =
                    RelationshipsXml.Write(package.Relationships, null);

            var partNames = new List<string>(resolved.Keys);
            partNames.Sort(CompareForStableOutput);

            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteEntry(zip, "[Content_Types].xml", ContentTypesXml.Write(package.ContentTypes), compress: true);
                foreach (var name in partNames)
                {
                    var entryName = ToEntryName(name);
                    WriteEntry(zip, entryName, resolved[name], compress && ShouldCompress(entryName));
                }
            }
            output.Flush();
        }

        private static readonly string[] PrecompressedExtensions =
            { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".mp4", ".mp3", ".wmv", ".m4a", ".zip" };

        private static bool ShouldCompress(string entryName)
        {
            // 按包内分隔符取扩展名：Path.GetExtension 在 Windows 上把 “\\” 当目录分隔符，在 macOS 上会把它当普通字符，
            // 同一个部件名在两端会得到不同扩展名，压缩策略随之不同（产物字节不同）。
            var ext = ExtensionOfEntry(entryName);
            for (var i = 0; i < PrecompressedExtensions.Length; i++)
                if (ext == PrecompressedExtensions[i]) return false;
            return true;
        }

        private static string ExtensionOfEntry(string entryName)
        {
            var cut = entryName.LastIndexOf('/');
            var name = cut >= 0 ? entryName.Substring(cut + 1) : entryName;
            var dot = name.LastIndexOf('.');
            return dot <= 0 || dot == name.Length - 1 ? string.Empty : name.Substring(dot).ToLowerInvariant();
        }

        private static int CompareForStableOutput(string a, string b)
        {
            var ra = Rank(a);
            var rb = Rank(b);
            return ra != rb ? ra.CompareTo(rb) : string.CompareOrdinal(a, b);
        }

        /// <summary>主干优先序：包关系 → 演示文稿 → 母版 → 版式 → 幻灯片 → 主题 → 属性 → 其余。</summary>
        private static int Rank(string partName)
        {
            var n = partName.ToLowerInvariant();
            if (n == "/_rels/.rels") return 0;
            if (n.EndsWith("/presentation.xml", StringComparison.Ordinal)) return 1;
            if (n.StartsWith("/ppt/slidemasters/", StringComparison.Ordinal)) return 2;
            if (n.StartsWith("/ppt/slidelayouts/", StringComparison.Ordinal)) return 3;
            if (n.StartsWith("/ppt/slides/", StringComparison.Ordinal)) return 4;
            if (n.StartsWith("/ppt/notesslides/", StringComparison.Ordinal)) return 5;
            if (n.StartsWith("/ppt/theme/", StringComparison.Ordinal)) return 6;
            if (n.StartsWith("/docprops/", StringComparison.Ordinal)) return 7;
            return 8;
        }

        private static void WriteEntry(ZipArchive zip, string entryName, byte[] bytes, bool compress)
        {
            var entry = zip.CreateEntry(entryName,
                compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
            entry.LastWriteTime = FixedTimestamp;
            using (var s = entry.Open())
            {
                if (bytes.Length > 0) s.Write(bytes, 0, bytes.Length);
            }
        }
    }
}