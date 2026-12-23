using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// 单个源部件（或包）的关系集合。不变量：
    /// ① RelateTo 使用给定 Id 时，Id 必须合法（NCName, ≤1024）且未占用；
    /// ② TargetMode 仅 Internal/External 两值；
    /// ③ 同一 Id 只存在一条关系（大小写不敏感去重，因 .rels 的 Id 在 XML 中按 xsd:ID 处理）。
    /// 3–1 个关系的常规规模下用 Dictionary 已足够，无需关系图索引。
    /// </summary>
    public sealed class PackageRelationshipCollection
    {
        private readonly Dictionary<string, PackageRelationship> _byId =
            new Dictionary<string, PackageRelationship>(StringComparer.Ordinal);

        public int Count => _byId.Count;

        public IEnumerable<PackageRelationship> Items => _byId.Values;

        public bool Contains(string id) => id != null && _byId.ContainsKey(id);

        public PackageRelationship GetById(string id)
        {
            if (id == null || !_byId.TryGetValue(id, out var rel))
                throw new PackagingException(PackagingError.InvalidRelationshipId, "relationship id not found: " + id);
            return rel;
        }

        public PackageRelationship Add(PackageRelationship relationship)
        {
            if (relationship == null) throw new ArgumentNullException(nameof(relationship));
            return Add(relationship.Id, relationship.Type, relationship.Target, relationship.Mode);
        }

        public PackageRelationship Add(string id, string type, string target, TargetMode mode = TargetMode.Internal)
        {
            if (!RelationshipId.IsValid(id))
                throw new PackagingException(PackagingError.InvalidRelationshipId,
                    "relationship id must be an NCName of at most 1024 chars: '" + id + "'");
            if (string.IsNullOrEmpty(type) || !Uri.IsWellFormedUriString(type, UriKind.Absolute))
                throw new PackagingException(PackagingError.InvalidRelationshipType,
                    "relationship type must be an absolute URI: '" + type + "'");
            if (target == null)
                throw new PackagingException(PackagingError.InvalidRelationshipTarget, "relationship target is null");
            if (mode == TargetMode.Internal)
            {
                if (target.IndexOf('#') >= 0)
                    throw new PackagingException(PackagingError.InvalidRelationshipTarget,
                        "internal target must not contain a fragment: '" + target + "'");
            }
            if (_byId.ContainsKey(id))
                throw new PackagingException(PackagingError.DuplicateRelationshipId, "duplicate relationship id: " + id);
            var rel = new PackageRelationship(id, type, target, mode);
            _byId.Add(id, rel);
            return rel;
        }

        public PackageRelationship AddAutoId(string type, string target, TargetMode mode = TargetMode.Internal)
        {
            var id = NextId();
            return Add(id, type, target, mode);
        }

        public string NextId()
        {
            // 常规规模很小，线性递增探测即可；号段稀疏时也能正确跳过。
            var n = _byId.Count + 1;
            while (true)
            {
                var candidate = "rId" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!_byId.ContainsKey(candidate)) return candidate;
                n++;
            }
        }

        public bool Remove(string id) => id != null && _byId.Remove(id);

        public void Clear() => _byId.Clear();

        /// <summary>包级关系过滤：External 关系跳过目标部件检查。</summary>
        public IEnumerable<PackageRelationship> InternalOnly() => _byId.Values.Where(r => !r.IsExternal);
    }
}