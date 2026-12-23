using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit.Interop;
using VpProj.Play.Platform;

namespace VpProj.Play
{
    /// <summary>放映状态。</summary>
    public enum ShowState
    {
        /// <summary>未在放映。</summary>
        Idle = 0,
        /// <summary>正在放映（含切换过程中）。</summary>
        Running = 1,
        /// <summary>已暂停（画面停留在当前页，计时停止）。</summary>
        Paused = 2,
        /// <summary>放映已结束（停在最后一页，等待退出）。</summary>
        Ended = 3,
    }

    /// <summary>一次翻页的结果：所有键、点击、自动换页都归一到这个结构。</summary>
    public readonly struct NavigationResult
    {
        private NavigationResult(bool moved, int from, int to, string cause, string transition)
        {
            Moved = moved;
            From = from;
            To = to;
            Cause = cause;
            Transition = transition;
        }

        public bool Moved { get; }
        public int From { get; }

        /// <summary>翻页后的页序号（未翻页时为原页）。</summary>
        public int To { get; }

        /// <summary>触发来源：键名、click、auto、goto、start、end。</summary>
        public string Cause { get; }

        /// <summary>本次翻页适用的切换效果（空表示直接切）。</summary>
        public string Transition { get; }

        public static NavigationResult Stay(int index, string cause) => new NavigationResult(false, index, index, cause, null);

        public static NavigationResult Move(int from, int to, string cause, string transition) =>
            new NavigationResult(true, from, to, cause, transition);

        public override string ToString() => (Moved ? "翻页" : "未翻页") + " " + (From + 1) + "→" + (To + 1) + " (" + Cause + ")";
    }

    /// <summary>当前画面：受切换效果影响的可见参数，渲染器只读这里。</summary>
    public readonly struct ShowFrame
    {
        public ShowFrame(int index, int previousIndex, string transition, double progress)
        {
            Index = index;
            PreviousIndex = previousIndex;
            Transition = transition;
            Progress = progress < 0 ? 0 : progress > 1 ? 1 : progress;
        }

        public int Index { get; }
        public int PreviousIndex { get; }

        /// <summary>正在播放的切换效果（空 = 静止画面）。</summary>
        public string Transition { get; }

        /// <summary>切换进度：0 = 上一页完全可见，1 = 当前页完全可见。</summary>
        public double Progress { get; }

        public bool IsTransitioning => !string.IsNullOrEmpty(Transition) && Progress < 1;

        public static ShowFrame Still(int index) => new ShowFrame(index, index, null, 1);
    }

    /// <summary>
    /// 放映引擎：全屏放映、翻页、切换动画、自动换页、计时与讲者视图状态。
    /// 只管“该显示第几页、切换到什么程度、计时多少”，不管怎么画（渲染由界面层完成，两端同一渲染器）。
    /// 所有按平台不同的判定都经 <see cref="WindowRules"/> 与宿主，本类不出现平台分支；计时只用经过时间。
    /// </summary>
    public sealed class ShowSession
    {
        /// <summary>切换动画总时长（毫秒）：两端同一数值，不读系统动画速度设置。</summary>
        public const long TransitionDurationMs = 320;

        /// <summary>两次翻页之间的最短间隔保护：防止触控板惯性滑动或按住方向键一次跳多页。</summary>
        public const long NavigationGuardMs = 40;

        /// <summary>放映最大页数（防止异常文稿把界面拖死）。</summary>
        public const int MaxSlides = 10000;

        private readonly PresentedDeck _deck;
        private readonly IPlaybackClock _clock;
        private readonly long _startedAtMs;

        private int _index;
        private int _previousIndex;
        private string _transitionKind;
        private long _transitionStartMs;
        private long _lastNavigationMs;
        private bool _navigated;
        private long _pauseStartedMs;
        private long _pausedTotalMs;
        private long _slideEnteredMs;
        private long _autoAdvanceMs;
        /// <summary>上一次生效翻页的方向：+1 前进、-1 后退、0 未翻页。</summary>
        private int _lastDirection;
        /// <summary>本帧累加进当前切换的已播放时长（系统窗口按帧推进时使用）。</summary>
        private long _transitionElapsedMs;
        /// <summary>结束放映的时刻（毫秒）：非空后所有计时读取都停在此时刻。</summary>
        private long? _frozenAtMs;

        /// <summary>
        /// 设置每页的自动换页时长（毫秒，0 或负数为“单击时”）。与“排练计时”一致：只按经过时间前进，
        /// 暂停期间不计时，两端同一判定。
        /// </summary>
        public void SetAutoAdvance(long milliseconds)
        {
            if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds), "自动换页时长不能为负");
            _autoAdvanceMs = milliseconds;
        }

        public ShowSession(PresentedDeck deck, IPlaybackClock clock, int startIndex = 0)
        {
            _deck = deck ?? throw new ArgumentNullException(nameof(deck));
            var problem = DeckPresenter.VerifyContract(deck);
            if (problem != null) throw new DeckContractMismatchException(problem);
            if (deck.Slides.Count == 0) throw new ArgumentException("文稿没有可放映的页", nameof(deck));
            if (deck.Slides.Count > MaxSlides) throw new ArgumentException("单次放映的页数超过上限 " + MaxSlides, nameof(deck));
            if (startIndex < 0 || startIndex >= deck.Slides.Count)
                throw new ArgumentOutOfRangeException(nameof(startIndex), "放映起点超出范围");

            _clock = clock ?? SystemPlaybackClock.Instance;
            _index = startIndex;
            _previousIndex = startIndex;
            _startedAtMs = _clock.NowMs;
            _slideEnteredMs = _startedAtMs;
            _lastNavigationMs = _startedAtMs;
            // 起点页不做入场切换（与 PowerPoint 从当前页开始放映一致）。
            _transitionKind = null;
            State = ShowState.Running;
        }

        public PresentedDeck Deck => _deck;

        public ShowState State { get; private set; }

        public int Index => _index;

        public int SlideCount => _deck.Slides.Count;

        /// <summary>是否在最后一页。</summary>
        public bool AtEnd => _index >= _deck.Slides.Count - 1;

        public bool AtStart => _index <= 0;

        /// <summary>当前时刻（相对放映开始，毫秒，扣除暂停时间）。结束后停在退出时刻，不再增长。</summary>
        public long ElapsedMs
        {
            get
            {
                var now = _frozenAtMs ?? _clock.NowMs;
                var pause = State == ShowState.Paused ? now - _pauseStartedMs : 0;
                return now - _startedAtMs - _pausedTotalMs - pause;
            }
        }

        /// <summary>当前页已停留时间（毫秒，扣除暂停时间）。结束后停在退出时刻，不再增长。</summary>
        public long TimeOnSlideMs
        {
            get
            {
                var now = _frozenAtMs ?? _clock.NowMs;
                var pause = State == ShowState.Paused ? now - _pauseStartedMs : 0;
                return now - _slideEnteredMs - pause;
            }
        }

        /// <summary>自动换页计时进度（0—1）；当前页未设置自动换页时为 0。</summary>
        public double AutoAdvanceProgress
        {
            get
            {
                var after = AutoAdvanceAfterMs;
                return after <= 0 ? 0 : Math.Min(1, (double)TimeOnSlideMs / after);
            }
        }

        /// <summary>当前页的自动换页时长（毫秒）；0 表示需手动翻页（默认，与 PowerPoint 的“单击时”一致）。</summary>
        public long AutoAdvanceAfterMs => _autoAdvanceMs;

        public string CurrentTransition => _deck.Slides[_index].Transition;

        /// <summary>当前画面（含切换进度）。</summary>
        public ShowFrame Frame
        {
            get
            {
                if (string.IsNullOrEmpty(_transitionKind)) return ShowFrame.Still(_index);
                return new ShowFrame(_index, _previousIndex, _transitionKind, TransitionProgress());
            }
        }

        /// <summary>每次推进后调用：切换动画走完后清除过渡状态。返回画面是否有变化。</summary>
        public bool Pump()
        {
            if (State != ShowState.Running || string.IsNullOrEmpty(_transitionKind)) return false;
            if (TransitionProgress() < 1) return true;
            _transitionKind = null;
            _transitionElapsedMs = 0;
            return true;
        }

        /// <summary>切换是否仍在进行。</summary>
        public bool IsTransitioning => !string.IsNullOrEmpty(_transitionKind) && TransitionProgress() < 1;

        /// <summary>立即结束切换动画（点击/再次翻页时跳过）。</summary>
        public void SkipTransition()
        {
            if (string.IsNullOrEmpty(_transitionKind)) return;
            _transitionKind = null;
            _transitionElapsedMs = 0;
        }

        /// <summary>
        /// 按帧推进切换动画：把“本帧经过的毫秒数”计入当前切换的已播放时长。
        /// 系统窗口每帧调用一次（传入帧间隔），自动化走查用固定步长调用。
        /// 切换走完时结束动画并返回 true；没有正在播放的切换时返回 false 且不改动状态。
        /// </summary>
        public bool AdvanceTransition(long milliseconds)
        {
            if (string.IsNullOrEmpty(_transitionKind)) return false;
            if (milliseconds > 0) _transitionElapsedMs += milliseconds;
            if (TransitionProgress() < 1) return false;
            _transitionKind = null;
            _transitionElapsedMs = 0;
            return true;
        }

        /// <summary>
        /// 切换进度（0—1）：系统时钟自切换起点以来经过的时间，加上窗口按帧推进的时间，除以切换总时长。
        /// 两种驱动共用同一个分母与同一张计时口径，因此换驱动方式不会改变动画快慢；没有切换时为 1。
        /// </summary>
        public double TransitionProgress()
        {
            if (string.IsNullOrEmpty(_transitionKind)) return 1;
            var clockElapsed = (_frozenAtMs ?? _clock.NowMs) - _transitionStartMs;
            var elapsed = clockElapsed + _transitionElapsedMs;
            var progress = (double)elapsed / TransitionDurationMs;
            return progress < 0 ? 0 : progress > 1 ? 1 : progress;
        }

        // ------------------------------------------------------------------ 翻页

        public NavigationResult Next() => AdvanceNext("key");

        public NavigationResult Next(string cause) => AdvanceNext(cause);

        private NavigationResult AdvanceNext(string cause)
        {
            if (State == ShowState.Idle || State == ShowState.Ended) return NavigationResult.Stay(_index, cause);
            if (State == ShowState.Paused) Resume();
            if (AtEnd)
            {
                if (!string.IsNullOrEmpty(_transitionKind)) SkipTransition();
                return NavigationResult.Stay(_index, cause);
            }
            return MoveTo(_index + 1, cause);
        }

        public NavigationResult Previous() => AdvancePrevious("key");

        public NavigationResult Previous(string cause) => AdvancePrevious(cause);

        private NavigationResult AdvancePrevious(string cause)
        {
            if (State == ShowState.Idle || State == ShowState.Ended) return NavigationResult.Stay(_index, cause);
            if (State == ShowState.Paused) Resume();
            if (AtStart)
            {
                // 首页再按上一页：不循环、不回绕（与 PowerPoint 一致），只重播本页入场切换。
                var kind = CurrentTransition;
                if (!string.IsNullOrEmpty(kind))
                {
                    _transitionKind = kind;
                    _transitionStartMs = _clock.NowMs;
                    _transitionElapsedMs = 0;
                }
                return NavigationResult.Stay(_index, cause);
            }
            return MoveTo(_index - 1, cause);
        }

        public NavigationResult GoTo(int index, string cause = "goto")
        {
            if (State == ShowState.Ended) return NavigationResult.Stay(_index, cause);
            if (index < 0 || index >= _deck.Slides.Count) return NavigationResult.Stay(_index, cause);
            if (index == _index) return NavigationResult.Stay(_index, cause);
            return MoveTo(index, cause);
        }

        public NavigationResult First(string cause = "Home") => MoveTo(0, cause);

        public NavigationResult Last(string cause = "End") => MoveTo(_deck.Slides.Count - 1, cause);

        private NavigationResult MoveTo(int target, string cause)
        {
            var now = _clock.NowMs;
            // 间隔保护只约束“同一方向”的连续翻页（触控板惯性滑动、按住方向键连发）；
            // 反向翻页是明确的新意图（按错马上按回），必须立即生效，否则会出现“按了没反应”。
            var sameDirection = _navigated && Math.Sign(target - _index) == _lastDirection;
            if (sameDirection && now - _lastNavigationMs < NavigationGuardMs)
                return NavigationResult.Stay(_index, cause);

            var from = _index;
            // 前进用目标页的切换效果，后退反向播放同一效果（与 PowerPoint 一致：效果挂在“进入的那一页”上）。
            var kind = _deck.Slides[target].Transition;
            _previousIndex = from;
            _index = target;
            // 只有真正生效的翻页才重置保护窗口：被拒绝的翻页不能顺带延长下一次翻页的等待。
            _lastNavigationMs = now;
            _lastDirection = Math.Sign(target - from);
            _navigated = true;
            _slideEnteredMs = now;
            _transitionElapsedMs = 0;
            if (string.IsNullOrEmpty(kind))
            {
                _transitionKind = null;
            }
            else
            {
                _transitionKind = kind;
                _transitionStartMs = now;
            }
            State = ShowState.Running;
            return NavigationResult.Move(from, target, cause, kind);
        }

        // ------------------------------------------------------------------ 键盘

        /// <summary>
        /// 处理一次按键。返回是否被放映消化（未消化时由上层继续分派给界面）。
        /// 键位判定统一走 <see cref="WindowRules"/>，两端同一张键表。
        /// </summary>
        public bool HandleKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (WindowRules.IsExitKey(key)) { Stop(); return true; }
            if (WindowRules.IsNextKey(key)) { Next(key); return true; }
            if (WindowRules.IsPreviousKey(key)) { Previous(key); return true; }
            if (WindowRules.IsBlackScreenKey(key)) { ToggleBlackout(); return true; }
            if (WindowRules.IsWhiteScreenKey(key)) { ToggleWhiteout(); return true; }
            switch (key)
            {
                case "Home": First(); return true;
                case "End": Last(); return true;
                case "F5": First("F5"); return true;
                case "s":
                case "S":
                    TogglePresenterNotes();
                    return true;
                case "Shift+P":
                case "Ctrl+P":
                case "⌘P":
                    TogglePause();
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 画面状态

        /// <summary>黑屏（放映时按 B 或句点）：画面全黑但放映继续，计时不断。</summary>
        public bool Blackout { get; private set; }

        public bool Whiteout { get; private set; }

        public void ToggleBlackout()
        {
            Blackout = !Blackout;
            if (Blackout) Whiteout = false;
        }

        public void ToggleWhiteout()
        {
            Whiteout = !Whiteout;
            if (Whiteout) Blackout = false;
        }

        /// <summary>讲者视图是否展开（单屏放映时叠在画面右侧）。</summary>
        public bool PresenterNotesVisible { get; private set; } = true;

        public void TogglePresenterNotes()
        {
            PresenterNotesVisible = !PresenterNotesVisible;
        }

        /// <summary>讲者视图要展示的内容。</summary>
        public PresenterPanel PresenterPanel
        {
            get
            {
                var next = _index + 1 < _deck.Slides.Count ? _index + 1 : -1;
                return new PresenterPanel(_index, next, SlideCount, CurrentTransition, ElapsedMs, TimeOnSlideMs, State == ShowState.Paused);
            }
        }

        // ------------------------------------------------------------------ 计时

        /// <summary>暂停放映（画面停在当前页，计时停止）。</summary>
        public void Pause()
        {
            if (State != ShowState.Running) return;
            State = ShowState.Paused;
            _pauseStartedMs = _clock.NowMs;
            if (!string.IsNullOrEmpty(_transitionKind)) SkipTransition();
        }

        public void Resume()
        {
            if (State != ShowState.Paused) return;
            var now = _clock.NowMs;
            _pausedTotalMs += now - _pauseStartedMs;
            _slideEnteredMs += now - _pauseStartedMs;
            State = ShowState.Running;
        }

        public void TogglePause()
        {
            if (State == ShowState.Paused) { Resume(); return; }
            Pause();
        }

        /// <summary>结束放映：停在当前页，等待退出。计时冻结在退出时刻。</summary>
        public void Stop()
        {
            if (State == ShowState.Ended) return;
            var now = _clock.NowMs;
            // 未开始放映时没有任何计时可冻结；直接置为已结束即可。
            if (State == ShowState.Paused) _pausedTotalMs += now - _pauseStartedMs;
            State = ShowState.Ended;
            _frozenAtMs = now;
            _transitionKind = null;
            _transitionElapsedMs = 0;
        }

        /// <summary>放映总时长（毫秒）：结束后保持退出时刻的数值。</summary>
        public long TotalElapsedMs => ElapsedMs;
    }

    /// <summary>讲者视图数据：当前页、下一页、页码、切换、计时、暂停状态。页面与计时口径两端一致。</summary>
    public sealed class PresenterPanel
    {
        public PresenterPanel(int index, int nextIndex, int slideCount, string transition, long elapsedMs, long timeOnSlideMs, bool paused)
        {
            Index = index;
            NextIndex = nextIndex;
            SlideCount = slideCount;
            Transition = transition;
            ElapsedMs = elapsedMs;
            TimeOnSlideMs = timeOnSlideMs;
            Paused = paused;
        }

        public int Index { get; }
        public int NextIndex { get; }
        public int SlideCount { get; }
        public string Transition { get; }
        public long ElapsedMs { get; }
        public long TimeOnSlideMs { get; }
        public bool Paused { get; }

        public string PageLabel => (Index + 1) + " / " + SlideCount;

        public string ElapsedLabel => WindowRules.FormatDuration(ElapsedMs);

        /// <summary>两端同一套切换名称表（不放英文标识符给用户看）。</summary>
        public string TransitionLabel
        {
            get
            {
                switch (Transition)
                {
                    case null:
                    case "": return "无";
                    case "fade": return "淡出";
                    case "push": return "推入";
                    case "wipe": return "擦除";
                    case "split": return "分割";
                    case "cover": return "覆盖";
                    case "zoom": return "缩放";
                    default: return Transition;
                }
            }
        }
    }
}