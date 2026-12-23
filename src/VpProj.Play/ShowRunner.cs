using System;
using System.Collections.Generic;
using VpProj.Edit.Interop;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Hosts;

namespace VpProj.Play
{
    /// <summary>本次放映的窗口配置：由放映模块算好交给宿主，宿主不再自行判断。</summary>
    public sealed class ShowWindowPlan
    {
        public ShowWindowPlan(bool fullScreen, string fullScreenScreenId, RectD stageArea, PresenterDisplays displays)
        {
            FullScreen = fullScreen;
            FullScreenScreenId = fullScreenScreenId;
            StageArea = stageArea;
            Displays = displays;
        }

        public bool FullScreen { get; }

        /// <summary>全屏所在屏幕标识（全屏时非空）。</summary>
        public string FullScreenScreenId { get; }

        /// <summary>观众画面的舞台区域（设备无关像素）。</summary>
        public RectD StageArea { get; }

        public PresenterDisplays Displays { get; }

        /// <summary>是否启用独立的讲者屏（双屏）。</summary>
        public bool SeparatePresenterScreen => Displays != null && Displays.TwoScreen;

        /// <summary>
        /// 全屏是否真正生效（以宿主的系统调用结果为准）。为 false 时放映画在窗口内并显示标题栏，
        /// 用户可据此判断当前不是全屏放映，而不是看到一个“以为已全屏”的画面。
        /// </summary>
        public bool FullScreenActive { get; internal set; }

        /// <summary>全屏未生效时的面向用户原因（全屏生效时为空）。</summary>
        public string FullScreenFailure { get; internal set; }

        public override string ToString() =>
            (FullScreen ? "全屏 " + FullScreenScreenId : "窗口模式") + " 舞台 " + StageArea + (SeparatePresenterScreen ? " 双屏" : " 单屏");
    }

    /// <summary>
    /// 放映调度：把放映引擎、宿主窗口、屏幕表接到一起。
    /// 启动顺序在两端固定为“先算窗口方案 → 再进入全屏 → 最后开始计时”，因此开始画面与计时零点不随平台漂移。
    /// </summary>
    public sealed class ShowRunner
    {
        private readonly PresentedDeck _deck;
        private readonly IHostWindow _host;
        private readonly IPlaybackClock _clock;
        private ShowSession _session;
        private ShowWindowPlan _plan;

        public ShowRunner(PresentedDeck deck, IHostWindow host, IPlaybackClock clock = null)
        {
            _deck = deck ?? throw new ArgumentNullException(nameof(deck));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _clock = clock ?? SystemPlaybackClock.Instance;
            Screens = new List<ScreenInfo>();
        }

        public ShowSession Session => _session;

        public ShowWindowPlan Plan => _plan;

        /// <summary>放映所在平台（供窗口装配时选择呈现实现；放映画面与翻页规则不据此变化）。</summary>
        public PlaybackPlatform Platform => _host.Platform;

        /// <summary>本机是否处于全屏（供窗口呈现层决定是否绘制标题栏）。</summary>
        public bool IsFullScreen => _host.IsFullScreen;

        /// <summary>启动时快照的屏幕表；“屏幕变化”与“启动配置”比对用同一份快照。</summary>
        public IReadOnlyList<ScreenInfo> Screens { get; private set; }

        public bool Running => _session != null && _session.State != ShowState.Idle;

        /// <summary>开始放映：先规划窗口，再进入全屏，最后创建放映会话（计时从此刻起算）。</summary>
        public ShowSession Start(int startIndex, IReadOnlyList<ScreenInfo> screens)
        {
            if (_session != null && _session.State != ShowState.Idle) throw new InvalidOperationException("已在放映中，须先退出再开始");
            return StartWith(new ShowSession(_deck, _clock, startIndex), screens);
        }

        /// <summary>
        /// 以调用方给定的会话开始放映：调度器沿用这一个实例推进，
        /// 界面层持有的会话与调度器推进的会话是同一个对象，不会出现两套各自推进的状态。
        /// </summary>
        public ShowSession StartWith(ShowSession session, IReadOnlyList<ScreenInfo> screens)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (_session != null && _session.State != ShowState.Idle) throw new InvalidOperationException("已在放映中，须先退出再开始");
            if (screens == null || screens.Count == 0) throw new ArgumentException("没有可用屏幕", nameof(screens));
            Screens = Copy(screens);
            var platform = _host.Platform;
            var displays = WindowRules.ResolvePresenterDisplays(platform, Screens);
            // 单屏与双屏都进入全屏：观众画面占据整块屏幕，讲者视图在双屏时移到讲者屏。
            var target = displays.Audience ?? displays.Presenter;
            _plan = new ShowWindowPlan(true, target.Id, target.WorkArea, displays);
            _host.SetFullScreen(true, target.Id);
            _plan.FullScreenActive = _host.IsFullScreen;
            if (!_plan.FullScreenActive)
                _plan.FullScreenFailure = "宿主窗口未能进入全屏：应用外壳尚未把窗口句柄交给放映模块，放映画在当前窗口内";
            _session = session;
            _host.Notify(displays.Reason);
            _host.PlayCue("presenter-start");
            return _session;
        }

        /// <summary>退出放映：先停会话，再恢复窗口模式（顺序反转，避免窗口模式切换期间仍画放映帧）。</summary>
        public void Stop()
        {
            if (_session == null) return;
            _session.Stop();
            _host.SetFullScreen(false, null);
            _host.PlayCue("presenter-end");
        }

        /// <summary>每帧推进：切换动画、自动换页。返回画面是否需要重绘。</summary>
        public bool Tick()
        {
            if (_session == null || _session.State != ShowState.Running) return false;
            var before = _session.Frame;
            var changed = _session.Pump();
            if (changed) return true;
            var after = _session.Frame;
            return !before.Equals(after);
        }

        /// <summary>
        /// 屏幕配置变化（投屏插拔、分辨率变化）。逐字段比对启动配置：
        /// 观众屏被拔掉时切换到单屏放映（讲者视图回到画面内），画面位置按新屏幕重算；其它变化只重估窗口方案。
        /// </summary>
        public ShowWindowPlan HandleScreensChanged(IReadOnlyList<ScreenInfo> screens)
        {
            if (screens == null || screens.Count == 0) throw new ArgumentException("没有可用屏幕", nameof(screens));
            if (_session == null) return null;
            // 先换屏幕表再进全屏：进入全屏时宿主按屏幕标识查表，用旧表会报“屏幕未找到”。
            Screens = Copy(screens);
            var platform = _host.Platform;
            var displays = WindowRules.ResolvePresenterDisplays(platform, screens);
            var target = displays.Audience ?? displays.Presenter;
            _plan = new ShowWindowPlan(true, target.Id, target.WorkArea, displays);
            _host.SetFullScreen(true, target.Id);
            _plan.FullScreenActive = _host.IsFullScreen;
            if (!_plan.FullScreenActive)
                _plan.FullScreenFailure = "宿主窗口未能进入全屏：应用外壳尚未把窗口句柄交给放映模块，放映画在当前窗口内";
            _host.Notify(displays.Reason);
            return _plan;
        }

        private static IReadOnlyList<ScreenInfo> Copy(IReadOnlyList<ScreenInfo> screens)
        {
            var list = new List<ScreenInfo>(screens.Count);
            foreach (var s in screens) list.Add(s);
            return list;
        }
    }
}