using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Contracts
{
    /// <summary>
    /// 构建产物集成契约：一份产物必须聚合并声明编辑、放映、文件读写、界面层四类模块及其版本。
    ///
    /// 约束：声明由“读取产物目录本身”生成，不以构建脚本的说法为准；缺任一模块、版本不可读、
    /// 运行目标与目标平台错位、同一产物重复生成声明不逐字节一致的，均判为不合格产物，不允许交付。
    /// </summary>
    public static class BuildArtifactContract
    {
        /// <summary>必须聚合的模块标识（顺序即说明文档中的呈现顺序）。</summary>
        public static readonly IReadOnlyList<string> RequiredModules = new[] { "edit", "play", "fileio", "ui" };

        /// <summary>声明文件的固定文件名（每个产物根目录一份）。</summary>
        public const string DeclarationFileName = "platform-artifact.json";

        /// <summary>平台取值（交付平台只有这两个，避免把 Windows 产物贴上 Linux 标签）。</summary>
        public static readonly IReadOnlyList<string> TargetPlatforms = new[] { "windows", "linux" };

        /// <summary>架构取值。</summary>
        public static readonly IReadOnlyList<string> Architectures = new[] { "x64", "arm64" };

        /// <summary>声明字段清单（字段 → 含义）。</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> DeclarationFields = new[]
        {
            new KeyValuePair<string, string>("artifact", "产物名称"),
            new KeyValuePair<string, string>("runtimeIdentifier", "构建目标（如 win-x64）"),
            new KeyValuePair<string, string>("targetPlatform", "目标平台（windows / linux）"),
            new KeyValuePair<string, string>("architecture", "架构（x64 / arm64）"),
            new KeyValuePair<string, string>("version", "产物版本（与程序集版本同源）"),
            new KeyValuePair<string, string>("entryAssembly", "启动程序集"),
            new KeyValuePair<string, string>("modules", "四类模块是否已包含"),
            new KeyValuePair<string, string>("moduleVersions", "四类模块各自的程序集版本"),
            new KeyValuePair<string, string>("assemblies", "产物内程序集清单"),
        };

        /// <summary>双平台必须一致的编译与产物规则（构建侧口径，便于核对方据此处复现）。</summary>
        public static readonly IReadOnlyList<string> BuildRules = new[]
        {
            "同一份源码、同一条构建命令产出四个目标，不为两端维护两套工程",
            "每个目标从一份不含 bin/obj 的源码快照构建，任意顺序、反复执行互不串扰",
            "产物为不带运行时的托管程序集与依赖清单，由目标平台上的 .NET 8 运行时启动",
            "目标平台原生启动程序由 SDK 按运行目标生成（Windows 为 PE，Linux 为 ELF）",
            "产物中出现本平台之外的二进制内容即判失败",
            "构建结束后自动对每份产物跑同一套核对用例，任一份不通过则以非零状态退出",
        };

        /// <summary>模块标识 → 面向使用者的名称（缺件提示直接可读，不必再查标识表）。</summary>
        public static string ChineseLabel(string moduleId) => moduleId switch
        {
            "edit" => "幻灯片编辑（edit）",
            "play" => "幻灯片播放（play）",
            "fileio" => "文件读写（fileio）",
            "ui" => "UI 界面层（ui）",
            _ => moduleId,
        };

        /// <summary>按已读到的声明字段核对产物是否可交付；返回不满足项。</summary>
        public static IReadOnlyList<string> Validate(string runtimeIdentifier, string targetPlatform, string architecture,
            string version, string entryAssembly, IReadOnlyDictionary<string, bool> modules,
            IReadOnlyDictionary<string, string> moduleVersions)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(runtimeIdentifier)) problems.Add("产物未声明构建目标");
            if (string.IsNullOrWhiteSpace(targetPlatform)) problems.Add("产物未声明目标平台");
            else if (!TargetPlatforms.Contains(targetPlatform)) problems.Add("目标平台取值非法：" + targetPlatform);
            if (!string.IsNullOrWhiteSpace(architecture) && !Architectures.Contains(architecture))
                problems.Add("架构取值非法：" + architecture);
            if (string.IsNullOrWhiteSpace(version)) problems.Add("产物未声明版本");
            if (string.IsNullOrWhiteSpace(entryAssembly)) problems.Add("产物未声明启动程序集");

            foreach (var id in RequiredModules)
            {
                var present = modules != null && modules.TryGetValue(id, out var v) && v;
                if (!present) problems.Add("产物缺少模块：" + ChineseLabel(id));
                else if (moduleVersions == null || !moduleVersions.TryGetValue(id, out var ver) || string.IsNullOrEmpty(ver))
                    problems.Add("模块未声明版本：" + ChineseLabel(id));
            }

            // 运行目标与目标平台必须吻合（win-* → windows，linux-* → linux）。
            if (!string.IsNullOrWhiteSpace(runtimeIdentifier))
            {
                var expected = runtimeIdentifier.StartsWith("win-", StringComparison.Ordinal) ? "windows"
                    : runtimeIdentifier.StartsWith("linux-", StringComparison.Ordinal) ? "linux" : null;
                if (expected != null && !string.Equals(expected, targetPlatform, StringComparison.Ordinal))
                    problems.Add("构建目标与目标平台不一致：" + runtimeIdentifier + " ≠ " + targetPlatform);
            }
            return problems;
        }
    }
}