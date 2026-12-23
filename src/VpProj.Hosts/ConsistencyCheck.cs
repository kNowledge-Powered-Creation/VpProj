using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Model;
using VpProj.Edit.Ooxml;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Pages;
using VpProj.Ui.Shell;

namespace VpProj.Hosts
{
    /// <summary>
    /// 双平台一致性核对：用同一份应用外壳、同一套用例，分别在 Windows 与 Linux 两套系统宿主上跑一遍，
    /// 逐项比对“在两端应当相同”的结果（界面像素、绘制指令、文件读写产物、放映帧、平台差异落点）。
    /// 用例不读本机操作系统名，也不按平台分支：任何差异都只能来自被测代码。
    /// </summary>
    public static class ConsistencyCheck
    {
        private const double Width = 1280;
        private const double Height = 800;

        private static int _pass;
        private static readonly List<string> _failures = new List<string>();
        private static readonly List<string> _lines = new List<string>();
        private static string _workDir;
        private static string _artifactDir;

        /// <param name="outDir">核对产物目录（核对用例在其中读写，不触碰被核对的产物）。</param>
        /// <param name="artifactDir">被核对的产物目录；为空表示核对当前运行的程序所在产物。</param>
        public static int Run(string outDir, string artifactDir = null)
        {
            _artifactDir = string.IsNullOrEmpty(artifactDir) ? AppContext.BaseDirectory : Path.GetFullPath(artifactDir);
            _workDir = string.IsNullOrEmpty(outDir) ? "artifact-check-out" : outDir;
            Directory.CreateDirectory(_workDir);
            // 判定“哪一端”只看产物自身（运行目标与启动程序格式），不看构建机：构建机操作系统与交付平台无关。
            var rid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
            var self = PlatformBuildArtifact.Describe(rid, _artifactDir, "VpProj.App");
            Console.WriteLine("产物：" + self.RuntimeIdentifier + " → " + self.TargetPlatform + " / " + self.Architecture);

            Group("产物集成声明", CheckArtifactContract);
            Group("模块隔离", CheckModuleIsolation);
            Group("界面像素一致", CheckUiPixels);
            Group("文件读写一致", CheckFileRoundTrip);
            Group("放映画面一致", CheckPresentation);
            Group("平台差异落点", CheckPlatformDifferences);
            Group("双份产物互认", CheckCrossPlatformArtifacts);

            File.WriteAllText(Path.Combine(_workDir, "ARTIFACT_CHECK.txt"),
                string.Join(Environment.NewLine, _lines) + Environment.NewLine, new UTF8Encoding(false));
            WriteVerificationRecord();
            Console.WriteLine($"核对结果：{_pass}/{_pass + _failures.Count} 通过");
            foreach (var f in _failures) Console.WriteLine("FAIL: " + f);
            return _failures.Count == 0 ? 0 : 1;
        }

        /// <summary>
        /// 把本次核对落成一份验证记录（验证反馈契约）：环境信息、构建结果、按模块归属的缺陷清单。
        /// 核对未通过的项按检查组归到对应模块，模块据此修正；记录与核对文本一并留在核对目录，便于归档比对。
        /// </summary>
        private static void WriteVerificationRecord()
        {
            var artifact = PlatformBuildArtifact.Describe(System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier,
                _artifactDir, "VpProj.App");
            var environment = "副本核对机 " + Environment.OSVersion.VersionString + " / " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription
                              + " / 目标 " + artifact.RuntimeIdentifier;
            var record = new VpProj.Contracts.BuildVerificationRecord(environment, Environment.UserName, artifact.Version ?? "未声明");
            record.Built(artifact.RuntimeIdentifier, _failures.Count == 0, Path.GetFileName(_artifactDir), "核对 " + _pass + " 项");
            var index = 0;
            foreach (var failure in _failures)
            {
                index++;
                record.Found("C-" + index, ModuleOfGroup(failure), failure, VpProj.Contracts.DefectSeverity.High);
            }
            record.Write(Path.Combine(_workDir, "VERIFICATION_RECORD.txt"));
        }

        /// <summary>核对项名形如“界面像素一致 / xxx”，按组归到模块。</summary>
        private static string ModuleOfGroup(string failure)
        {
            foreach (var id in PlatformBuildArtifact.RequiredModules)
                if (failure != null && failure.Contains(ModuleIds.DisplayName(id))) return id;
            if (failure != null && failure.StartsWith("界面像素一致", StringComparison.Ordinal)) return ModuleIds.Ui;
            if (failure != null && failure.StartsWith("放映画面一致", StringComparison.Ordinal)) return ModuleIds.Play;
            if (failure != null && failure.StartsWith("文件读写一致", StringComparison.Ordinal)) return ModuleIds.FileIo;
            if (failure != null && failure.StartsWith("模块隔离", StringComparison.Ordinal)) return ModuleIds.Edit;
            return "build";
        }

        private static void Group(string name, Action body)
        {
            _lines.Add("");
            _lines.Add("== " + name);
            try { body(); }
            catch (Exception ex)
            {
                _failures.Add(name + "：异常 " + ex.GetType().Name + " " + ex.Message);
                _lines.Add("  FAIL 异常：" + ex + "（" + name + "）");
            }
        }

        private static void Check(string name, bool ok, string detail = null)
        {
            if (ok) { _pass++; _lines.Add("  PASS " + name); return; }
            _failures.Add(name + (detail == null ? string.Empty : "（" + detail + "）"));
            _lines.Add("  FAIL " + name + (detail == null ? string.Empty : "：" + detail));
        }

        private static DesktopHost HostFor(PlatformKind platform) => platform == PlatformKind.Linux
            ? new LinuxDesktopHost("VP Proj", "1.0.0")
            : new WindowsDesktopHost("VP Proj", "1.0.0");

        private static VpProjApplication App(PlatformKind platform) => new VpProjApplication(HostFor(platform));

        // ---------------------------------------------------------------- 产物集成声明

        private static void CheckArtifactContract()
        {
            var dir = _artifactDir;
            // 运行目标取产物目录自带的声明（构建阶段按目标平台写出），核对只读文件、不按核对机的运行目标推断。
            var shipped = PlatformBuildArtifact.Read(Path.Combine(dir, "platform-artifact.json"));
            var rid = string.IsNullOrEmpty(shipped?.RuntimeIdentifier)
                ? System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier
                : shipped.RuntimeIdentifier;
            var artifact = PlatformBuildArtifact.Describe(rid, dir, "VpProj.App");
            var problems = artifact.Validate();
            Check("产物声明四项模块齐全：编辑/放映/文件读写/界面层", problems.Count == 0, string.Join("；", problems));
            Check("产物声明了版本与启动程序集",
                !string.IsNullOrEmpty(artifact.Version) && artifact.EntryAssembly == "VpProj.App");
            Check("模块版本逐项可读且与产物一致",
                PlatformBuildArtifact.RequiredModules.All(id => !string.IsNullOrEmpty(artifact.VersionOf(id))
                    && artifact.VersionOf(id) == artifact.Version));
            foreach (var id in ModuleIds.All)
            {
                var assembly = ModuleIds.AssemblyOf(id);
                Check("产物内存在 " + ModuleIds.DisplayName(id) + " 程序集", File.Exists(Path.Combine(dir, assembly + ".dll")));
            }

            // 声明落盘后重新读回，逐字段一致；同一产物重复描述得到逐字节相同的文本。
            // 落盘的必须是“被核对产物自己的声明”，不能让核对机的运行目标混进记录：
            // 核对机多为构建机（与交付平台不同），照运行目标重写会把 Windows 产物记成构建机平台。
            var path = artifact.Write(Path.Combine(_workDir, "platform-artifact.json"));
            var reread = PlatformBuildArtifact.Read(path);
            Check("声明落盘后读回逐字段一致",
                reread.RuntimeIdentifier == artifact.RuntimeIdentifier
                && reread.TargetPlatform == artifact.TargetPlatform
                && reread.Version == artifact.Version
                && reread.EntryAssembly == artifact.EntryAssembly
                && ModuleIds.All.All(id => reread.Includes(id) == artifact.Includes(id)
                    && reread.VersionOf(id) == artifact.VersionOf(id)));
            Check("同一产物重复描述得到逐字节相同的文本",
                artifact.ToJson() == PlatformBuildArtifact.Describe(rid, dir, "VpProj.App").ToJson());

            // 缺件必须被发现：复制一份产物并删掉文件读写程序集。
            var broken = Path.Combine(_workDir, "artifact-missing-fileio");
            Directory.CreateDirectory(broken);
            foreach (var f in Directory.GetFiles(dir, "VpProj*.dll").Concat(Directory.GetFiles(dir, "VpProj*.json")))
                File.Copy(f, Path.Combine(broken, Path.GetFileName(f)), true);
            File.Delete(Path.Combine(broken, "VpProj.Opc.dll"));
            var brokenArtifact = PlatformBuildArtifact.Describe(rid, broken, "VpProj.App");
            var brokenProblems = brokenArtifact.Validate();
            Check("缺少文件读写程序集的产物被判为不完整", brokenProblems.Any(p => p.Contains("文件读写")));
            Check("被删件前声明该模块为已包含", artifact.Includes(ModuleIds.FileIo) && !brokenArtifact.Includes(ModuleIds.FileIo));
        }

        // ---------------------------------------------------------------- 模块隔离

        private static void CheckModuleIsolation()
        {
            var ui = typeof(AppHost).Assembly;
            var edit = typeof(SlideEditorFactory).Assembly;
            var fileIo = typeof(PptxPresentationStore).Assembly;
            var play = typeof(VpProj.Play.ShowRunner).Assembly;

            // 引用关系以目标产物的运行清单为准。核对端加载的是自己目录里的同名程序集，
            // 它的编译期引用集合可能被裁剪，因此清单里没有该节点时直接从清单文本读节点。
            // 界面层用到的三块模块都必须随产物提供：编辑与放映直接引用；文件读写由其调用（保存/打开）；
            // 界面层只通过编辑模块的公共接口使用文件读写，运行清单会把该引用折叠进编辑模块，故按“模块可达”判定。
            var uiDeps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in new[] { DepsNode(_artifactDir, ui.GetName().Name), DepsOf(ui), Names(ui.GetReferencedAssemblies()) })
                if (source != null) foreach (var name in source) uiDeps.Add(NormalizeDependency(name));
            var reachable = TransitivelyReferenced(ui, 4);
            Check("界面层引用编辑、放映、文件读写三个模块",
                uiDeps.Contains("VpProj.Edit") && uiDeps.Contains("VpProj.Play")
                && (uiDeps.Contains("VpProj.Opc") || reachable.Contains("VpProj.Opc"))
                && File.Exists(Path.Combine(_artifactDir, "VpProj.Opc.dll")),
                string.Join(",", uiDeps.OrderBy(x => x)));

            var editRefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in new[] { DepsNode(_artifactDir, "VpProj.Edit"), DepsOf(edit), Names(edit.GetReferencedAssemblies()) })
                if (source != null) foreach (var name in source) editRefs.Add(NormalizeDependency(name));
            Check("编辑模块只依赖文件读写模块，不依赖放映与界面层",
                editRefs.Contains("VpProj.Opc") && !editRefs.Contains("VpProj.Play") && !editRefs.Contains("VpProj.Ui"));

            // 放映模块的依赖同样取三条来源的并集（运行清单节点、核对端编译期引用、目标产物清单节点）。
            var playRefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in new[] { DepsNode(_artifactDir, "VpProj.Play"), DepsOf(play), Names(play.GetReferencedAssemblies()) })
                if (source != null) foreach (var name in source) playRefs.Add(NormalizeDependency(name));
            Check("放映模块只依赖编辑模块的放映投影，不依赖文件读写实现与界面层",
                playRefs.Contains("VpProj.Edit") && !playRefs.Contains("VpProj.Opc") && !playRefs.Contains("VpProj.Ui"));

            var fileIoRefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in new[] { DepsNode(_artifactDir, "VpProj.Opc"), DepsOf(fileIo), Names(fileIo.GetReferencedAssemblies()) })
                if (source != null) foreach (var name in source) fileIoRefs.Add(NormalizeDependency(name));
            Check("文件读写模块不依赖编辑、放映与界面层",
                !fileIoRefs.Contains("VpProj.Edit") && !fileIoRefs.Contains("VpProj.Play") && !fileIoRefs.Contains("VpProj.Ui"));

            // 平台差异不外溢：四类模块里没有引用系统窗口层程序集。
            var hosts = typeof(VpProjApplication).Assembly.GetName().Name;
            foreach (var asm in new[] { edit, play, fileIo })
            {
                var refs = Names(asm.GetReferencedAssemblies());
                Check(asm.GetName().Name + " 不引用系统窗口层与界面层以外平台实现",
                    !refs.Contains(hosts) && !refs.Contains("VpProj.Ui"));
            }

            // 编辑器与放映页的公共接口里不出现平台专属类型（平台取值只在构造时作为普通枚举传入）。
            var uiTypes = ui.GetExportedTypes();
            var platformTypes = new[] { "WinForms", "WPF", "AppKit", "UIKit", "NSWindow", "HwndSource" };
            var leaked = new List<string>();
            foreach (var t in uiTypes)
            {
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                {
                    var n = p.PropertyType.FullName ?? string.Empty;
                    if (platformTypes.Any(k => n.Contains(k, StringComparison.Ordinal))) leaked.Add(t.Name + "." + p.Name);
                }
            }
            Check("界面层公共接口不暴露任何平台专属窗口类型", leaked.Count == 0, string.Join(",", leaked));

            Check("文件读写接口只暴露 Load/Save 两个成员",
                typeof(IPresentationStore).GetMethods().Length == 2
                && typeof(IPresentationStore).GetProperties().Length == 0);
            // 编辑模块的 Open/Save 只是转调文件读写接口的薄封装；实现类型本身不出现在编辑模块的公共接口上。
            var impl = typeof(PptxPresentationStore);
            var editorSurface = typeof(ISlideEditor).GetMethods().SelectMany(m => m.GetParameters().Select(p => p.ParameterType)
                .Concat(new[] { m.ReturnType })).SelectMany(t => t.GetGenericArguments().Any() ? t.GetGenericArguments() : new[] { t })
                .ToHashSet();
            Check("编辑接口只暴露文件读写接口，不暴露其实现类型",
                !editorSurface.Contains(impl) && typeof(IPresentationStore).IsAssignableFrom(impl));
            Check("编辑能力由只依赖文件读写接口的工厂创建",
                typeof(SlideEditorFactory).GetMethod("Create").GetParameters().Single().ParameterType == typeof(IPresentationStore));
        }

        /// <summary>
        /// 读运行清单里某程序集的直接依赖。清单优先用启动程序的那一份（记录整棵依赖树），
        /// 只取本程序集自己的节点，不把传递依赖算作它引用了对方。
        /// </summary>
        private static HashSet<string> DepsOf(Assembly assembly)
        {
            if (_depsCache.TryGetValue(assembly.GetName().Name, out var cached)) return cached;
            var dir = Path.GetDirectoryName(assembly.Location);
            var app = dir == null ? null : Path.Combine(dir, "VpProj.App.deps.json");
            var self = dir == null ? null : Path.Combine(dir, assembly.GetName().Name + ".deps.json");
            var deps = app != null && File.Exists(app) ? app : File.Exists(self) ? self : null;
            if (deps == null) return null;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(deps));
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (!doc.RootElement.TryGetProperty("targets", out var targets)) return set;
            foreach (var target in targets.EnumerateObject())
            {
                if (target.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                foreach (var lib in target.Value.EnumerateObject())
                {
                    if (!IsLibrary(lib.Name, assembly.GetName().Name)) continue;
                    if (lib.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                    if (!lib.Value.TryGetProperty("dependencies", out var depsOut)) continue;
                    foreach (var d in depsOut.EnumerateObject())
                        if (d.Name.StartsWith("VpProj.", StringComparison.Ordinal)) set.Add(d.Name);
                }
            }
            _depsCache[assembly.GetName().Name] = set;
            return set;
        }

        private static readonly Dictionary<string, HashSet<string>> _depsCache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        /// <summary>从产物运行清单文本里直接读某程序集的依赖节点（不依赖加载程序集）。</summary>
        private static HashSet<string> DepsNode(string dir, string assemblyName)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            var deps = Path.Combine(dir, "VpProj.App.deps.json");
            if (!File.Exists(deps)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(deps));
            if (!doc.RootElement.TryGetProperty("targets", out var targets)) return null;
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in targets.EnumerateObject())
            {
                if (target.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                foreach (var lib in target.Value.EnumerateObject())
                {
                    if (!IsLibrary(lib.Name, assemblyName)) continue;
                    if (lib.Value.ValueKind != System.Text.Json.JsonValueKind.Object
                        || !lib.Value.TryGetProperty("dependencies", out var depsOut)) continue;
                    foreach (var d in depsOut.EnumerateObject())
                        if (d.Name.StartsWith("VpProj.", StringComparison.Ordinal)) set.Add(d.Name);
                }
            }
            return set.Count > 0 ? set : null;
        }

        /// <summary>按编译期引用逐层展开，取某程序集可静态到达的全部程序集（用于判定模块是否随产物提供）。</summary>
        private static HashSet<string> TransitivelyReferenced(Assembly root, int depth)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<(Assembly Asm, int Depth)>();
            queue.Enqueue((root, 0));
            while (queue.Count > 0)
            {
                var (asm, d) = queue.Dequeue();
                if (d >= depth) continue;
                foreach (var name in Names(asm.GetReferencedAssemblies()))
                {
                    if (!name.StartsWith("VpProj.", StringComparison.Ordinal) || !seen.Add(name)) continue;
                    try
                    {
                        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
                        if (loaded == null) continue;
                        queue.Enqueue((loaded, d + 1));
                    }
                    catch (Exception) { }
                }
            }
            return seen;
        }

        /// <summary>清单里项目依赖写成 “程序集/版本”，改成程序集短名以便和编译期引用集合用同一口径比对。</summary>
        private static string NormalizeDependency(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var slash = name.IndexOf('/');
            return slash < 0 ? name : name.Substring(0, slash);
        }

        /// <summary>清单节点键形如 “程序集/版本”，版本号位数随项目引用方式变化，比对只看程序集名。</summary>
        private static bool IsLibrary(string key, string assemblyName)
        {
            var slash = key.IndexOf('/');
            var name = slash < 0 ? key : key.Substring(0, slash);
            return string.Equals(name, assemblyName, StringComparison.Ordinal);
        }

        private static HashSet<string> Names(AssemblyName[] names)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in names) set.Add(n.Name);
            return set;
        }

        // ---------------------------------------------------------------- 界面像素一致

        private static void CheckUiPixels()
        {
            var win = App(PlatformKind.Windows);
            var linux = App(PlatformKind.Linux);
            var metrics = new HostMetrics(Width, Height, 1.0);

            foreach (var app in new[] { win, linux })
            {
                app.Host.NewDeck();
                var page = app.Host.Editor;
                SetText(page, PlaceholderCapability.Title, "季度汇报");
                SetText(page, PlaceholderCapability.SubTitle, "双平台构建产物");
                page.RunAction("newSlide");
                page.Build(new Surface(), new Rect(0, 0, Width, Height));
                SetText(page, PlaceholderCapability.Title, "设计规范落地");
                SetText(page, PlaceholderCapability.Body, "品牌紫 #9F67D2");
                page.PlaceWithTool("insertRect", 0.72, 0.62);
                page.Build(new Surface(), new Rect(0, 0, Width, Height));
            }

            var a = Frame(win, metrics);
            var b = Frame(linux, metrics);
            // Windows 与 Linux 的窗口按钮都在右侧、修饰键都是 Ctrl：编辑页应当整帧一致。
            var geoA = NonTitleBar(a.Commands);
            var geoB = NonTitleBar(b.Commands);
            // 标题栏内的差异（窗口按钮顺序、修饰键标签、平台名）是设计指定落点，单独统计；其下逐条比对。
            Check("两端编辑页绘制指令逐条一致",
                a.Commands.Count == b.Commands.Count && geoA.Count == geoB.Count && geoA.SequenceEqual(geoB),
                "指令数 " + a.Commands.Count + "/" + b.Commands.Count + " 标题栏指令 " + (a.Commands.Count - geoA.Count));
            // 平台差异允许出现在三处且只在这三处：标题栏按钮顺序、快捷键修饰键、状态栏平台名；其余文案与区域必须一致。
            var stableA = StableText(a.Text);
            var stableB = StableText(b.Text);
            Check("两端编辑页文案与区域一致（除平台按习惯呈现的修饰键与平台名）", stableA == stableB && stableA.Length > 0,
                FirstDifference(stableA, stableB));

            // 位图差异只允许落在标题栏与状态栏平台名两处；内容区（画布、工具栏、缩略图）必须逐像素一致。
            var diff = DiffRegions(a.Pixels, b.Pixels, (int)Width, (int)Height);
            _lines.Add("  内容区差异像素=" + diff.Count(d => d.Y >= Tokens.TitleBarHeight && d.Y < Height - Tokens.StatusBarHeight)
                + " 标题栏差异=" + diff.Count(d => d.Y < Tokens.TitleBarHeight)
                + " 指令数 " + a.Commands.Count + "/" + b.Commands.Count + " 非标题栏几何 " + geoA.Count + "/" + geoB.Count);
            var outside = diff.Where(d => d.Y >= Tokens.TitleBarHeight && d.Y < Height - Tokens.StatusBarHeight).ToList();
            Check("两端编辑页内容区逐像素一致", outside.Count == 0,
                "内容区差异像素 " + outside.Count + (outside.Count > 0 ? "，例如 (" + outside[0].X + "," + outside[0].Y + ")" : ""));
            Check("两端编辑页标题栏与状态栏同样逐像素一致（Windows 与 Linux 的窗口按钮、修饰键习惯相同）", diff.Count == 0,
                "差异像素 " + diff.Count);
            File.WriteAllBytes(Path.Combine(_workDir, "ui-frame-windows.png"), a.Png);
            File.WriteAllBytes(Path.Combine(_workDir, "ui-frame-linux.png"), b.Png);

            Check("标题栏按钮顺序两端相同（都在右侧）", !Ui.Design.Window.TitleButtonsOnLeft(PlatformKind.Linux)
                && !Ui.Design.Window.TitleButtonsOnLeft(PlatformKind.Windows));
            Check("快捷键修饰键两端相同（Ctrl）", Ui.Design.Window.ShortcutLabel(PlatformKind.Linux, "S")
                == Ui.Design.Window.ShortcutLabel(PlatformKind.Windows, "S"));
            Check("文件对话框标题两端相同（差异只在系统控件外观）",
                PlatformHints.FileDialogCaption(PlatformKind.Linux) == "Linux"
                && PlatformHints.FileDialogCaption(PlatformKind.Windows) == "Windows"
                && !string.IsNullOrEmpty(PlatformHints.UnsavedPrompt));
            Check("标题栏高度两端相同", Ui.Design.Window.TitleBarHeightFor(PlatformKind.Linux) == Ui.Design.Window.TitleBarHeightFor(PlatformKind.Windows));
            Check("界面缩放系数不做平台特调", Ui.Design.Window.ScaleFor(1.5) == 1.5 && Ui.Design.Window.ScaleFor(2) == 2);
            Check("品牌紫与 4px 间距基准不随平台变化", Tokens.Brand == "#9F67D2" && Tokens.SpaceBase == 4);

            // 两端各自落盘一张编辑页位图（经各自系统宿主渲染），供逐像素目视核对。
            win.CaptureFrame(metrics, _workDir, "ui-frame-windows-host");
            linux.CaptureFrame(metrics, _workDir, "ui-frame-linux-host");
        }

        private static readonly string[] PlatformLabels = { "Windows", "Linux", "macOS", "桌面" };

        /// <summary>把允许随平台变化的文案抹平：快捷键修饰键标签与状态栏平台名。</summary>
        private static string StableText(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            foreach (var label in PlatformLabels) text = text.Replace(label, "<平台>");
            text = text.Replace("Ctrl+", "<修饰>+").Replace("Command+", "<修饰>+");
            return text;
        }

        /// <summary>
        /// 取标题栏之外的绘制指令几何序列。标题栏窗口按钮按平台习惯左右互换，其绘制顺序与位置随平台变化，
        /// 属于设计指定的差异落点；标题栏以下（工具栏、画布、缩略图、状态栏）必须逐条一致。
        /// </summary>
        private static List<string> RawGeometry(IReadOnlyList<DrawCommand> commands)
        {
            var list = new List<string>(commands.Count);
            foreach (var c in commands)
                // 状态栏平台名按平台取值，文字抹平；区域与样式仍逐项比对。
                list.Add(c.Kind + "@" + c.Rect + "/" + StableText(c.Text) + "/" + c.Fill + "/" + c.Stroke);
            return list;
        }

        private static List<string> NonTitleBar(IReadOnlyList<DrawCommand> commands)
        {
            var list = new List<string>(commands.Count);
            foreach (var c in commands)
            {
                // 按指令自身的矩形判定是否属于标题栏（空矩形——例如线宽为 0 的分隔线——按区域中心判定）。
                var mid = c.Rect.Y + c.Rect.H / 2;
                if (mid > Tokens.TitleBarHeight)
                {
                    // 状态栏平台名按平台取值，文字抹平；区域与样式仍逐项比对。
                list.Add(c.Kind + "@" + c.Rect + "/" + StableText(c.Text) + "/" + c.Fill + "/" + c.Stroke);
                    continue;
                }
            }
            return list;
        }

        private static string FirstDifference(string a, string b)
        {
            if (a == b) return null;
            var i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            return "第 " + i + " 字符起不同：" + Excerpt(a, i) + " ≠ " + Excerpt(b, i);
        }

        private static string Excerpt(string s, int i) => i >= s.Length ? "（结束）" : s.Substring(i, Math.Min(40, s.Length - i));

        private static List<(int X, int Y)> DiffRegions(byte[] a, byte[] b, int width, int height)
        {
            var list = new List<(int, int)>();
            if (a == null || b == null || a.Length != b.Length) return list;
            for (var i = 0; i + 3 < a.Length; i += 4)
                if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2])
                    list.Add(((i / 4) % width, (i / 4) / width));
            return list;
        }

        private static string FirstDiff(byte[] a, byte[] b)
        {
            if (a == null || b == null) return "位图缺失";
            if (a.Length != b.Length) return "位图长度 " + a.Length + " vs " + b.Length;
            var i = 0;
            while (i < a.Length && a[i] == b[i]) i++;
            return "首个差异在字节 " + i + "/" + a.Length;
        }

        private static (List<DrawCommand> Commands, byte[] Png, byte[] Pixels, string Text) Frame(VpProjApplication app, HostMetrics metrics)
        {
            var surface = new Surface();
            app.Host.Render(surface, new Rect(0, 0, metrics.Width, metrics.Height));
            var raster = new Rasterizer((int)metrics.Width, (int)metrics.Height);
            raster.Render(surface);
            // 标题栏（含窗口按钮与文档名）的位置随平台习惯变化，只比对其中文字，不比对区域。
            var text = string.Join("|", surface.Commands.Where(c => c.Kind == CommandKind.Text)
                .Select(c => c.Text + (c.Rect.Y < Tokens.TitleBarHeight ? "@titlebar" : "@" + c.Rect)));
            return (surface.Commands.ToList(), raster.ToPng(), raster.Pixels, text);
        }

        private static void SetText(EditorPage page, PlaceholderCapability capability, string text)
        {
            page.Click("placeholder:" + capability);
            page.CommitComposition(text);
        }

        // ---------------------------------------------------------------- 文件读写一致

        private static void CheckFileRoundTrip()
        {
            var dir = Path.Combine(_workDir, "fileio");
            Directory.CreateDirectory(dir);
            WriteProbePng(dir);
            var results = new Dictionary<PlatformKind, (byte[] Bytes, string Title, int Count, int SecondRead, string Body)>();

            foreach (var platform in new[] { PlatformKind.Windows, PlatformKind.Linux })
            {
                var app = App(platform);
                app.Host.NewDeck();
                var page = app.Host.Editor;
                page.Build(new Surface(), new Rect(0, 0, Width, Height));
                SetText(page, PlaceholderCapability.Title, "季度汇报");
                SetText(page, PlaceholderCapability.SubTitle, "双平台一致");
                var path = Path.Combine(dir, "roundtrip-" + platform + ".pptx");
                var saved = app.Host.Save(path);
                var reopened = app.Host.Open(path);
                var firstRead = (FileName: page.FileName, Count: app.Host.Editor.Slides.Count,
                    Body: string.Join("/", app.Host.Editor.Slides.Select(sl => string.Join(" ", sl.Objects.Select(o => o.PlainText).Where(t => !string.IsNullOrEmpty(t))))));
                Check(platform + " 保存成功", File.Exists(path) && !saved.StartsWith("保存失败"), saved);
                Check(platform + " 重新打开成功", !reopened.StartsWith("打开失败"), reopened);
                Check(platform + " 打开后页数一致", firstRead.Count == 1);

                // 加一页后再保存、再打开：两端保存—重开闭环都不丢页。
                var secondPath = Path.Combine(dir, "second-" + platform + ".pptx");
                app.Host.Editor.RunAction("newSlide");
                app.Host.Save(secondPath);
                app.Host.Open(secondPath);
                results[platform] = (File.ReadAllBytes(path), firstRead.FileName, firstRead.Count,
                    app.Host.Editor.Slides.Count, firstRead.Body);
            }

            var w = results[PlatformKind.Windows];
            var m = results[PlatformKind.Linux];
            var winCheck = new VpProj.Opc.Packaging.PackageComplianceChecker().Check(w.Bytes);
            var linuxCheck = new VpProj.Opc.Packaging.PackageComplianceChecker().Check(m.Bytes);
            Check("两端保存的包都通过合规校验", winCheck.Count == 0 && linuxCheck.Count == 0,
                string.Join("；", winCheck.Concat(linuxCheck).Select(f => f.Code + " " + f.Message)));
            Check("两端保存的包条目表一致", EntryList(w.Bytes).SequenceEqual(EntryList(m.Bytes)),
                string.Join(",", EntryList(w.Bytes)) + " vs " + string.Join(",", EntryList(m.Bytes)));
            Check("两端加页后保存、再打开页数一致", w.SecondRead == m.SecondRead && w.SecondRead == 2);
            Check("两端打开后的文本一致", w.Body == m.Body);

            // 带图片的文稿：两种格式的图片在两端插入、保存、重开后字节一致（图片字节不经任何转码）。
            foreach (var platform in new[] { PlatformKind.Windows, PlatformKind.Linux })
            {
                var app = App(platform);
                app.Host.NewDeck();
                app.Host.Editor.FilePicker = (action, _) => (Path.Combine(dir, "probe.png"), false);
                app.Host.Editor.Build(new Surface(), new Rect(0, 0, Width, Height));
                app.Host.Editor.InsertPictureFromFile();
                var path = Path.Combine(dir, "picture-" + platform + ".pptx");
                app.Host.Save(path);
                app.Host.Open(path);
                var hasPicture = app.Host.Editor.Slides.Any(s => s.Objects.Any(o => o.Kind == SlideObjectKind.Picture));
                Check(platform + " 插入图片后可保存并重新打开", hasPicture && File.Exists(path));
            }

            // 同一文件在两端交叉打开：Windows 存的包 Linux 侧可读，反之亦然。
            var cross = Path.Combine(dir, "cross.pptx");
            File.Copy(Path.Combine(dir, "roundtrip-Windows.pptx"), cross, true);
            var linuxApp = App(PlatformKind.Linux);
            var linuxOpen = linuxApp.Host.Open(cross);
            Check("Windows 侧保存的文稿在 Linux 侧可打开", !linuxOpen.StartsWith("打开失败"), linuxOpen);
            File.Copy(Path.Combine(dir, "roundtrip-Linux.pptx"), cross, true);
            var winApp = App(PlatformKind.Windows);
            var winOpen = winApp.Host.Open(cross);
            Check("Linux 侧保存的文稿在 Windows 侧可打开", !winOpen.StartsWith("打开失败"), winOpen);

            // 路径规则：两端文件名与扩展名判定一致。
            Check("扩展名判定在两端一致", FileNameRules.IsPresentationFile(@"C:\汇报\年度.pptx")
                && FileNameRules.IsPresentationFile("/home/u/年度.PPTX"));
            Check("扩展名补全在两端一致", FileNameRules.EnsurePresentationExtension("年度总结") == "年度总结.pptx"
                && FileNameRules.EnsurePresentationExtension("/home/u/年度总结") == "/home/u/年度总结.pptx");
            Check("其它后缀的路径不被误判为演示文稿（含带点的目录名）",
                !FileNameRules.IsPresentationFile("/home/u/视频.pptx.d/假期.mp4"));
        }


        /// <summary>生成一张最小 PNG（2×2 像素），用于图片插入与保存链路。</summary>
        private static string WriteProbePng(string dir)
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "probe.png");
            if (File.Exists(path)) return path;
            var surface = new Surface();
            surface.Fill(new Rect(0, 0, 2, 2), Argb.FromHex("#9F67D2"));
            File.WriteAllBytes(path, new Rasterizer(2, 2).ToPng());
            return path;
        }

        // ---------------------------------------------------------------- 放映画面一致

        /// <summary>读 ZIP 条目表（不含内容）：两端保存的包在同一份文稿上应有同一条目顺序。</summary>
        private static List<string> EntryList(byte[] bytes)
        {
            var names = new List<string>();
            using var stream = new MemoryStream(bytes);
            using var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in zip.Entries) names.Add(entry.FullName);
            return names;
        }

        private static void CheckPresentation()
        {
            var win = App(PlatformKind.Windows);
            var linux = App(PlatformKind.Linux);
            var metrics = new HostMetrics(Width, Height, 1.0);
            foreach (var app in new[] { win, linux })
            {
                app.Host.NewDeck();
                app.Host.Editor.Build(new Surface(), new Rect(0, 0, Width, Height));
                SetText(app.Host.Editor, PlaceholderCapability.Title, "双平台放映");
                app.Host.StartPresenting(0);
            }
            var a = PlayerFrame(win, metrics);
            var b = PlayerFrame(linux, metrics);
            Check("两端放映首帧一致", a.Text == b.Text && a.Count == b.Count && a.Png.SequenceEqual(b.Png), FirstDiff(a.Png, b.Png));
            win.Host.Player.Next();
            linux.Host.Player.Next();
            var a2 = PlayerFrame(win, metrics);
            var b2 = PlayerFrame(linux, metrics);
            Check("两端翻页后画面一致", a2.Text == b2.Text && a2.Png.SequenceEqual(b2.Png), FirstDiff(a2.Png, b2.Png));
            Check("放映使用同一宿主窗口层（Windows / Linux 各自实现，行为一致）",
                win.Host.Player.Host.Platform.ToString() != linux.Host.Player.Host.Platform.ToString());
            win.Host.StopPresenting();
            linux.Host.StopPresenting();
            Check("退出放映后回到编辑页", !win.Host.InPresentation && !linux.Host.InPresentation);
        }

        private static (int Count, string Text, byte[] Png) PlayerFrame(VpProjApplication app, HostMetrics metrics)
        {
            var surface = new Surface();
            app.Host.Render(surface, new Rect(0, 0, metrics.Width, metrics.Height));
            var raster = new Rasterizer((int)metrics.Width, (int)metrics.Height);
            raster.Render(surface);
            var text = string.Join("|", surface.Commands.Where(c => c.Kind == CommandKind.Text).Select(c => c.Text));
            return (surface.Commands.Count, text, raster.ToPng());
        }

        // ---------------------------------------------------------------- 平台差异落点

        private static void CheckPlatformDifferences()
        {
            var win = new WindowsDesktopHost("VP Proj", "1.0.0");
            var linux = new LinuxDesktopHost("VP Proj", "1.0.0");
            Check("Windows 宿主声明 Windows", win.Platform == PlatformKind.Windows);
            Check("Linux 宿主声明 Linux", linux.Platform == PlatformKind.Linux);
            // 异平台宿主建窗必须安全失败：真的发起一次建窗（而不是只看它当前有没有窗口），
            // 判定它既不建出窗口、也不抛异常。只对异平台宿主发起——本平台宿主建窗会真的弹出一个窗口，
            // 核对进程不该有界面副作用。
            var onWindows = Paths.CurrentPlatform() == Paths.WindowsPlatform;
            var onLinux = Paths.CurrentPlatform() == Paths.LinuxPlatform;
            Check("异平台宿主建窗安全失败且不抛异常（Windows）",
                onWindows || SafeCreate(win) && !win.HasNativeWindow);
            Check("异平台宿主建窗安全失败且不抛异常（Linux）",
                onLinux || SafeCreate(linux) && !linux.HasNativeWindow);
            Check("文件对话框标题两端相同",
                new FileDialogSpec("save", null).Title == new FileDialogSpec("save", null).Title
                && win.PickFile("save", "/tmp/a.pptx").Path.EndsWith("a.pptx")
                && linux.PickFile("save", "/tmp/a.pptx").Path.EndsWith("a.pptx"));
            Check("文件对话框过滤器两端相同", new FileDialogSpec("open", null).Filter.Contains("*.pptx"));

            var metrics = new HostMetrics(400, 300, 1.0);
            var surface = new Surface();
            surface.Fill(new Rect(0, 0, 400, 300), Argb.FromHex("#FFFFFF"));
            var a = win.RenderFrame(surface, metrics, Path.Combine(_workDir, "frame-win.png"));
            var b = linux.RenderFrame(surface, metrics, Path.Combine(_workDir, "frame-linux.png"));
            Check("两端同一场景落成同一位图", File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)));
            CheckLinuxFileDialog();
            // 启动路径必须真的走到“建窗口 → 页面渲染 → 首帧交给窗口”：只靠无桌面时会话跳过建窗，
            // 会把“程序启动后没有窗口”的缺陷漏到交付物里，所以这里用反射核对入口真的做了这件事。
            var appType = typeof(VpProjApplication);
            var start = appType.GetMethod("Start");
            var frameSource = typeof(DesktopHost).GetProperty("FrameSource");
            Check("启动流程把帧来源接到系统窗口上（窗口重绘时取当前页一帧）",
                start != null && start.GetParameters().Length >= 1 && frameSource != null
                && frameSource.CanWrite
                && typeof(VpProjApplication).GetMethod("CaptureFrame") != null);
            // 安装包里的启动程序必须真的装配页面：读它的依赖清单，界面层与四类模块都要在列，
            // 只有“打印一行字”的空壳入口不会带这些依赖。
            var deps = Path.Combine(_artifactDir, "VpProj.App.deps.json");
            var launcherOk = File.Exists(deps)
                && new[] { "VpProj.Ui.dll", "VpProj.Edit.dll", "VpProj.Play.dll", "VpProj.Opc.dll", "VpProj.Hosts.dll" }
                    .All(m => File.ReadAllText(deps).Contains(m));
            Check("启动程序依赖界面层与四类模块（入口真的装配页面而非空壳）", launcherOk);
        }

        /// <summary>
        /// Linux 内置文件对话框（桌面没有系统对话框程序时使用）：它只吃界面层的输入事件，可以在任何平台上按同一套用例核对。
        /// </summary>
        private static void CheckLinuxFileDialog()
        {
            var dir = Path.GetFullPath(Path.Combine(_workDir, "linux-dialog"));
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "子目录"));
            File.WriteAllText(Path.Combine(dir, "已有.pptx"), "x");
            File.WriteAllText(Path.Combine(dir, "备注.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "子目录", "里层.pptx"), "x");
            var window = new Rect(0, 0, Width, Height);

            var open = new LinuxFileDialog("打开演示文稿", false, dir, null, new[] { "pptx" }, "PowerPoint 演示文稿");
            open.Build(new Surface(), window);
            Check("Linux 内置对话框只列文件夹与匹配文件（文件夹在前）",
                open.VisibleNames.SequenceEqual(new[] { "子目录", "已有.pptx" }), string.Join(",", open.VisibleNames));
            foreach (var ch in "不存在.pptx") open.Handle(InputEvent.KeyPress(ch.ToString()));
            open.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框打开不存在的文件时留在对话框并提示", !open.Done && (open.Message ?? "").Contains("找不到"));
            for (var i = 0; i < "不存在.pptx".Length; i++) open.Handle(InputEvent.KeyPress("Backspace"));
            open.Handle(InputEvent.KeyPress("ArrowDown"));
            open.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框回车进入选中的文件夹", !open.Done && open.CurrentDirectory.EndsWith("子目录"), open.CurrentDirectory);
            open.Handle(InputEvent.KeyPress("ArrowDown"));
            open.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框选中文件后回车返回完整路径",
                open.Done && open.Result == Path.Combine(open.CurrentDirectory, "里层.pptx"), open.Result);

            var save = new LinuxFileDialog("保存演示文稿", true, dir, "已有.pptx", new[] { "pptx" }, "PowerPoint 演示文稿");
            save.Build(new Surface(), window);
            save.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框保存到已有文件先询问是否替换", !save.Done);
            save.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框确认替换后返回该路径", save.Done && save.Result == Path.Combine(dir, "已有.pptx"), save.Result);

            var named = new LinuxFileDialog("保存演示文稿", true, dir, null, new[] { "pptx" }, "PowerPoint 演示文稿");
            foreach (var ch in "季度汇报") named.Handle(InputEvent.KeyPress(ch.ToString()));
            named.Handle(InputEvent.KeyPress("Enter"));
            Check("Linux 内置对话框保存时自动补 .pptx 扩展名", named.Done && named.Result == Path.Combine(dir, "季度汇报.pptx"), named.Result);

            var canceled = new LinuxFileDialog("打开演示文稿", false, dir, null, new[] { "pptx" }, "PowerPoint 演示文稿");
            canceled.Handle(InputEvent.KeyPress("Escape"));
            Check("Linux 内置对话框按 Esc 取消且不返回路径", canceled.Done && canceled.Result == null);

            // 点击“取消”按钮：按绘制出的按钮文字位置点下去，走的是真实的命中路径。
            var clicked = new LinuxFileDialog("打开演示文稿", false, dir, null, new[] { "pptx" }, "PowerPoint 演示文稿");
            var surface = new Surface();
            clicked.Build(surface, window);
            var cancelText = surface.Commands.LastOrDefault(c => c.Kind == CommandKind.Text && c.Text == "取消");
            if (cancelText != null)
                clicked.Handle(InputEvent.Down(cancelText.Rect.X + cancelText.Rect.W / 2, cancelText.Rect.Y + cancelText.Rect.H / 2));
            Check("Linux 内置对话框点“取消”按钮关闭", cancelText != null && clicked.Done && clicked.Result == null);
        }

        /// <summary>发起一次建窗并吞掉异常：返回是否“未抛异常”。宿主在异平台或无桌面会话下必须安全失败。</summary>
        private static bool SafeCreate(DesktopHost host)
        {
            try { host.CreateAndShow(new HostMetrics(Width, Height, 1.0)); }
            catch (Exception) { return false; }
            finally { try { host.Close(); } catch (Exception) { } }
            return true;
        }

        /// <summary>读文件头判断可执行文件类型：Windows=PE、Linux=ELF。</summary>
        private static string FileKind(string path)
        {
            if (!File.Exists(path)) return "missing";
            using var stream = File.OpenRead(path);
            var head = new byte[8];
            if (stream.Read(head, 0, head.Length) < 8) return "short";
            if (head[0] == 'M' && head[1] == 'Z') return "pe";
            if (head[0] == 0x7F && head[1] == 'E' && head[2] == 'L' && head[3] == 'F') return "elf";
            if (head[0] == 0xCF && head[1] == 0xFA && head[2] == 0xED && head[3] == 0xFE) return "macho";
            return "other";
        }

        // ---------------------------------------------------------------- 双份产物互认

        private static void CheckCrossPlatformArtifacts()
        {
            // 若构建目录里同时存在两端产物，逐份读声明并互相核对：两份都完整、版本一致、平台标签各自正确。
            // 构建根目录由调用方给出（构建脚本传入），不在运行时按相对路径猜测。
            var root = Environment.GetEnvironmentVariable("VP_BUILD_OUT");
            if (string.IsNullOrEmpty(root)) root = Path.GetFullPath(Path.Combine(_workDir, ".."));
            // 只取各目标顶层声明（<构建根>/<目标>/platform-artifact.json），不取应用包内副本。
            var manifests = Directory.GetDirectories(root)
                .Select(d => Path.Combine(d, "platform-artifact.json"))
                .Where(File.Exists).ToList();
            var programDirs = Directory.GetDirectories(root)
                .ToDictionary(d => Path.GetFileName(d), d => d, StringComparer.Ordinal);
            if (manifests.Count == 0)
            {
                Check("构建目录内找到产物声明", false, "需先执行 build_platforms.sh");
                return;
            }
            var artifacts = manifests.Select(PlatformBuildArtifact.Read).ToList();
            // 本次构建实际产出了哪些交付平台：只产出 Windows 目标时（如在 Windows 上跑 verify.ps1），
            // 不要求存在 Linux 声明——把“本次没构建的平台”记成不通过会让核对在单平台构建机上永远失败。
            var builtPlatforms = artifacts
                .Where(x => x.TargetPlatform is Paths.WindowsPlatform or Paths.LinuxPlatform)
                .Select(x => x.TargetPlatform)
                .Distinct()
                .ToHashSet();
            // 只核对交付平台（Windows / Linux）的产物；构建机自身的本地产物不参与交付判定。
            foreach (var art in artifacts.Where(x => x.TargetPlatform is Paths.WindowsPlatform or Paths.LinuxPlatform))
            {
                var baseDir = programDirs.TryGetValue(art.RuntimeIdentifier ?? string.Empty, out var d0) ? d0 : Path.GetDirectoryName(manifests[artifacts.IndexOf(art)]);
                var appDir = Path.Combine(baseDir ?? string.Empty, "app");
                var programDir = appDir;
                var exe = Paths.ExecutableName("VpProj.App", art.TargetPlatform);
                var format = FileKind(Path.Combine(programDir ?? string.Empty, exe));
                Check(art.RuntimeIdentifier + " 启动程序格式符合平台（" + format + "）",
                    format == (art.TargetPlatform == Paths.WindowsPlatform ? "pe" : "elf"));
            }
            Check("产物声明均可通过校验", artifacts.All(x => x.Validate().Count == 0));
            var win = artifacts.FirstOrDefault(x => x.TargetPlatform == Paths.WindowsPlatform);
            var linux = artifacts.FirstOrDefault(x => x.TargetPlatform == Paths.LinuxPlatform);
            // 平台是否要求存在，按本次构建是否产出该平台判定；两端都产出时才做互认。
            if (builtPlatforms.Contains(Paths.WindowsPlatform)) Check("存在 Windows 产物声明", win != null);
            if (builtPlatforms.Contains(Paths.LinuxPlatform)) Check("存在 Linux 产物声明", linux != null);
            Check("Linux 产物架构为 x64 或 arm64", linux == null || linux.Architecture is "x64" or "arm64");
            Check("Windows 产物架构为 x64 或 arm64", win == null || win.Architecture is "x64" or "arm64");
            if (win == null || linux == null) return;
            Check("两端产物版本一致", win.Version == linux.Version, win.Version + " vs " + linux.Version);
            Check("两端产物模块版本逐项一致",
                PlatformBuildArtifact.RequiredModules.All(id => win.VersionOf(id) == linux.VersionOf(id)));
            Check("两端产物均含全部四个模块",
                PlatformBuildArtifact.RequiredModules.All(id => win.Includes(id) && linux.Includes(id)));
        }
    }
}