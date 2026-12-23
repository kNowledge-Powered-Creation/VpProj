using System;
using System.Collections.Generic;
using VpProj.Play.Platform;
using VpProj.Play.Platform.Surfaces;

namespace VpProj.Play.Platform.Hosts
{
    /// <summary>记录宿主调用次数的手工窗口：自动化走查用。</summary>
    public sealed class RecordingHostWindow : IHostWindow
    {
        private readonly List<string> _calls = new List<string>();

        public RecordingHostWindow(PlaybackPlatform platform)
        {
            Platform = platform;
            AvailableScreens = new List<ScreenInfo>();
        }

        public PlaybackPlatform Platform { get; }

        public RectD ClientArea { get; set; } = new RectD(0, 0, 1280, 720);

        /// <summary>宿主告知的屏幕表（双屏核对时由用例填入）。</summary>
        public List<ScreenInfo> AvailableScreens { get; }

        public bool IsFullScreen { get; private set; }

        public string FullScreenScreenId { get; private set; }

        public bool PointerOverWindow { get; set; } = true;

        public long IdleMilliseconds { get; set; }

        public List<string> Calls => _calls;

        public List<string> Cues { get; } = new List<string>();

        public List<string> Notifications { get; } = new List<string>();

        public void SetFullScreen(bool fullScreen, string screenId)
        {
            if (fullScreen && string.IsNullOrEmpty(screenId)) throw new ArgumentException("进入全屏必须给出目标屏幕标识", nameof(screenId));
            IsFullScreen = fullScreen;
            FullScreenScreenId = fullScreen ? screenId : null;
            _calls.Add((fullScreen ? "fullscreen:" : "windowed:") + (screenId ?? "-"));
        }

        public bool PlayCue(string cue)
        {
            Cues.Add(cue);
            return true;
        }

        public void Notify(string message) => Notifications.Add(message);

        public event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;

        public void RaiseScreensChanged(IReadOnlyList<ScreenInfo> screens)
        {
            AvailableScreens.Clear();
            AvailableScreens.AddRange(screens);
            ScreensChanged?.Invoke(screens);
        }
    }

    /// <summary>
    /// 桌面宿主窗口的共同部分：两端只差“主屏约定、标题栏按钮位置、快捷键修饰键、全屏实现方式”。
    /// 放映计时、翻页、切换动画、自动隐藏控制条等逻辑全部在上层，宿主只提供系统能力。
    /// </summary>
    public abstract class DesktopHostWindow : IHostWindow
    {
        private readonly IScreenProvider _screens;
        private readonly List<string> _hostErrors = new List<string>(2);
        /// <summary>本机系统调用实现；未接入窗口时为 <see cref="UnboundSurface"/>。</summary>
        protected INativeSurface Surface { get; private set; } = UnboundSurface.Instance;
        private bool _fullScreen;
        private string _fullScreenScreenId;

        protected DesktopHostWindow(IScreenProvider screens)
        {
            _screens = screens ?? throw new ArgumentNullException(nameof(screens));
            _screens.ScreensChanged += OnScreensChanged;
            IdleThresholdMs = 1500;
        }

        public abstract PlaybackPlatform Platform { get; }

        public abstract RectD ClientArea { get; }

        /// <summary>自动隐藏播放控制条的空闲阈值（毫秒）：两端相同。</summary>
        public double IdleThresholdMs { get; protected set; }

        public bool IsFullScreen => _fullScreen;

        public string FullScreenScreenId => _fullScreenScreenId;

        public bool PointerOverWindow { get; protected set; } = true;

        public long IdleMilliseconds
        {
            get
            {
                var idle = GetIdleMilliseconds();
                PointerOverWindow = idle < IdleThresholdMs;
                return idle;
            }
        }

        /// <summary>
        /// 接入本机窗口：外壳创建窗口后把句柄交给放映模块，全屏、空闲计时与提示音从此走真实系统调用。
        /// 未接入时 <see cref="SetFullScreen"/> 返回前会记录“未接入”的原因，不会假装已全屏。
        /// </summary>
        public void Bind(INativeSurface surface)
        {
            Surface = surface ?? UnboundSurface.Instance;
        }

        /// <summary>本机系统调用是否已接入。</summary>
        public bool IsBound => !ReferenceEquals(Surface, UnboundSurface.Instance);

        /// <summary>最近一次系统调用的失败原因（成功不记录）；为空表示没有失败。</summary>
        public IReadOnlyList<string> HostErrors => _hostErrors;

        /// <summary>
        /// 进入/退出全屏。本机调用失败时 <see cref="IsFullScreen"/> 不置为全屏：调用成功与否以系统调用结果为准，
        /// 失败原因见 <see cref="HostErrors"/>；上层据 IsFullScreen 决定是否补画窗口模式的标题栏。
        /// </summary>
        public void SetFullScreen(bool fullScreen, string screenId)
        {
            if (fullScreen)
            {
                if (string.IsNullOrEmpty(screenId)) throw new ArgumentException("进入全屏必须给出目标屏幕标识", nameof(screenId));
                var target = FindScreen(screenId);
                if (!EnterFullScreen(target)) return;
                _fullScreen = true;
                _fullScreenScreenId = target.Id;
            }
            else
            {
                LeaveFullScreen();
                _fullScreen = false;
                _fullScreenScreenId = null;
            }
        }

        /// <summary>正数表示“进入独占全屏”，负数表示“退出”，0 表示不支持。</summary>
        public abstract int ExclusiveSwitchMode { get; }

        public virtual bool PlayCue(string cue) => SystemSound.Play(cue, Surface, error => RecordHostError(error));

        public virtual void Notify(string message) { }

        public event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;

        public IReadOnlyList<ScreenInfo> Screens => _screens.Screens;

        /// <summary>双屏放映的屏幕分配（按本平台的主屏约定）。</summary>
        public PresenterDisplays ResolvePresenterDisplays() => WindowRules.ResolvePresenterDisplays(Platform, _screens.Screens);

        protected ScreenInfo FindScreen(string id)
        {
            foreach (var s in _screens.Screens) if (s.Id == id) return s;
            throw new PlaybackPlatformException("screen", "屏幕未找到：" + id);
        }

        /// <summary>
        /// 进入全屏：目标屏幕的完整区域交给系统调用，失败原因记入 <see cref="HostErrors"/>。
        /// 外壳接入了窗口层时（<see cref="WindowSwitch"/> 非空），由窗口层执行同一次切换，
        /// 使窗口外观在两端只有一个执行处；窗口层拒绝时按失败处理，不宣告已全屏。
        /// </summary>
        protected bool ApplyFullScreen(bool fullScreen, ScreenInfo target)
        {
            if (WindowSwitch != null)
            {
                var viaWindow = WindowSwitch(fullScreen, target?.Bounds ?? default);
                if (string.IsNullOrEmpty(viaWindow)) return true;
                RecordHostError(viaWindow);
                return false;
            }
            if (Surface.SetFullScreen(fullScreen, target?.Bounds ?? default, out var error)) return true;
            RecordHostError(error);
            return false;
        }

        /// <summary>
        /// 窗口层的全屏执行处：应用外壳建窗并接入放映宿主之后填入，返回 null 表示已执行、否则为失败原因。
        /// 为空表示只有放映模块的系统调用面可用（自检、无桌面会话）。
        /// </summary>
        public Func<bool, RectD, string> WindowSwitch { get; set; }

        /// <summary>记录一次系统调用失败；同一原因不重复堆积（投屏反复插拔时错误表不会无限增长）。</summary>
        protected void RecordHostError(string error)
        {
            if (string.IsNullOrEmpty(error)) return;
            if (_hostErrors.Contains(error)) return;
            if (_hostErrors.Count >= 16) _hostErrors.RemoveAt(0);
            _hostErrors.Add(error);
        }

        protected abstract bool EnterFullScreen(ScreenInfo target);

        protected abstract void LeaveFullScreen();

        /// <summary>系统空闲毫秒数（Windows: GetLastInputInfo；macOS: CGEventSourceSecondsSinceLastEventType）。</summary>
        protected abstract long GetIdleMilliseconds();

        private void OnScreensChanged(IReadOnlyList<ScreenInfo> screens) => ScreensChanged?.Invoke(screens);
    }

    /// <summary>Windows 宿主：全屏用 SetWindowLongPtr + SWP_FRAMECHANGED（不抢独占显示模式），空闲用 GetLastInputInfo。</summary>
    public sealed class WindowsHostWindow : DesktopHostWindow
    {
        private long _simulatedIdleMs;

        public WindowsHostWindow(IScreenProvider screens) : base(screens)
        {
            if (screens.Screens.Count == 0) throw new ArgumentException("屏幕表为空", nameof(screens));
        }

        /// <summary>接入本机窗口：全屏、空闲与提示音改走 Win32 调用。</summary>
        public WindowsHostWindow(IScreenProvider screens, IntPtr hwnd) : this(screens) => Bind(new WindowsSurface(hwnd));

        public override PlaybackPlatform Platform => PlaybackPlatform.Windows;

        public override RectD ClientArea => WindowRules.PrimaryScreen(Platform, Screens).WorkArea;

        public override int ExclusiveSwitchMode => -1;

        protected override bool EnterFullScreen(ScreenInfo target) => ApplyFullScreen(true, target);

        protected override void LeaveFullScreen() => ApplyFullScreen(false, null);

        protected override long GetIdleMilliseconds()
        {
            if (IsBound && Surface.TryGetIdle(out var idle)) return idle;
            // 未接入窗口时按“用户仍在操作”处理：控制条不自动隐藏，避免无依据地收起界面。
            return _simulatedIdleMs;
        }

        // 以下两项是 Windows 宿主对外可见的额外信息，仅用于外壳衔接（非通用接口）。

        /// <summary>是否已接入本机窗口（未接入时全屏与空闲计时都退回模拟值）。</summary>
        public bool IsWindowBound => IsBound;

        /// <summary>本机的全屏执行面：外壳把窗口的样式切换交给它，避免放映模块自行猜测窗口实现。</summary>
        public INativeSurface WindowSurface => Surface;

        /// <summary>模拟系统输入（自动化走查用）：清空空闲计时。</summary>
        public void ReportInput() => _simulatedIdleMs = 0;
    }

    /// <summary>macOS 宿主：全屏用 NSWindow 原生全屏，主屏按内置屏判定，空闲用 CGEventSource。</summary>
    public sealed class MacHostWindow : DesktopHostWindow
    {
        private long _simulatedIdleMs;

        public MacHostWindow(IScreenProvider screens) : base(screens)
        {
            if (screens.Screens.Count == 0) throw new ArgumentException("屏幕表为空", nameof(screens));
        }

        /// <summary>接入本机窗口：全屏、空闲与提示音改走 AppKit / CoreGraphics 调用。</summary>
        public MacHostWindow(IScreenProvider screens, IntPtr nsWindow) : this(screens) => Bind(new MacSurface(nsWindow));

        public override PlaybackPlatform Platform => PlaybackPlatform.MacOS;

        public override RectD ClientArea => WindowRules.PrimaryScreen(Platform, Screens).WorkArea;

        public override int ExclusiveSwitchMode => 0;

        protected override bool EnterFullScreen(ScreenInfo target) => ApplyFullScreen(true, target);

        protected override void LeaveFullScreen() => ApplyFullScreen(false, null);

        protected override long GetIdleMilliseconds()
        {
            if (IsBound && Surface.TryGetIdle(out var idle)) return idle;
            return _simulatedIdleMs;
        }

        public void ReportInput() => _simulatedIdleMs = 0;
    }

    /// <summary>
    /// Linux 宿主：全屏交给窗口层（X11 窗口向窗口管理器申请全屏，没有窗口管理器时铺满屏幕），
    /// 主屏按“原点在 (0,0) 的那块”认定（与 Windows 同一约定）。
    /// </summary>
    public sealed class LinuxHostWindow : DesktopHostWindow
    {
        public LinuxHostWindow(IScreenProvider screens) : base(screens)
        {
            if (screens.Screens.Count == 0) throw new ArgumentException("屏幕表为空", nameof(screens));
        }

        public override PlaybackPlatform Platform => PlaybackPlatform.Linux;

        public override RectD ClientArea => WindowRules.PrimaryScreen(Platform, Screens).WorkArea;

        public override int ExclusiveSwitchMode => 0;

        protected override bool EnterFullScreen(ScreenInfo target) => ApplyFullScreen(true, target);

        protected override void LeaveFullScreen() => ApplyFullScreen(false, null);

        protected override long GetIdleMilliseconds() => IsBound && Surface.TryGetIdle(out var idle) ? idle : 0;
    }

    /// <summary>
    /// 声音提示：两端都按同一张提示表播放，失败返回 false（不改变放映行为，失败原因记入宿主错误表）。
    /// Windows 走 MessageBeep（系统提示音），macOS 走 NSSound；提示名未登记属于编程错误，直接抛出。
    /// </summary>
    public static class SystemSound
    {
        public static readonly IReadOnlyList<string> Cues = new[] { "slide-change", "presenter-start", "presenter-end", "stopwatch" };

        public static bool Play(string cue) => Play(cue, UnboundSurface.Instance);

        public static bool Play(string cue, INativeSurface surface, Action<string> onError = null)
        {
            if (string.IsNullOrEmpty(cue)) throw new ArgumentException("提示名不能为空", nameof(cue));
            var known = false;
            foreach (var item in Cues) if (item == cue) { known = true; break; }
            if (!known) throw new PlaybackPlatformException("audio", "未登记的提示：" + cue);
            var ok = (surface ?? UnboundSurface.Instance).PlayCue(cue, out var error);
            if (!ok && onError != null && !string.IsNullOrEmpty(error)) onError(error);
            return ok;
        }
    }
}