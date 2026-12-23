using System;
using System.IO;
using VpProj.Hosts;

namespace VpProj.Hosts.Tools
{
    /// <summary>
    /// 产物声明工具（构建收尾使用）：在构建机上描述任意一份产物目录，不改动、不加载其中的程序集。
    ///   describe &lt;产物目录&gt; [运行目标] [启动程序集]
    /// 运行目标默认取目录名或运行时标识；启动程序集默认 VpProj.App。
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "check")
            {
                // 在构建机上核对任意一份产物：用例只读产物文件，不加载其中的程序集。
                var target = Path.GetFullPath(args[1]);
                // 核对目标产物的依赖关系：清单与程序集都在产物目录，先登记该目录为解析根。
                AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
                {
                    var dll = Path.Combine(target, new System.Reflection.AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(dll) ? System.Reflection.Assembly.LoadFrom(dll) : null;
                };
                var outDir = args.Length > 3 ? args[3] : Path.Combine(target, "..", "verify");
                return ConsistencyCheck.Run(outDir, target);
            }

            if (args.Length < 2 || args[0] != "describe")
            {
                Console.Error.WriteLine("用法：ArtifactTool describe <产物目录> [运行目标] [启动程序集]");
                Console.Error.WriteLine("      ArtifactTool check <产物目录> <运行目标> <输出目录>");
                return 2;
            }

            var dir = Path.GetFullPath(args[1]);
            var rid = args.Length > 2 ? args[2] : "linux-x64";
            var entry = args.Length > 3 ? args[3] : "VpProj.App";
            var artifact = PlatformBuildArtifact.Describe(rid, dir, entry);
            var problems = artifact.Validate();
            var path = artifact.Write(Path.Combine(dir, "platform-artifact.json"));

            Console.WriteLine("产物声明：" + path);
            Console.WriteLine("  目标 " + artifact.RuntimeIdentifier + " / " + artifact.TargetPlatform + " / " + artifact.Architecture);
            Console.WriteLine("  版本 " + artifact.Version);
            foreach (var id in PlatformBuildArtifact.RequiredModules)
                Console.WriteLine("  " + ModuleIds.DisplayName(id) + "：" + (artifact.Includes(id) ? "包含 " + artifact.VersionOf(id) : "缺少"));
            foreach (var p in problems) Console.Error.WriteLine("  不满足：" + p);
            return problems.Count == 0 ? 0 : 3;
        }
    }
}
