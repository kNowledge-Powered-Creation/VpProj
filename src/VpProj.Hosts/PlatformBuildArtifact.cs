using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace VpProj.Hosts
{
    /// <summary>
    /// 构建产物集成契约：一份产物声明自己承载了哪些模块、各自版本、面向哪个平台。
    /// 各构建目标只产出这一份声明（<c>platform-artifact.json</c>），聚合方按它判断该产物是否可直接交付。
    /// 契约要求聚合的模块固定为：编辑、放映、文件读写、界面层；缺任一项即视为该产物不完整。
    /// </summary>
    public sealed class PlatformBuildArtifact
    {
        /// <summary>必须随产物聚合的模块标识（顺序即文档中的呈现顺序）。</summary>
        public static readonly IReadOnlyList<string> RequiredModules = VpProj.Contracts.BuildArtifactContract.RequiredModules;

        public string Artifact { get; set; }

        public string RuntimeIdentifier { get; set; }

        public string TargetPlatform { get; set; }

        public string Architecture { get; set; }

        public string Version { get; set; }

        public string EntryAssembly { get; set; }

        /// <summary>模块标识 → 是否已包含进产物。</summary>
        public Dictionary<string, bool> Modules { get; set; } = new Dictionary<string, bool>(StringComparer.Ordinal);

        /// <summary>模块标识 → 程序集版本（未包含时为空）。</summary>
        public Dictionary<string, string> ModuleVersions { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>产物内的程序集文件（相对产物根目录）。</summary>
        public List<string> Assemblies { get; set; } = new List<string>();

        public bool Includes(string moduleId) => Modules.TryGetValue(moduleId ?? string.Empty, out var value) && value;

        public string VersionOf(string moduleId) =>
            ModuleVersions.TryGetValue(moduleId ?? string.Empty, out var value) ? value : null;

        /// <summary>逐项核对契约；返回全部不满足项（空表示满足）。规则取自构建产物集成契约，一处定义。</summary>
        public IReadOnlyList<string> Validate() =>
            VpProj.Contracts.BuildArtifactContract.Validate(
                RuntimeIdentifier, TargetPlatform, Architecture, Version, EntryAssembly, Modules, ModuleVersions);

        /// <summary>
        /// 从产物目录读出实际内容生成声明：模块是否包含以“程序集文件存在且版本可读”为准，
        /// 不以构建脚本的说法为准。这样产物被删件或替换后，声明会随之不成立。
        /// </summary>
        public static PlatformBuildArtifact Describe(string runtimeIdentifier, string artifactDirectory, string entryAssembly)
        {
            if (string.IsNullOrEmpty(artifactDirectory)) throw new ArgumentNullException(nameof(artifactDirectory));
            var dir = Path.GetFullPath(artifactDirectory);
            var artifact = new PlatformBuildArtifact
            {
                Artifact = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)),
                RuntimeIdentifier = runtimeIdentifier,
                TargetPlatform = Paths.PlatformOf(runtimeIdentifier),
                Architecture = Paths.ArchitectureOf(runtimeIdentifier),
                EntryAssembly = entryAssembly ?? string.Empty,
            };

            // 版本取应用清单里的统一版本；清单缺失时退回到启动程序集的程序集版本。
            artifact.Version = Paths.ReadManifestVersion(dir) ?? Paths.ReadAssemblyVersion(dir, artifact.EntryAssembly);

            foreach (var assembly in Directory.GetFiles(dir, "VpProj.*.dll", SearchOption.TopDirectoryOnly))
                artifact.Assemblies.Add(Path.GetFileName(assembly));
            artifact.Assemblies.Sort(StringComparer.Ordinal);

            foreach (var id in ModuleIds.All)
            {
                var assemblyName = ModuleIds.AssemblyOf(id);
                var path = Path.Combine(dir, assemblyName + ".dll");
                var present = File.Exists(path);
                artifact.Modules[id] = present;
                artifact.ModuleVersions[id] = present ? Paths.ReadAssemblyVersion(dir, assemblyName) : null;
            }
            return artifact;
        }

        /// <summary>序列化为稳定顺序的 JSON（同一产物重复读取得到逐字节相同的文本）。</summary>
        public string ToJson()
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            Field(sb, "artifact", Artifact, true);
            Field(sb, "runtimeIdentifier", RuntimeIdentifier, true);
            Field(sb, "targetPlatform", TargetPlatform, true);
            Field(sb, "architecture", Architecture, true);
            Field(sb, "version", Version, true);
            Field(sb, "entryAssembly", EntryAssembly, true);
            sb.Append("  \"modules\": {");
            var first = true;
            foreach (var id in ModuleIds.All)
            {
                sb.Append(first ? "\n" : ",\n");
                first = false;
                sb.Append("    \"").Append(id).Append("\": ").Append(Includes(id) ? "true" : "false");
            }
            sb.Append("\n  },\n  \"moduleVersions\": {");
            first = true;
            foreach (var id in ModuleIds.All)
            {
                sb.Append(first ? "\n" : ",\n");
                first = false;
                sb.Append("    \"").Append(id).Append("\": ").Append(Quote(VersionOf(id)));
            }
            sb.Append("\n  },\n  \"assemblies\": [");
            for (var i = 0; i < Assemblies.Count; i++)
            {
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    ").Append(Quote(Assemblies[i]));
            }
            sb.Append(Assemblies.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
            return sb.ToString();
        }

        /// <summary>写声明文本到产物目录，返回落盘路径。</summary>
        public string Write(string path)
        {
            File.WriteAllText(path, ToJson(), new UTF8Encoding(false));
            return path;
        }

        /// <summary>读取一次声明（只解析本契约关心的字段；声明由本程序生成，字段顺序稳定）。</summary>
        public static PlatformBuildArtifact Read(string path)
        {
            var text = File.ReadAllText(path);
            var artifact = new PlatformBuildArtifact
            {
                Artifact = Scalar(text, "artifact"),
                RuntimeIdentifier = Scalar(text, "runtimeIdentifier"),
                TargetPlatform = Scalar(text, "targetPlatform"),
                Architecture = Scalar(text, "architecture"),
                Version = Scalar(text, "version"),
                EntryAssembly = Scalar(text, "entryAssembly"),
            };
            var modules = Section(text, "modules");
            foreach (var id in ModuleIds.All)
                artifact.Modules[id] = Regex.IsMatch(modules, "\"" + Regex.Escape(id) + "\":\\s*true");
            var versions = Section(text, "moduleVersions");
            foreach (var id in ModuleIds.All)
                artifact.ModuleVersions[id] = Value(versions, id);
            var assemblies = Section(text, "assemblies");
            foreach (Match m in Regex.Matches(assemblies, "\"([^\"]+)\""))
                artifact.Assemblies.Add(m.Groups[1].Value);
            return artifact;
        }

        private static void Field(StringBuilder sb, string name, string value, bool comma) =>
            sb.Append("  ").Append(Quote(name)).Append(": ").Append(Quote(value)).Append(comma ? ",\n" : "\n");

        private static string Quote(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(ch); break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static string Scalar(string text, string name)
        {
            var m = Regex.Match(text, "\"" + Regex.Escape(name) + "\":\\s*(?:\"([^\"]*)\"|null)");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string Section(string text, string name)
        {
            var start = text.IndexOf("\"" + name + "\":", StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            var open = text.IndexOfAny(new[] { '{', '[' }, start);
            if (open < 0) return string.Empty;
            var target = text[open];
            var close = target == '{' ? '}' : ']';
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                if (text[i] == target) depth++;
                else if (text[i] == close && --depth == 0) return text.Substring(open + 1, i - open - 1);
            }
            return string.Empty;
        }

        private static string Value(string section, string name)
        {
            var m = Regex.Match(section, "\"" + Regex.Escape(name) + "\":\\s*(?:\"([^\"]*)\"|null)");
            return m.Success && m.Groups[1].Success ? m.Groups[1].Value : null;
        }
    }

    /// <summary>模块标识与程序集的对应关系：一处定义，构建、核对、文档三处共用。</summary>
    public static class ModuleIds
    {
        public const string Edit = "edit";
        public const string Play = "play";
        public const string FileIo = "fileio";
        public const string Ui = "ui";

        public static readonly IReadOnlyList<string> All = new[] { Edit, Play, FileIo, Ui };

        public static string AssemblyOf(string moduleId) => moduleId switch
        {
            Edit => "VpProj.Edit",
            Play => "VpProj.Play",
            FileIo => "VpProj.Opc",
            Ui => "VpProj.Ui",
            _ => null,
        };

        public static string DisplayName(string moduleId) => moduleId switch
        {
            Edit => "幻灯片编辑模块",
            Play => "幻灯片播放模块",
            FileIo => "文件读写模块",
            Ui => "UI 界面层",
            _ => moduleId ?? "未知模块",
        };
    }

    /// <summary>运行目标到平台、架构、可执行文件名的换算。</summary>
    public static class Paths
    {
        public const string WindowsPlatform = "windows";
        public const string MacPlatform = "macos";
        public const string LinuxPlatform = "linux";

        public static string PlatformOf(string runtimeIdentifier)
        {
            if (string.IsNullOrEmpty(runtimeIdentifier)) return null;
            if (runtimeIdentifier.StartsWith("win-", StringComparison.Ordinal) || runtimeIdentifier == "win") return WindowsPlatform;
            if (runtimeIdentifier.StartsWith("osx-", StringComparison.Ordinal) || runtimeIdentifier == "osx") return MacPlatform;
            if (runtimeIdentifier.StartsWith("linux-", StringComparison.Ordinal) || runtimeIdentifier == "linux") return LinuxPlatform;
            return "other";
        }

        public static string ArchitectureOf(string runtimeIdentifier)
        {
            if (string.IsNullOrEmpty(runtimeIdentifier)) return null;
            var dash = runtimeIdentifier.IndexOf('-');
            return dash < 0 ? null : runtimeIdentifier.Substring(dash + 1);
        }

        public static string ExecutableName(string baseName, string platform) =>
            platform == WindowsPlatform ? baseName + ".exe" : baseName;

        /// <summary>从目录里的 <c>*.deps.json</c> 读应用版本（发布清单与程序集版本同源时为同一值）。</summary>
        public static string ReadManifestVersion(string dir)
        {
            foreach (var deps in Directory.GetFiles(dir, "VpProj.App.deps.json"))
            {
                var text = File.ReadAllText(deps);
                var m = Regex.Match(text, "\"version\"\\s*:\\s*\"([0-9]+\\.[0-9]+\\.[0-9]+)\"");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        public static string ReadAssemblyVersion(string dir, string assemblyBaseName)
        {
            if (string.IsNullOrEmpty(assemblyBaseName)) return null;
            var name = assemblyBaseName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? assemblyBaseName.Substring(0, assemblyBaseName.Length - 4)
                : assemblyBaseName;
            var path = Path.Combine(dir, name + ".dll");
            if (!File.Exists(path)) return null;
            try
            {
                // 只读程序集元数据，不加载、不执行产物代码（产物可能属于另一平台，不能在本机运行）。
                return System.Reflection.AssemblyName.GetAssemblyName(path).Version is { } v
                    ? $"{v.Major}.{v.Minor}.{v.Build}"
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>本机运行平台，用于给“当前进程”贴上同一个平台标签。</summary>
        public static string CurrentPlatform()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return WindowsPlatform;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return MacPlatform;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return LinuxPlatform;
            return "other";
        }
    }
}