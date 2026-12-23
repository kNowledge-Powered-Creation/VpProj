using System;
using System.Collections.Generic;

namespace VpProj.Opc.Packaging
{
    /// <summary>ECMA-376 Part 2 §9.3.2.1：TargetMode。</summary>
    public enum TargetMode
    {
        Internal = 0,
        External = 1
    }

    /// <summary>ECMA-376 Part 2 §9.3.2：一条关系（Id / Type / Target / TargetMode）。</summary>
    public sealed class PackageRelationship
    {
        public const string InternalModeToken = "Internal";
        public const string ExternalModeToken = "External";

        public PackageRelationship(string id, string type, string target, TargetMode mode)
        {
            Id = id;
            Type = type;
            Target = target;
            Mode = mode;
        }

        public string Id { get; }
        public string Type { get; }
        public string Target { get; }
        public TargetMode Mode { get; }

        public bool IsExternal => Mode == TargetMode.External;

        /// <summary>仅在 Internal 关系上可用；External 关系返回到其 URI 的字符串。</summary>
        public string ResolveTargetPartName(string sourcePartName)
        {
            if (IsExternal) throw new PackagingException(PackagingError.InvalidRelationshipTarget, "external relationship has no package part: " + Target);
            return PackUri.ResolveRelative(sourcePartName, Target);
        }
    }
}