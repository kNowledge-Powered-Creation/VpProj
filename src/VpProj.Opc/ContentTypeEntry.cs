using System;
using System.Text.RegularExpressions;

namespace VpProj.Opc.Packaging
{
    /// <summary>ECMA-376 Part 2 §8.2：[Content_Types].xml 中的 Override / Default 条目。</summary>
    public sealed class ContentTypeEntry
    {
        private static readonly Regex MediaTypePattern = new Regex(
            @"^[!#$%&'*+\-.^_`|~0-9A-Za-z]+/[!#$%&'*+\-.^_`|~0-9A-Za-z]+(\s*;\s*[!#$%&'*+\-.^_`|~0-9A-Za-z]+=[^;\s]+)*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex ExtensionPattern = new Regex(
            @"^[^./\\]{1,255}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private ContentTypeEntry(string contentType, bool isDefault, string key)
        {
            ContentType = contentType;
            IsDefault = isDefault;
            Key = key;
        }

        public string ContentType { get; }
        public bool IsDefault { get; }

        /// <summary>Default 条目为扩展名（不含点，大小写不敏感）；Override 条目为规范部件名。</summary>
        public string Key { get; }

        public string PartName => IsDefault ? null : Key;
        public string Extension => IsDefault ? Key : null;

        public static ContentTypeEntry ForDefault(string extension, string contentType)
        {
            if (extension == null) throw new ArgumentNullException(nameof(extension));
            var ext = extension;
            if (ext.StartsWith(".", StringComparison.Ordinal)) ext = ext.Substring(1);
            ValidateMediaType(contentType, "Default");
            if (!ExtensionPattern.IsMatch(ext))
                throw new PackagingException(PackagingError.InvalidContentType, "invalid part extension: '" + extension + "'");
            return new ContentTypeEntry(contentType, true, ext.ToLowerInvariant());
        }

        public static ContentTypeEntry ForOverride(string partName, string contentType, bool canonicalize = true)
        {
            if (partName == null) throw new ArgumentNullException(nameof(partName));
            ValidateMediaType(contentType, "Override");
            var pn = canonicalize ? PackUri.ToPartName(partName) : partName;
            if (!PackUri.IsCanonicalPartName(pn))
                throw new PackagingException(PackagingError.InvalidPartName, "Override part name is not canonical: '" + pn + "'");
            return new ContentTypeEntry(contentType, false, pn);
        }

        private static void ValidateMediaType(string contentType, string kind)
        {
            if (contentType == null || !MediaTypePattern.IsMatch(contentType))
                throw new PackagingException(PackagingError.InvalidContentType,
                    kind + " content type is not a valid RFC 2616 media type: '" + contentType + "'");
        }

        public override string ToString() => (IsDefault ? "Default(" : "Override(") + Key + " -> " + ContentType + ")";
    }
}