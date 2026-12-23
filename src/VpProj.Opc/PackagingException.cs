using System;

namespace VpProj.Opc.Packaging
{
    /// <summary>包处理错误码。</summary>
    public enum PackagingError
    {
        InvalidPartName,
        DuplicatePart,
        PartNotFound,
        InvalidRelationshipId,
        DuplicateRelationshipId,
        InvalidRelationshipType,
        InvalidRelationshipMode,
        InvalidRelationshipTarget,
        InvalidContentType,
        MissingContentType,
        DuplicateContentType,
        InvalidXmlContent,
        ZipError,
        PackageCorrupt
    }

    public class PackagingException : Exception
    {
        public PackagingException(PackagingError code, string message, Exception inner = null)
            : base("[" + code + "] " + message, inner)
        {
            Code = code;
        }

        public PackagingError Code { get; }
    }
}