using System;
using System.Collections.Generic;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 文件名判定：与所在操作系统无关的同一套规则。
    /// 直接用 <see cref="System.IO.Path.GetExtension(string)"/> 判扩展名会引入平台差异：
    /// macOS 上 “2024 年度汇报” 这类无扩展名文件可能带包后缀（.photoslibrary、.fcpbundle 等），
    /// 隐藏文件 “.pptx” 在不同实现下的“扩展名”口径也不一致，导致同一路径在两端被识别成不同格式。
    /// 因此界面层与保存层统一调用此处，只按“最后一个点、且点不在首位”取扩展名。
    /// </summary>
    public static class FileNameRules
    {
        /// <summary>可保存的演示文稿扩展名（不含点，小写）。</summary>
        public static readonly IReadOnlyList<string> PresentationExtensions = new[] { "pptx", "pptm" };

        /// <summary>可打开的文件扩展名：演示文稿、放映文件、模板（三者包结构相同）。</summary>
        public static readonly IReadOnlyList<string> OpenableExtensions = new[] { "pptx", "ppsx", "potx" };

        /// <summary>是否模板文件：打开模板得到的是一份未命名的新文稿，保存时另起文件名，不覆盖模板。</summary>
        public static bool IsTemplateFile(string path) => ExtensionOf(path) == "potx";

        /// <summary>取扩展名（小写、不含点）；无扩展名返回空串。分隔符同时接受 “/” 与 “\”（用户可粘贴另一平台的路径）。</summary>
        public static string ExtensionOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var name = LeafName(path);
            var dot = name.LastIndexOf('.');
            if (dot <= 0 || dot == name.Length - 1) return string.Empty;
            return name.Substring(dot + 1).ToLowerInvariant();
        }

        /// <summary>取文件名部分（不含目录）。</summary>
        public static string LeafName(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var cut = path.LastIndexOfAny(new[] { '/', '\\' });
            var name = cut >= 0 ? path.Substring(cut + 1) : path;
            return name;
        }

        /// <summary>是否演示文稿文件（按扩展名，不区分大小写）。</summary>
        public static bool IsPresentationFile(string path)
        {
            var ext = ExtensionOf(path);
            foreach (var known in PresentationExtensions)
                if (string.Equals(ext, known, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// 保存对话框的默认补全：已是演示文稿扩展名则原样返回；扩展名为空则补 .pptx；
        /// 其它扩展名（含只有点、无扩展名的隐藏文件）追加 .pptx 而不是静默覆盖原扩展名。
        /// </summary>
        public static string EnsurePresentationExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            var ext = ExtensionOf(path);
            if (ext.Length > 0 && IsPresentationFile(path)) return path;
            return path + "." + PresentationExtensions[0];
        }
    }
}