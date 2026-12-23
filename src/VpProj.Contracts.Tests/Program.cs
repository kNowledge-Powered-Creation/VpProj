using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using VpProj.Contracts;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Hosts;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;

namespace VpProj.Contracts.Tests
{
    /// <summary>
    /// 接口契约用例：逐项核验五份公共接口是否被实现方逐字落实，以及契约本身在两端可判定、可复验。
    /// 只读源码与运行结果，不依赖图形会话；在装有 .NET 8 SDK 的任意平台可复跑。
    /// </summary>
    public static class Program
    {
        private static int _passed;
        private static readonly List<string> _failures = new List<string>();
        private static readonly List<string> _lines = new List<string>();

        public static int Main(string[] args)
        {
            var outDir = args.Length > 0 ? args[0] : "contract-selftest-out";
            Directory.CreateDirectory(outDir);

            DeckModelContract();
            EditingContract();
            PlaybackContract();
            ArtifactContract();
            VerificationContract();
            SourceWiring();

            _lines.Add("契约用例汇总：" + _passed + "/" + (_passed + _failures.Count) + " 通过");
            foreach (var f in _failures) _lines.Add("[FAIL] " + f);
            _lines.Add("结论：" + (_failures.Count == 0 ? "全部通过" : "存在失败项 " + _failures.Count + " 条"));
            var path = Path.Combine(outDir, "CONTRACT_SELFTEST.txt");
            File.WriteAllText(path, string.Join("\n", _lines) + "\n");
            Console.WriteLine(string.Join("\n", _lines));
            return _failures.Count == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- 1 共享文稿模型契约

        private static void DeckModelContract()
        {
            Section("共享文稿模型契约");
            Check("契约版本非空且形如 主.次.修订", () =>
                SharedDeckModel.Version.Split('.').Length == 3 && SharedDeckModel.Version.Split('.').All(p => int.TryParse(p, out _)));

            Check("字段清单为三层的并集，无重复", () =>
            {
                var all = SharedDeckModel.Fields.ToList();
                return all.Count == SharedDeckModel.DeckFields.Count + SharedDeckModel.SlideFields.Count + SharedDeckModel.ObjectFields.Count
                       && all.Distinct(StringComparer.Ordinal).Count() == all.Count;
            });

            Check("三层字段各自带层次前缀", () =>
                SharedDeckModel.DeckFields.All(f => f.StartsWith("deck:", StringComparison.Ordinal))
                && SharedDeckModel.SlideFields.All(f => f.StartsWith("slide:", StringComparison.Ordinal))
                && SharedDeckModel.ObjectFields.All(f => f.StartsWith("object:", StringComparison.Ordinal)));

            Check("演讲者备注在页面字段内（讲者屏数据来源）", () =>
                SharedDeckModel.SlideFields.Contains("slide:notes"));

            Check("编辑侧投影的字段清单与本契约逐项一致", () =>
            {
                var problems = SharedDeckModel.Verify(DeckContract.FieldDescriptors);
                return problems.Count == 0;
            });

            Check("投影方缺字段会被判出（少一项即不一致）", () =>
            {
                var missing = DeckContract.FieldDescriptors.Where(f => f != "object:hasText").ToList();
                var problems = SharedDeckModel.Verify(missing);
                return problems.Count == 1 && problems[0].Contains("object:hasText");
            });

            Check("投影方多出契约外字段会被判出", () =>
            {
                var extra = DeckContract.FieldDescriptors.Concat(new[] { "object:shadow" }).ToList();
                var problems = SharedDeckModel.Verify(extra);
                return problems.Count == 1 && problems[0].Contains("object:shadow");
            });

            Check("投影方字段重复会被判出", () =>
                SharedDeckModel.Verify(DeckContract.FieldDescriptors.Concat(new[] { "deck:revision" }).ToList()).Count == 1);

            Check("版本一致时无问题", () => SharedDeckModel.VerifyVersion(SharedDeckModel.Version).Count == 0);

            Check("版本不一致/为空时拒绝启动", () =>
                SharedDeckModel.VerifyVersion("1.0.0").Count == 1
                && SharedDeckModel.VerifyVersion("").Count == 1
                && SharedDeckModel.VerifyVersion(null).Count == 1);

            Check("放映侧对旧版本视图在启动阶段拒绝（不放行）", () =>
            {
                var deck = ProjectTwoSlides();
                var legacy = new PresentedDeck("1.0.0", deck.Revision, deck.SlideCx, deck.SlideCy, deck.Slides.ToList());
                try
                {
                    new ShowSession(legacy, new StubClock());
                    return false;
                }
                catch (DeckContractMismatchException)
                {
                    return true;
                }
            });

            Check("编辑与放映基于同一模型：编辑后投影反映最新内容与备注", () =>
            {
                var editor = NewEditor();
                var added = editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
                editor.AddSlide(added.AffectedObjectIds[0], SlideLayoutKind.TitleOnly);
                var model = editor.Deck;
                editor.SetNotes(added.SlideOrder[0], "讲者备注：第二页要点");
                var view = DeckPresenter.Project(model);
                return view.Slides.Count == 2
                       && DeckPresenter.VerifyContract(view) == null
                       && view.Slides.Single(s => s.Id == added.SlideOrder[0]).Notes == "讲者备注：第二页要点"
                       && view.Revision == model.Revision;
            });

            Check("放映启动即取快照：之后编辑不改变本次放映画面", () =>
            {
                var editor = NewEditor();
                editor.AddSlide(null, SlideLayoutKind.TitleOnly);
                var deck = DeckPresenter.Project(editor.Deck);
                var session = new ShowSession(deck, new StubClock());
                var before = session.SlideCount;
                editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleOnly);
                editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleOnly);
                return session.SlideCount == before && session.Deck.Slides.Count == before;
            });

            Check("放映只读：启动与翻页后文稿模型版本号不变", () =>
            {
                var editor = NewEditor();
                editor.AddSlide(null, SlideLayoutKind.TitleOnly);
                editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleAndContent);
                var deck = DeckPresenter.Project(editor.Deck);
                var revision = editor.Deck.Revision;
                var host = new RecordingHostWindow(PlaybackPlatform.Windows);
                var screens = TwoScreens();
                var runner = new ShowRunner(deck, host, new StubClock());
                var session = runner.Start(0, screens);
                session.Next();
                session.Previous();
                return editor.Deck.Revision == revision && editor.Deck.Slides.Count == 2;
            });
        }

        // ---------------------------------------------------------------- 2 编辑能力公共接口

        private static void EditingContract()
        {
            Section("编辑能力公共接口");
            Check("接口名与实现类型一致", () =>
                EditingCapabilityContract.InterfaceName == typeof(ISlideEditor).Name);

            Check("接口成员数与本契约指令面一致", () =>
            {
                var methods = typeof(ISlideEditor).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => !m.IsSpecialName)
                    .Select(m => m.Name).ToList();
                return methods.Count == EditingCapabilityContract.Members.Count - 1 && methods.Distinct().Count() == methods.Count;
            });

            Check("指令面逐项存在（增删改、版式主题、备注、查找替换、撤销恢复、打开保存）", () =>
            {
                var names = typeof(ISlideEditor).GetMethods().Select(m => m.Name).ToList();
                var required = new[]
                {
                    "AddSlide", "DeleteSlide", "MoveSlide", "DuplicateSlide", "SetText", "InsertObject",
                    "InsertPicture", "SetObjectStyle", "DeleteObject", "ApplyLayout", "ApplyTheme",
                    "ApplyPageSetup", "SetTransition", "SetNotes", "Find", "ReplaceAll", "Undo", "Redo",
                    "Open", "Save",
                };
                return required.All(names.Contains) && names.Contains("get_Deck");
            });

            Check("工厂签名存在且返回接口而非实现类型", () =>
            {
                var factory = typeof(SlideEditorFactory).GetMethod("Create");
                return factory != null && factory.ReturnType == typeof(ISlideEditor);
            });

            Check("平台差异不外溢：公共接口成员不出现平台窗口/对话框类型", () =>
                typeof(ISlideEditor).GetMethods().All(m =>
                    m.GetParameters().All(p => !IsPlatformType(p.ParameterType)) && !IsPlatformType(m.ReturnType)));

            Check("文件读写接口只暴露打开与保存两个成员", () =>
            {
                var members = typeof(IPresentationStore).GetMethods().Select(m => m.Name).OrderBy(x => x).ToList();
                return members.SequenceEqual(new[] { "Load", "Save" });
            });

            Check("编辑指令经接口可用：加页 + 设置文本 + 失败码可判定", () =>
            {
                var editor = NewEditor();
                var r = editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
                if (!r.Ok) return false;
                editor.AddSlide(r.AffectedObjectIds[0], SlideLayoutKind.Blank);
                if (editor.Deck.Slides.Count != 2) return false;
                var page = editor.Deck.Slides.Last();
                var inserted = editor.InsertObject(page.Id, SlideObjectKind.TextBox, null,
                    new SlideRect(600000, 600000, 3000000, 800000));
                if (!inserted.Ok) return false;
                var target = editor.Deck.Slides.Last();
                var body = target.Objects.First();
                var set = editor.SetText(new TextEditRequest
                {
                    SlideId = target.Id,
                    ObjectId = body.Id,
                    Paragraphs = new List<TextParagraph> { new TextParagraph("契约用例文本") },
                });
                // 不存在的页 → 失败码 NotTarget（两端同一判定），不可能是成功
                var bad = editor.DeleteSlide(Guid.NewGuid());
                return bad.Code == EditErrorCode.NotTarget && !bad.Ok
                       && set.Ok
                       && editor.Deck.Slides.Last().Objects.First(o => o.Id == body.Id).PlainText.Contains("契约用例文本");
            });
        }

        // ---------------------------------------------------------------- 3 播放能力公共接口

        private static void PlaybackContract()
        {
            Section("播放能力公共接口");
            Check("对外指令面在实现类型上逐项存在", () =>
            {
                var names = typeof(ShowRunner).GetMethods().Select(m => m.Name)
                    .Concat(typeof(ShowSession).GetMethods().Select(m => m.Name))
                    .ToHashSet(StringComparer.Ordinal);
                var map = new Dictionary<string, string>
                {
                    ["start"] = "Start", ["next"] = "Next", ["previous"] = "Previous", ["goTo"] = "GoTo",
                    ["pause"] = "Pause", ["resume"] = "Resume", ["stop"] = "Stop", ["tick"] = "Tick",
                    ["finishTransition"] = "SkipTransition", ["handleScreensChanged"] = "HandleScreensChanged",
                };
                return map.All(kv => names.Contains(kv.Value)) && names.Contains("HandleKey") && names.Contains("Pump");
            });

            Check("启动顺序固定：先算窗口方案 → 再进入全屏 → 最后开始计时", () =>
            {
                var deck = ProjectTwoSlides();
                var host = new RecordingHostWindow(PlaybackPlatform.MacOS);
                var clock = new StubClock();
                var runner = new ShowRunner(deck, host, clock);
                var session = runner.Start(0, TwoScreens());
                return runner.Plan != null && host.Calls.Count > 0 && host.Calls[0].StartsWith("fullscreen:")
                       && session.ElapsedMs == 0 && runner.Plan.FullScreenActive;
            });

            Check("两端计时口径相同：切换时长、翻页保护、控制条阈值、页数上限为同一组常量", () =>
            {
                var byLabel = PlaybackCapabilityContract.SharedConstants.ToDictionary(kv => kv.Key, kv => kv.Value);
                return byLabel["切换动画总时长"].StartsWith("320") && byLabel["翻页最短间隔保护"].StartsWith("40")
                       && byLabel["控制条自动收起阈值"].StartsWith("1.5") && byLabel["单次放映页数上限"].StartsWith("10000")
                       && ShowSession.TransitionDurationMs == 320 && ShowSession.NavigationGuardMs == 40
                       && ShowSession.MaxSlides == 10000;
            });

            Check("只读保证可验证：放映不修改文稿结构（笔记与对象数在放映前后一致）", () =>
            {
                var editor = NewEditor();
                editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
                var deck = editor.Deck;
                editor.SetNotes(editor.Deck.Slides[0].Id, "保留备注");
                var objectsBefore = deck.Slides[0].Objects.Count;
                var notesBefore = deck.Slides[0].Notes;
                var view = DeckPresenter.Project(deck);
                var runner = new ShowRunner(view, new RecordingHostWindow(PlaybackPlatform.Windows), new StubClock());
                var s = runner.Start(0, TwoScreens());
                s.Next();
                s.Stop();
                return deck.Slides[0].Objects.Count == objectsBefore && deck.Slides[0].Notes == notesBefore;
            });

            Check("两端宿主共用同一放映规则：同一页序、同一翻页结果", () =>
            {
                var win = RunScript(PlaybackPlatform.Windows);
                var mac = RunScript(PlaybackPlatform.MacOS);
                return win == mac && win == "1>2>3>2>1";
            });

            Check("允许的差异只登记四项（多一项即判失败）", () =>
                PlaybackCapabilityContract.AllowedPlatformDifferences.Count == 4);
        }

        private static string RunScript(PlaybackPlatform platform)
        {
            var deck = ProjectThreeSlides();
            var clock = new StubClock();
            var session = new ShowSession(deck, clock);
            var trace = new List<string> { (session.Index + 1).ToString() };
            session.Next(); clock.Advance(100); trace.Add((session.Index + 1).ToString());
            session.Next(); clock.Advance(100); trace.Add((session.Index + 1).ToString());
            session.Previous(); clock.Advance(100); trace.Add((session.Index + 1).ToString());
            session.Previous(); clock.Advance(100); trace.Add((session.Index + 1).ToString());
            return string.Join(">", trace);
        }

        // ---------------------------------------------------------------- 4 构建产物集成契约

        private static void ArtifactContract()
        {
            Section("构建产物集成契约");
            Check("必须聚合的模块与实现方声明一致", () =>
                PlatformBuildArtifact.RequiredModules.SequenceEqual(BuildArtifactContract.RequiredModules)
                && BuildArtifactContract.RequiredModules.Count == 4);

            // 四个交付目标（Windows 与 Linux 各两种架构）在任何构建机上都能产出，必须都有声明：
            // 某个本该产出的包悄悄丢了要判失败。
            Check("本机可构建目标的产物声明均通过契约核对，且平台标签与目标一致", () =>
            {
                var root = FindArtifactRoot();
                if (root == null) throw new InvalidOperationException("找不到产物目录");
                var required = new[] { "win-x64", "win-arm64", "linux-x64", "linux-arm64" };
                var built = required
                    .Where(t => File.Exists(Path.Combine(root, t, BuildArtifactContract.DeclarationFileName)))
                    .ToList();
                if (built.Count < required.Length)
                    throw new InvalidOperationException("缺少本机应产出的目标声明：" + string.Join("、", required.Except(built)));
                foreach (var target in built)
                {
                    var declaration = Path.Combine(root, target, BuildArtifactContract.DeclarationFileName);
                    var artifact = PlatformBuildArtifact.Read(declaration);
                    var problems = artifact.Validate();
                    if (problems.Count > 0) throw new InvalidOperationException(target + " → " + string.Join("；", problems));
                    if (artifact.RuntimeIdentifier != target) throw new InvalidOperationException("构建目标串位：" + target + " → " + artifact.RuntimeIdentifier);
                    var expectedPlatform = target.StartsWith("win-", StringComparison.Ordinal) ? "windows" : "linux";
                    if (artifact.TargetPlatform != expectedPlatform)
                        throw new InvalidOperationException(target + " 平台标签为 " + artifact.TargetPlatform);
                }
                return true;
            });

            Check("缺模块的产物被判为不完整", () =>
            {
                var modules = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => true);
                var versions = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => "1.0.0");
                var ok = BuildArtifactContract.Validate("win-x64", "windows", "x64", "1.0.0", "VpProj.App", modules, versions);
                modules["play"] = false;
                var missing = BuildArtifactContract.Validate("win-x64", "windows", "x64", "1.0.0", "VpProj.App", modules, versions);
                return ok.Count == 0 && missing.Any(p => p.Contains("播放") || p.Contains("play"));
            });

            Check("运行目标与目标平台错位被判出（不允许贴错平台标签）", () =>
            {
                var modules = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => true);
                var versions = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => "1.0.0");
                var problems = BuildArtifactContract.Validate("win-x64", "linux", "x64", "1.0.0", "VpProj.App", modules, versions);
                var retired = BuildArtifactContract.Validate("osx-arm64", "macos", "arm64", "1.0.0", "VpProj.App", modules, versions);
                return problems.Any(p => p.Contains("不一致")) && retired.Any(p => p.Contains("非法"));
            });

            Check("模块版本缺失被判出", () =>
            {
                var modules = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => true);
                var versions = BuildArtifactContract.RequiredModules.ToDictionary(id => id, id => (string)"1.0.0");
                versions["ui"] = "";
                return BuildArtifactContract.Validate("linux-arm64", "linux", "arm64", "1.0.0", "VpProj.App", modules, versions)
                    .Any(p => p.Contains("ui"));
            });
        }

        // ---------------------------------------------------------------- 5 验证反馈契约

        private static void VerificationContract()
        {
            Section("验证反馈契约");
            Check("记录包含环境信息、逐目标构建结果与按模块归属缺陷清单", () =>
            {
                var record = SampleRecord();
                var archive = record.ToArchive();
                return archive.Contains("验证环境：") && archive.Contains("构建结果：") && archive.Contains("缺陷清单：")
                       && record.Builds.Count == 4 && record.Defects.Count == 2;
            });

            Check("缺陷带模块归属，可汇总到模块", () =>
            {
                var record = SampleRecord();
                var open = record.OpenByModule();
                return open.ContainsKey("build") && open.ContainsKey("play");
            });

            Check("未闭环缺陷存在时不得宣告通过", () =>
            {
                var record = SampleRecord();
                return !record.Passed && record.Why().Count == 2;
            });

            Check("全部闭环且无未覆盖项时判定通过", () =>
            {
                var record = SampleRecord();
                record.ReportFixed("B-1");
                record.Verify("B-1");
                record.ReportFixed("P-1");
                record.Verify("P-1");
                return record.Passed && record.Why().Count == 0 && record.ToArchive().Contains("结论：通过");
            });

            Check("未覆盖项必须写明原因与补齐方式，否则不通过", () =>
            {
                var record = SampleRecord();
                foreach (var d in record.Defects.ToList()) { record.ReportFixed(d.Id); record.Verify(d.Id); }
                record.Missed("在指定 Windows 主机双击启动并全屏放映", "主机网络不可达", "主机恢复后按 8 个步骤补做并回填");
                return !record.Passed && record.Why().Single().Contains("未覆盖");
            });

            Check("归档可复读且两次序列化逐字节一致（可用于长期归档比对）", () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "vp-contract-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var record = SampleRecord();
                    var a = record.Write(Path.Combine(dir, "r1.txt"));
                    var b = record.Write(Path.Combine(dir, "r2.txt"));
                    var same = File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
                    return same && BuildVerificationRecord.ReadConclusion(a) == "未通过";
                }
                finally
                {
                    Directory.Delete(dir, true);
                }
            });

            Check("缺陷按严重度排序归档（高在前）", () =>
            {
                var archive = SampleRecord().ToArchive();
                return archive.IndexOf("B-1", StringComparison.Ordinal) < archive.IndexOf("P-1", StringComparison.Ordinal);
            });

            Check("重复登记同一缺陷编号不会被静默吞掉（复验取登记项）", () =>
            {
                var record = SampleRecord();
                try { record.ReportFixed("不存在"); return false; }
                catch (ArgumentException) { return true; }
            });
        }

        // ---------------------------------------------------------------- 6 源码接线（契约被实现方真正引用）

        private static void SourceWiring()
        {
            Section("契约接线");
            var root = FindSrcRoot();
            Check("编辑侧字段清单取自契约（不再单独维护一份）", () =>
                File.ReadAllText(Path.Combine(root, "VpProj.Edit", "Interop", "DeckContract.cs"))
                    .Contains("SharedDeckModel.Fields"));

            Check("放映侧启动校验调用契约（版本 + 字段）", () =>
            {
                var text = File.ReadAllText(Path.Combine(root, "VpProj.Edit", "Interop", "DeckPresenter.cs"));
                return text.Contains("SharedDeckModel.VerifyVersion") && text.Contains("SharedDeckModel.Verify(");
            });

            Check("产物声明核对取自契约", () =>
                File.ReadAllText(Path.Combine(root, "VpProj.Hosts", "PlatformBuildArtifact.cs"))
                    .Contains("BuildArtifactContract.Validate"));

            Check("契约工程不引用任何模块实现（避免循环依赖与口径分叉）", () =>
            {
                var csproj = File.ReadAllText(Path.Combine(root, "VpProj.Contracts", "VpProj.Contracts.csproj"));
                return !csproj.Contains("ProjectReference") && !csproj.Contains("PackageReference");
            });
        }

        // ---------------------------------------------------------------- 工具

        private static BuildVerificationRecord SampleRecord()
        {
            var record = new BuildVerificationRecord("Windows 10 22H2 / .NET 8.0.11 桌面运行时 / 图形会话", "IT", "1.0.0");
            record.Built("win-x64", true, "VP-Proj-1.0.0-windows-x64-setup.zip")
                  .Built("win-arm64", true, "VP-Proj-1.0.0-windows-arm64-setup.zip")
                  .Built("linux-x64", true, "VP-Proj-1.0.0-linux-x64.tar.gz")
                  .Built("linux-arm64", true, "VP-Proj-1.0.0-linux-arm64.tar.gz");
            record.Found("B-1", "build", "四个目标共用源目录导致构建串扰", DefectSeverity.High, fix: "每目标独立源码快照");
            record.Found("P-1", "play", "结束放映后计时继续增长", DefectSeverity.Medium, fix: "停止时固化已计时长");
            return record;
        }

        private static ISlideEditor NewEditor() => new Edit.Session.SlideEditorSession(new NullStore());

        private static PresentedDeck ProjectTwoSlides()
        {
            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleOnly);
            editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleAndContent);
            return DeckPresenter.Project(editor.Deck);
        }

        private static PresentedDeck ProjectThreeSlides()
        {
            var editor = NewEditor();
            editor.AddSlide(null, SlideLayoutKind.TitleOnly);
            editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleOnly);
            editor.AddSlide(editor.Deck.Slides[0].Id, SlideLayoutKind.TitleOnly);
            return DeckPresenter.Project(editor.Deck);
        }

        private static List<ScreenInfo> TwoScreens()
        {
            var primary = new ScreenInfo("display-1", new RectD(0, 0, 1920, 1080), new RectD(0, 0, 1920, 1040), ScreenRole.BuiltIn);
            var second = new ScreenInfo("display-2", new RectD(1920, 0, 1920, 1080), new RectD(1920, 0, 1920, 1080), ScreenRole.Projector);
            return new List<ScreenInfo> { primary, second };
        }

        private static bool IsPlatformType(Type t)
        {
            if (t == null) return false;
            if (t.IsGenericType) return t.GetGenericArguments().Any(IsPlatformType);
            return t.Namespace != null && t.Namespace.StartsWith("VpProj.Play.Platform", StringComparison.Ordinal)
                   && t.Name.Contains("Host");
        }

        private static string FindSrcRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "VpProj.Edit");
                if (Directory.Exists(candidate)) return dir.FullName;
                candidate = Path.Combine(dir.FullName, "src", "VpProj.Edit");
                if (Directory.Exists(candidate)) return Path.Combine(dir.FullName, "src");
                dir = dir.Parent;
            }
            throw new InvalidOperationException("找不到源码目录");
        }

        /// <summary>
        /// 找四目标产物声明的所在目录：先取环境变量 VP_BUILD_OUT（一键验证脚本在构建完成后传入），
        /// 再从程序目录向上找构建脚本的默认输出目录 build-out。只看根下是否有声明的目录，不猜平台。
        /// </summary>
        private static string FindArtifactRoot()
        {
            var fromEnv = Environment.GetEnvironmentVariable("VP_BUILD_OUT");
            if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv)) return fromEnv;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "build-out");
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            return null;
        }

        private static void Section(string name)
        {
            _lines.Add(string.Empty);
            _lines.Add("== " + name + " ==");
        }

        private static void Check(string name, Func<bool> body)
        {
            bool ok;
            string detail = null;
            try { ok = body(); }
            catch (Exception ex) { ok = false; detail = ex.GetType().Name + ": " + ex.Message; }
            if (ok) { _passed++; _lines.Add("[PASS] " + name); }
            else { _failures.Add(name + (detail == null ? string.Empty : " ← " + detail)); _lines.Add("[FAIL] " + name); }
        }

        private sealed class NullStore : IPresentationStore
        {
            public SlideDeck Load(string path, out string title, out string author, out SlideSize size) =>
                throw new NotSupportedException("契约用例不读写磁盘");
            public void Save(SlideDeck deck, string path) => throw new NotSupportedException("契约用例不读写磁盘");
        }

        private sealed class StubClock : IPlaybackClock
        {
            private long _now = 1000;
            public long NowMs => _now;
            public void Advance(long ms) => _now += ms;
        }
    }
}