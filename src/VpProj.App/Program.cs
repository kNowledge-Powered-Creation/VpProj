using System;
using System.IO;
using System.Runtime.InteropServices;
using VpProj.Edit;
using VpProj.Hosts;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Shell;

namespace VpProj.App
{
    /// <summary>
    /// VP Proj 桌面程序入口：按运行平台选择系统宿主（唯一平台差异落点），随后全流程与平台无关。
    ///
    /// 用法：
    ///   VP Proj[.exe] [文稿路径]                  打开文稿；无参数则新建文稿
    ///   VP Proj[.exe] --artifact-check=&lt;目录&gt;    本机核对：产物集成声明、模块隔离、双宿主一致
    ///   VP Proj[.exe] --write-artifact=&lt;目录&gt;    生成/更新本产物的集成声明（构建收尾调用）
    ///   VP Proj[.exe] --capture=&lt;目录&gt; [文稿路径] 无交互呈现：把编辑页与放映首帧落成图片（无桌面时用）
    ///   VP Proj[.exe] --exec=&lt;指令号&gt; --out=&lt;目录&gt; [--payload=&lt;文档正文&gt;]
    ///                                            执行驱动：根进程派生执行子进程跑一条指令并回传成果
    ///   VP Proj[.exe] --exec-child --style=&lt;指令号&gt; --out=&lt;目录&gt;
    ///                                            执行子进程入口（由根进程派生，不建议手工调用）
    /// </summary>
    public static class Program
    {
        /// <summary>设计基准窗口：1280×800 设计像素（与界面层设计稿一致）。</summary>
        private const double WindowWidth = 1280;
        private const double WindowHeight = 800;

        public static int Main(string[] args)
        {
            try
            {
                if (HasFlag(args, "--artifact-check", out var checkDir)) return ConsistencyCheck.Run(checkDir);
                if (HasFlag(args, "--write-artifact", out var artifactDir)) return WriteArtifact(artifactDir);
                if (HasFlag(args, "--capture", out var captureDir)) return Capture(captureDir, args);
                if (ExecutionDriver.HasFlag(args, ExecutionDriver.ChildFlag)) return ExecutionDriver.RunChild(args);
                if (HasFlag(args, "--exec", out var execStyle)) return ExecutionDriver.RunRoot(execStyle, args);
                return RunDesktop(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("启动失败：" + ex.GetType().Name + " " + ex.Message);
                return 1;
            }
        }

        private static DesktopHost CreateHost()
        {
            var platform = Paths.CurrentPlatform();
            if (platform == Paths.MacPlatform) return new MacDesktopHost("VP Proj", "1.0.0");
            if (platform == Paths.WindowsPlatform) return new WindowsDesktopHost("VP Proj", "1.0.0");
            if (platform == Paths.LinuxPlatform) return new LinuxDesktopHost("VP Proj", "1.0.0");
            return new HeadlessHost("VP Proj", "1.0.0");
        }

        private static int RunDesktop(string[] args)
        {
            var (path, workDir) = StartupArguments.Parse(args);
            var host = CreateHost();
            var app = new VpProjApplication(host);
            var metrics = new HostMetrics(WindowWidth, WindowHeight, InterfaceScale());
            var shown = app.Start(metrics, path);
            if (!shown)
            {
                // 无图形会话（自检进程、无桌面的远程会话）：不建窗口，只把第一帧交给输出目录，便于核对。
                var dir = Path.GetFullPath(workDir);
                var frame = app.CaptureFrame(metrics, dir, "startup-frame");
                // Linux 上把“为什么没有窗口”说清楚（没有图形会话、缺 X11 库……），而不是静默退出。
                if (host is LinuxDesktopHost linux && !string.IsNullOrEmpty(linux.StartupDiagnostic))
                    Console.Error.WriteLine("VP Proj 无法打开窗口：" + linux.StartupDiagnostic);
                Console.WriteLine("VP Proj 1.0.0 · 无桌面会话，未建立窗口；已呈现首帧：" + frame);
                app.Shutdown();
                return 0;
            }
            RunMessageLoop(app);
            app.Shutdown();
            return 0;
        }

        /// <summary>
        /// 窗口消息循环：两端同一份。窗口层取消息并阻塞等待（最多 16ms），超时即空闲帧；
        /// 每次唤醒后推进计时，再按页面状态决定是否标记重绘。页面无变化时不重画。
        /// 退出条件由窗口层给出（Windows 收到 WM_QUIT / 窗口销毁；Linux 收到窗口管理器的关窗请求）。
        /// </summary>
        private static void RunMessageLoop(VpProjApplication app)
        {
            var last = Environment.TickCount64;
            while (true)
            {
                var pulse = app.Desktop.PumpMessages(16);
                if (pulse == HostPulse.Closed) break;
                var now = Environment.TickCount64;
                app.Tick(now - last);
                last = now;
                app.Present();
            }
        }

        /// <summary>系统界面缩放：只用于把设计单位换成设备像素，不改变布局（真实系数由窗口层按显示器 DPI 给出）。</summary>
        private static double InterfaceScale() => 1.0;

        private static int Capture(string dir, string[] args)
        {
            var target = Path.GetFullPath(string.IsNullOrEmpty(dir) ? "capture-out" : dir);
            Directory.CreateDirectory(target);
            var host = CreateHost();
            var app = new VpProjApplication(host);
            var metrics = new HostMetrics(WindowWidth, WindowHeight, 1.0);
            app.Start(metrics, StartupArguments.Parse(args).Path);
            var editor = app.CaptureFrame(metrics, target, "editor");
            app.Host.StartPresenting(0);
            var stage = app.CaptureFrame(new HostMetrics(WindowWidth, WindowHeight - 80, 1.0), target, "present-first");
            app.Host.StopPresenting();
            app.Shutdown();
            Console.WriteLine("编辑页：" + editor);
            Console.WriteLine("放映首帧：" + stage);
            return 0;
        }

        private static int WriteArtifact(string dir)
        {
            var target = string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir;
            var rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
            var artifact = PlatformBuildArtifact.Describe(rid, target, "VpProj.App");
            var problems = artifact.Validate();
            var path = artifact.Write(Path.Combine(target, "platform-artifact.json"));
            Console.WriteLine("产物声明：" + path);
            Console.WriteLine("  平台 " + artifact.TargetPlatform + " / " + artifact.Architecture + " / 版本 " + artifact.Version);
            foreach (var id in PlatformBuildArtifact.RequiredModules)
                Console.WriteLine("  " + ModuleIds.DisplayName(id) + "：" + (artifact.Includes(id) ? "包含 " + artifact.VersionOf(id) : "缺少"));
            if (problems.Count > 0)
            {
                foreach (var p in problems) Console.Error.WriteLine("  不满足：" + p);
                return 2;
            }
            return 0;
        }

        private static bool HasFlag(string[] args, string name, out string value)
        {
            value = null;
            if (args == null) return false;
            foreach (var raw in args)
            {
                if (raw == name) { value = AppContext.BaseDirectory; return true; }
                if (raw.StartsWith(name + "=", StringComparison.Ordinal))
                {
                    value = raw.Substring(name.Length + 1);
                    return true;
                }
            }
            return false;
        }
    }
}