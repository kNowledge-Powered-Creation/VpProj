using System;
using System.Collections.Generic;
using VpProj.Edit.Interop;
using VpProj.Play.Platform;
using VpProj.Play.Presenter;
using VpProj.Play.Render;

namespace VpProj.Play
{
    /// <summary>一次放映帧：观众画面计划 + 讲者屏计划（双屏时非空）。</summary>
    public sealed class ShowFramePlan
    {
        public ShowFramePlan(ShowRenderPlan audience, ShowRenderPlan presenter)
        {
            Audience = audience;
            Presenter = presenter;
        }

        public ShowRenderPlan Audience { get; }

        /// <summary>讲者屏计划；单屏放映时为空。</summary>
        public ShowRenderPlan Presenter { get; }
    }

    /// <summary>
    /// 放映画面的唯一出口：放映会话 + 舞台区域 + 叠层开关 → <see cref="ShowFramePlan"/>。
    /// 两端窗口调用同一方法、传入同一屏幕表，得到的绘制计划逐条相同；因此“画面不一致”只能是窗口绘制出错，不会是判定差异。
    /// </summary>
    public sealed class ShowSurface
    {
        private readonly ShowSession _session;
        private readonly IReadOnlyDictionary<string, byte[]> _media;
        private readonly string _userName;
        private bool _controlsVisible;

        public ShowSurface(ShowSession session, IReadOnlyDictionary<string, byte[]> media, string userName = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _media = media ?? new Dictionary<string, byte[]>();
            _userName = userName;
        }

        public ShowSession Session => _session;

        /// <summary>播放控制条是否显示（由指针停留/空闲决定，判定在上层调用方）。</summary>
        public bool ControlsVisible
        {
            get => _controlsVisible;
            set => _controlsVisible = value;
        }

        public IReadOnlyDictionary<string, byte[]> Media => _media;

        /// <summary>观众画面（单屏）与讲者屏画面（双屏）。区域由窗口方案给出。</summary>
        public ShowFramePlan Render(RectD audienceArea, RectD presenterArea = default, bool hasPresenterScreen = false)
        {
            if (audienceArea.IsEmpty) throw new ArgumentException("观众画面区域为空", nameof(audienceArea));
            var deck = _session.Deck;
            var frame = _session.Frame;
            var slide = deck.Slides[frame.Index];
            var previous = frame.IsTransitioning && frame.PreviousIndex >= 0 && frame.PreviousIndex < deck.Slides.Count
                ? deck.Slides[frame.PreviousIndex]
                : null;
            var audience = ShowRenderer.Render(slide, previous, deck.SlideCx, deck.SlideCy, deck.Slides.Count,
                audienceArea, frame, _session.State, _session.PresenterNotesVisible && !hasPresenterScreen,
                _controlsVisible, _userName, _session.Blackout, _session.Whiteout);

            if (!hasPresenterScreen || presenterArea.IsEmpty) return new ShowFramePlan(audience, null);

            // 讲者屏：当前页 + 下一页缩略、计时、页码；黑屏/白屏只影响观众屏。
            var next = frame.Index + 1 < deck.Slides.Count ? frame.Index + 1 : -1;
            var panel = _session.PresenterPanel;
            var presenter = PresenterLayout.Compose(new ScreenInfo("presenter-view", presenterArea, presenterArea, ScreenRole.BuiltIn, "讲者屏"),
                frame.Index, next, deck.Slides.Count, panel.ElapsedMs, panel.TimeOnSlideMs, panel.TransitionLabel, panel.Paused, _userName,
                slide.Notes);
            return new ShowFramePlan(audience, presenter);
        }
    }
}