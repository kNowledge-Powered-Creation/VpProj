using System;
using System.Collections.Generic;
using VpProj.Edit.Interop;
using VpProj.Play;
using VpProj.Play.Platform;
using VpProj.Play.Render;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>
    /// 放映页：翻页、切换进度、计时、双屏分配由放映模块（VpProj.Play）给出，本页负责把画面画出来并转发输入。
    /// 幻灯片内容用与编辑画布同一个绘制函数（由装配层注入 <see cref="SlidePainter"/>），放映所得即编辑所见；
    /// 未注入时退回按放映模块的绘制计划逐条绘制。
    /// </summary>
    public sealed class PlayerPage : Page
    {
        private readonly ShowSession _session;
        private readonly ShowSurface _surface;
        private readonly IHostWindow _host;
        private readonly PresentedDeck _deck;
        private readonly PlatformKind _platform;

        private Rect _viewport;

        public PlayerPage(PresentedDeck deck, IReadOnlyDictionary<string, byte[]> media, PlatformKind platform, int startIndex = 0,
            IClockSource clock = null, IPlaybackHostFactory hostFactory = null)
        {
            _deck = deck ?? throw new ArgumentNullException(nameof(deck));
            var verify = DeckPresenter.VerifyContract(deck);
            if (verify != null) throw new DeckContractMismatchException(verify);
            _platform = platform;
            _session = new ShowSession(deck, clock == null ? SystemPlaybackClock.Instance : clock.Clock, startIndex);
            _surface = new ShowSurface(_session, media);
            // 放映文字的折行与编辑画面用同一个换行算法（字宽表在界面层，放映层不引用它，这里注入）。
            ShowRenderer.MeasureLines ??= (text, px, bold, width) =>
                TextMeasure.Wrap(text ?? string.Empty, TextStyle.ForSlide(px, bold), width).Count;
            var screens = hostFactory ?? Shell.PlaybackHosts.Create(platform);
            _host = screens.Host;
            _host.ScreensChanged += OnScreensChanged;
            Layout(new Rect(0, 0, 1280, 720));
        }

        public override string Title => "放映";

        public ShowSession Session => _session;

        public IHostWindow Host => _host;

        public int SlideCount => _deck.Slides.Count;

        public int Index => _session.Index;

        public PresentedDeck Deck => _deck;

        public bool ExitRequested => _session.State == ShowState.Ended;

        /// <summary>幻灯片绘制函数（绘制面、页面换算、页序号）：与编辑画布共用，保证所见即所得。</summary>
        public Action<Surface, CanvasTransform, int> SlidePainter { get; set; }

        /// <summary>演示者视图单屏预览（Alt+F5）：当前页、下一页、备注、计时同屏显示。</summary>
        public bool PresenterPreview { get; set; }

        /// <summary>设备像素与设计单位之比（切换动画的离屏画面按它的分辨率生成）。</summary>
        public double PixelScale { get; set; } = 1;

        /// <summary>是否停在“放映结束”画面（最后一页之后）。</summary>
        public bool EndScreenVisible => _endScreen;

        /// <summary>正在输入的跳页页码（数字 + Enter）。</summary>
        public string PendingJump => _jump;

        private bool _endScreen;
        private string _jump = string.Empty;
        private bool _controlsShown;
        private double _controlsIdleMs;
        private long _lastTimerSecond = -1;
        private readonly Dictionary<int, ImageBitmap> _snapshots = new Dictionary<int, ImageBitmap>(2);
        private double _snapshotW, _snapshotH;

        public bool Animating => _session.IsTransitioning;

        public bool PresenterViewVisible => _session.PresenterNotesVisible;

        /// <summary>当前过渡效果标识（空表示静止画面）。</summary>
        public string TransitionKind => _session.IsTransitioning ? _session.CurrentTransition : null;

        /// <summary>演讲者视图两屏模式的当前页（观众侧）与下一页矩形。</summary>
        public Rect StageRect { get; private set; }

        /// <summary>当前帧的观众画面命令条数（走查与核对用）。</summary>
        public int LastOpCount { get; private set; }

        public void Layout(Rect viewport)
        {
            if (viewport.W <= 0 || viewport.H <= 0) throw new ArgumentException("视口尺寸必须为正", nameof(viewport));
            _viewport = viewport;
            StageRect = new Rect(0, 0, viewport.W, viewport.H);
        }

        /// <summary>放映窗口方案：双屏时为讲者屏，单屏时为空（讲者视图叠在画面内）。由装配层在开始放映与投屏变化时给出。</summary>
        public ShowWindowPlan WindowPlan { get; private set; }

        /// <summary>讲者窗口的画面计划（双屏时非空）：外壳据此把第二块屏画出来。</summary>
        public ShowRenderPlan PresenterPlan { get; private set; }

        public void UpdateWindowPlan(ShowWindowPlan plan)
        {
            WindowPlan = plan;
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 绘制

        public override void Build(Surface s, Rect viewport)
        {
            Layout(viewport);
            Layer.Clear();
            _surface.ControlsVisible = ControlsRequested;
            var area = new RectD(0, 0, viewport.W, viewport.H);
            // 双屏：观众画面占本窗口，讲者画面单独产出（由外壳画到讲者屏）；单屏：讲者视图叠在画面内。
            var separate = WindowPlan != null && WindowPlan.SeparatePresenterScreen;
            var plan = separate
                ? _surface.Render(area, WindowPlan.Displays.Presenter.WorkArea, true)
                : _surface.Render(area);
            PresenterPlan = plan.Presenter;
            LastOpCount = plan.Audience.Ops.Count;
            if (SlidePainter == null)
            {
                foreach (var op in plan.Audience.Ops) Draw(s, op);
                RegisterStage();
            }
            else if (PresenterPreview && !separate) DrawPresenterView(s, viewport);
            else DrawAudience(s, viewport);
            DrawToasts(s, viewport);
            if (HasDialog) RegisterDialogTargets(viewport);
            BuildDirty = false;
        }

        // ---------------------------------------------------------------- 所见即所得的观众画面

        private static readonly Argb Black = Argb.FromHex("#000000");
        private static readonly Argb White = Argb.FromHex("#FFFFFF");

        private VpProj.Edit.Model.SlideSize DeckSize => new VpProj.Edit.Model.SlideSize(_deck.SlideCx, _deck.SlideCy);

        /// <summary>按文稿比例等比放进给定区域并居中（基线 B-R28：非等比屏幕留黑边，不拉伸）。</summary>
        private Rect Fit(Rect box)
        {
            var scale = Math.Min(box.W / _deck.SlideCx, box.H / _deck.SlideCy);
            var w = _deck.SlideCx * scale;
            var h = _deck.SlideCy * scale;
            return new Rect(box.X + (box.W - w) / 2, box.Y + (box.H - h) / 2, w, h);
        }

        private void Paint(Surface s, Rect stage, int index)
        {
            if (index < 0 || index >= _deck.Slides.Count) return;
            SlidePainter(s, new CanvasTransform(DeckSize, stage), index);
        }

        /// <summary>把一页画成离屏位图（切换动画期间两页各画一次，之后每帧只做位图合成）。</summary>
        private ImageBitmap Snapshot(int index, Rect stage)
        {
            if (Math.Abs(_snapshotW - stage.W) > 0.5 || Math.Abs(_snapshotH - stage.H) > 0.5)
            {
                _snapshots.Clear();
                _snapshotW = stage.W; _snapshotH = stage.H;
            }
            if (_snapshots.TryGetValue(index, out var cached)) return cached;
            var scale = Math.Max(0.5, Math.Min(3, PixelScale));
            var w = Math.Max(1, (int)Math.Round(stage.W * scale));
            var h = Math.Max(1, (int)Math.Round(stage.H * scale));
            var surface = new Surface();
            SlidePainter(surface, new CanvasTransform(DeckSize, new Rect(0, 0, stage.W, stage.H)), index);
            var raster = new Rasterizer(w, h, scale);
            raster.Render(surface);
            var bitmap = new ImageBitmap(w, h, (byte[])raster.Pixels.Clone()) { Opaque = true };
            _snapshots[index] = bitmap;
            return bitmap;
        }

        private void DrawAudience(Surface s, Rect viewport)
        {
            s.Fill(viewport, Black);
            var stage = Fit(viewport);
            StageRect = stage;
            Layer.Add(viewport, "stage", OnStagePointer);
            if (_endScreen)
            {
                // 放映结束画面（与 PowerPoint 一致：最后一页之后是一屏黑底提示）。
                s.Label("放映结束，单击鼠标或按 Esc 退出。", new Rect(viewport.X, viewport.Y + 24, viewport.W, 28),
                    TextStyle.Body.WithColor(White), TextAlign.Center);
                return;
            }
            if (_session.Blackout) return;
            if (_session.Whiteout) { s.Fill(viewport, White); return; }

            var frame = _session.Frame;
            var animating = frame.IsTransitioning && frame.PreviousIndex >= 0 && frame.PreviousIndex < _deck.Slides.Count
                && frame.PreviousIndex != frame.Index;
            if (!animating)
            {
                if (!_session.IsTransitioning) _snapshots.Clear();
                Paint(s, stage, frame.Index);
            }
            else
            {
                var prev = Snapshot(frame.PreviousIndex, stage);
                var cur = Snapshot(frame.Index, stage);
                var e = TransitionModel.Frame(frame.Transition, frame.Progress).Eased;
                s.ClipPush(stage);
                switch (frame.Transition)
                {
                    case "fade":
                        s.Image(stage, prev, 1);
                        s.Image(stage, cur, e);
                        break;
                    case "push":
                        // 推入：新页从下方进来，把旧页顶出去。
                        s.Image(stage.Offset(0, -stage.H * e), prev, 1);
                        s.Image(stage.Offset(0, stage.H * (1 - e)), cur, 1);
                        break;
                    case "cover":
                        // 覆盖：旧页不动，新页从右侧滑入盖住它。
                        s.Image(stage, prev, 1);
                        s.Image(stage.Offset(stage.W * (1 - e), 0), cur, 1);
                        break;
                    case "wipe":
                        // 擦除：新页自右向左逐步露出。
                        s.Image(stage, prev, 1);
                        s.ClipPush(new Rect(stage.Right - stage.W * e, stage.Y, stage.W * e, stage.H));
                        s.Image(stage, cur, 1);
                        s.ClipPop();
                        break;
                    case "split":
                        // 分割：新页从中线向左右两侧展开。
                        s.Image(stage, prev, 1);
                        s.ClipPush(new Rect(stage.X + stage.W * (1 - e) / 2, stage.Y, stage.W * e, stage.H));
                        s.Image(stage, cur, 1);
                        s.ClipPop();
                        break;
                    case "zoom":
                    {
                        // 缩放：新页由小到大并淡入。
                        var k = 0.6 + 0.4 * e;
                        s.Image(stage, prev, 1);
                        s.Image(new Rect(stage.X + stage.W * (1 - k) / 2, stage.Y + stage.H * (1 - k) / 2, stage.W * k, stage.H * k), cur, Math.Min(1, e * 1.4));
                        break;
                    }
                    default:
                        s.Image(stage, cur, 1);
                        break;
                }
                s.ClipPop();
            }

            if (_jump.Length > 0)
            {
                // 数字 + Enter 跳页：输入中的页码显示在左下角。
                var tag = new Rect(viewport.X + 16, viewport.Bottom - 48, 150, 32);
                s.Fill(tag, Argb.WithAlpha(Argb.FromHex("#1C1E22"), 0.86), 6);
                s.Label("跳到第 " + _jump + " 张 ⏎", tag, TextStyle.Body.WithColor(White), TextAlign.Center);
            }
            if (_controlsShown || ControlsRequested) DrawControls(s, viewport);
        }

        private void DrawControls(Surface s, Rect viewport)
        {
            foreach (var op in ShowRenderer.Controls(new RectD(viewport.X, viewport.Y, viewport.W, viewport.H), _session.Index + 1, _deck.Slides.Count))
                Draw(s, op);
            var bar = new Rect(viewport.X + viewport.W / 2 - 160, viewport.Bottom - 76, 320, 44);
            Layer.Add(bar, "controls", _ => { });
            AddClick(new Rect(bar.X + 6, bar.Y + 6, 32, 32), "controls:prev", () => Previous());
            AddClick(new Rect(bar.X + 42, bar.Y + 6, 32, 32), "controls:next", () => Next());
            AddClick(new Rect(bar.Right - 38, bar.Y + 6, 32, 32), "controls:exit", RequestExit);
        }

        private void OnStagePointer(InputEvent e)
        {
            if (e.Kind == InputEventKind.Scroll)
            {
                if (e.DeltaY < 0) Next(); else if (e.DeltaY > 0) Previous();
                return;
            }
            if (e.Kind != InputEventKind.PointerDown) return;
            _jump = string.Empty;
            // 单击左键前进一张，右键后退一张；停在结束画面时单击退出放映。
            if (e.Button == 1) Previous();
            else if (_endScreen) RequestExit();
            else Next();
        }

        /// <summary>结束放映（Esc、控制条上的退出、结束画面上的单击）。</summary>
        public void RequestExit()
        {
            _session.Stop();
            BuildDirty = true;
        }

        protected override void OnPointerMoved(InputEvent e)
        {
            if (e.Kind != InputEventKind.PointerMove || SlidePainter == null) return;
            // 指针一动就显示控制条，静止几秒后自动收起。
            _controlsIdleMs = 0;
            if (!_controlsShown) { _controlsShown = true; BuildDirty = true; }
        }

        // ---------------------------------------------------------------- 演示者视图（单屏预览）

        private void DrawPresenterView(Surface s, Rect v)
        {
            var back = Argb.FromHex("#1F2125");
            var dim = Argb.FromHex("#A8ADB7");
            s.Fill(v, back);
            Layer.Add(v, "presenter", e => { if (e.Kind == InputEventKind.Scroll) { if (e.DeltaY < 0) Next(); else if (e.DeltaY > 0) Previous(); } });
            var panel = _session.PresenterPanel;
            const double pad = 24;
            var top = new Rect(v.X, v.Y, v.W, 56);
            s.Label("演示者视图", new Rect(top.X + pad, top.Y, 200, top.H), TextStyle.Section.WithColor(White));
            s.Label(panel.ElapsedLabel, new Rect(top.X, top.Y, top.W, top.H), TextStyle.PageTitle.WithColor(White), TextAlign.Center);
            s.Label(_endScreen ? "放映结束" : "幻灯片 " + (_session.Index + 1) + " / " + _deck.Slides.Count,
                new Rect(top.Right - 240 - pad, top.Y, 240, top.H), TextStyle.BodyLarge.WithColor(dim), TextAlign.Right);

            var bottomH = 64.0;
            var body = new Rect(v.X + pad, top.Bottom + 4, v.W - pad * 2, Math.Max(80, v.H - top.H - bottomH - 12));
            var leftW = Math.Floor(body.W * 0.62);
            var curBox = new Rect(body.X, body.Y, leftW, body.H);
            var cur = Fit(curBox);
            cur = new Rect(curBox.X, curBox.Y, cur.W, cur.H);
            StageRect = cur;
            if (_endScreen)
            {
                s.Fill(cur, Black);
                s.Label("放映结束，单击鼠标或按 Esc 退出。", cur, TextStyle.Body.WithColor(White), TextAlign.Center);
            }
            else if (_session.Blackout) s.Fill(cur, Black);
            else if (_session.Whiteout) s.Fill(cur, White);
            else Paint(s, cur, _session.Index);
            s.Stroke(cur.Inflate(1), Argb.FromHex("#9F67D2"), 2);
            Layer.Add(cur, "presenter:current", e =>
            {
                if (e.Kind != InputEventKind.PointerDown) return;
                if (e.Button == 1) Previous(); else if (_endScreen) RequestExit(); else Next();
            });

            var rx = body.X + leftW + pad;
            var rw = Math.Max(60, body.Right - rx);
            s.Label("下一张幻灯片", new Rect(rx, body.Y, rw, 20), TextStyle.Caption.WithColor(dim));
            var nextBox = Fit(new Rect(rx, body.Y + 26, rw, Math.Max(40, body.H * 0.42)));
            nextBox = new Rect(rx, body.Y + 26, nextBox.W, nextBox.H);
            var nextIndex = _session.Index + 1;
            if (!_endScreen && nextIndex < _deck.Slides.Count) Paint(s, nextBox, nextIndex);
            else
            {
                s.Fill(nextBox, Black);
                s.Label("放映结束", nextBox, TextStyle.Body.WithColor(dim), TextAlign.Center);
            }
            s.Stroke(nextBox.Inflate(0.5), Argb.FromHex("#3A3D44"), 1);

            var notesTop = nextBox.Bottom + 20;
            s.Label("备注", new Rect(rx, notesTop, rw, 20), TextStyle.Caption.WithColor(dim));
            var notes = _endScreen ? string.Empty : _deck.Slides[_session.Index].Notes;
            var notesRect = new Rect(rx, notesTop + 26, rw, Math.Max(20, body.Bottom - notesTop - 26));
            s.ClipPush(notesRect);
            if (string.IsNullOrWhiteSpace(notes))
                s.Label("此幻灯片没有备注", new Rect(notesRect.X, notesRect.Y, notesRect.W, 24), TextStyle.Body.WithColor(Argb.FromHex("#6F7480")));
            else
            {
                var style = TextStyle.BodyLarge.WithColor(White);
                var y = notesRect.Y;
                var lineH = style.Size * 1.6;
                foreach (var para in notes.Replace("\r\n", "\n").Split('\n'))
                {
                    foreach (var (start, len) in SlideTextLayout.Wrap(para, style, notesRect.W))
                    {
                        if (y > notesRect.Bottom) break;
                        if (len > 0) s.TextLine(para.Substring(start, len), notesRect.X, y, notesRect.W, style);
                        y += lineH;
                    }
                }
            }
            s.ClipPop();

            // 底部工具栏：上一张 / 页码 / 下一张；右侧结束放映。
            var by = v.Bottom - bottomH + 12;
            var cx = v.X + v.W / 2;
            PresenterButton(s, new Rect(cx - 110, by, 40, 40), "presenter:prev", "chevron-left", null, () => Previous());
            s.Label(panel.PageLabel, new Rect(cx - 60, by, 120, 40), TextStyle.BodyLarge.WithColor(White), TextAlign.Center);
            PresenterButton(s, new Rect(cx + 70, by, 40, 40), "presenter:next", "chevron-right", null, () => Next());
            PresenterButton(s, new Rect(v.Right - pad - 108, by + 2, 108, 36), "presenter:exit", null, "结束放映", RequestExit);
            s.Label("空格 / → 下一张 · ← 上一张 · 数字+Enter 跳页 · Esc 退出", new Rect(v.X + pad, by, Math.Max(40, cx - 130 - v.X - pad), 40),
                TextStyle.Caption.WithColor(Argb.FromHex("#6F7480")));
            if (_jump.Length > 0)
                s.Label("跳到第 " + _jump + " 张 ⏎", new Rect(cx + 120, by, 160, 40), TextStyle.Body.WithColor(White));
        }

        private void PresenterButton(Surface s, Rect r, string key, string icon, string text, Action action)
        {
            s.Fill(r, Argb.FromHex(Layer.IsHover(key) ? "#4A4E57" : "#33363D"), 6);
            if (icon != null) s.Icon(icon, new Rect(r.X + (r.W - 20) / 2, r.Y + (r.H - 20) / 2, 20, 20), White, 1.8);
            if (text != null) s.Label(text, r, TextStyle.Body.WithColor(White), TextAlign.Center);
            AddClick(r, key, action);
        }

        /// <summary>把一条绘制命令画到绘制面。命令种类固定，界面框架不支持的种类在此忽略而不是报错。</summary>
        private static void Draw(Surface s, ShowOp op)
        {
                    var r = new Rect(op.Rect.X, op.Rect.Y, op.Rect.W, op.Rect.H);
                    switch (op.Kind)
                    {
                        case ShowOpKind.Fill:
                    var fill = Argb.FromHex(op.Color);
                    s.Fill(r, op.Alpha >= 1 ? fill : Argb.WithAlpha(fill, op.Alpha), op.Radius);
                    break;
                case ShowOpKind.Stroke:
                    s.Stroke(r, Argb.FromHex(op.Color), op.StrokeWidth, op.Radius);
                    break;
                case ShowOpKind.Text:
                    // 段内格式（加粗 / 字号 / 对齐）由文稿里的段落设置带过来；字号为 0 时按文字档位取默认。
                    var style = StyleFor(op.TextStyle);
                    if (op.FontPoints > 0 || op.Bold)
                        style = TextStyle.ForSlide(op.FontPoints > 0 ? op.FontPoints : style.Size, style.IsTitleWeight || op.Bold);
                    // 文稿里的文字按矩形宽度折行（与编辑画面同一个换行算法）；界面自身的文字仍是单行。
                    // 此前一律单行绘制并在尾部截断：长标题、长正文在放映里后半截看不到。
                    if (op.FontPoints > 0)
                    {
                        var lines = TextMeasure.Wrap(op.Text, style, Math.Max(20, r.W));
                        if (lines.Count > 1)
                        {
                            s.Text(op.Text, new Rect(r.X, r.Y, r.W, lines.Count * op.FontPoints * style.LineHeight),
                                style.WithColor(Argb.FromHex(op.Color)),
                                op.Alignment == TextAlignment.Center ? TextAlign.Center
                                : op.Alignment == TextAlignment.Right ? TextAlign.Right : TextAlign.Left);
                            break;
                        }
                    }
                    s.Label(op.Text, r, style.WithColor(Argb.FromHex(op.Color)),
                        op.Alignment == TextAlignment.Center ? TextAlign.Center
                            : op.Alignment == TextAlignment.Right ? TextAlign.Right : TextAlign.Left);
                    break;
                case ShowOpKind.Icon:
                    // 放映命令来自放映模块，图标名不在界面层图标集中时跳过该条，不让一张缺图拖垮整帧。
                    if (Icons.Has(op.Asset)) s.Icon(op.Asset, r, Argb.FromHex(op.Color), op.StrokeWidth);
                    break;
                case ShowOpKind.Shadow:
                    s.Shadow(r, new Shadow(0, 4, 20, (byte)Math.Round(255 * op.Alpha)), op.Radius);
                    break;
                case ShowOpKind.Image:
                    // 讲者屏的当前页/下一页缩略（slide:N 素材）由本页按文稿内容直接绘制；
                    // 页面图片仍由窗口侧解码器消费，离屏走查不做光栅化。
                    break;
            }
        }

        /// <summary>
        /// 讲者画面：双屏时由外壳画到讲者屏。缩略（slide:N）按文稿内容重画进缩略框，
        /// 其它命令与观众画面走同一绘制函数，保证两端像素一致。
        /// </summary>
        public void BuildPresenter(Surface s, Rect viewport)
        {
            if (PresenterPlan == null) return;
            foreach (var op in PresenterPlan.Ops)
            {
                if (op.Kind == ShowOpKind.Image && op.Asset != null && op.Asset.StartsWith("slide:", StringComparison.Ordinal)
                    && int.TryParse(op.Asset.Substring(6), out var index))
                {
                    DrawSlideThumbnail(s, new Rect(op.Rect.X, op.Rect.Y, op.Rect.W, op.Rect.H), index);
                    continue;
                }
                Draw(s, op);
            }
        }

        /// <summary>把一页按等比缩放画进缩略框（左右或上下留白），文字按缩略比例缩小但不小于 6px。</summary>
        private void DrawSlideThumbnail(Surface s, Rect box, int index)
        {
            if (box.IsEmpty || index < 0 || index >= _deck.Slides.Count) return;
            var slide = _deck.Slides[index];
            var scale = Math.Min(box.W / _deck.SlideCx, box.H / _deck.SlideCy);
            var w = _deck.SlideCx * scale;
            var h = _deck.SlideCy * scale;
            var origin = new Rect(box.X + (box.W - w) / 2, box.Y + (box.H - h) / 2, w, h);
            s.Fill(origin, Argb.FromHex("#FFFFFF"));
            foreach (var o in slide.Objects)
            {
                var r = new Rect(origin.X + o.Bounds.X * scale, origin.Y + o.Bounds.Y * scale,
                    Math.Max(0, o.Bounds.Cx * scale), Math.Max(0, o.Bounds.Cy * scale));
                if (r.IsEmpty) continue;
                if (!string.IsNullOrEmpty(o.FillColor)) s.Fill(r, Argb.FromHex(o.FillColor));
                var y = r.Y + 1;
                foreach (var p in o.Paragraphs)
                {
                    if (string.IsNullOrEmpty(p.Text)) { y += 6; continue; }
                    // 段内字号优先；没设字号时沿用「一级 1.6 倍」的缩略比例。
                    var size = p.SizePt > 0 ? Math.Max(6, 18 * scale * p.SizePt / 18.0)
                        : Math.Max(6, 18 * scale * (p.Level == 1 ? 1.6 : 1.0));
                    var style = TextStyle.ForSlide(size, p.Level == 1 || p.Bold);
                    var lineRect = new Rect(r.X + 1, y, Math.Max(0, r.W - 2), Math.Max(6, size * 1.25));
                    s.Text(p.Text, lineRect, style, SlideRenderer.ToUiAlign(p.Alignment), TextVerticalAlign.Middle, size * 1.25);
                    y += style.Size * style.LineHeight;
                }
            }
        }

        /// <summary>文字档位映射到界面字号（只影响字体与字号，不影响放映模块给出的区域）。</summary>
        private static TextStyle StyleFor(TextRole kind) => kind switch
        {
            TextRole.Title => TextStyle.Section,
            TextRole.Caption => TextStyle.Caption,
            TextRole.Timer => TextStyle.PageTitle,
            _ => TextStyle.Body,
        };

        private void RegisterStage()
        {
            Layer.Add(_viewport, "stage", e =>
            {
                if (e.Kind != InputEventKind.PointerDown) return;
                if (e.Button == 1) Previous();
                else Next();
            });
        }

        // ---------------------------------------------------------------- 导航与动画

        public bool Next()
        {
            BuildDirty = true;
            if (_endScreen) return false;
            if (_session.AtEnd && SlidePainter != null)
            {
                // 最后一页之后：进入“放映结束”画面（放映仍未退出，Esc 或单击才退出）。
                _session.SkipTransition();
                _endScreen = true;
                return false;
            }
            return _session.Next().Moved;
        }

        public bool Previous()
        {
            BuildDirty = true;
            if (_endScreen) { _endScreen = false; return true; }
            return _session.Previous().Moved;
        }

        public void GoTo(int index)
        {
            _endScreen = false;
            _session.GoTo(index);
            BuildDirty = true;
        }

        /// <summary>直接设置过渡进度（0—1），供系统层按帧驱动与自动化走查使用。</summary>
        public void SetTransitionProgress(double t)
        {
            while (_session.IsTransitioning && (double)(Environment.TickCount64 % ShowSession.TransitionDurationMs) / ShowSession.TransitionDurationMs < t)
                _session.Pump();
            if (t >= 1) _session.SkipTransition();
            BuildDirty = true;
        }

        /// <summary>按帧推进动画：把本帧经过的毫秒数交给放映模块（进度只由经过时间决定），返回是否仍在切换。</summary>
        public bool AdvanceAnimation(double milliseconds)
        {
            var was = _session.IsTransitioning;
            _session.AdvanceTransition((long)Math.Round(milliseconds));
            var now = _session.IsTransitioning;
            // 只在画面确有变化时重画：切换进行中、控制条收起、演示者视图的计时跳秒。
            if (was || now || SlidePainter == null) BuildDirty = true;
            if (_controlsShown)
            {
                _controlsIdleMs += Math.Max(0, milliseconds);
                if (_controlsIdleMs > 2500) { _controlsShown = false; BuildDirty = true; }
            }
            if (PresenterPreview)
            {
                var second = _session.ElapsedMs / 1000;
                if (second != _lastTimerSecond) { _lastTimerSecond = second; BuildDirty = true; }
            }
            return now;
        }

        public void SkipAnimation()
        {
            _session.SkipTransition();
            BuildDirty = true;
        }

        /// <summary>
        /// 放映视图独占键位（基线 B-R15 / B-R17）：空格 / → / PageDown 下一张，← / PageUp 上一张，数字 + Enter 跳页，Esc 退出；
        /// 编辑快捷键（撤销、复制、插入…）一律屏蔽。
        /// </summary>
        protected override bool OnKey(InputEvent e)
        {
            var k = e.Key ?? string.Empty;
            if (k.StartsWith("Alt+", StringComparison.Ordinal)) return true;
            if (k == "Space") k = " ";
            else if (k == "Backspace") k = "Back";
            BuildDirty = true;
            if (e.PrimaryModifier || e.Alt) return true;

            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9')
            {
                _jump = _jump.Length >= 5 ? _jump : _jump + k;
                return true;
            }
            if (k == "Enter" && _jump.Length > 0)
            {
                if (int.TryParse(_jump, out var page) && page >= 1 && page <= _deck.Slides.Count) GoTo(page - 1);
                else Toast("没有第 " + _jump + " 张幻灯片（共 " + _deck.Slides.Count + " 张）");
                _jump = string.Empty;
                return true;
            }
            if (_jump.Length > 0)
            {
                _jump = string.Empty;
                if (k == "Escape" || k == "Back") return true;      // 先取消正在输入的页码
            }

            if (WindowRules.IsExitKey(k))
            {
                // Esc 是唯一的退出键；Q 不在基线键位内，吞掉不处理。
                if (k == "Escape") RequestExit();
                return true;
            }
            if (WindowRules.IsNextKey(k)) { Next(); return true; }
            if (WindowRules.IsPreviousKey(k)) { Previous(); return true; }
            // 与 PowerPoint 一致：N 下一张、P 上一张。
            if (k == "n" || k == "N") { Next(); return true; }
            if (k == "p" || k == "P") { Previous(); return true; }
            if (_endScreen) return true;
            if (k == "Home") { GoTo(0); return true; }
            if (k == "End") { GoTo(_deck.Slides.Count - 1); return true; }
            if (WindowRules.IsBlackScreenKey(k)) { _session.ToggleBlackout(); return true; }
            if (WindowRules.IsWhiteScreenKey(k)) { _session.ToggleWhiteout(); return true; }
            return true;
        }

        /// <summary>播放控制条是否被固定显示（自动化走查用；平时由鼠标移动唤起、静止后自动隐藏）。</summary>
        public bool ControlsRequested { get; set; }

        protected override void RebuildTargets() { }

        private void OnScreensChanged(IReadOnlyList<ScreenInfo> screens) => BuildDirty = true;
    }

    /// <summary>放映计时来源：系统单调时钟或手动时钟（自动化走查）。</summary>
    public interface IClockSource
    {
        IPlaybackClock Clock { get; }
    }

    /// <summary>平台宿主的装配点：Windows / macOS 分别给出宿主窗口与屏幕表。</summary>
    public interface IPlaybackHostFactory
    {
        IHostWindow Host { get; }

        IScreenProvider Screens { get; }
    }
}