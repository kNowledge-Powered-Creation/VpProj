using System;
using System.Collections.Generic;
using System.Linq;

namespace VpProj.Contracts
{
    // 本文件是四类跨模块公共接口的源码指代（骨架 + 逐条核对），字段与签名按 M06 接口定义逐字给出，不得删减。
    // SRC_01_0 功能交互基线契约 / SRC_01_1 模块边界与接口契约 / SRC_01_6 双平台构建产物契约 / SRC_01_7 构建验证回馈契约。
    // SRC_01_2 / SRC_01_3 / SRC_01_4 / SRC_01_5 的实现体分别在 VpProj.Edit、VpProj.Play、VpProj.Opc、VpProj.Edit.Interop。

    /// <summary>功能范围类别。</summary>
    public enum BaselineCategory
    {
        Feature = 1,
        Path = 2,
        Rule = 3,
        Decision = 4,
        Exclusion = 5,
        Boundary = 6,
    }

    /// <summary>基线中的一条条目：编号 + 适用范围 + 内容 + 来源章节。</summary>
    public sealed class BaselineEntry
    {
        public BaselineEntry(string id, string category, BaselineCategory kind, string content, string source)
        {
            Id = id;
            Category = category;
            Kind = kind;
            Content = content;
            Source = source;
        }

        public string Id { get; }
        public string Category { get; }
        public BaselineCategory Kind { get; }
        public string Content { get; }
        public string Source { get; }
    }

    /// <summary>基线契约声明：版本、条目集合、来源与修订记录。</summary>
    public sealed class BaselineRevision
    {
        public BaselineRevision(string version, string issuedAt, string note)
        {
            Version = version;
            IssuedAt = issuedAt;
            Note = note;
        }

        public string Version { get; }
        public string IssuedAt { get; }
        public string Note { get; }
    }

    /// <summary>供实现方取用的基线内容（按类别与编号检索，变更以修订版本下发）。</summary>
    public sealed class BehaviorBaselineContract
    {
        public BehaviorBaselineContract(string version, IReadOnlyList<BaselineEntry> entries, BaselineRevision revision)
        {
            Version = version;
            Entries = entries ?? Array.Empty<BaselineEntry>();
            Revision = revision;
        }

        public string Version { get; }
        public IReadOnlyList<BaselineEntry> Entries { get; }
        public BaselineRevision Revision { get; }

        public IReadOnlyList<BaselineEntry> Of(BaselineCategory kind) => Entries.Where(e => e.Kind == kind).ToArray();

        /// <summary>取一条基线条目；不存在返回 null（调用方不得以“未收录”为由自行发挥）。</summary>
        public BaselineEntry Find(string id) => Entries.FirstOrDefault(e => e.Id == id);

        /// <summary>核对实现方引用的基线版本与本契约一致；不一致返回原因。</summary>
        public string VerifyVersion(string declaredVersion) =>
            string.Equals(declaredVersion, Version, StringComparison.Ordinal)
                ? null
                : "基线版本不一致：可用 " + Version + " / 引用 " + declaredVersion;
    }

    /// <summary>模块依赖方向与允许引用：依赖只允许指向更底层，禁止绕行与反向。</summary>
    public sealed class ModuleBoundary
    {
        public ModuleBoundary(string module, IReadOnlyList<string> mayReference, IReadOnlyList<string> exposedInterfaces)
        {
            Module = module;
            MayReference = mayReference ?? Array.Empty<string>();
            ExposedInterfaces = exposedInterfaces ?? Array.Empty<string>();
        }

        public string Module { get; }
        public IReadOnlyList<string> MayReference { get; }
        public IReadOnlyList<string> ExposedInterfaces { get; }

        public bool Allows(string dependency) => dependency != null && MayReference.Contains(dependency, StringComparer.Ordinal);
    }

    /// <summary>模块边界契约声明。</summary>
    public sealed class ModuleBoundaryContract
    {
        public ModuleBoundaryContract(string version, IReadOnlyList<ModuleBoundary> boundaries)
        {
            Version = version;
            Boundaries = boundaries ?? Array.Empty<ModuleBoundary>();
        }

        public string Version { get; }
        public IReadOnlyList<ModuleBoundary> Boundaries { get; }

        public ModuleBoundary Of(string module) => Boundaries.FirstOrDefault(b => string.Equals(b.Module, module, StringComparison.Ordinal));

        /// <summary>核对一条实际引用是否落在边界内；越界返回原因。</summary>
        public string VerifyReference(string module, string dependency)
        {
            var boundary = Of(module);
            if (boundary == null) return "未登记的模块：" + module;
            if (string.Equals(module, dependency, StringComparison.Ordinal)) return null;
            return boundary.Allows(dependency) ? null : "越界引用：" + module + " → " + dependency;
        }
    }

    /// <summary>双平台构建产物声明：目标平台、架构、启动程序集、包含的模块与版本。</summary>
    public sealed class PlatformArtifactDeclaration
    {
        public PlatformArtifactDeclaration(string targetPlatform, string architecture, string launcher, string version,
            IReadOnlyDictionary<string, string> modules)
        {
            TargetPlatform = targetPlatform;
            Architecture = architecture;
            Launcher = launcher;
            Version = version;
            Modules = modules ?? new Dictionary<string, string>();
        }

        public string TargetPlatform { get; }
        public string Architecture { get; }
        public string Launcher { get; }
        public string Version { get; }
        public IReadOnlyDictionary<string, string> Modules { get; }

        /// <summary>核对两个平台的产物声明：模块集合一致、版本一致、启动程序非空。</summary>
        public IReadOnlyList<string> CompareWith(PlatformArtifactDeclaration other)
        {
            var problems = new List<string>();
            if (other == null) return new[] { "缺少对照产物声明" };
            if (string.IsNullOrEmpty(Launcher)) problems.Add("启动程序集为空：" + TargetPlatform);
            if (string.IsNullOrEmpty(other.Launcher)) problems.Add("启动程序集为空：" + other.TargetPlatform);
            if (!string.Equals(Version, other.Version, StringComparison.Ordinal))
                problems.Add("两端版本不一致：" + Version + " / " + other.Version);
            foreach (var kv in Modules)
                if (!other.Modules.TryGetValue(kv.Key, out var otherVersion)) problems.Add("对端缺少模块：" + kv.Key);
                else if (!string.Equals(kv.Value, otherVersion, StringComparison.Ordinal))
                    problems.Add("模块版本不一致：" + kv.Key + " " + kv.Value + " / " + otherVersion);
            foreach (var kv in other.Modules)
                if (!Modules.ContainsKey(kv.Key)) problems.Add("本端缺少模块：" + kv.Key);
            return problems;
        }
    }

    /// <summary>一条构建或运行验证结论：对象 + 结论 + 证据位置 + 执行环境。</summary>
    public sealed class VerificationConclusion
    {
        public VerificationConclusion(string subject, bool passed, string evidence, string environment)
        {
            Subject = subject;
            Passed = passed;
            Evidence = evidence;
            Environment = environment;
        }

        public string Subject { get; }
        public bool Passed { get; }
        public string Evidence { get; }
        public string Environment { get; }
    }

    /// <summary>缺陷回馈：归属模块、现象、面向用户的修正建议、严重程度。</summary>
    public sealed class VerificationDefect
    {
        public VerificationDefect(string targetModule, string phenomenon, string remedy, string severity)
        {
            TargetModule = targetModule;
            Phenomenon = phenomenon;
            Remedy = remedy;
            Severity = severity;
        }

        public string TargetModule { get; }
        public string Phenomenon { get; }
        public string Remedy { get; }
        public string Severity { get; }
    }

    /// <summary>
    /// 构建验证回馈契约：验证记录（环境 + 结论 + 缺陷清单）从验证方向构建方与功能模块回馈。
    /// 构建可重复性以同一环境两次结论比对判定；缺陷清单为空才视为闭环通过。
    /// </summary>
    public sealed class BuildFeedbackContract
    {
        public BuildFeedbackContract(string environment, IReadOnlyList<VerificationConclusion> conclusions,
            IReadOnlyList<VerificationDefect> defects)
        {
            Environment = environment;
            Conclusions = conclusions ?? Array.Empty<VerificationConclusion>();
            Defects = defects ?? Array.Empty<VerificationDefect>();
        }

        public string Environment { get; }
        public IReadOnlyList<VerificationConclusion> Conclusions { get; }
        public IReadOnlyList<VerificationDefect> Defects { get; }

        public IReadOnlyList<VerificationConclusion> Failed => Conclusions.Where(c => !c.Passed).ToArray();

        public IReadOnlyList<VerificationDefect> For(string module) =>
            Defects.Where(d => string.Equals(d.TargetModule, module, StringComparison.Ordinal)).ToArray();

        /// <summary>闭环判定：全部结论通过且无缺陷回馈。</summary>
        public bool IsClosed => Defects.Count == 0 && Conclusions.All(c => c.Passed);

        /// <summary>可重复构建判定：两次结论的对象集合与通过状态完全一致。</summary>
        public string VerifyReproducible(BuildFeedbackContract rerun)
        {
            if (rerun == null) return "缺少第二次验证结论";
            if (Conclusions.Count != rerun.Conclusions.Count) return "两次验证项数不同";
            for (var i = 0; i < Conclusions.Count; i++)
                if (!string.Equals(Conclusions[i].Subject, rerun.Conclusions[i].Subject, StringComparison.Ordinal)
                    || Conclusions[i].Passed != rerun.Conclusions[i].Passed)
                    return "第 " + (i + 1) + " 项两次结论不一致：" + Conclusions[i].Subject;
            return null;
        }
    }

    /// <summary>编辑指令：指令名 + 目标页 + 操作参数（不改写实现方签名，只用于逐字核对指令面）。</summary>
    public sealed class EditingCapabilityRequest
    {
        public EditingCapabilityRequest(string command, Guid? slideId, IReadOnlyDictionary<string, string> arguments)
        {
            Command = command;
            SlideId = slideId;
            Arguments = arguments ?? new Dictionary<string, string>();
        }

        public string Command { get; }
        public Guid? SlideId { get; }
        public IReadOnlyDictionary<string, string> Arguments { get; }
    }

    /// <summary>编辑指令的执行回执：是否成功、结果提示、版本号、页顺序。</summary>
    public sealed class EditingCapabilityResponse
    {
        public EditingCapabilityResponse(bool ok, string message, long revision, IReadOnlyList<Guid> slideOrder)
        {
            Ok = ok;
            Message = message ?? string.Empty;
            Revision = revision;
            SlideOrder = slideOrder ?? Array.Empty<Guid>();
        }

        public bool Ok { get; }
        public string Message { get; }
        public long Revision { get; }
        public IReadOnlyList<Guid> SlideOrder { get; }
    }

    /// <summary>编辑能力公共接口骨架（SRC_01_2）：指令名集合必须与实现方 ISlideEditor 逐条对应。</summary>
    public static class EditingCapabilitySkeleton
    {
        public const string InterfaceName = "ISlideEditor";

        public static readonly IReadOnlyList<string> Commands = new[]
        {
            "addSlide", "deleteSlide", "moveSlide", "duplicateSlide", "setText", "insertObject", "insertPicture",
            "setObjectStyle", "deleteObject", "applyLayout", "applyTheme", "applyPageSetup", "setTransition",
            "setNotes", "find", "replaceAll", "undo", "redo", "open", "save",
        };

        /// <summary>核对实现方是否覆盖全部指令名与工厂入口。</summary>
        public static bool Covers(IEnumerable<string> implementedCommands) =>
            implementedCommands != null && new HashSet<string>(Commands, StringComparer.Ordinal)
                .SetEquals(implementedCommands.Where(c => !string.IsNullOrEmpty(c)));
    }

    /// <summary>放映控制指令：开始放映、翻页、跳页、退出；返回放映状态与当前页信息。</summary>
    public sealed class PlaybackCapabilityRequest
    {
        public PlaybackCapabilityRequest(string command, int index = -1)
        {
            Command = command;
            Index = index;
        }

        public string Command { get; }
        public int Index { get; }
    }

    /// <summary>放映状态快照：状态名、当前页序号、总页数、是否在切换动画中。</summary>
    public sealed class PlaybackCapabilityResponse
    {
        public PlaybackCapabilityResponse(string state, int index, int slideCount, bool transitioning)
        {
            State = state;
            Index = index;
            SlideCount = slideCount;
            Transitioning = transitioning;
        }

        public string State { get; }
        public int Index { get; }
        public int SlideCount { get; }
        public bool Transitioning { get; }
    }

    /// <summary>播放能力公共接口骨架（SRC_01_3）：控制指令集合与放映实现 ShowSession 逐条对应。</summary>
    public static class PlaybackCapabilitySkeleton
    {
        public const string InterfaceName = "ShowSession";

        public static readonly IReadOnlyList<string> Commands = new[]
        {
            "start", "next", "previous", "goTo", "first", "last", "stop",
        };

        public static bool Covers(IEnumerable<string> implementedCommands) =>
            implementedCommands != null && new HashSet<string>(Commands, StringComparer.Ordinal)
                .SetEquals(implementedCommands.Where(c => !string.IsNullOrEmpty(c)));
    }

    /// <summary>一条公共接口声明：编号、接口名、两端、契约要求与源码指代。</summary>
    public sealed class InterfaceDeclaration
    {
        public InterfaceDeclaration(string id, string name, string between, string definition, string source)
        {
            Id = id;
            Name = name;
            Between = between;
            Definition = definition;
            Source = source;
        }

        public string Id { get; }
        public string Name { get; }
        public string Between { get; }
        public string Definition { get; }
        public string Source { get; }
    }

    /// <summary>
    /// 本节点 23 条公共接口的登记（与拓扑连接顺序一一对应），供接口落位核对与交付说明取用。
    /// 实现侧签名以各源码指代为准：SRC_01_2/3/4/5 为类与方法签名，SRC_01_0/1/6/7 为本文件骨架类型。
    /// </summary>
    public static class InterfaceCatalog
    {
        public static readonly IReadOnlyList<InterfaceDeclaration> All = new[]
        {
            new InterfaceDeclaration("IFC_01_0", "功能交互基线契约", "A1→A2", "基线定稿后分发；编辑行为逐条对照，不得引入基线外路径", "SRC_01_0"),
            new InterfaceDeclaration("IFC_01_1", "功能交互基线契约", "A1→A3", "基线定稿后分发；播放行为逐条对照", "SRC_01_0"),
            new InterfaceDeclaration("IFC_01_2", "功能交互基线契约", "A1→A4", "基线定稿后分发；读写互操作要求对照", "SRC_01_0"),
            new InterfaceDeclaration("IFC_01_3", "功能交互基线契约", "A1→A5", "基线定稿后分发；界面操作路径与规则对照", "SRC_01_0"),
            new InterfaceDeclaration("IFC_01_4", "模块边界与接口契约", "A8→A2", "编辑模块职责边界与依赖方向", "SRC_01_1"),
            new InterfaceDeclaration("IFC_01_5", "模块边界与接口契约", "A8→A3", "放映模块职责边界与依赖方向", "SRC_01_1"),
            new InterfaceDeclaration("IFC_01_6", "模块边界与接口契约", "A8→A4", "文件读写模块职责边界与依赖方向", "SRC_01_1"),
            new InterfaceDeclaration("IFC_01_7", "模块边界与接口契约", "A8→A5", "界面层职责边界与公共接口调用方式", "SRC_01_1"),
            new InterfaceDeclaration("IFC_01_8", "编辑能力公共接口", "A2↔A5", "文稿模型与编辑指令进，更新后的模型与结果出", "SRC_01_2"),
            new InterfaceDeclaration("IFC_01_9", "播放能力公共接口", "A3↔A5", "放映视图与放映控制指令进，放映状态与当前页信息出", "SRC_01_3"),
            new InterfaceDeclaration("IFC_01_10", "文件读写公共接口", "A4↔A5", "路径与打开/保存指令进，文稿模型或保存结果出", "SRC_01_4"),
            new InterfaceDeclaration("IFC_01_11", "文稿模型共享契约", "A2↔A3", "编辑产出可直接放映，字段一一对应", "SRC_01_5"),
            new InterfaceDeclaration("IFC_01_12", "文稿模型共享契约", "A2↔A4", "打开解析出的模型可直接编辑，编辑结果可保存回标准格式", "SRC_01_5"),
            new InterfaceDeclaration("IFC_01_13", "文稿模型共享契约", "A3↔A4", "打开解析出的模型可直接放映", "SRC_01_5"),
            new InterfaceDeclaration("IFC_01_14", "双平台构建产物契约", "A6→A2", "两端编辑行为一致、平台差异在模块内隔离", "SRC_01_6"),
            new InterfaceDeclaration("IFC_01_15", "双平台构建产物契约", "A6→A3", "两端播放行为一致、平台差异在模块内隔离", "SRC_01_6"),
            new InterfaceDeclaration("IFC_01_16", "双平台构建产物契约", "A6→A4", "两端读写行为一致、平台差异在模块内隔离", "SRC_01_6"),
            new InterfaceDeclaration("IFC_01_17", "双平台构建产物契约", "A6→A5", "两端界面按设计参考一致呈现", "SRC_01_6"),
            new InterfaceDeclaration("IFC_01_18", "构建验证回馈契约", "A7→A6", "构建与运行验证记录及缺陷清单回馈构建方", "SRC_01_7"),
            new InterfaceDeclaration("IFC_01_19", "构建验证回馈契约", "A7→A2", "编辑行为偏差记录回馈编辑模块", "SRC_01_7"),
            new InterfaceDeclaration("IFC_01_20", "构建验证回馈契约", "A7→A3", "播放行为偏差记录回馈放映模块", "SRC_01_7"),
            new InterfaceDeclaration("IFC_01_21", "构建验证回馈契约", "A7→A4", "读写行为偏差记录回馈文件读写模块", "SRC_01_7"),
            new InterfaceDeclaration("IFC_01_22", "构建验证回馈契约", "A7→A5", "界面呈现偏差记录回馈界面层", "SRC_01_7"),
        };

        public static InterfaceDeclaration Of(string id) => All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));

        /// <summary>核对登记完整：23 条编号连续且源码指代都在登记表内。</summary>
        public static IReadOnlyList<string> Verify()
        {
            var problems = new List<string>();
            if (All.Count != 23) problems.Add("接口条数应为 23，实际 " + All.Count);
            for (var i = 0; i < All.Count; i++)
            {
                var expected = "IFC_01_" + i;
                if (!string.Equals(All[i].Id, expected, StringComparison.Ordinal)) problems.Add("第 " + (i + 1) + " 条编号应为 " + expected);
                if (!InterfaceSources.Placement.ContainsKey(All[i].Source)) problems.Add("未登记的源码指代：" + All[i].Source);
            }
            return problems;
        }
    }

    /// <summary>接口源码指代登记：编号 → 骨架类型 → 落点文件。</summary>
    public static class InterfaceSources
    {
        public static readonly IReadOnlyList<string> Codes = new[]
        {
            "SRC_01_0", "SRC_01_1", "SRC_01_2", "SRC_01_3", "SRC_01_4", "SRC_01_5", "SRC_01_6", "SRC_01_7",
        };

        public static readonly IReadOnlyDictionary<string, string> Placement = new Dictionary<string, string>
        {
            { "SRC_01_0", "VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(BehaviorBaselineContract) + "）" },
            { "SRC_01_1", "VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(ModuleBoundaryContract) + "）" },
            // SRC_01_2 / SRC_01_3 的实现体在 VpProj.Edit / VpProj.Play，Contracts 不引用实现工程（依赖方向由模块边界契约约束），
            // 因此落点按文件与类型名登记为文本，不用 nameof 取类型（那会让本工程反向依赖实现工程而编译不过）。
            { "SRC_01_2", "VpProj.Edit/EditingContracts.cs（ISlideEditor）；骨架 VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(EditingCapabilitySkeleton) + "）" },
            { "SRC_01_3", "VpProj.Play/ShowSession.cs（ShowSession）；骨架 VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(PlaybackCapabilitySkeleton) + "）" },
            { "SRC_01_4", "VpProj.Edit/EditingContracts.cs（IPresentationStore）" },
            { "SRC_01_5", "VpProj.Edit/Interop/DeckPresenter.cs（PresentedDeck）" },
            { "SRC_01_6", "VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(PlatformArtifactDeclaration) + "）" },
            { "SRC_01_7", "VpProj.Contracts/InterfaceSkeletons.cs（" + nameof(BuildFeedbackContract) + "）" },
        };
    }
}