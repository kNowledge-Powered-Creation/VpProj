using System;
using System.Collections.Generic;
using System.IO;

namespace VpProj.Opc.Packaging
{
    /// <summary>ECMA-376 Part 2 §10：包内一个部件。</summary>
    public sealed class PackagePart
    {
        internal PackagePart(string partName, string contentType)
        {
            Name = partName;
            ContentType = contentType;
        }

        /// <summary>规范部件名，始终以 "/" 开头，各段已百分号编码。</summary>
        public string Name { get; }

        public string ContentType { get; internal set; }

        public PackageRelationshipCollection Relationships { get; } = new PackageRelationshipCollection();

        /// <summary>OOXML 流程型 XML 的写出去向；由 Part1 序列化器注入。</summary>
        internal Func<Stream> StreamFactory { get; set; }

        /// <summary>“脏”标记：内容或关系被修改后置位，保存期用于增量写出与一致性检查。</summary>
        public bool IsDirty { get; internal set; }

        public void MarkDirty() => IsDirty = true;

        /// <summary>读取路径专用：读取侧先以 Default 内容类型占位（可能为 null），随后由 [Content_Types].xml 的 Override 补齐。</summary>
        internal static PackagePart CreateForRead(string partName) => new PackagePart(partName, null);

        /// <summary>读取部件字节流；未绑定具体存储时抛 PartNotFound。</summary>
        public Stream OpenRead()
        {
            if (StreamFactory == null)
                throw new PackagingException(PackagingError.PartNotFound, "part has no backing store: " + Name);
            return StreamFactory();
        }

        public byte[] ReadAllBytes()
        {
            using (var s = OpenRead())
            {
                var ms = s as MemoryStream;
                if (ms != null) return ms.ToArray();
                using (var copy = new MemoryStream())
                {
                    s.CopyTo(copy);
                    return copy.ToArray();
                }
            }
        }

        public override string ToString() => Name + " (" + ContentType + ")";
    }
}