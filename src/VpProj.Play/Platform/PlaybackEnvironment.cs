using System;
using System.Collections.Generic;

namespace VpProj.Play.Platform
{
    /// <summary>宿主操作系统。与界面层的 <c>PlatformKind</c> 是同一组取值（数值一致），但分属两个程序集，互不引用。</summary>
    public enum PlaybackPlatform
    {
        Windows = 1,
        MacOS = 2,
        Other = 3,
        Linux = 4,
    }

    /// <summary>
    /// 演示者身份：决定屏幕编号沿用哪套系统约定（幻灯片放映用）。
    /// </summary>
    public enum ScreenRole
    {
        /// <summary>系统尚未告知（投影器未接入或无线投屏未连接）。</summary>
        Unknown = 0,
        /// <summary>本机内置屏（笔记本屏幕）。</summary>
        BuiltIn = 1,
        /// <summary>外接投影器 / 外接显示器（观众观看的那块屏）。</summary>
        Projector = 2,
    }

    /// <summary>宿主屏幕：以设备无关像素给出可用区域。</summary>
    public sealed class ScreenInfo : IEquatable<ScreenInfo>
    {
        public ScreenInfo(string id, RectD bounds, RectD workArea, ScreenRole role, string name = null)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("屏幕标识不能为空", nameof(id));
            Id = id;
            Bounds = bounds;
            WorkArea = workArea;
            Role = role;
            Name = name ?? id;
        }

        public string Id { get; }
        public RectD Bounds { get; }
        /// <summary>去掉系统任务栏/菜单栏/Dock 之后的可用区域。</summary>
        public RectD WorkArea { get; }
        public ScreenRole Role { get; }
        public string Name { get; }

        public bool Equals(ScreenInfo other) =>
            other != null && other.Id == Id && other.Bounds.Equals(Bounds) && other.WorkArea.Equals(WorkArea) && other.Role == Role;

        public override bool Equals(object obj) => Equals(obj as ScreenInfo);

        public override int GetHashCode() => Id.GetHashCode();

        public override string ToString() => Name + " " + Bounds + " 角色=" + Role;
    }

    /// <summary>设备无关像素下的矩形（左上原点，向下为正）。</summary>
    public readonly struct RectD : IEquatable<RectD>
    {
        public RectD(double x, double y, double w, double h)
        {
            if (w < 0 || h < 0) throw new ArgumentOutOfRangeException(nameof(w), "矩形的宽高不能为负");
            X = x;
            Y = y;
            W = w;
            H = h;
        }

        public double X { get; }
        public double Y { get; }
        public double W { get; }
        public double H { get; }
        public double Right => X + W;
        public double Bottom => Y + H;
        public double CenterX => X + W / 2;
        public double CenterY => Y + H / 2;
        public bool IsEmpty => W <= 0 || H <= 0;

        public bool Equals(RectD other) => X.Equals(other.X) && Y.Equals(other.Y) && W.Equals(other.W) && H.Equals(other.H);

        public override bool Equals(object obj) => obj is RectD other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, W, H);

        public override string ToString() => FormattableString.Invariant($"{X:0.##},{Y:0.##} {W:0.##}×{H:0.##}");
    }

    /// <summary>时间轴：毫秒单调递增。播放计时、切换动画、自动换页只认经过时间，不读系统绝对计时值。</summary>
    public interface IPlaybackClock
    {
        /// <summary>单调递增的毫秒数；两次调用只保证“后者不小于前者”。</summary>
        long NowMs { get; }
    }

    /// <summary>系统单调时钟。两端都用 <see cref="Environment.TickCount64"/>（自开机起的毫秒数），量程与精度一致。</summary>
    public sealed class SystemPlaybackClock : IPlaybackClock
    {
        public static SystemPlaybackClock Instance { get; } = new SystemPlaybackClock();

        public long NowMs => Environment.TickCount64;
    }

    /// <summary>手动时钟：自动化走查与一致性核对用，让“经过时间”完全可控。</summary>
    public sealed class ManualPlaybackClock : IPlaybackClock
    {
        private long _now;

        public ManualPlaybackClock(long startMs = 0) => _now = startMs;

        public long NowMs => _now;

        /// <summary>推进时间。方法名刻意不用 <c>Advance</c>：与事件订阅（Action/EventHandler）同名时会绑定成无参委托而静默丢参数。</summary>
        public void Step(long milliseconds)
        {
            if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds), "时间只能前进");
            _now += milliseconds;
        }
    }

    /// <summary>宿主显示器/CGDisplay/EnumDisplayMonitors 的抽象。放映模块只经此读取屏幕，不直接调系统接口。</summary>
    public interface IScreenProvider
    {
        /// <summary>全部屏幕，顺序稳定（第一块为系统主屏）。</summary>
        IReadOnlyList<ScreenInfo> Screens { get; }

        /// <summary>屏幕接入/移除/分辨率变化。参数为变化后的全量屏幕表。</summary>
        event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;
    }

    /// <summary>固定屏幕表：单屏演示、自动化走查与双屏核对用。</summary>
    public sealed class FixedScreenProvider : IScreenProvider
    {
        private IReadOnlyList<ScreenInfo> _screens;

        public FixedScreenProvider(params ScreenInfo[] screens)
        {
            if (screens == null || screens.Length == 0) throw new ArgumentException("至少需要一块屏幕", nameof(screens));
            _screens = screens;
        }

        public IReadOnlyList<ScreenInfo> Screens => _screens;

        public event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;

        /// <summary>模拟投屏接入或拔出。</summary>
        public void Set(IReadOnlyList<ScreenInfo> screens)
        {
            if (screens == null || screens.Count == 0) throw new ArgumentException("至少需要一块屏幕", nameof(screens));
            _screens = screens;
            ScreensChanged?.Invoke(screens);
        }
    }

    /// <summary>
    /// 宿主窗口/输入/音频的抽象。Windows 与 macOS 的实现分别提供，放映模块只经此驱动。
    /// 所有坐标均为设备无关像素。
    /// </summary>
    public interface IHostWindow
    {
        PlaybackPlatform Platform { get; }

        /// <summary>当前窗口所在屏幕的可用区域（窗口模式）。</summary>
        RectD ClientArea { get; }

        /// <summary>进入/退出全屏。目标屏幕为放映使用的观众屏。</summary>
        /// <param name="fullScreen">true 进入独占全屏，false 恢复窗口模式。</param>
        /// <param name="screenId">全屏所在的屏幕；null 表示当前屏幕。</param>
        void SetFullScreen(bool fullScreen, string screenId);

        bool IsFullScreen { get; }

        /// <summary>指针是否仍停留在某个窗口上（决定自动隐藏的播放控制条是否显示）。</summary>
        bool PointerOverWindow { get; }

        /// <summary>系统空闲毫秒数（屏保/锁屏前请勿播放）。</summary>
        long IdleMilliseconds { get; }

        /// <summary>播放声音提示。宿主未接入音频时返回 false，放映不据此改变画面。</summary>
        bool PlayCue(string cue);

        /// <summary>宿主提示（如“已切换到演示者视图”）。宿主可忽略。</summary>
        void Notify(string message);

        /// <summary>屏幕配置变化（投屏插拔、分辨率改变）。由宿主在系统事件里转发。</summary>
        event Action<IReadOnlyList<ScreenInfo>> ScreensChanged;
    }

    /// <summary>平台不支持某项能力时的统一异常：放映模块据此降级，而不是崩溃或换一套行为。</summary>
    public sealed class PlaybackPlatformException : Exception
    {
        public PlaybackPlatformException(string capability, string message) : base(message) => Capability = capability;

        public string Capability { get; }
    }
}