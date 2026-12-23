using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §10：包（Package）抽象。
    /// 包内不变量（保存时强制检查）：
    /// ① 部件名唯一且规范；② 除内容类型部件与关系部件外，每个部件都有内容类型（Override 或 Default）；
    /// ③ 关系部件只描述其合法源部件的关系；④ Internal 关系目标必须存在；⑤ 关系 Id 局部唯一。
    /// </summary>
    public sealed class Package : IDisposable
    {
        public const string ContentTypesPartName = "/[Content_Types].xml";
        public const string RootRelationshipsPartName = "/_rels/.rels";

        private readonly Dictionary<string, PackagePart> _parts =
            new Dictionary<string, PackagePart>(StringComparer.OrdinalIgnoreCase);

        private readonly Func<byte[], Stream> _storeFactory;

        /// <param name="storeFactory">给定部件字节内容返回读取流的工厂；null 表示只存在于写回管线（内存模型）。</param>
        public Package(Func<byte[], Stream> storeFactory = null)
        {
            _storeFactory = storeFactory;
            ContentTypes = new ContentTypeMap();
        }

        public ContentTypeMap ContentTypes { get; }

        /// <summary>包级关系（"RelatedPart" 语义的入口，如 OfficeDocument）。</summary>
        public PackageRelationshipCollection Relationships { get; } = new PackageRelationshipCollection();

        public int PartCount => _parts.Count;

        public IEnumerable<PackagePart> Parts => _parts.Values;

        public bool ContainsPart(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            return _parts.ContainsKey(canonical);
        }

        public PackagePart GetPart(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            if (!_parts.TryGetValue(canonical, out var part))
                throw new PackagingException(PackagingError.PartNotFound, "part not found: " + canonical);
            return part;
        }

        public bool TryGetPart(string partName, out PackagePart part)
        {
            var canonical = PackUri.ToPartName(partName);
            return _parts.TryGetValue(canonical, out part);
        }

        public PackagePart CreatePart(string partName, string contentType)
        {
            var canonical = PackUri.ToPartName(partName);
            if (_parts.ContainsKey(canonical))
                throw new PackagingException(PackagingError.DuplicatePart, "part already exists: " + canonical);
            if (PackUri.IsRelationshipPart(canonical) || string.Equals(canonical, ContentTypesPartName, StringComparison.OrdinalIgnoreCase))
                throw new PackagingException(PackagingError.InvalidPartName, "reserved part name: " + canonical);
            ContentTypeEntry.ForOverride(canonical, contentType);
            var part = new PackagePart(canonical, contentType);
            _parts.Add(canonical, part);
            // 内容类型落位：Default 已覆盖则不再写 Override。
            var dot = canonical.LastIndexOf('.');
            var ext = dot > canonical.LastIndexOf('/') ? canonical.Substring(dot + 1) : null;
            var defaultEntry = ext == null ? null : ContentTypes.GetDefault(ext);
            if (defaultEntry == null || !string.Equals(defaultEntry.ContentType, contentType, StringComparison.OrdinalIgnoreCase))
                ContentTypes.SetOverride(canonical, contentType);
            return part;
        }

        /// <summary>读取路径专用：内容类型稍后由 [Content_Types].xml 解析补齐，不写 Override。</summary>
        internal PackagePart CreatePartWithResolvedContentType(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            if (_parts.ContainsKey(canonical))
                throw new PackagingException(PackagingError.DuplicatePart, "part already exists: " + canonical);
            var part = PackagePart.CreateForRead(canonical);
            _parts.Add(canonical, part);
            return part;
        }

        public PackagePart CreateXmlPart(string partName, string contentType, byte[] xmlBytes)
        {
            var part = CreatePart(partName, contentType);
            AttachBytes(part, xmlBytes);
            return part;
        }

        /// <summary>把字节内容绑定到部件（内存模型写回的来源）。</summary>
        public void AttachBytes(PackagePart part, byte[] bytes)
        {
            if (part == null) throw new ArgumentNullException(nameof(part));
            var copy = bytes == null ? Array.Empty<byte>() : (byte[])bytes.Clone();
            var factory = _storeFactory;
            part.StreamFactory = factory == null ? null : new Func<Stream>(() => factory(copy));
            part.MarkDirty();
        }

        public bool DeletePart(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            if (!_parts.Remove(canonical)) return false;

            // ② 连带删除该部件的关系部件及所有指向它的 Internal 关系（保持图闭合）。
            var relPartName = PackUri.RelationshipPartName(canonical);
            _parts.Remove(relPartName);
            foreach (var source in _parts.Values.ToList())
            {
                var stale = source.Relationships.Items
                    .Where(r => !r.IsExternal && string.Equals(r.ResolveTargetPartName(source.Name), canonical, StringComparison.OrdinalIgnoreCase))
                    .Select(r => r.Id).ToList();
                foreach (var id in stale) source.Relationships.Remove(id);
                if (stale.Count > 0) source.MarkDirty();
            }
            var pkgStale = Relationships.Items
                .Where(r => !r.IsExternal && string.Equals(r.ResolveTargetPartName(null), canonical, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.Id).ToList();
            foreach (var id in pkgStale) Relationships.Remove(id);

            ContentTypes.RemoveOverride(canonical);
            return true;
        }

        /// <summary>把部件改名并同步关系目标与内容类型；用于“移动/重命名部件”场景。</summary>
        public PackagePart RenamePart(string oldName, string newName)
        {
            var part = GetPart(oldName);
            var from = part.Name;
            var to = PackUri.ToPartName(newName);
            if (_parts.ContainsKey(to))
                throw new PackagingException(PackagingError.DuplicatePart, "part already exists: " + to);

            var newPart = new PackagePart(to, part.ContentType);
            foreach (var rel in part.Relationships.Items) newPart.Relationships.Add(rel);
            newPart.StreamFactory = part.StreamFactory;
            newPart.MarkDirty();

            // 先在旧拓扑上解析受影响的 Internal 关系，再迁移部件。
            var repoints = new List<(PackageRelationshipCollection Owner, PackageRelationship Rel)>();
            foreach (var source in _parts.Values)
            {
                if (ReferenceEquals(source, part)) continue;
                foreach (var rel in source.Relationships.Items)
                    if (!rel.IsExternal && string.Equals(rel.ResolveTargetPartName(source.Name), from, StringComparison.OrdinalIgnoreCase))
                        repoints.Add((source.Relationships, rel));
            }
            foreach (var rel in Relationships.Items)
                if (!rel.IsExternal && string.Equals(rel.ResolveTargetPartName(null), from, StringComparison.OrdinalIgnoreCase))
                    repoints.Add((Relationships, rel));

            _parts.Remove(from);
            _parts.Remove(PackUri.RelationshipPartName(from));
            _parts.Add(to, newPart);

            foreach (var pair in repoints)
            {
                var sourceName = ReferenceEquals(pair.Owner, Relationships) ? null : newPart.Name;
                pair.Owner.Remove(pair.Rel.Id);
                var target = PackUri.MakeRelative(sourceName ?? "/", to);
                pair.Owner.Add(pair.Rel.Id, pair.Rel.Type, target, pair.Rel.Mode);
            }

            if (ContentTypes.GetOverride(from) != null)
            {
                var ct = ContentTypes.GetOverride(from).ContentType;
                ContentTypes.RemoveOverride(from);
                ContentTypes.SetOverride(to, ct);
            }
            return newPart;
        }

        /// <summary>保存前置一致性检查；返回违规清单，空表示可安全写出。</summary>
        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            foreach (var part in _parts.Values)
            {
                if (!PackUri.IsCanonicalPartName(part.Name))
                    errors.Add("non-canonical part name: " + part.Name);
                if (ContentTypes.Resolve(part.Name) == null)
                    errors.Add("no content type for part: " + part.Name);
                foreach (var rel in part.Relationships.Items)
                {
                    if (!RelationshipId.IsValid(rel.Id))
                        errors.Add("illegal relationship id '" + rel.Id + "' on " + part.Name);
                    if (rel.IsExternal) continue;
                    string target;
                    try { target = rel.ResolveTargetPartName(part.Name); }
                    catch (PackagingException ex) { errors.Add(part.Name + " -> " + rel.Id + ": " + ex.Message); continue; }
                    if (!_parts.ContainsKey(target))
                        errors.Add(part.Name + " -> " + rel.Id + " points to missing part " + target);
                }
            }
            foreach (var rel in Relationships.InternalOnly())
            {
                string target;
                try { target = rel.ResolveTargetPartName(null); }
                catch (PackagingException ex) { errors.Add("package rel " + rel.Id + ": " + ex.Message); continue; }
                if (!_parts.ContainsKey(target))
                    errors.Add("package rel " + rel.Id + " points to missing part " + target);
            }
            var danglingOverrides = ContentTypes.Overrides
                .Where(o => !_parts.ContainsKey(o.PartName))
                .Select(o => "Override references missing part: " + o.PartName);
            errors.AddRange(danglingOverrides);
            return errors;
        }

        public void Dispose()
        {
            _parts.Clear();
        }
    }
}