using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using VpProj.Opc.Packaging;

namespace VpProj.Pptx.Io
{
    /// <summary>
    /// 保存入口（文件读写模块对外 API）：内存模型 → .pptx 文件。
    /// 流程顺序即规范要求的顺序：
    /// ① 关系图/内容类型归一化（Part 2 §8、§9）；
    /// ② Part 1 XML 部件序列化（schema 顺序、命名空间前缀、转义）；
    /// ③ ZIP 封装（Part 2 §10）；
    /// ④ 封装结果再做一次独立合规检查，任何违反项都不落盘（原文件保持不变）。
    /// </summary>
    public static class PptxSaveService
    {
        /// <summary>保存为字节流；saveAsCopy=false 时先写临时文件再原子替换。</summary>
        public static byte[] SaveToBytes(SlideDeckModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            return PptxPackageBuilder.Build(model);
        }

        /// <summary>
        /// 保存到路径。写临时文件 → 合规检查 → 原子替换，保证“要么得到合规文件，要么原文件不被破坏”。
        /// </summary>
        public static void SaveToFile(SlideDeckModel model, string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path required", nameof(path));
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var bytes = SaveToBytes(model);
            IReadOnlyList<PackageComplianceChecker.Finding> findings;
            try
            {
                findings = new PackageComplianceChecker().Check(bytes);
            }
            catch (Exception ex) when (!(ex is PackagingException))
            {
                throw new PackagingException(PackagingError.PackageCorrupt, "package self-check failed: " + ex.Message);
            }
            if (findings.Count > 0)
                throw new PackagingException(PackagingError.PackageCorrupt,
                    "refusing to write non-compliant package: " + string.Join(" | ", findings));

            var temp = TempPathFor(path, dir);
            try
            {
                WriteAndReplace(temp, path, bytes);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { /* 清理失败不覆盖原始异常 */ }
                catch (UnauthorizedAccessException) { /* 同上 */ }
                throw;
            }
        }

        /// <summary>
        /// 临时文件名：同目录、带随机后缀。
        /// Windows 上 Delete/Move 对“目标正被其它进程或索引服务打开”会抛 IOException，
        /// 固定名（如 “.文件.pptx.tmp”）一旦有残留就会让后续保存永久失败；随机名保证每次保存互不干扰。
        /// 同目录可保证最终替换是同卷改名，而不是跨卷复制（跨卷复制不是原子操作）。
        /// </summary>
        public static string TempPathFor(string path, string directory)
        {
            var suffix = BitConverter.ToString(RandomNumberGenerator.GetBytes(8)).Replace("-", string.Empty);
            return Path.Combine(string.IsNullOrEmpty(directory) ? "." : directory,
                "." + Path.GetFileName(path) + "." + suffix + ".tmp");
        }

        /// <summary>
        /// 落盘并替换：先整体写完并关闭句柄（含落盘刷新），再做替换。
        /// 目标已存在时按平台可得的最强语义替换，失败则退回“删除目标后改名”，
        /// 避免 Windows 上 Delete→Move 之间被别的进程打开而出现的空窗与半失败。
        /// </summary>
        public static void WriteAndReplace(string tempPath, string path, byte[] bytes)
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }

            if (!File.Exists(path))
            {
                File.Move(tempPath, path);
                return;
            }

            try
            {
                File.Replace(tempPath, path, null);
                return;
            }
            catch (PlatformNotSupportedException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            File.Delete(path);
            File.Move(tempPath, path);
        }

        /// <summary>打开 .pptx：解析到包 + 读取页数/标题（供编辑模块重建模型）。</summary>
        public static PresentationSnapshot Open(byte[] packageBytes)
        {
            var package = ZipPackageReader.Open(new MemoryStream(packageBytes), requireContentTypesFirst: true);
            var snapshot = new PresentationSnapshot(package);
            snapshot.Load();
            return snapshot;
        }

        public static PresentationSnapshot OpenFile(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("presentation not found", path);
            return Open(File.ReadAllBytes(path));
        }
    }

    /// <summary>打开结果快照：保留完整 Package，便于调用方继续编辑后原样保存。</summary>
    public sealed class PresentationSnapshot
    {
        public PresentationSnapshot(Package package)
        {
            Package = package ?? throw new ArgumentNullException(nameof(package));
        }

        public Package Package { get; }
        public string Title { get; private set; }
        public int SlideCount { get; private set; }
        public string SlideSize { get; private set; }

        internal void Load()
        {
            var officeDoc = FindPackageRel(RelationshipTypes.OfficeDocument);
            if (officeDoc == null)
                throw new PackagingException(PackagingError.PackageCorrupt, "package has no officeDocument relationship");
            if (!Package.TryGetPart(officeDoc, out var presentation))
                throw new PackagingException(PackagingError.PartNotFound, "officeDocument target missing: " + officeDoc);

            SlideCount = presentation.Relationships.Items.Where_Count(RelationshipTypes.Slide);
            Title = FindCoreTitle();
        }

        private string FindPackageRel(string type)
        {
            foreach (var rel in Package.Relationships.Items)
            {
                if (rel.Type == type && !rel.IsExternal) return rel.ResolveTargetPartName(null);
            }
            return null;
        }

        private string FindCoreTitle()
        {
            foreach (var rel in Package.Relationships.Items)
            {
                if (rel.Type != RelationshipTypes.CoreProperties || rel.IsExternal) continue;
                var name = rel.ResolveTargetPartName(null);
                if (!Package.TryGetPart(name, out var part)) return null;
                var doc = new System.Xml.XmlDocument { XmlResolver = null };
                using (var ms = new MemoryStream(part.ReadAllBytes()))
                    doc.Load(ms);
                var node = doc.GetElementsByTagName("title", "http://purl.org/dc/elements/1.1/");
                return node.Count > 0 ? node[0].InnerText : null;
            }
            return null;
        }
    }

    internal static class RelationshipEnumeration
    {
        public static int Where_Count(this System.Collections.Generic.IEnumerable<PackageRelationship> items, string type)
        {
            var n = 0;
            foreach (var r in items)
                if (!r.IsExternal && r.Type == type) n++;
            return n;
        }
    }
}