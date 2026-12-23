using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Opc.Packaging
{
    /// <summary>
    /// ECMA-376 Part 2 §8.2 的内容类型集合：Override 优先、Default 按扩展名回退。
    /// 不变量：同一部件名/扩展名不得存在两条互相冲突的条目；同一内容类型可有多个条目。
    /// </summary>
    public sealed class ContentTypeMap
    {
        private readonly Dictionary<string, ContentTypeEntry> _overrides =
            new Dictionary<string, ContentTypeEntry>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, ContentTypeEntry> _defaults =
            new Dictionary<string, ContentTypeEntry>(StringComparer.OrdinalIgnoreCase);

        public int OverrideCount => _overrides.Count;
        public int DefaultCount => _defaults.Count;

        public IEnumerable<ContentTypeEntry> Overrides => _overrides.Values;
        public IEnumerable<ContentTypeEntry> Defaults => _defaults.Values;

        /// <summary>新增 Default；若已存在且内容类型不同则视为冲突（§8.2.3 唯一性约束）。</summary>
        public ContentTypeEntry AddDefault(string extension, string contentType)
        {
            var entry = ContentTypeEntry.ForDefault(extension, contentType);
            if (_defaults.TryGetValue(entry.Key, out var existing))
            {
                if (!string.Equals(existing.ContentType, entry.ContentType, StringComparison.OrdinalIgnoreCase))
                    throw new PackagingException(PackagingError.DuplicateContentType,
                        "conflicting Default entries for extension '" + entry.Key + "': '" + existing.ContentType + "' vs '" + entry.ContentType + "'");
                return existing;
            }
            _defaults.Add(entry.Key, entry);
            return entry;
        }

        public ContentTypeEntry SetOverride(string partName, string contentType, bool canonicalize = true)
        {
            var entry = ContentTypeEntry.ForOverride(partName, contentType, canonicalize);
            if (_overrides.TryGetValue(entry.Key, out var existing))
            {
                if (!string.Equals(existing.ContentType, entry.ContentType, StringComparison.OrdinalIgnoreCase))
                    throw new PackagingException(PackagingError.DuplicateContentType,
                        "conflicting Override entries for part '" + entry.Key + "': '" + existing.ContentType + "' vs '" + entry.ContentType + "'");
                return existing;
            }
            _overrides.Add(entry.Key, entry);
            return entry;
        }

        public ContentTypeEntry GetOverride(string partName) =>
            partName != null && _overrides.TryGetValue(partName, out var e) ? e : null;

        public ContentTypeEntry GetDefault(string extension) =>
            extension != null && _defaults.TryGetValue(extension, out var e) ? e : null;

        /// <summary>解析某部件的内容类型：Override 优先于 Default（§8.2.3）。未找到返回 null。</summary>
        public string Resolve(string partName)
        {
            var canonical = PackUri.ToPartName(partName);
            if (_overrides.TryGetValue(canonical, out var ov)) return ov.ContentType;
            var dot = canonical.LastIndexOf('.');
            var slash = canonical.LastIndexOf('/');
            if (dot <= slash) return null;
            var ext = canonical.Substring(dot + 1);
            return _defaults.TryGetValue(ext, out var df) ? df.ContentType : null;
        }

        public bool RemoveOverride(string partName) =>
            _overrides.Remove(partName ?? string.Empty);

        /// <summary>清理指向已删除部件的 Override 条目（删除部件、替换内容类型时调用）。</summary>
        public int PruneOverridesNotIn(ISet<string> existingPartNames)
        {
            var stale = _overrides.Keys.Where(k => !existingPartNames.Contains(k)).ToList();
            foreach (var k in stale) _overrides.Remove(k);
            return stale.Count;
        }

        /// <summary>Default 表最小补齐：仅加入实际被引用的扩展名，避免无谓条目。</summary>
        public void EnsureDefaults(IEnumerable<string> partNames, Func<string, string> contentTypeOf)
        {
            foreach (var pn in partNames)
            {
                var dot = pn.LastIndexOf('.');
                if (dot <= pn.LastIndexOf('/')) continue;
                var ext = pn.Substring(dot + 1);
                if (_defaults.ContainsKey(ext)) continue;
                AddDefault(ext, contentTypeOf(pn));
            }
        }
    }
}