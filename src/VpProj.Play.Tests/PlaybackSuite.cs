using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Collaboration;
using VpProj.Edit.Interop;
using VpProj.Edit.Model;
using VpProj.Edit.Session;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;
using VpProj.Play.Platform.Surfaces;
using VpProj.Play.Presenter;
using VpProj.Play.Render;

namespace VpProj.Play.Tests
{
    /// <summary>
    /// 放映模块自检：双平台一致、平台差异隔离、屏幕与全屏、计时与切换、讲者视图、
    /// 由“同一份放映调度代码 + 两套平台宿主”在两端运行时必须得到同一结论。
    /// 用例不读本机操作系统名，也不按平台分支：任何差异都只能来自被测代码。
    /// </summary>
    public static class PlaybackSuite
    {
        private static int _pass;
        private static readonly List<string> _failures = new List<string>();
        private static readonly List<string> _lines = new List<string>();
        private static string _outDir;

        public static int Run(string outDir)
        {
            _outDir = outDir;
            Directory.CreateDirectory(outDir);
            Group("平台差异落点", PlatformIsolation);
            Group("屏幕与全屏", ScreensAndFullScreen);
            Group("翻页与键位", Navigation);
            Group("切换动画", Transitions);
            Group("计时与暂停", Timing);
            Group("画面一致", Rendering);
            Group("讲者视图", Presenter);
            Group("应用装配与契约", AppAndContract);

            var summary = $"放映模块自检：{_pass}/{_pass + _failures.Count} 通过";
            _lines.Add(summary);
            File.WriteAllText(Path.Combine(outDir, "PLAYBACK_SELFTEST.txt"), summary + Environment.NewLine + string.Join(Environment.NewLine, _lines));
            Console.WriteLine(summary);
            foreach (var f in _failures) Console.WriteLine("  FAIL " + f);
            return _failures.Count == 0 ? 0 : 1;
        }

        private static void Group(string name, Action body)
        {
            _lines.Add(string.Empty);
            _lines.Add("== " + name);
            try
            {
                body();
            }
            catch (Exception ex)
            {
                Check(name + " 执行中断：" + ex.Message, false, ex.GetType().Name);
            }
        }

        private static void Check(string name, bool ok, string detail = null)
        {
            if (ok)
            {
                _pass++;
                _lines.Add("  PASS " + name);
            }
            else
            {
                var line = name + (string.IsNullOrEmpty(detail) ? string.Empty : " — " + detail);
                _failures.Add(line);
                _lines.Add("  FAIL " + line);
            }
        }

        // ------------------------------------------------------------------ 平台差异落点

        private static void PlatformIsolation()
        {
            // 只有平台层与放映调度（装配点）允许接触平台取值；画面、翻页、计时、讲者视图不得出现平台分支。
            var moduleRoot = FindModuleRoot();
            var offenders = new List<string>();
            foreach (var file in Directory.GetFiles(moduleRoot, "*.cs", SearchOption.AllDirectories))
            {
                var rel = file.Substring(moduleRoot.Length).TrimStart(Path.DirectorySeparatorChar);
                if (rel.StartsWith("Platform" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                if (rel == "ShowRunner.cs") continue;
                if (rel.StartsWith("Tests" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                var text = File.ReadAllText(file);
                if (text.Contains("PlaybackPlatform") || text.Contains("PlatformKind") || text.Contains("RuntimeInformation")
                    || text.Contains("#if WINDOWS") || text.Contains("OperatingSystem."))
                    offenders.Add(rel.Replace(Path.DirectorySeparatorChar, '/'));
            }
            Check("平台判定只出现在平台层（其余模块无平台分支）", offenders.Count == 0, string.Join(",", offenders));

            // 公共接口只出现“与平台无关”的类型
            var publicTypes = new[] { typeof(ShowSession), typeof(ShowRunner), typeof(ShowSurface), typeof(ShowRenderPlan) };
            var surfaceLeaks = new List<string>();
            foreach (var t in publicTypes)
                foreach (var p in t.GetProperties())
                    if (p.PropertyType.Namespace == "VpProj.Play.Platform" && p.PropertyType != typeof(ShowWindowPlan)
                        && p.PropertyType != typeof(PresenterDisplays) && p.PropertyType != typeof(RectD)
                        && p.PropertyType != typeof(PlaybackPlatform))
                        surfaceLeaks.Add(t.Name + "." + p.Name + ":" + p.PropertyType.Name);
            Check("放映公共接口不暴露平台类型（窗口方案/屏幕分配除外）", surfaceLeaks.Count == 0, string.Join(",", surfaceLeaks));

            Check("标题栏按钮位置差异有明确来源",
                WindowRules.TitleButtonsOnLeft(PlaybackPlatform.MacOS) && !WindowRules.TitleButtonsOnLeft(PlaybackPlatform.Windows));
            Check("快捷键修饰键差异有明确来源",
                WindowRules.ShortcutLabel(PlaybackPlatform.MacOS, "S") == "⌘S" && WindowRules.ShortcutLabel(PlaybackPlatform.Windows, "S") == "CtrlS");
            Check("标题栏高度与最小窗口两端相同",
                WindowRules.TitleBarHeight == 40 && WindowRules.MinWidth == 1024 && WindowRules.MinHeight == 640);
            Check("数值格式化与区域设置无关",
                WindowRules.FormatNumber(1.5) == "1.50" && WindowRules.FormatDuration(65_000) == "01:05");
        }

        private static string FindModuleRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "VpProj.Play");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "VpProj.Play.csproj"))) return candidate;
                var nested = Path.Combine(dir.FullName, "VpProj.Play", "VpProj.Play");
                if (Directory.Exists(nested)) return nested;
                dir = dir.Parent;
            }
            return Path.Combine(Directory.GetCurrentDirectory(), "VpProj.Play");
        }

        // ------------------------------------------------------------------ 屏幕与全屏

        private static ScreenInfo Screen(string id, double x, double y, double w, double h, ScreenRole role, string name) =>
            new ScreenInfo(id, new RectD(x, y, w, h), new RectD(x, y, w, h - 40), role, name);

        private static IReadOnlyList<ScreenInfo> SingleScreen() => new List<ScreenInfo>
        {
            Screen("builtin", 0, 0, 1440, 900, ScreenRole.BuiltIn, "内置屏"),
        };

        private static IReadOnlyList<ScreenInfo> DualScreen() => new List<ScreenInfo>
        {
            Screen("builtin", 0, 0, 1440, 900, ScreenRole.BuiltIn, "内置屏"),
            Screen("projector", 1440, 0, 1920, 1080, ScreenRole.Projector, "投影器"),
        };

        private static void ScreensAndFullScreen()
        {
            var single = WindowRules.ResolvePresenterDisplays(PlaybackPlatform.Windows, SingleScreen());
            Check("单屏放映不启用讲者屏（讲者视图叠在画面内）", !single.TwoScreen && single.Audience == null && single.Presenter != null);

            var winDual = WindowRules.ResolvePresenterDisplays(PlaybackPlatform.Windows, DualScreen());
            var macDual = WindowRules.ResolvePresenterDisplays(PlaybackPlatform.MacOS, DualScreen());
            Check("双屏放映：观众看投影器、讲者看本机屏（两端一致）",
                winDual.TwoScreen && macDual.TwoScreen
                && winDual.Audience.Id == "projector" && macDual.Audience.Id == "projector"
                && winDual.Presenter.Id == "builtin" && macDual.Presenter.Id == "builtin");
            Check("双屏判定说明含屏幕名（面向用户）", winDual.Reason.Contains("投影器") && macDual.Reason.Contains("内置屏"));

            // 主屏约定的平台差异只在“主屏识别”，不影响双屏分配结果
            var winPrimary = WindowRules.PrimaryScreen(PlaybackPlatform.Windows, DualScreen());
            var macPrimary = WindowRules.PrimaryScreen(PlaybackPlatform.MacOS, DualScreen());
            Check("主屏识别按平台约定（Windows 工作区原点 / macOS 内置屏）", winPrimary.Id == "builtin" && macPrimary.Id == "builtin");

            // Windows 上“主屏”的约定是工作区原点所在的屏；投影器排在原点时它就是主屏，讲者屏给另一块屏。
            var reversed = new List<ScreenInfo>
            {
                Screen("builtin", -1440, 0, 1440, 900, ScreenRole.BuiltIn, "内置屏"),
                Screen("projector", 0, 0, 1920, 1080, ScreenRole.Projector, "投影器"),
            };
            Check("Windows 主屏按工作区原点识别", WindowRules.PrimaryScreen(PlaybackPlatform.Windows, reversed).Id == "projector");
            Check("macOS 主屏按内置屏识别（两端主屏约定不同）", WindowRules.PrimaryScreen(PlaybackPlatform.MacOS, reversed).Id == "builtin");
            Check("投影器为主屏时观众屏取另一块屏、讲者屏为主屏",
                WindowRules.ResolvePresenterDisplays(PlaybackPlatform.Windows, reversed).Audience.Id == "builtin"
                && WindowRules.ResolvePresenterDisplays(PlaybackPlatform.MacOS, reversed).Presenter.Id == "builtin");

            foreach (var platform in new[] { PlaybackPlatform.Windows, PlaybackPlatform.MacOS })
            {
                var host = NewHost(platform, DualScreen());
                var runner = new ShowRunner(Deck(3), host, new ManualPlaybackClock());
                var session = runner.Start(0, DualScreen());
                Check(platform + "：开始放映进入全屏且落在观众屏", host.IsFullScreen && host.FullScreenScreenId == "projector");
                Check(platform + "：开始放映先全屏再计时（计时从 0 起）", session.ElapsedMs == 0);
                Check(platform + "：讲者屏为内置屏", runner.Plan.SeparatePresenterScreen && runner.Plan.Displays.Presenter.Id == "builtin");
                Check(platform + "：开始放映播放提示音", host.Cues.Count == 1 && host.Cues[0] == "presenter-start");
                runner.Stop();
                Check(platform + "：退出放映恢复窗口模式", !host.IsFullScreen && host.FullScreenScreenId == null);
            }

            // 投屏中途拔出：切回单屏放映，画面与讲者视图回到同一块屏
            var mac = NewHost(PlaybackPlatform.MacOS, DualScreen());
            var macRunner = new ShowRunner(Deck(3), mac, new ManualPlaybackClock());
            macRunner.Start(0, DualScreen());
            var plan = macRunner.HandleScreensChanged(SingleScreen());
            Check("投影器拔出后切回单屏放映", plan != null && !plan.SeparatePresenterScreen && mac.FullScreenScreenId == "builtin");

            var win = NewHost(PlaybackPlatform.Windows, SingleScreen());
            new ShowRunner(Deck(3), win, new ManualPlaybackClock()).Start(0, SingleScreen());
            Check("单屏放映在全屏内叠讲者视图", win.IsFullScreen && win.FullScreenScreenId == "builtin");

            var bad = new RecordingHostWindow(PlaybackPlatform.Windows);
            try
            {
                bad.SetFullScreen(true, null);
                Check("进入全屏必须给出目标屏幕", false);
            }
            catch (ArgumentException)
            {
                Check("进入全屏必须给出目标屏幕", true);
            }

            var winHost = new WindowsHostWindow(new FixedScreenProvider(DualScreen().ToArray()));
            var macHost = new MacHostWindow(new FixedScreenProvider(DualScreen().ToArray()));
            Check("Windows 宿主不抢独占显示模式、macOS 宿主不使用独占切换",
                winHost.ExclusiveSwitchMode == -1 && macHost.ExclusiveSwitchMode == 0);
            Check("两端宿主给出同一份双屏分配",
                winHost.ResolvePresenterDisplays().Audience.Id == macHost.ResolvePresenterDisplays().Audience.Id);
        }

        // ------------------------------------------------------------------ 翻页与键位

        private static void Navigation()
        {
            var clock = new ManualPlaybackClock();
            var session = new ShowSession(Deck(4), clock);

            Check("起点页不做入场切换", !session.IsTransitioning && session.Index == 0);
            clock.Step(ShowSession.NavigationGuardMs);
            var first = session.Next();
            Check("下一页进入增量翻页", first.Moved && session.Index == 1 && first.From == 0 && first.To == 1);

            var guardClock = new ManualPlaybackClock();
            var guarded = new ShowSession(Deck(4), guardClock);
            guardClock.Step(ShowSession.NavigationGuardMs);
            guarded.Next();
            guardClock.Step(ShowSession.NavigationGuardMs - 1);
            var blocked = guarded.Next();
            Check("连续两次翻页间隔不足 40ms 时忽略第二次（防惯性连翻）", !blocked.Moved && guarded.Index == 1,
                "moved=" + blocked.Moved);

            var endClock = new ManualPlaybackClock();
            var ender = new ShowSession(Deck(4), endClock);
            endClock.Step(ShowSession.NavigationGuardMs);
            Check("末页再下一页不越界", MoveToEnd(ender) && !ender.Next().Moved && ender.Index == 3);
            endClock.Step(ShowSession.NavigationGuardMs);
            Check("首页再上一页不越界也不回绕", ender.First().Moved && !ender.Previous().Moved && ender.Index == 0);

            foreach (var key in new[] { "ArrowRight", "ArrowDown", "PageDown", " ", "Enter", "n" })
            {
                var s = new ShowSession(Deck(3), new ManualPlaybackClock());
                Check("翻页键 " + key + " 前进", s.HandleKey(key) && s.Index == 1);
            }
            foreach (var key in new[] { "ArrowLeft", "ArrowUp", "PageUp", "Back", "p" })
            {
                var s = new ShowSession(Deck(3), new ManualPlaybackClock(), 2);
                Check("翻页键 " + key + " 后退", s.HandleKey(key) && s.Index == 1);
            }
            Check("翻页键表两端同源（同一张键表、无平台分支）",
                WindowRules.IsNextKey("ArrowRight") && WindowRules.IsNextKey("Enter")
                && WindowRules.IsPreviousKey("ArrowLeft") && WindowRules.IsExitKey("Escape"));

            var keys = new ShowSession(Deck(3), new ManualPlaybackClock());
            Check("End 跳末页", keys.HandleKey("End") && keys.Index == 2);
            var home = new ShowSession(Deck(3), new ManualPlaybackClock(), 2);
            Check("Home 跳首页", home.HandleKey("Home") && home.Index == 0);
            Check("Esc 与 Q 都结束放映", keys.HandleKey("Escape") && keys.State == ShowState.Ended);
            var quit = new ShowSession(Deck(3), new ManualPlaybackClock());
            Check("Q 结束放映", quit.HandleKey("q") && quit.State == ShowState.Ended);

            var black = new ShowSession(Deck(2), new ManualPlaybackClock());
            Check("B 键黑屏、W 键白屏，二者互斥", Toggle(black, "b") && black.Blackout
                && Toggle(black, "w") && black.Whiteout && !black.Blackout
                && Toggle(black, "b") && black.Blackout && !black.Whiteout);
            black.ToggleBlackout();
            Check("macOS 句点/逗号也能黑屏白屏（两端都接受）",
                Toggle(black, ".") && black.Blackout && Toggle(black, ",") && black.Whiteout);

            var notes = new ShowSession(Deck(2), new ManualPlaybackClock());
            Check("S 键切换讲者视图显隐", notes.PresenterNotesVisible && Toggle(notes, "s") && !notes.PresenterNotesVisible);

            var unknown = new ShowSession(Deck(2), new ManualPlaybackClock());
            Check("未登记的键交还上层（不吞键）", !unknown.HandleKey("F1") && !unknown.HandleKey(null));
        }

        private static bool Toggle(ShowSession s, string key) => s.HandleKey(key);

        /// <summary>暂停并确认状态（不在单行语句里直接调用 Pause 方法组）。</summary>
        private static bool PauseSession(ShowSession s)
        {
            s.Pause();
            return s.State == ShowState.Paused;
        }

        private static bool ResumeSession(ShowSession s)
        {
            s.Resume();
            return s.State == ShowState.Running;
        }

        private static bool StopSession(ShowSession s)
        {
            s.Stop();
            return s.State == ShowState.Ended;
        }

        private static bool MoveToEnd(ShowSession s)
        {
            s.Last();
            return s.Index == s.SlideCount - 1;
        }

        // ------------------------------------------------------------------ 切换动画

        private static void Transitions()
        {
            foreach (var kind in TransitionModel.Known)
            {
                var clock = new ManualPlaybackClock();
                var session = new ShowSession(DeckWithTransition(kind), clock);
                clock.Step(ShowSession.TransitionDurationMs);
                var move = session.Next();
                Check("切换 " + kind + "：翻页带出该效果", move.Transition == kind && session.IsTransitioning);

                var halfway = clock.NowMs + ShowSession.TransitionDurationMs / 2;
                clock.Step(ShowSession.TransitionDurationMs / 2);
                var frame = session.Frame;
                Check("切换 " + kind + "：中途画面进度在 0—1 之间", frame.IsTransitioning && frame.Progress > 0.4 && frame.Progress < 0.6,
                    "中间帧 " + frame.Progress.ToString("0.00", CultureInfo.InvariantCulture));

                clock.Step(ShowSession.TransitionDurationMs);
                var done = session.Pump();
                Check("切换 " + kind + "：到时后动画结束", done && !session.IsTransitioning);
                Check("切换 " + kind + "：结束后停在目标页", session.Index == 1 && session.Frame.Progress >= 1);
            }

            var fast = new ManualPlaybackClock();
            var s2 = new ShowSession(DeckWithTransition("fade"), fast);
            fast.Step(ShowSession.NavigationGuardMs);
            s2.Next();
            fast.Step(10);
            Check("切换中再次翻页会跳过动画（响应不等待动画）", s2.Next().Moved || s2.Pump());

            var curve = new[] { 0.0, 0.25, 0.6, 0.99, 1.0 }.Select(TransitionModel.Ease).ToList();
            Check("切换速度曲线单调不减且端点正确",
                curve.Zip(curve.Skip(1), (a, b) => b >= a - 1e-9).All(x => x) && Math.Abs(curve[0]) < 1e-9 && Math.Abs(curve[4] - 1) < 1e-9);

            var wipe = TransitionModel.Frame("wipe", 0.5);
            Check("擦除按速度曲线揭示当前页（遮罩比例随曲线推进）", Math.Abs(wipe.RevealFraction - TransitionModel.Ease(0.5)) < 1e-9
                && wipe.RevealFraction > 0.5);
            var split = TransitionModel.Frame("split", 0);
            Check("分割从中间向两侧展开", Math.Abs(split.RevealFraction - 0.5) < 1e-9);
            var push = TransitionModel.Frame("push", 0.5);
            Check("推入：当前页从下进入、上一页被顶出，两者位移互补",
                push.CurrentDy > 0 && push.CurrentDy < 1 && push.PreviousDy < 0 && push.PreviousDy > -1
                && Math.Abs(push.CurrentDy - push.PreviousDy - 1) < 0.02,
                "当前页位移 " + push.CurrentDy.ToString("0.00", CultureInfo.InvariantCulture)
                + "，上一页位移 " + push.PreviousDy.ToString("0.00", CultureInfo.InvariantCulture));
            var fade = TransitionModel.Frame("fade", 0.5);
            Check("淡出：只改当前页不透明度", Math.Abs(fade.CurrentAlpha - TransitionModel.Ease(0.5)) < 1e-9 && fade.CurrentDy == 0);
        }

        // ------------------------------------------------------------------ 计时与暂停

        private static void Timing()
        {
            var clock = new ManualPlaybackClock(1_000_000);
            var deck = Deck(3);

            var running = new ShowSession(deck, clock);
            clock.Step(1500);
            Check("放映计时按经过时间累加（不受起始时刻量级影响）", running.ElapsedMs == 1500);
            running.Next();
            clock.Step(500);
            Check("每页停留时间独立计时", running.ElapsedMs == 2000 && running.TimeOnSlideMs == 500);

            var pauseClock = new ManualPlaybackClock(1_000_000);
            var paused = new ShowSession(deck, pauseClock);
            pauseClock.Step(1500);
            paused.Next();
            pauseClock.Step(500);
            Check("暂停把状态置为已暂停", PauseSession(paused));
            pauseClock.Step(3000);
            Check("暂停期间不计时", paused.ElapsedMs == 2000 && paused.TimeOnSlideMs == 500);
            var resumed = ResumeSession(paused);
            pauseClock.Step(200);
            Check("恢复后继续计时", resumed && paused.ElapsedMs == 2200 && paused.TimeOnSlideMs == 700);

            var frozenSession = new ShowSession(deck, new ManualPlaybackClock());
            var frozenClock = new ManualPlaybackClock(1_000_000);
            frozenSession = new ShowSession(deck, frozenClock);
            frozenClock.Step(1500);
            frozenSession.Next();
            frozenClock.Step(500);
            var ended = StopSession(frozenSession);
            var frozen = frozenSession.ElapsedMs;
            frozenClock.Step(5000);
            Check("结束放映后计时冻结", ended && frozen == 2000 && frozenSession.ElapsedMs == frozen
                && frozenSession.State == ShowState.Ended,
                "frozen=" + frozen + " elapsed=" + frozenSession.ElapsedMs + " state=" + frozenSession.State);

            // 计时起点量级跨越 32 位：用“经过时间”实现时两端同一结论
            foreach (var start in new long[] { 0, 4_294_967_000, 9_000_000_000 })
            {
                var c = new ManualPlaybackClock(start);
                var s = new ShowSession(Deck(2), c);
                c.Step(1234);
                var auto = s.ElapsedMs;
                c.Step(766);
                Check("起始时刻 " + start + " 下计时一致", auto == 1234 && s.ElapsedMs == 2000);
            }

            var paged = new ShowSession(Deck(3), new ManualPlaybackClock());
            paged.SetAutoAdvance(1000);
            Check("自动换页进度按停留时间计算", Math.Abs(paged.AutoAdvanceProgress) < 1e-9);
        }

        // ------------------------------------------------------------------ 画面一致

        private static void Rendering()
        {
            var deck = Deck(3);
            var clock = new ManualPlaybackClock();
            var winHost = NewHost(PlaybackPlatform.Windows, SingleScreen());
            var macHost = NewHost(PlaybackPlatform.MacOS, SingleScreen());
            var winRunner = new ShowRunner(deck, winHost, clock);
            var macRunner = new ShowRunner(deck, macHost, clock);
            var winSession = winRunner.Start(0, SingleScreen());
            var macSession = macRunner.Start(0, SingleScreen());

            var area = new RectD(0, 0, 1280, 720);
            var winPlan = new ShowSurface(winSession, new Dictionary<string, byte[]>()).Render(area);
            var macPlan = new ShowSurface(macSession, new Dictionary<string, byte[]>()).Render(area);
            Check("两端首页画面绘制指令逐条一致", winPlan.Audience.Key().SequenceEqual(macPlan.Audience.Key()));
            Check("舞台区域按屏幕可用区域等比居中",
                Math.Abs(winPlan.Audience.Stage.W / winPlan.Audience.Stage.H - 16.0 / 9) < 0.01);

            clock.Step(ShowSession.NavigationGuardMs);
            winSession.Next();
            macSession.Next();
            clock.Step(ShowSession.TransitionDurationMs / 2);
            var winMid = new ShowSurface(winSession, new Dictionary<string, byte[]>()).Render(area);
            var macMid = new ShowSurface(macSession, new Dictionary<string, byte[]>()).Render(area);
            Check("两端切换中间帧逐条一致", winMid.Audience.Key().SequenceEqual(macMid.Audience.Key()));

            // 不同窗口尺寸下两端仍一致
            foreach (var size in new[] { new RectD(0, 0, 1920, 1080), new RectD(0, 0, 1024, 640), new RectD(0, 0, 2560, 1440) })
            {
                var a = new ShowSurface(winSession, new Dictionary<string, byte[]>()).Render(size);
                var b = new ShowSurface(macSession, new Dictionary<string, byte[]>()).Render(size);
                Check("窗口 " + size.W + "×" + size.H + " 下两端一致", a.Audience.Key().SequenceEqual(b.Audience.Key()));
            }

            var ops = winPlan.Audience.Ops;
            Check("放映画面含背景、内容与页码", ops.Count >= 8
                && ops.Any(o => o.Kind == ShowOpKind.Text && o.Text.EndsWith(" / 3", StringComparison.Ordinal))
                && ops.Any(o => o.Kind == ShowOpKind.Text && o.Text == "第一页标题"));

            var blackout = new ShowSession(Deck(2), new ManualPlaybackClock());
            blackout.ToggleBlackout();
            var dark = new ShowSurface(blackout, new Dictionary<string, byte[]>()).Render(area).Audience;
            Check("黑屏时最后一条命令以整屏纯黑盖住全部内容",
                dark.Ops.Last().Color == "#000000" && dark.Ops.Last().Rect.W >= 1280 && dark.Ops.Last().Rect.H >= 720);

            var plan = ShowRenderer.SlideOps(Deck(1).Slides[0], new ShowRenderer.StageTransform(12192000, 6858000, area));
            Check("颜色统一补齐 # 前缀（两端色值解析同口径）", plan.All(o => o.Color == null || o.Color.StartsWith("#", StringComparison.Ordinal)));

            // 未设字号的段落：放映字号与编辑画面同一张表（标题 44pt），并按舞台缩放换算成像素。
            // 此前这类段落按文字档位取固定的 14px，放映时标题只有编辑画面的一半不到。
            var stage = new ShowRenderer.StageTransform(12192000, 6858000, area);
            var titleOp = plan.First(o => o.Kind == ShowOpKind.Text && o.Text == "第一页标题");
            var expected = 44 * 12700 * stage.Scale;
            Check("放映时未设字号的标题按 44pt 随舞台缩放（与编辑画面一致）",
                Math.Abs(titleOp.FontPoints - expected) < 0.5, titleOp.FontPoints.ToString("0.0") + " vs " + expected.ToString("0.0"));
            Check("放映标题行高随字号（不再固定 20）", Math.Abs(titleOp.Rect.H - titleOp.FontPoints * 1.55) < 0.5, titleOp.Rect.H.ToString("0.0"));
            Check("标题占位符在放映里默认加粗", titleOp.Bold);
            // 折行：注入“每 4 个字折一行”的换行计算后，这一段占 2 行高。
            var wrapped = ShowRenderer.SlideOps(Deck(1).Slides[0], stage, (t, px, b, w) => (t.Length + 3) / 4)
                .First(o => o.Kind == ShowOpKind.Text && o.Text == "第一页标题");
            Check("放映文字按折行数占高度", Math.Abs(wrapped.Rect.H - 2 * titleOp.Rect.H) < 0.01, wrapped.Rect.H.ToString("0.0") + " vs " + (2 * titleOp.Rect.H).ToString("0.0"));
            // 正文占位符的一级要点：字号按级别默认 28pt，字重常规（此前按“级别 1 即标题”被画成粗体）。
            var session = new SlideEditorSession(new PptxPresentationStore());
            session.AddSlide(null, SlideLayoutKind.TitleAndContent);
            var body = session.Deck.Slides[0].Objects.First(o => o.Placeholder == PlaceholderCapability.Body);
            session.SetText(new TextEditRequest { SlideId = session.Deck.Slides[0].Id, ObjectId = body.Id, Paragraphs = new[] { new TextParagraph("正文要点", 1, false) } });
            var bodyOps = ShowRenderer.SlideOps(DeckPresenter.Project(session.Deck).Slides[0], stage);
            var bodyOp = bodyOps.First(o => o.Kind == ShowOpKind.Text && o.Text == "正文要点");
            // 放映页的默认字重取自文字角色：角色为标题即粗体。所以“不加粗”要连角色一起看。
            Check("正文占位符的一级段落放映时不加粗、按 28pt",
                !bodyOp.Bold && bodyOp.TextStyle != TextRole.Title && Math.Abs(bodyOp.FontPoints - 28 * 12700 * stage.Scale) < 0.5,
                bodyOp.Bold + "/" + bodyOp.TextStyle + "/" + bodyOp.FontPoints.ToString("0.0"));
            var moved = titleOp.With(1, 10, 20);
            Check("过渡变换保留加粗、字号与对齐",
                moved.Bold == titleOp.Bold && moved.FontPoints == titleOp.FontPoints && moved.Alignment == titleOp.Alignment
                && moved.Rect.X == titleOp.Rect.X + 10 && moved.Rect.Y == titleOp.Rect.Y + 20,
                moved.Bold + "/" + moved.FontPoints + "/" + moved.Alignment);

            Check("幻灯片外区域为纯黑（不跟随系统主题）", TransitionComposer.Backdrop == "#000000");
        }

        // ------------------------------------------------------------------ 讲者视图

        private static void Presenter()
        {
            var deck = Deck(3);
            var panel = new PresenterPanel(0, 1, 3, "fade", 65_000, 15_000, false);
            Check("讲者视图页码与计时口径", panel.PageLabel == "1 / 3" && panel.ElapsedLabel == "01:05" && panel.TransitionLabel == "淡出");

            var screenA = WindowRules.ResolvePresenterDisplays(PlaybackPlatform.Windows, DualScreen());
            var screenB = WindowRules.ResolvePresenterDisplays(PlaybackPlatform.MacOS, DualScreen());
            var a = PresenterLayout.Compose(screenA.Presenter, 0, 1, 3, 65_000, 15_000, "淡出", false, "讲解人");
            var b = PresenterLayout.Compose(screenB.Presenter, 0, 1, 3, 65_000, 15_000, "淡出", false, "讲解人");
            Check("两端讲者屏绘制指令逐条一致", a.Key().SequenceEqual(b.Key()));
            Check("讲者屏含当前页、下一页与计时",
                a.Ops.Any(o => o.Asset == "slide:0") && a.Ops.Any(o => o.Asset == "slide:1")
                && a.Ops.Any(o => o.Text == "01:05") && a.Ops.Any(o => o.Text == "讲解人"));

            // 演讲者备注：讲者屏显示每页真实备注文本，无备注页给出明确提示，两端逐条一致。
            var withNotesA = PresenterLayout.Compose(screenA.Presenter, 0, 1, 3, 65_000, 15_000, "淡出", false, "讲解人", "开场：先讲目标\n再讲范围");
            var withNotesB = PresenterLayout.Compose(screenB.Presenter, 0, 1, 3, 65_000, 15_000, "淡出", false, "讲解人", "开场：先讲目标\n再讲范围");
            Check("两端讲者屏在含备注时仍逐条一致", withNotesA.Key().SequenceEqual(withNotesB.Key()));
            Check("讲者屏显示本页备注原文", withNotesA.Ops.Any(o => o.Text == "开场：先讲目标") && withNotesA.Ops.Any(o => o.Text == "再讲范围"));
            var noNotes = PresenterLayout.Compose(screenA.Presenter, 0, 1, 3, 0, 0, "无", false, null, string.Empty);
            Check("无备注页给出明确提示而非固定文案", noNotes.Ops.Any(o => o.Text == "本页没有备注"));

            var longNotes = new string('备', 200);
            var wrapped = PresenterLayout.PresenterNoteLines(new RectD(0, 0, 600, 66), longNotes, 3);
            Check("长备注按宽度折行且不超过区域行数", wrapped.Count == 3 && wrapped.All(l => l.Text.Length <= PresenterLayout.NoteCharsPerLine)
                && wrapped[0].Rect.Y < 0 + 1 && wrapped[1].Rect.Y == PresenterLayout.NoteLineHeight);

            var last = PresenterLayout.Compose(screenA.Presenter, 2, -1, 3, 0, 0, "无", true, null);
            Check("末页讲者屏显示放映结束与暂停态", last.Ops.Any(o => o.Text == "放映结束") && last.Ops.Any(o => o.Text != null && o.Text.Contains("已暂停")));

            var session = new ShowSession(deck, new ManualPlaybackClock());
            var surface = new ShowSurface(session, new Dictionary<string, byte[]>());
            var dual = surface.Render(new RectD(0, 0, 1920, 1040), new RectD(0, 0, 1440, 860), true);
            Check("双屏时观众画面不再叠讲者视图", dual.Audience.Ops.All(o => o.Text != "讲者视图") && dual.Presenter != null);
            var single = surface.Render(new RectD(0, 0, 1440, 860));
            Check("单屏时讲者视图叠在画面内（含下一页提示）", single.Presenter == null
                && single.Audience.Ops.Any(o => o.Text == "讲者视图") && single.Audience.Ops.Any(o => o.Text != null && o.Text.StartsWith("下一页", StringComparison.Ordinal)));

            var runner = new ShowRunner(deck, NewHost(PlaybackPlatform.Windows, DualScreen()), new ManualPlaybackClock());
            runner.Start(0, DualScreen());
            var dualPlan = new ShowSurface(runner.Session, new Dictionary<string, byte[]>())
                .Render(runner.Plan.StageArea, runner.Plan.Displays.Presenter.WorkArea, true);
            var frames = PresenterLayout.Windows(dualPlan, runner.Plan);
            Check("双屏组装出观众与讲者两个窗口", frames.Count == 2 && frames[0].WindowId == "audience" && frames[1].WindowId == "presenter");
            Check("讲者窗口仍在讲者屏（切换后不漂移）", frames[1].ScreenId == "builtin");
        }

        // ------------------------------------------------------------------ 应用装配

        private static void AppAndContract()
        {
            var clock = new ManualPlaybackClock();
            var session = new ShowSession(Deck(2), clock);
            clock.Step(ShowSession.NavigationGuardMs);
            session.Next();
            Check("显示切换进度与翻页保持一致", session.Frame.Index == 1);

            Check("放映视图为空时拒绝开始放映", Throws<ArgumentNullException>(() => new ShowSession(null, clock)));
            Check("空文稿拒绝开始放映",
                Throws<ArgumentException>(() => new ShowSession(Deck(0), clock)));
            Check("放映起点越界被拒绝",
                Throws<ArgumentOutOfRangeException>(() => new ShowSession(Deck(2), clock, 5)));

            var session2 = new ShowSession(Deck(2), clock);
            session2.Stop();
            Check("结束后不再翻页但保留页码", session2.State == ShowState.Ended && !session2.Next().Moved);

            var runner = new ShowRunner(Deck(2), NewHost(PlaybackPlatform.Windows, SingleScreen()), clock);
            runner.Start(0, SingleScreen());
            Check("重复开始放映被拒绝", Throws<InvalidOperationException>(() => runner.Start(0, SingleScreen())));

            // 未接入本机窗口时：全屏不假装成功，并给出可读原因；接入后全屏走真实系统调用。
            var unbound = new ShowRunner(Deck(2), new WindowsHostWindow(new FixedScreenProvider(SingleScreen().ToArray())), new ManualPlaybackClock());
            unbound.Start(0, SingleScreen());
            Check("未接入窗口时全屏不谎报成功",
                !unbound.Plan.FullScreenActive && !string.IsNullOrEmpty(unbound.Plan.FullScreenFailure)
                && unbound.Plan.FullScreenFailure.Contains("外壳"));

            var bound = new WindowsHostWindow(new FixedScreenProvider(SingleScreen().ToArray()));
            bound.Bind(new ScriptedSurface(true));
            var boundRunner = new ShowRunner(Deck(2), bound, new ManualPlaybackClock());
            boundRunner.Start(0, SingleScreen());
            Check("接入窗口后全屏按系统调用结果生效",
                boundRunner.Plan.FullScreenActive && bound.IsFullScreen && boundRunner.Plan.FullScreenFailure == null
                && bound.HostErrors.Count == 0);

            var failing = new WindowsHostWindow(new FixedScreenProvider(SingleScreen().ToArray()));
            failing.Bind(new ScriptedSurface(false));
            var failingRunner = new ShowRunner(Deck(2), failing, new ManualPlaybackClock());
            failingRunner.Start(0, SingleScreen());
            Check("系统调用失败时记录原因且不置为全屏",
                !failingRunner.Plan.FullScreenActive && !failing.IsFullScreen && failing.HostErrors.Count >= 1);

            // 备注随文稿落盘并回读：讲者屏读到的就是文件里的备注。
            var notesFile = Path.Combine(_outDir, "notes-roundtrip.pptx");
            var session3 = new SlideEditorSession(new PptxPresentationStore());
            session3.AddSlide(null, SlideLayoutKind.TitleAndContent);
            session3.AddSlide(null, SlideLayoutKind.Blank);
            var first = session3.Deck.Slides[0];
            var setNotes = session3.SetNotes(first.Id, "开场：先讲目标\n再讲范围 & 约束");
            session3.Save(notesFile);
            var store = new PptxPresentationStore();
            var reloaded = DeckPresenter.Project(store.Load(notesFile, out _, out _, out _));
            Check("备注随文稿保存并回读一致",
                setNotes.Ok && reloaded.Slides[0].Notes == "开场：先讲目标\n再讲范围 & 约束" && reloaded.Slides[1].Notes.Length == 0);
            var notesSession = new ShowSession(reloaded, clock);
            var notesFrame = new ShowSurface(notesSession, new Dictionary<string, byte[]>())
                .Render(new RectD(0, 0, 1920, 1040), new RectD(0, 0, 1440, 860), true);
            Check("双屏讲者屏显示文件中的备注", notesFrame.Presenter.Ops.Any(o => o.Text == "开场：先讲目标"));
            Check("打开没有备注页的旧文稿不报错", reloaded.Slides.Count == 2);

            var empty = new RecordingHostWindow(PlaybackPlatform.MacOS);
            TryInvalid(() => new ShowRunner(Deck(2), empty, clock).Start(0, new List<ScreenInfo>()), "空屏幕表被拒绝");
        }

        /// <summary>可控的系统调用：用于核对“成功才置全屏、失败必留原因”，不依赖真实桌面。</summary>
        private sealed class ScriptedSurface : INativeSurface
        {
            private readonly bool _ok;
            public ScriptedSurface(bool ok) => _ok = ok;
            public PlaybackPlatform Platform => PlaybackPlatform.Windows;
            public FullScreenKind FullScreenKind => FullScreenKind.FramelessWindow;
            public bool SetFullScreen(bool fullScreen, RectD screen, out string error)
            {
                error = _ok ? null : "系统拒绝切换全屏";
                return _ok;
            }
            public bool TryGetIdle(out long milliseconds) { milliseconds = 0; return _ok; }
            public bool PlayCue(string cue, out string error) { error = _ok ? null : "无可用音频设备"; return _ok; }
        }

        private static bool Throws<T>(Action a) where T : Exception
        {
            try { a(); return false; }
            catch (T) { return true; }
            catch { return false; }
        }

        private static void TryInvalid(Action a, string name)
        {
            try
            {
                a();
                Check(name, false);
            }
            catch (ArgumentException)
            {
                Check(name, true);
            }
        }

        // ------------------------------------------------------------------ 素材

        private static RecordingHostWindow NewHost(PlaybackPlatform platform, IReadOnlyList<ScreenInfo> screens)
        {
            var host = new RecordingHostWindow(platform);
            host.RaiseScreensChanged(screens);
            return host;
        }

        private static PresentedDeck Deck(int slides)
        {
            var file = Path.Combine(_outDir, "deck-" + slides + ".pptx");
            var deck = BuildDeck(slides, null);
            if (slides > 0) new PptxPresentationStore().Save(deck, file);
            return DeckPresenter.Project(deck);
        }

        private static PresentedDeck DeckWithTransition(string kind)
        {
            return DeckPresenter.Project(BuildDeck(3, kind));
        }

        /// <summary>用编辑模块的公共接口造稿：每页一个标题占位符 + 一个紫色矩形（不碰内部构造函数）。</summary>
        private static SlideDeck BuildDeck(int slides, string transition)
        {
            var session = new SlideEditorSession(new PptxPresentationStore());
            for (var i = 0; i < slides; i++)
            {
                var added = session.AddSlide(null, SlideLayoutKind.TitleAndContent);
                if (!added.Ok) throw new InvalidOperationException("造稿失败：" + added.Message);
                var slide = session.Deck.Slides[session.Deck.Slides.Count - 1];
                var title = slide.Objects.Find(o => o.Placeholder == PlaceholderCapability.Title);
                if (title != null)
                {
                    var text = session.SetText(new TextEditRequest
                    {
                        SlideId = slide.Id,
                        ObjectId = title.Id,
                        Paragraphs = new[] { new TextParagraph(i == 0 ? "第一页标题" : "第 " + (i + 1) + " 页标题", 1, false) },
                    });
                    if (!text.Ok) throw new InvalidOperationException("写入标题失败：" + text.Message);
                }
                var rect = session.InsertObject(slide.Id, SlideObjectKind.Shape, ShapeGeometry.Rectangle,
                    new SlideRect(914400, 2000000, 3000000, 1200000));
                if (!rect.Ok) throw new InvalidOperationException("插入形状失败：" + rect.Message);
                if (!string.IsNullOrEmpty(transition))
                {
                    var set = session.SetTransition(slide.Id, transition);
                    if (!set.Ok) throw new InvalidOperationException("设置切换失败：" + set.Message);
                }
            }
            session.Deck.Title = "放映自检";
            return session.Deck;
        }
    }
}