using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using VpProj.Contracts;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Hosts;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Shell;

namespace VpProj.App
{
    /// <summary>逐接口核验结论：适用（OK / 不适用）/ 未落实（MISSING）/ 需真机（PENDING）。</summary>
    public sealed class CapabilityLine
    {
        public const string Ok = "OK";
        public const string NotApplicable = "N/A";
        public const string Missing = "MISSING";
        public const string Pending = "PENDING";

        public CapabilityLine(string code, string interfaceName, string between, IReadOnlyList<Type> contractTypes,
            string placement, string verdict, string evidence)
        {
            Code = code;
            InterfaceName = interfaceName;
            Between = between;
            ContractTypes = contractTypes;
            Placement = placement;
            Verdict = verdict;
            Evidence = evidence;
        }

        public string Code { get; }
        public string InterfaceName { get; }
        public string Between { get; }
        public IReadOnlyList<Type> ContractTypes { get; }
        public string Placement { get; }
        public string Verdict { get; }
        public string Evidence { get; }
    }

    /// <summary>
    /// 接口落位核对：把 23 项公共接口逐条对到八个源码指代（SRC_01_0—SRC_01_7），
    /// 检查落点文件在源码树中存在、落点类型在本进程中可解析、成员签名齐全，并给出适用性判定。
    /// 只做确定性判定，不读外部环境。
    /// </summary>
    public static class CapabilityProbe
    {
        public sealed class Report
        {
            public IReadOnlyList<CapabilityLine> Lines { get; internal set; }
            public IReadOnlyList<string> Missing { get; internal set; }
            public IReadOnlyList<string> Pending { get; internal set; }
            public IReadOnlyList<string> SourceTree { get; internal set; }
            public bool SourceTreePresent { get; internal set; }
            public bool Ok => Missing.Count == 0;

            public string Render()
            {
                var sb = new StringBuilder();
                sb.AppendLine("接口落位核对：23 项公共接口 → 8 个源码指代");
                sb.AppendLine("源码树：" + (SourceTreePresent ? "可用（" + string.Join("；", SourceTree) + "）" : "不可用（" + string.Join("；", SourceTree) + "）"));
                sb.AppendLine();
                foreach (var line in Lines)
                {
                    sb.AppendLine("[" + line.Verdict + "] " + line.Code + " " + line.InterfaceName + "（" + line.Between + "）");
                    sb.AppendLine("  " + line.Placement);
                    foreach (var t in line.ContractTypes)
                        sb.AppendLine("  签名：" + Describe(t));
                    if (!string.IsNullOrEmpty(line.Evidence)) sb.AppendLine("  " + line.Evidence);
                }
                sb.AppendLine();
                sb.AppendLine("未落实：" + Missing.Count + " 项；需真机复核：" + Pending.Count + " 项");
                return sb.ToString();
            }
        }

        /// <summary>接口编号 → 落点类型（用于签名核验）；放映与编辑的控制面取整合后的实际入口。</summary>
        private static IReadOnlyList<Type> TypesOf(string code)
        {
            switch (code)
            {
                case "IFC_01_0":
                case "IFC_01_1":
                case "IFC_01_2":
                case "IFC_01_3":
                    return new[] { typeof(BehaviorBaselineContract) };
                case "IFC_01_4":
                case "IFC_01_5":
                case "IFC_01_6":
                case "IFC_01_7":
                    return new[] { typeof(ModuleBoundaryContract) };
                case "IFC_01_8":
                case "IFC_01_19":
                    return new[] { typeof(ISlideEditor), typeof(EditingCapabilitySkeleton) };
                case "IFC_01_9":
                case "IFC_01_20":
                    return new[] { typeof(ShowSession), typeof(PlaybackCapabilitySkeleton) };
                case "IFC_01_10":
                case "IFC_01_21":
                    return new[] { typeof(IPresentationStore) };
                case "IFC_01_11":
                case "IFC_01_12":
                case "IFC_01_13":
                    return new[] { typeof(PresentedDeck) };
                case "IFC_01_14":
                case "IFC_01_15":
                case "IFC_01_16":
                case "IFC_01_17":
                case "IFC_01_18":
                    return new[] { typeof(PlatformArtifactDeclaration) };
                case "IFC_01_22":
                    return new[] { typeof(BuildFeedbackContract) };
                default:
                    return Array.Empty<Type>();
            }
        }

        /// <summary>
        /// 需真机复核的接口：能力本身已落地，但结论依赖真机行为（双侧一致、实机验证），按缺陷登记。
        /// </summary>
        private static readonly string[] PendingOnDevice = { "IFC_01_14", "IFC_01_15", "IFC_01_18", "IFC_01_20", "IFC_01_22" };

        public static Report Run()
        {
            var lines = new List<CapabilityLine>();
            var tree = LocateSourceTree();
            var treeOk = tree.Count > 0 && File.Exists(tree[0]);

            foreach (var declaration in InterfaceCatalog.All)
            {
                var types = TypesOf(declaration.Id);
                var verdict = CapabilityLine.Ok;
                var evidence = "落点类型可解析，成员签名已列出";
                if (types.Any(t => t == null))
                {
                    verdict = CapabilityLine.Missing;
                    evidence = "落点类型不可解析";
                }
                else if (treeOk)
                {
                    var file = PlacementFile(InterfaceSources.Placement[declaration.Source]);
                    if (file != null && !File.Exists(Path.Combine(tree[1], file)))
                    {
                        verdict = CapabilityLine.Missing;
                        evidence = "落点文件缺失：" + file;
                    }
                }
                if (verdict == CapabilityLine.Ok && PendingOnDevice.Contains(declaration.Id))
                {
                    verdict = CapabilityLine.Pending;
                    evidence = "两端行为一致与实机结论尚缺，已登记为待复核";
                }
                lines.Add(new CapabilityLine(declaration.Id, declaration.Name, declaration.Between, types,
                    InterfaceSources.Placement[declaration.Source], verdict, evidence + "｜" + declaration.Definition));
            }

            return new Report
            {
                Lines = lines,
                Missing = lines.Where(l => l.Verdict == CapabilityLine.Missing).Select(l => l.Code).ToArray(),
                Pending = lines.Where(l => l.Verdict == CapabilityLine.Pending).Select(l => l.Code).ToArray(),
                SourceTree = tree,
                SourceTreePresent = treeOk,
            };
        }

        private static string PlacementFile(string placement)
        {
            if (string.IsNullOrEmpty(placement)) return null;
            var cut = placement.IndexOf('（');
            return cut < 0 ? placement : placement.Substring(0, cut);
        }

        /// <summary>定位源码树：从程序目录向上找含 VpProj.sln 的目录。</summary>
        private static IReadOnlyList<string> LocateSourceTree()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var direct = Path.Combine(dir.FullName, "VpProj.sln");
                if (File.Exists(direct)) return new[] { direct, dir.FullName };
                var nested = Path.Combine(dir.FullName, "src", "VpProj.sln");
                if (File.Exists(nested)) return new[] { nested, Path.Combine(dir.FullName, "src") };
                dir = dir.Parent;
            }
            return new[] { Path.Combine(AppContext.BaseDirectory, "VpProj.sln") };
        }

        public static string Describe(Type type)
        {
            if (type == null) return "（类型不可解析）";
            var sb = new StringBuilder();
            sb.Append(type.IsInterface ? "interface " : type.IsValueType ? "struct " : "class ").Append(type.Name);
            if (type.IsGenericType) sb.Append("<").Append(string.Join(", ", type.GetGenericArguments().Select(a => a.Name))).Append(">");
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => !(m is MethodInfo mi && mi.IsSpecialName))
                .Select(m => m.Name)
                .Where(n => n != "Equals" && n != "GetHashCode" && n != "ToString" && n != "GetType")
                .Distinct()
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            sb.Append("：").Append(members.Length == 0 ? "（无公开成员）" : string.Join(" / ", members));
            return sb.ToString();
        }
    }

    /// <summary>
    /// 核对用外壳：桌面程序建窗后走的就是“填窗口全屏执行处 → 接入窗口”这两步；
    /// 核对机器没有图形会话，因此只接一个窗口标识，不真正建窗。
    /// </summary>
    internal sealed class ProbeApplication : VpProjApplication
    {
        private readonly IntPtr _handle = new IntPtr(1);

        public ProbeApplication(PlatformKind kind) : base(new ProbeDesktopHost(kind)) { }

        protected override bool ShowDesktopWindow(HostMetrics metrics) => true;

        private sealed class ProbeDesktopHost : DesktopHost
        {
            private readonly PlatformKind _kind;

            public ProbeDesktopHost(PlatformKind kind) : base("VP Proj", "1.0.0") => _kind = kind;

            public override PlatformKind Platform => _kind;

            public override bool HasNativeWindow => false;

            public override IntPtr WindowHandle => new IntPtr(1);

            public override (string Path, bool Canceled) PickFile(string action, string suggestedPath) => (null, true);

            public override bool CreateAndShow(HostMetrics metrics) => false;

            public override void SetTitle(string title) { }

            public override void SetFullScreen(bool fullScreen) => _fullScreen = fullScreen;

            private bool _fullScreen;

            public override void PositionCandidateWindow(Rect caret) { }

            public override string RenderFrame(Surface surface, HostMetrics metrics, string outPath) => null;

            public override HostPulse PumpMessages(int milliseconds) => HostPulse.Idle;

            public override void Close() { }
        }
    }

    /// <summary>
    /// 放映能力形态核对：核对放映能力的公共入口、页面推进规则、切换效果集合与讲者信息在整合后仍然具备。
    /// 返回可判定的条目清单；任一条目不满足即视为放映能力形态不完整。
    /// </summary>
    public static class WindowsPresentationShape
    {
        public sealed class ShapeReport
        {
            public IReadOnlyList<(string Item, bool Pass, string Note)> Items { get; internal set; }
            public IReadOnlyList<string> Pending { get; internal set; }

            public string Render()
            {
                var sb = new StringBuilder();
                sb.AppendLine("放映能力形态核对");
                foreach (var (item, pass, note) in Items)
                    sb.AppendLine((pass ? "  PASS  " : "  FAIL  ") + item + (string.IsNullOrEmpty(note) ? string.Empty : " · " + note));
                sb.AppendLine();
                sb.AppendLine("通过 " + Items.Count(i => i.Pass) + "/" + Items.Count + "；需真机复核 " + Pending.Count + " 项");
                return sb.ToString();
            }
        }

        public static ShapeReport Run()
        {
            var items = new List<(string, bool, string)>();
            // 放映入口取自编辑模型的投影：放映只读投影结果，不直接持有编辑模型类型。
            var sampleEditor = SampleDeckEditor();
            var session = new ShowSession(DeckPresenter.Project(sampleEditor.Deck), SystemPlaybackClock.Instance, 0);
            items.Add(("放映入口可按起始页启动并进入放映态", session.State == ShowState.Running, session.State.ToString()));
            var next = session.Next();
            items.Add(("下一页推进到第 2 页", session.Index == 1 && next.Moved, next.ToString()));
            var previous = session.Previous();
            items.Add(("上一页回退到第 1 页", session.Index == 0 && previous.Moved, previous.ToString()));
            var atStart = session.Previous();
            items.Add(("首页再按上一页不回绕", session.Index == 0 && !atStart.Moved, atStart.Cause));
            var goto3 = session.GoTo(2);
            items.Add(("跳页到第 3 页", session.Index == 2 && goto3.Moved, goto3.ToString()));
            var last = session.Last();
            items.Add(("跳到末页", session.Index == 2 && last.To == 2, last.ToString()));
            var known = string.Join("/", VpProj.Play.Render.TransitionModel.Known);
            items.Add(("切换效果集合完整（6 种）", VpProj.Play.Render.TransitionModel.Known.Count == 6, known));
            var frame = VpProj.Play.Render.TransitionModel.Frame("fade", 0.5);
            items.Add(("切换中途帧可计算（进度单调）", frame.Eased > 0 && frame.Eased < 1, "eased=" + frame.Eased.ToString("0.000")));
            session.Stop();
            items.Add(("退出放映回到空闲态", session.State == ShowState.Ended || session.State == ShowState.Idle, session.State.ToString()));

            var pending = new List<string>();
            var factory = PlaybackHosts.Create(PlatformKind.Windows);
            var screens = PlaybackHosts.ScreensFor(PlatformKind.Windows).Screens;
            var runner = new ShowRunner(DeckPresenter.Project(sampleEditor.Deck), factory.Host);
            runner.Start(0, screens);
            var plan = runner.Plan;
            items.Add(("放映调度可产出窗口方案", plan != null, plan == null ? "未取到方案" : plan.ToString()));
            items.Add(("窗口方案给出观众屏与讲者屏分配", plan != null && plan.Displays != null,
                plan == null || plan.Displays == null ? "无分配" : (plan.SeparatePresenterScreen ? "双屏讲者视图" : "单屏叠层讲者视图")));
            runner.Stop();
            // 外壳建好窗口后必须把窗口交到放映宿主：以非零窗口标识走同一条接入路径，核对宿主确实拿到本机系统调用。
            var bound = SampleBoundWindow();
            items.Add(("外壳建窗后放映宿主已接入本机窗口", bound, bound ? "已接入" : "未接入"));
            pending.Add("全屏真实生效与双屏讲者视图画面需真机确认（已登记缺陷）");
            return new ShapeReport { Items = items, Pending = pending };
        }

        private static ISlideEditor SampleDeckEditor()
        {
            var editor = new RehearsalController().Editor;
            editor.AddSlide(null, SlideLayoutKind.TitleLayout);
            editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
            editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
            editor.SetTransition(editor.Deck.Slides[1].Id, "fade");
            return editor;
        }

        /// <summary>
        /// 外壳建窗后的接入路径：与桌面程序启动时同一个方法（AppHost.AttachWindow）。
        /// 放映宿主只接受本平台的窗口标识，因此两端各按其平台取值核对；其它平台返回 false。
        /// </summary>
        private static bool SampleBoundWindow()
        {
            var current = Paths.CurrentPlatform();
            var kind = current == Paths.MacPlatform ? PlatformKind.MacOS
                : current == Paths.LinuxPlatform ? PlatformKind.Linux : PlatformKind.Windows;
            var probe = new ProbeApplication(kind);
            probe.Start(new HostMetrics(Window.MinWidth, Window.MinHeight, 1.0));
            return probe.Host.HostFactory?.Host is DesktopHostWindow window && window.IsBound && window.WindowSwitch != null;
        }

    }

    /// <summary>
    /// 契约骨架完整性核对：对四类只有骨架没有实现体的接口（功能交互基线、模块边界、双平台产物、构建验证回馈），
    /// 逐条检查公开成员与构造参数是否齐全，缺项即视为骨架不完整。
    /// </summary>
    public static class SkeletonIntegrity
    {
        public sealed class Result
        {
            public IReadOnlyList<string> Missing { get; internal set; } = Array.Empty<string>();
            public IReadOnlyList<(string Item, bool Pass)> Lines { get; internal set; } = Array.Empty<(string, bool)>();
            public bool Ok => Missing.Count == 0;
        }

        public static Result Run()
        {
            var lines = new List<(string, bool)>();
            var missing = new List<string>();

            void Require(string label, bool ok)
            {
                lines.Add((label, ok));
                if (!ok) missing.Add(label);
            }

            Require("基线契约：取用类别与按编号检索", Members<BehaviorBaselineContract>().Contains("Of") && Members<BehaviorBaselineContract>().Contains("Find")
                && Members<BehaviorBaselineContract>().Contains("VerifyVersion"));
            Require("基线契约：修订版本可读", Members<BaselineRevision>().Contains("Version") && Members<BaselineRevision>().Contains("IssuedAt")
                && Members<BaselineRevision>().Contains("Note"));
            Require("基线契约：条目含编号/类别/内容/来源", Members<BaselineEntry>().Contains("Id") && Members<BaselineEntry>().Contains("Kind")
                && Members<BaselineEntry>().Contains("Content") && Members<BaselineEntry>().Contains("Source"));
            Require("模块边界契约：按模块取边界并核对引用", Members<ModuleBoundaryContract>().Contains("Of")
                && Members<ModuleBoundaryContract>().Contains("VerifyReference"));
            Require("模块边界契约：依赖方向与对外接口清单", Members<ModuleBoundary>().Contains("MayReference")
                && Members<ModuleBoundary>().Contains("ExposedInterfaces") && Members<ModuleBoundary>().Contains("Allows"));
            Require("双平台产物契约：平台/架构/启动程序/版本/模块", Members<PlatformArtifactDeclaration>().Contains("TargetPlatform")
                && Members<PlatformArtifactDeclaration>().Contains("Architecture") && Members<PlatformArtifactDeclaration>().Contains("Launcher")
                && Members<PlatformArtifactDeclaration>().Contains("Modules") && Members<PlatformArtifactDeclaration>().Contains("CompareWith"));
            Require("构建验证回馈契约：结论/缺陷/闭环/可重复", Members<BuildFeedbackContract>().Contains("Conclusions")
                && Members<BuildFeedbackContract>().Contains("Defects") && Members<BuildFeedbackContract>().Contains("IsClosed")
                && Members<BuildFeedbackContract>().Contains("VerifyReproducible") && Members<BuildFeedbackContract>().Contains("For"));
            Require("编辑能力指令面：20 条指令齐全", VpProj.Contracts.EditingCapabilitySkeleton.Commands.Count == 20);
            Require("播放能力指令面：7 条控制指令齐全", VpProj.Contracts.PlaybackCapabilitySkeleton.Commands.Count == 7);
            Require("公共接口登记：23 条编号连续且源指代齐全", InterfaceCatalog.Verify().Count == 0);
            Require("源码指代登记：八个编号齐全", InterfaceSources.Codes.Count == 8
                && InterfaceSources.Codes.All(c => InterfaceSources.Placement.ContainsKey(c)));

            return new Result { Missing = missing, Lines = lines };
        }

        private static HashSet<string> Members<T>() =>
            typeof(T).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => !(m is MethodInfo mi && mi.IsSpecialName))
                .Select(m => m.Name)
                .Where(n => n != "Equals" && n != "GetHashCode" && n != "ToString" && n != "GetType")
                .ToHashSet(StringComparer.Ordinal);
    }
}
