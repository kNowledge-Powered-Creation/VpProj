using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Model;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>缩略图窗格与编辑画布：选择、拖动、缩放、框选、待插入、右键菜单、滚动与缩放。</summary>
    public sealed partial class EditorPage
    {
        private enum DragMode { None, Pending, Move, Resize, Rotate, MarqueePending, Marquee, Insert, ThumbPending, Thumb, TextSelect }

        private sealed class DragState
        {
            public DragMode Mode;
            public double StartX, StartY, CurX, CurY;
            public string Handle;
            public Guid Target;
            public bool ToggleOnUp;
            public bool Additive;
            public int ThumbFrom, ThumbInsert;
            public readonly Dictionary<Guid, SlideRect> Start = new Dictionary<Guid, SlideRect>();
            public double? GuideX, GuideY;
        }

        private sealed class InsertTool
        {
            public string Action, Label;
            public SlideObjectKind Kind;
            public ShapeGeometry? Geometry;
        }

        private readonly DragState _drag = new DragState();
        private readonly Dictionary<Guid, SlideRect> _preview = new Dictionary<Guid, SlideRect>();
        private InsertTool _insertTool;
        private Guid _lastClickObject;
        private double _lastClickAt = double.MinValue;
        private double _lastClickX, _lastClickY;
        private const double DoubleClickInterval = 500;
        /// <summary>1 像素对应的 EMU（96 像素 / 英寸）：方向键微移的步长。</summary>
        private const long EmuPerPixel = 9525;

        private SlideRect BoundsOf(SlideObject o) => _preview.TryGetValue(o.Id, out var b) ? b : o.Bounds;
        private readonly Dictionary<Guid, double> _previewRotation = new Dictionary<Guid, double>();
        private double RotationOf(SlideObject o) => _previewRotation.TryGetValue(o.Id, out var d) ? d : o.RotationDeg;

        /// <summary>点 (x, y) 绕矩形中心顺时针转 deg 度。</summary>
        private static (double X, double Y) Turn(Rect r, double x, double y, double deg)
        {
            if (Math.Abs(deg % 360) < 0.01) return (x, y);
            var rad = deg * Math.PI / 180; double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double cx = r.X + r.W / 2, cy = r.Y + r.H / 2, dx = x - cx, dy = y - cy;
            return (cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }

        /// <summary>旋转手柄离对象上边的距离（设计单位）。</summary>
        private const double RotateHandleGap = 22;

        // ================================================================ 缩略图窗格

        private double ThumbW => _thumbPane.W - 52;
        private double ThumbH => ThumbW * _editor.Deck.Size.Cy / Math.Max(1.0, _editor.Deck.Size.Cx);
        private double ThumbPitch => ThumbH + 14;
        private const double ThumbTop = 10;

        private Rect ThumbRect(int index) =>
            new Rect(_thumbPane.X + 36, _thumbPane.Y + ThumbTop + index * ThumbPitch - _thumbScroll, ThumbW, ThumbH);

        private double ThumbContentHeight => ThumbTop * 2 + _editor.Deck.Slides.Count * ThumbPitch;

        private void EnsureThumbVisible()
        {
            if (_thumbPane.H <= 0) return;
            var top = ThumbTop + _selectedSlideIndex * ThumbPitch - 6;
            var bottom = top + ThumbPitch + 6;
            if (top < _thumbScroll) _thumbScroll = top;
            else if (bottom > _thumbScroll + _thumbPane.H) _thumbScroll = bottom - _thumbPane.H;
            _thumbScroll = Math.Max(0, Math.Min(Math.Max(0, ThumbContentHeight - _thumbPane.H), _thumbScroll));
        }

        private void DrawThumbnails(Surface s)
        {
            s.Fill(_thumbPane, C(Tokens.FooterWeak));
            s.Fill(new Rect(_thumbPane.Right - 1, _thumbPane.Y, 1, _thumbPane.H), C(Tokens.Border));
            _thumbScroll = Math.Max(0, Math.Min(Math.Max(0, ThumbContentHeight - _thumbPane.H), _thumbScroll));
            Hit(_thumbPane, "thumbs", e =>
            {
                if (e.Kind == InputEventKind.Scroll) { ScrollThumbs(e.DeltaY); return; }
                if (_masterView) return;
                if (e.Kind == InputEventKind.PointerDown)
                {
                    if (_textEdit != null) CommitTextEdit();
                    _domain = Domain.Thumbs;
                    FocusKey = "thumb:" + _selectedSlideIndex;
                    _selection.Clear();
                    BuildDirty = true;
                }
                else if (e.Kind == InputEventKind.PointerUp && e.Button == 1)
                    OpenThumbMenu(e.X, e.Y);
            });

            var deck = _editor.Deck;
            var media = Media();
            s.ClipPush(_thumbPane);
            if (_masterView)
            {
                // 母版视图：左侧只有母版本身一张缩略图（基线 B-R03：只有一个母版，不提供增删）。
                var r = ThumbRect(0);
                s.Stroke(r.Inflate(3), C(Tokens.Action), 2, 2);
                DrawMasterPreview(s, new CanvasTransform(deck.Size, r));
                s.Stroke(r, C(Tokens.Border), 1);
                s.Label("母版", new Rect(_thumbPane.X + 2, r.Y, 30, 18), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)), TextAlign.Right);
                s.ClipPop();
                return;
            }
            for (var i = 0; i < deck.Slides.Count; i++)
            {
                var r = ThumbRect(i);
                if (r.Bottom < _thumbPane.Y - 4 || r.Y > _thumbPane.Bottom + 4) continue;
                var slide = deck.Slides[i];
                var key = "thumb:" + i;
                var selected = i == _selectedSlideIndex;
                var item = new Rect(_thumbPane.X + 2, r.Y - 5, _thumbPane.W - 6, r.H + 10);
                s.Label((i + 1).ToString(), new Rect(_thumbPane.X + 2, r.Y, 28, 18),
                    TextStyle.Caption.WithColor(C(selected ? Tokens.Action : Tokens.TextSecondary)), TextAlign.Right);
                // 切换标记（基线 B-P10）：设置了切换效果的页在页码下方出现一个小标记。
                if (!string.IsNullOrEmpty(slide.Transition))
                {
                    s.Icon("star", new Rect(_thumbPane.X + 17, r.Y + 21, 12, 12), C(Tokens.TextCaption), 1.4);
                    _tips[key] = "切换效果：" + TransitionName(slide.Transition);
                }
                SlideRenderer.PaintSlide(s, new CanvasTransform(deck.Size, r), slide, deck.Theme, media);
                if (slide.Hidden)
                {
                    // 隐藏页：缩略图蒙一层淡色，页码上划一道斜线（放映时跳过）。
                    s.Fill(r, Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 0.55));
                    s.Path(new[] { (_thumbPane.X + 16.0, r.Y + 17.0), (_thumbPane.X + 31.0, r.Y + 2.0) }, C(Tokens.TextSecondary), 1.3);
                    _tips[key] = "隐藏的幻灯片：放映时跳过";
                }
                if (_slideClipCut && _slideClip != null && _slideClip.SourceId == slide.Id)
                    s.Fill(r, Argb.WithAlpha(Argb.FromHex("#FFFFFF"), 0.6));
                if (selected) s.Stroke(r.Inflate(3), C(_domain == Domain.Thumbs ? Tokens.Action : Tokens.Brand), _domain == Domain.Thumbs ? 2.5 : 1.5, 2);
                else s.Stroke(r, C(Hover(key) ? Tokens.TextPlaceholder : Tokens.Border), 1);
                var index = i;
                Hit(item, key, e => OnThumbPointer(index, e));
            }
            if (_drag.Mode == DragMode.Thumb)
            {
                var y = _thumbPane.Y + ThumbTop + _drag.ThumbInsert * ThumbPitch - _thumbScroll - 7;
                s.Fill(new Rect(_thumbPane.X + 30, y, _thumbPane.W - 40, 2), C(Tokens.Action), 1);
            }
            s.ClipPop();
            if (ThumbContentHeight > _thumbPane.H)
                ScrollBar.Draw(s, new Rect(_thumbPane.Right - 8, _thumbPane.Y + 2, 6, _thumbPane.H - 4), _thumbPane.H, ThumbContentHeight, _thumbScroll, false);
        }

        private static string TransitionName(string id)
        {
            foreach (var (tid, name) in TransitionChoices)
                if (string.Equals(tid, id ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return name;
            return id;
        }

        private void ScrollThumbs(double delta)
        {
            _thumbScroll = Math.Max(0, Math.Min(Math.Max(0, ThumbContentHeight - _thumbPane.H), _thumbScroll - delta * 0.4));
            BuildDirty = true;
        }

        private void OnThumbPointer(int index, InputEvent e)
        {
            switch (e.Kind)
            {
                case InputEventKind.Scroll:
                    ScrollThumbs(e.DeltaY);
                    break;
                case InputEventKind.PointerDown:
                    _popup = null;
                    SelectSlideFromThumbnail(index);
                    if (e.Button == 0)
                    {
                        _drag.Mode = DragMode.ThumbPending;
                        _drag.StartX = e.X; _drag.StartY = e.Y;
                        _drag.ThumbFrom = index;
                        _drag.ThumbInsert = index;
                    }
                    break;
                case InputEventKind.PointerMove:
                    if (_drag.Mode == DragMode.ThumbPending && Math.Abs(e.Y - _drag.StartY) + Math.Abs(e.X - _drag.StartX) >= 4)
                        _drag.Mode = DragMode.Thumb;
                    if (_drag.Mode == DragMode.Thumb)
                    {
                        // 落点：指针所在的页间隙（0 … 页数）。拖动中只画一条插入线，文稿不变（基线 B-R06）。
                        var rel = e.Y - _thumbPane.Y - ThumbTop + _thumbScroll;
                        _drag.ThumbInsert = Math.Max(0, Math.Min(_editor.Deck.Slides.Count, (int)Math.Round(rel / ThumbPitch)));
                        if (e.Y < _thumbPane.Y + 24) ScrollThumbs(40);
                        else if (e.Y > _thumbPane.Bottom - 24) ScrollThumbs(-40);
                        BuildDirty = true;
                    }
                    break;
                case InputEventKind.PointerUp:
                    if (e.Button == 1) { OpenThumbMenu(e.X, e.Y); break; }
                    if (_drag.Mode == DragMode.Thumb)
                    {
                        var from = _drag.ThumbFrom;
                        var gap = _drag.ThumbInsert;
                        var target = gap > from ? gap - 1 : gap;
                        _drag.Mode = DragMode.None;
                        if (target != from) MoveSlideTo(from, target);
                    }
                    _drag.Mode = DragMode.None;
                    BuildDirty = true;
                    break;
            }
        }

        private void MoveSlideTo(int from, int target)
        {
            if (from < 0 || from >= _editor.Deck.Slides.Count) return;
            var result = _editor.MoveSlide(_editor.Deck.Slides[from].Id, target);
            Note(result.Message, result.Ok);
            if (!result.Ok) return;
            SelectSlideFromThumbnail(target);
        }

        /// <summary>调整页序（Alt+↑ / Alt+↓）：一次移动一步，页序只由页表表达。</summary>
        public bool MoveSelectedSlide(int delta)
        {
            var target = _selectedSlideIndex + delta;
            if (target < 0 || target >= _editor.Deck.Slides.Count)
            {
                Hint(delta < 0 ? "已经是第一张幻灯片" : "已经是最后一张幻灯片");
                return false;
            }
            var before = _selectedSlideIndex;
            MoveSlideTo(before, target);
            return _selectedSlideIndex == target;
        }

        private void OpenThumbMenu(double x, double y)
        {
            var many = _editor.Deck.Slides.Count > 1;
            var items = new List<MenuItem>
            {
                Item("cut", "剪切", () => RunAction("cut"), "Ctrl+X", true, false, "scissors"),
                Item("copy", "复制", () => RunAction("copy"), "Ctrl+C", true, false, "copy"),
                Item("paste", "粘贴", () => RunAction("paste"), "Ctrl+V", _slideClip != null, false, "clipboard"),
                Sep(),
                Item("newSlide", "新建幻灯片", () => RunAction("newSlide"), "Ctrl+M", true, false, "slide-plus"),
                Item("duplicateSlide", "复制幻灯片", () => RunAction("duplicateSlide"), "Ctrl+D"),
                Item("deleteSlide", "删除幻灯片", () => RunAction("deleteSlide"), "Delete", many, false, "trash-2"),
                Item("hideSlide", CurrentSlide != null && CurrentSlide.Hidden ? "取消隐藏幻灯片" : "隐藏幻灯片", () => RunAction("hideSlide"), null, _extras != null, false, "minus-circle"),
                Sep(),
                new MenuItem { Header = true, Label = "版式" },
            };
            var current = CurrentSlide?.Layout;
            for (var i = 0; i < LayoutChoices.Length; i++)
            {
                var index = i;
                items.Add(Item("layout:" + i, LayoutChoices[i].Name, () => RunAction("layout:" + index), null, true, current == LayoutChoices[i].Kind));
            }
            items.Add(Sep());
            items.Add(Item("moveUp", "上移", () => MoveSelectedSlide(-1), "Alt+↑", _selectedSlideIndex > 0, false, "arrow-up"));
            items.Add(Item("moveDown", "下移", () => MoveSelectedSlide(1), "Alt+↓", _selectedSlideIndex < _editor.Deck.Slides.Count - 1, false, "arrow-down"));
            OpenContextMenu("thumbMenu", x, y, items);
        }

        // ================================================================ 画布

        private void DrawCanvas(Surface s)
        {
            var slide = CurrentSlide;
            var deck = _editor.Deck;
            Hit(_canvasArea, "canvas", e => CanvasPointer(e));
            s.ClipPush(_canvasArea);
            s.Fill(_canvasArea, C(Tokens.Workspace));
            var page = _transform.SlideRect;
            s.Shadow(page, Tokens.CardShadow, 0);
            if (_masterView)
            {
                DrawMasterPreview(s, _transform);
                s.Stroke(page.Inflate(0.5), C(Tokens.Border), 1);
                s.ClipPop();
                DrawCanvasScrollBars(s);
                return;
            }
            if (slide != null)
            {
                SlideRenderer.PaintSlide(s, _transform, slide, deck.Theme, Media(), new SlideRenderer.PaintOptions
                {
                    PlaceholderHints = true,
                    SkipTextOf = _textEdit?.ObjectId,
                    BoundsOverride = _preview.Count > 0 ? _preview : null,
                    RotationOverride = _previewRotation.Count > 0 ? _previewRotation : null,
                    EditingCellRow = _textEdit != null && _textEdit.IsCell ? _textEdit.CellRow : -1,
                    EditingCellColumn = _textEdit != null && _textEdit.IsCell ? _textEdit.CellColumn : -1,
                    EditingCellParagraphs = _textEdit != null && _textEdit.IsCell ? _editingParagraphs : null,
                });
                s.Stroke(page.Inflate(0.5), C(Tokens.Border), 1);

                // 对象命中区（按叠放次序登记，后登记者在上层）。待插入状态下不登记：整块画布都用来画新形状。
                if (_insertTool == null)
                    foreach (var o in slide.Objects)
                    {
                        var r = _transform.Map(BoundsOf(o));
                        if (o.IsLine || r.W < 8 || r.H < 8) r = new Rect(r.X - 6, r.Y - 6, r.W + 12, r.H + 12);
                        // 旋转过的对象：命中区取转过之后的外接范围，精确判定在 HitObjectAt 里做。
                        if (!o.IsLine && Math.Abs(RotationOf(o) % 360) > 0.01) r = FrameDiff.RotatedBounds(r, (r.X + r.W / 2, r.Y + r.H / 2), RotationOf(o));
                        var id = o.Id;
                        Hit(r, "object:" + id, e => CanvasPointer(e, id));
                    }

                DrawFindHighlight(s, slide);
                DrawSelection(s, slide);
                if (_textEdit != null) DrawTextEditor(s);
            }

            // 拖动中的辅助图形：对齐参考线、框选框、待插入形状的轮廓。
            if (_drag.GuideX.HasValue) SlideRenderer.DashedRect(s, new Rect(_drag.GuideX.Value, page.Y, 1, page.H), C(Tokens.StatusRed), 4, 3);
            if (_drag.GuideY.HasValue) SlideRenderer.DashedRect(s, new Rect(page.X, _drag.GuideY.Value, page.W, 1), C(Tokens.StatusRed), 4, 3);
            if (_drag.Mode == DragMode.Marquee)
            {
                var m = DragRect();
                s.Fill(m, Argb.WithAlpha(C(Tokens.Brand), 0.10));
                s.Stroke(m, C(Tokens.Brand), 1);
            }
            if (_drag.Mode == DragMode.Insert && _insertTool != null && Moved(4))
            {
                var color = C(Tokens.Action);
                if (_insertTool.Geometry == ShapeGeometry.Line || _insertTool.Geometry == ShapeGeometry.Arrow)
                    s.Path(new[] { (_drag.StartX, _drag.StartY), (_drag.CurX, _drag.CurY) }, color, 1.5);
                else if (_insertTool.Geometry == ShapeGeometry.Ellipse)
                {
                    var m = DragRect();
                    var pts = new List<(double, double)>(49);
                    for (var i = 0; i <= 48; i++)
                        pts.Add((m.X + m.W / 2 + Math.Cos(Math.PI * 2 * i / 48) * m.W / 2, m.Y + m.H / 2 + Math.Sin(Math.PI * 2 * i / 48) * m.H / 2));
                    s.Path(pts, color, 1.5);
                }
                else s.Stroke(DragRect(), color, 1.5);
            }
            s.ClipPop();
            DrawCanvasScrollBars(s);
        }

        private Rect DragRect() => new Rect(Math.Min(_drag.StartX, _drag.CurX), Math.Min(_drag.StartY, _drag.CurY),
            Math.Abs(_drag.CurX - _drag.StartX), Math.Abs(_drag.CurY - _drag.StartY));

        private bool Moved(double threshold) =>
            Math.Abs(_drag.CurX - _drag.StartX) >= threshold || Math.Abs(_drag.CurY - _drag.StartY) >= threshold;

        private void DrawCanvasScrollBars(Surface s)
        {
            var contentW = _transform.Width + CanvasMargin * 2;
            var contentH = _transform.Height + CanvasMargin * 2;
            if (contentH > _canvasArea.H + 0.5)
                ScrollBar.Draw(s, new Rect(_canvasArea.Right - 10, _canvasArea.Y + 2, 8, _canvasArea.H - 14), _canvasArea.H, contentH, _scrollY, false);
            if (contentW > _canvasArea.W + 0.5)
            {
                // 横向滚动条：复用纵向滚动条的画法（细长圆角滑块）。
                var track = new Rect(_canvasArea.X + 2, _canvasArea.Bottom - 10, _canvasArea.W - 14, 8);
                var thumbW = Math.Max(24, track.W * _canvasArea.W / contentW);
                var tx = track.X + (track.W - thumbW) * (_scrollX / Math.Max(1, contentW - _canvasArea.W));
                s.Fill(new Rect(tx, track.Y + 1, thumbW, 6), C(Tokens.TextPlaceholder), 3);
            }
        }

        /// <summary>母版预览：按母版当前的标题 / 正文字号与配色映射画一页样张（只读，基线 B-R26）。</summary>
        private void DrawMasterPreview(Surface s, CanvasTransform t)
        {
            var theme = _editor.Deck.Theme;
            var page = t.SlideRect;
            s.Fill(page, Tokens.Parse(theme.BackgroundColor));
            s.ClipPush(page);
            var titleBox = t.Map(Edit.Session.PlaceholderReconciler.DefaultBounds(SlideLayoutKind.TitleAndContent, PlaceholderCapability.Title, _editor.Deck.Size));
            var bodyBox = t.Map(Edit.Session.PlaceholderReconciler.DefaultBounds(SlideLayoutKind.TitleAndContent, PlaceholderCapability.Body, _editor.Deck.Size));
            SlideRenderer.DashedRect(s, titleBox, C(Tokens.StatusGray));
            SlideRenderer.DashedRect(s, bodyBox, C(Tokens.StatusGray));
            SlideRenderer.DrawLayout(s, SlideTextLayout.Build(titleBox, SlideObjectKind.Placeholder, PlaceholderCapability.Title,
                new[] { new TextParagraph("单击此处编辑母版标题样式") }, theme, t.Scale));
            var levels = new[] { "编辑母版文本样式", "第二级", "第三级", "第四级", "第五级" };
            var paragraphs = new List<TextParagraph>(5);
            for (var i = 0; i < levels.Length; i++) paragraphs.Add(new TextParagraph(levels[i], i + 1, true));
            SlideRenderer.DrawLayout(s, SlideTextLayout.Build(bodyBox, SlideObjectKind.Placeholder, PlaceholderCapability.Body, paragraphs, theme, t.Scale));
            s.ClipPop();
        }

        // ---------------------------------------------------------------- 选中框与手柄

        private static readonly string[] HandleNames = { "nw", "n", "ne", "e", "se", "s", "sw", "w" };

        private static (double X, double Y) HandlePoint(Rect r, string handle) => handle switch
        {
            "nw" => (r.X, r.Y), "n" => (r.X + r.W / 2, r.Y), "ne" => (r.Right, r.Y), "e" => (r.Right, r.Y + r.H / 2),
            "se" => (r.Right, r.Bottom), "s" => (r.X + r.W / 2, r.Bottom), "sw" => (r.X, r.Bottom), _ => (r.X, r.Y + r.H / 2),
        };

        private void DrawSelection(Surface s, Slide slide)
        {
            var objects = SelectedObjects();
            if (objects.Count == 0) return;
            var editingId = _textEdit?.ObjectId;
            var single = objects.Count == 1;
            foreach (var o in objects)
            {
                var r = _transform.Map(BoundsOf(o));
                if (o.Id == editingId) continue;       // 编辑中的对象由编辑层画虚线框
                if (o.IsLine)
                {
                    var (from, to) = SlideRenderer.LineEnds(r, o.FlipH, o.FlipV);
                    DrawHandle(s, from.X, from.Y);
                    DrawHandle(s, to.X, to.Y);
                    if (single && _insertTool == null)
                    {
                        Hit(new Rect(from.X - 7, from.Y - 7, 14, 14), "resize:start", e => OnHandlePointer("start", e));
                        Hit(new Rect(to.X - 7, to.Y - 7, 14, 14), "resize:end", e => OnHandlePointer("end", e));
                    }
                    continue;
                }
                var deg = RotationOf(o);
                if (Math.Abs(deg % 360) < 0.01) s.Stroke(r.Inflate(0.5), C(Tokens.TextCaption), 1);
                else
                {
                    // 旋转过的对象：选中框跟着转。
                    var f = r.Inflate(0.5);
                    s.Path(new[] { Turn(r, f.X, f.Y, deg), Turn(r, f.Right, f.Y, deg), Turn(r, f.Right, f.Bottom, deg), Turn(r, f.X, f.Bottom, deg) },
                        C(Tokens.TextCaption), 1, true);
                }
                if (single && _insertTool == null && o.Kind != SlideObjectKind.Table)
                {
                    // 旋转手柄：上边中点外侧的小圆，用细线连到选中框。
                    var top = Turn(r, r.X + r.W / 2, r.Y, deg);
                    var knob = Turn(r, r.X + r.W / 2, r.Y - RotateHandleGap, deg);
                    s.Path(new[] { top, knob }, C(Tokens.TextCaption), 1);
                    s.Ellipse(new Rect(knob.X - 6, knob.Y - 6, 12, 12), C(Tokens.TextCaption));
                    s.Ellipse(new Rect(knob.X - 5, knob.Y - 5, 10, 10), Argb.FromHex("#FFFFFF"));
                }
                foreach (var h in HandleNames)
                {
                    // 对象太小时只保留四个角的手柄，避免手柄把对象整个盖住。
                    if ((r.W < 28 && (h == "n" || h == "s")) || (r.H < 28 && (h == "e" || h == "w"))) continue;
                    var (hx, hy) = HandlePoint(r, h);
                    (hx, hy) = Turn(r, hx, hy, deg);
                    DrawHandle(s, hx, hy);
                }
            }
            if (!single || _insertTool != null) return;
            var primary = objects[0];
            if (primary.IsLine || primary.Id == editingId) return;
            var box = _transform.Map(BoundsOf(primary));
            var turn = RotationOf(primary);
            foreach (var h in HandleNames)
            {
                if ((box.W < 28 && (h == "n" || h == "s")) || (box.H < 28 && (h == "e" || h == "w"))) continue;
                var (hx, hy) = HandlePoint(box, h);
                (hx, hy) = Turn(box, hx, hy, turn);
                var name = h;
                Hit(new Rect(hx - 6, hy - 6, 12, 12), "resize:" + h, e => OnHandlePointer(name, e));
            }
            if (primary.Kind == SlideObjectKind.Table) return;   // 表格不旋转（与 PowerPoint 一致）
            var grip = Turn(box, box.X + box.W / 2, box.Y - RotateHandleGap, turn);
            Hit(new Rect(grip.X - 8, grip.Y - 8, 16, 16), "rotate", OnRotatePointer);
        }

        /// <summary>
        /// 拖旋转手柄：角度取“对象中心 → 指针”的方向（正上方为 0°，顺时针为正）。
        /// 默认吸附到 15° 的整数倍（差 4° 以内），按住 Shift 强制 15° 一档，按住 Alt 不吸附。
        /// </summary>
        private void OnRotatePointer(InputEvent e)
        {
            var obj = PrimaryObject;
            if (obj == null) return;
            switch (e.Kind)
            {
                case InputEventKind.Scroll: CanvasScroll(e); return;
                case InputEventKind.PointerDown:
                    if (e.Button != 0) return;
                    if (_textEdit != null) CommitTextEdit();
                    _drag.Mode = DragMode.Rotate;
                    _drag.Target = obj.Id;
                    _drag.StartX = _drag.CurX = e.X; _drag.StartY = _drag.CurY = e.Y;
                    BuildDirty = true;
                    return;
                case InputEventKind.PointerMove:
                    if (_drag.Mode != DragMode.Rotate) return;
                    _drag.CurX = e.X; _drag.CurY = e.Y;
                    _previewRotation[obj.Id] = AngleFromPointer(obj, e);
                    BuildDirty = true;
                    return;
                case InputEventKind.PointerUp:
                    if (_drag.Mode != DragMode.Rotate) return;
                    _drag.CurX = e.X; _drag.CurY = e.Y;
                    _drag.Mode = DragMode.None;
                    _previewRotation.Clear();
                    BuildDirty = true;
                    var slide = CurrentSlide;
                    if (slide == null || _extras == null || !Moved(0.5)) return;
                    var result = _extras.SetObjectRotation(slide.Id, obj.Id, AngleFromPointer(obj, e));
                    Note(result.Ok ? "已旋转到 " + Math.Round(FindObject(obj.Id)?.RotationDeg ?? 0) + "°" : result.Message, result.Ok);
                    return;
            }
        }

        private double AngleFromPointer(SlideObject obj, InputEvent e)
        {
            var r = _transform.Map(BoundsOf(obj));
            double dx = e.X - (r.X + r.W / 2), dy = e.Y - (r.Y + r.H / 2);
            if (Math.Abs(dx) + Math.Abs(dy) < 1) return obj.RotationDeg;
            var deg = (Math.Atan2(dx, -dy) * 180 / Math.PI + 360) % 360;
            if (e.Alt) return deg;
            var snapped = Math.Round(deg / 15) * 15;
            if (e.Shift || Math.Abs(snapped - deg) <= 4) deg = snapped % 360;
            return deg;
        }

        /// <summary>向右 / 向左旋转 90°（所选对象逐个转）。</summary>
        private void RotateSelected(double delta)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null) return;
            var any = false;
            foreach (var o in SelectedObjects())
            {
                if (o.IsLine || o.Kind == SlideObjectKind.Table) continue;
                var r = _extras.SetObjectRotation(slide.Id, o.Id, o.RotationDeg + delta);
                if (!r.Ok) { Note(r.Message, false); return; }
                any = true;
            }
            if (any) Note(delta > 0 ? "已向右旋转 90°" : "已向左旋转 90°");
            BuildDirty = true;
        }

        private static void DrawHandle(Surface s, double x, double y)
        {
            s.Ellipse(new Rect(x - 5, y - 5, 10, 10), Tokens.Parse(Tokens.TextCaption));
            s.Ellipse(new Rect(x - 4, y - 4, 8, 8), Argb.FromHex("#FFFFFF"));
        }

        // ---------------------------------------------------------------- 命中判定

        private static double DistanceToSegment(double px, double py, (double X, double Y) a, (double X, double Y) b)
        {
            var dx = b.X - a.X; var dy = b.Y - a.Y;
            var len2 = dx * dx + dy * dy;
            var t = len2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - a.X) * dx + (py - a.Y) * dy) / len2));
            var cx = a.X + dx * t; var cy = a.Y + dy * t;
            return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        }

        /// <summary>画布坐标处最上层的对象（直线按离线段的距离判定，其余按外接矩形）。</summary>
        private SlideObject HitObjectAt(double x, double y)
        {
            var slide = CurrentSlide;
            if (slide == null) return null;
            for (var i = slide.Objects.Count - 1; i >= 0; i--)
            {
                var o = slide.Objects[i];
                var r = _transform.Map(BoundsOf(o));
                if (o.IsLine)
                {
                    var (from, to) = SlideRenderer.LineEnds(r, o.FlipH, o.FlipV);
                    if (DistanceToSegment(x, y, from, to) <= 6) return o;
                    continue;
                }
                var hit = r.W < 8 || r.H < 8 ? r.Inflate(4) : r;
                // 旋转过的对象：把指针位置反向转回对象自己的坐标再判。
                var (lx, ly) = Turn(r, x, y, -RotationOf(o));
                if (hit.Contains(lx, ly)) return o;
            }
            return null;
        }

        // ---------------------------------------------------------------- 画布指针

        private void CanvasPointer(InputEvent e, Guid? hinted = null)
        {
            switch (e.Kind)
            {
                case InputEventKind.Scroll: CanvasScroll(e); return;
                case InputEventKind.PointerDown: CanvasDown(e, hinted); return;
                case InputEventKind.PointerMove: CanvasMove(e); return;
                case InputEventKind.PointerUp: CanvasUp(e); return;
            }
        }

        private void CanvasScroll(InputEvent e)
        {
            if (e.PrimaryModifier)
            {
                SetZoom(EffectiveZoom * (e.DeltaY > 0 ? 1.1 : 1 / 1.1));
                return;
            }
            var contentH = _transform.Height + CanvasMargin * 2;
            var contentW = _transform.Width + CanvasMargin * 2;
            if (e.Shift && contentW > _canvasArea.W + 0.5)
            {
                _scrollX -= e.DeltaY * 0.4;
                UpdateTransform();
                BuildDirty = true;
                return;
            }
            if (contentH > _canvasArea.H + 0.5)
            {
                var before = _scrollY;
                _scrollY -= e.DeltaY * 0.4;
                UpdateTransform();
                if (Math.Abs(before - _scrollY) > 0.01) { BuildDirty = true; return; }
            }
            // 整页都看得见（或已滚到头）：滚轮翻页，与 PowerPoint 普通视图一致。
            if (_textEdit != null || _masterView) return;
            var next = _selectedSlideIndex + (e.DeltaY < 0 ? 1 : -1);
            if (next < 0 || next >= _editor.Deck.Slides.Count) return;
            var domain = _domain;
            SelectSlide(next);
            _domain = domain;
            if (contentH > _canvasArea.H + 0.5) { _scrollY = e.DeltaY < 0 ? 0 : contentH; UpdateTransform(); }
        }

        private void CanvasDown(InputEvent e, Guid? hinted)
        {
            _popup = null;
            if (_masterView) return;
            var slide = CurrentSlide;
            if (slide == null) return;
            _domain = Domain.Canvas;
            _drag.StartX = _drag.CurX = e.X;
            _drag.StartY = _drag.CurY = e.Y;
            _drag.GuideX = _drag.GuideY = null;
            _drag.ToggleOnUp = false;
            _drag.Start.Clear();
            BuildDirty = true;

            if (_insertTool != null)
            {
                if (e.Button != 0) { _insertTool = null; return; }
                if (_textEdit != null) CommitTextEdit();
                _drag.Mode = DragMode.Insert;
                return;
            }

            var obj = HitObjectAt(e.X, e.Y);
            // 程序化点击（按命中键点对象中心）在直线的外接框里可能离线段稍远：按登记的对象算。
            if (obj == null && hinted.HasValue && !(FindObject(hinted)?.IsLine ?? true)) obj = FindObject(hinted);
            if (_textEdit != null) CommitTextEdit();

            if (_painter != null && e.Button == 0)
            {
                if (obj != null) ApplyPainter(obj);
                else { _painter = null; Note("已取消格式刷"); }
                _drag.Mode = DragMode.None;
                return;
            }

            var additive = e.PrimaryModifier || e.Shift;
            if (obj == null)
            {
                FocusKey = "canvas";
                if (!additive) _selection.Clear();
                _drag.Additive = additive;
                _drag.Mode = e.Button == 0 ? DragMode.MarqueePending : DragMode.None;
                return;
            }

            FocusKey = "object:" + obj.Id;
            if (e.Button == 1)
            {
                // 右键：点在未选中的对象上先选中它；点在已选中的对象上保持当前（多选）选择。
                if (!_selection.Contains(obj.Id)) { _selection.Clear(); _selection.Add(obj.Id); }
                _drag.Mode = DragMode.None;
                return;
            }

            var dbl = e.IsDoubleClick || (_lastClickObject == obj.Id && e.Time - _lastClickAt <= DoubleClickInterval
                && Math.Abs(e.X - _lastClickX) < 5 && Math.Abs(e.Y - _lastClickY) < 5);
            _lastClickObject = obj.Id;
            _lastClickAt = e.Time;
            _lastClickX = e.X; _lastClickY = e.Y;
            if (dbl && obj.Kind == SlideObjectKind.Table && !additive)
            {
                // 双击表格：进入双击处那个单元格的文字编辑。
                var cell = CellAt(obj, e.X, e.Y);
                if (cell != null && BeginCellEdit(obj.Id, cell.Row, cell.Column))
                {
                    PlaceCaretAt(e.X, e.Y, false);
                    _lastClickAt = double.MinValue;
                    _drag.Mode = DragMode.None;
                    return;
                }
            }
            if (dbl && obj.IsTextBearing && !additive)
            {
                // 双击进入文本编辑（基线 B-R10）；光标落在双击的位置。
                _selection.Clear();
                _selection.Add(obj.Id);
                BeginTextEdit(obj.Id);
                PlaceCaretAt(e.X, e.Y, false);
                _lastClickAt = double.MinValue;
                _drag.Mode = DragMode.None;
                return;
            }

            if (additive)
            {
                if (_selection.Contains(obj.Id)) _drag.ToggleOnUp = true;
                else _selection.Add(obj.Id);
            }
            else if (!_selection.Contains(obj.Id))
            {
                _selection.Clear();
                _selection.Add(obj.Id);
            }
            else
            {
                // 已选中的对象再点一下：把它提为主选对象（多选时手柄与属性面板跟着走）。
                _selection.Remove(obj.Id);
                _selection.Add(obj.Id);
            }
            _drag.Target = obj.Id;
            _drag.Mode = DragMode.Pending;
            foreach (var o in SelectedObjects()) _drag.Start[o.Id] = o.Bounds;
        }

        private void CanvasMove(InputEvent e)
        {
            if (_drag.Mode == DragMode.None) return;
            _drag.CurX = e.X; _drag.CurY = e.Y;
            switch (_drag.Mode)
            {
                case DragMode.Pending:
                    if (!Moved(3)) return;
                    _drag.Mode = DragMode.Move;
                    _drag.ToggleOnUp = false;
                    UpdateMovePreview(e);
                    break;
                case DragMode.Move:
                    UpdateMovePreview(e);
                    break;
                case DragMode.MarqueePending:
                    if (Moved(3)) _drag.Mode = DragMode.Marquee;
                    break;
            }
            BuildDirty = true;
        }

        /// <summary>拖动预览：整组对象跟着指针走；Shift 锁定水平 / 垂直；靠近页面中线或边缘时吸附并显示参考线。文稿在抬手时才改。</summary>
        private void UpdateMovePreview(InputEvent e)
        {
            var dx = (e.X - _drag.StartX) / _transform.Scale;
            var dy = (e.Y - _drag.StartY) / _transform.Scale;
            if (e.Shift) { if (Math.Abs(dx) >= Math.Abs(dy)) dy = 0; else dx = 0; }
            _drag.GuideX = _drag.GuideY = null;
            if (_drag.Start.Count > 0 && !e.Alt)
            {
                long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
                foreach (var b in _drag.Start.Values)
                {
                    minX = Math.Min(minX, b.X); minY = Math.Min(minY, b.Y);
                    maxX = Math.Max(maxX, b.X + b.Cx); maxY = Math.Max(maxY, b.Y + b.Cy);
                }
                var size = _editor.Deck.Size;
                var tol = 5 / _transform.Scale;
                foreach (var (edge, target) in new[] { ((minX + maxX) / 2.0, size.Cx / 2.0), ((double)minX, 0.0), ((double)maxX, (double)size.Cx) })
                    if (Math.Abs(edge + dx - target) <= tol) { dx = target - edge; _drag.GuideX = _transform.OffsetX + target * _transform.Scale; break; }
                foreach (var (edge, target) in new[] { ((minY + maxY) / 2.0, size.Cy / 2.0), ((double)minY, 0.0), ((double)maxY, (double)size.Cy) })
                    if (Math.Abs(edge + dy - target) <= tol) { dy = target - edge; _drag.GuideY = _transform.OffsetY + target * _transform.Scale; break; }
            }
            _preview.Clear();
            foreach (var kv in _drag.Start)
                _preview[kv.Key] = new SlideRect(kv.Value.X + (long)Math.Round(dx), kv.Value.Y + (long)Math.Round(dy), kv.Value.Cx, kv.Value.Cy);
        }

        private void CanvasUp(InputEvent e)
        {
            var mode = _drag.Mode;
            _drag.CurX = e.X; _drag.CurY = e.Y;
            _drag.Mode = DragMode.None;
            _drag.GuideX = _drag.GuideY = null;
            BuildDirty = true;
            var slide = CurrentSlide;
            if (slide == null) { _preview.Clear(); return; }

            if (e.Button == 1)
            {
                if (!_masterView) OpenCanvasMenu(e.X, e.Y);
                return;
            }

            switch (mode)
            {
                case DragMode.Pending:
                {
                    // 只是点了一下（没有拖动）。测试脚本可能不发 Move 直接在别处抬手：按一次拖动处理。
                    if (Moved(3)) { UpdateMovePreview(e); goto case DragMode.Move; }
                    if (_drag.ToggleOnUp) _selection.Remove(_drag.Target);
                    else if (!e.PrimaryModifier && !e.Shift && _selection.Count > 1) { _selection.Clear(); _selection.Add(_drag.Target); }
                    break;
                }
                case DragMode.Move:
                {
                    var moved = _preview.ToList();
                    _preview.Clear();
                    if (moved.Count == 0) break;
                    if (e.PrimaryModifier && _extras != null)
                    {
                        // Ctrl+拖动：在落点留下一份副本，原对象不动。
                        var first = moved[0];
                        var origin = _drag.Start[first.Key];
                        var copies = _extras.InsertObjectCopies(slide.Id, SelectedObjects(), first.Value.X - origin.X, first.Value.Y - origin.Y);
                        Note(copies.Message, copies.Ok);
                        if (copies.Ok) { _selection.Clear(); _selection.AddRange(copies.AffectedObjectIds); }
                        break;
                    }
                    CommitBounds(slide, moved, null);
                    break;
                }
                case DragMode.Marquee:
                {
                    var m = DragRect();
                    if (!_drag.Additive) _selection.Clear();
                    foreach (var o in slide.Objects)
                    {
                        var r = _transform.Map(o.Bounds);
                        // 框选：整个对象落在框内才算选中（与 PowerPoint 一致）。
                        if (r.X >= m.X && r.Right <= m.Right && r.Y >= m.Y && r.Bottom <= m.Bottom && !_selection.Contains(o.Id))
                            _selection.Add(o.Id);
                    }
                    if (_selection.Count > 0) FocusKey = "object:" + _selection[_selection.Count - 1];
                    break;
                }
                case DragMode.Insert:
                    FinishInsert(slide);
                    break;
            }
        }

        private void CommitBounds(Slide slide, List<KeyValuePair<Guid, SlideRect>> bounds, string mergeKey)
        {
            EditResult result;
            if (_extras != null) result = _extras.SetObjectsBounds(slide.Id, bounds, mergeKey);
            else
            {
                result = null;
                foreach (var kv in bounds)
                    result = _editor.SetObjectStyle(new ObjectStyleRequest { SlideId = slide.Id, ObjectId = kv.Key, Bounds = kv.Value });
            }
            if (result != null && !result.Ok) Note(result.Message, false);
            BuildDirty = true;
        }

        /// <summary>待插入状态下在画布上抬手：拖动 ≥4px 按拖出的框插入，否则按默认尺寸插入（基线 B-R09）；插入后为对象选中态。</summary>
        private void FinishInsert(Slide slide)
        {
            var tool = _insertTool;
            if (tool == null) return;
            var line = tool.Geometry == ShapeGeometry.Line || tool.Geometry == ShapeGeometry.Arrow;
            SlideRect bounds;
            bool flipH = false, flipV = false;
            if (Moved(4))
            {
                var m = DragRect();
                bounds = new SlideRect(_transform.ToEmuX(m.X), _transform.ToEmuY(m.Y),
                    Math.Max(line ? 0 : EmuPerPixel * 4, _transform.ToEmuLength(m.W)), Math.Max(line ? 0 : EmuPerPixel * 4, _transform.ToEmuLength(m.H)));
                flipH = _drag.CurX < _drag.StartX;
                flipV = _drag.CurY < _drag.StartY;
            }
            else
            {
                var x = _transform.ToEmuX(_drag.StartX);
                var y = _transform.ToEmuY(_drag.StartY);
                bounds = tool.Kind == SlideObjectKind.TextBox ? new SlideRect(x, y, 4572000, 461665)
                    : line ? new SlideRect(x, y, 1828800, 0)
                    : new SlideRect(x, y, 1828800, 1371600);
            }
            InsertAt(slide, tool, bounds, flipH, flipV);
        }

        private void InsertAt(Slide slide, InsertTool tool, SlideRect bounds, bool flipH, bool flipV)
        {
            var result = _editor.InsertObject(slide.Id, tool.Kind, tool.Geometry, bounds);
            _insertTool = null;
            if (!result.Ok) { Note(result.Message, false); return; }
            var id = result.AffectedObjectIds.Count > 0 ? result.AffectedObjectIds[0] : Guid.Empty;
            if ((flipH || flipV) && _extras != null && id != Guid.Empty)
                _extras.SetObjectFlip(slide.Id, id, bounds, flipH, flipV);
            SelectObject(id);
            Note(result.Message, true);
        }

        // ---------------------------------------------------------------- 缩放手柄

        private void OnHandlePointer(string handle, InputEvent e)
        {
            var obj = PrimaryObject;
            if (obj == null) return;
            switch (e.Kind)
            {
                case InputEventKind.Scroll: CanvasScroll(e); return;
                case InputEventKind.PointerDown:
                    if (e.Button != 0) return;
                    if (_textEdit != null) CommitTextEdit();
                    _drag.Mode = DragMode.Resize;
                    _drag.Handle = handle;
                    _drag.Target = obj.Id;
                    _drag.StartX = _drag.CurX = e.X; _drag.StartY = _drag.CurY = e.Y;
                    _drag.Start.Clear();
                    _drag.Start[obj.Id] = obj.Bounds;
                    BuildDirty = true;
                    return;
                case InputEventKind.PointerMove:
                    if (_drag.Mode != DragMode.Resize) return;
                    _drag.CurX = e.X; _drag.CurY = e.Y;
                    if (!obj.IsLine) _preview[obj.Id] = ResizedBounds(obj, e);
                    else
                    {
                        var (b, _, __) = LineFromDrag(obj, e);
                        _preview[obj.Id] = b;
                    }
                    BuildDirty = true;
                    return;
                case InputEventKind.PointerUp:
                    if (_drag.Mode != DragMode.Resize) return;
                    _drag.CurX = e.X; _drag.CurY = e.Y;
                    _drag.Mode = DragMode.None;
                    _preview.Clear();
                    BuildDirty = true;
                    var slide = CurrentSlide;
                    if (slide == null || !Moved(0.5)) return;
                    if (obj.IsLine)
                    {
                        var (b, fh, fv) = LineFromDrag(obj, e);
                        var r = _extras?.SetObjectFlip(slide.Id, obj.Id, b, fh, fv);
                        if (r != null && !r.Ok) Note(r.Message, false);
                        return;
                    }
                    var result = _editor.SetObjectStyle(new ObjectStyleRequest { SlideId = slide.Id, ObjectId = obj.Id, Bounds = ResizedBounds(obj, e) });
                    if (!result.Ok) Note(result.Message, false);
                    return;
            }
        }

        /// <summary>
        /// 按手柄与指针位移算出新的位置尺寸。图片拖四角时保持宽高比（Shift 对其它对象同样锁定比例）；
        /// 最小 0.06 英寸，避免把对象拖成不可见。
        /// </summary>
        private SlideRect ResizedBounds(SlideObject obj, InputEvent e)
        {
            var b = _drag.Start.TryGetValue(obj.Id, out var start) ? start : obj.Bounds;
            var handle = _drag.Handle ?? "se";
            // 旋转过的对象：指针位移先转回对象自己的坐标，拉的就是手柄所在的那条边。
            var turned = Math.Abs(obj.RotationDeg % 360) > 0.01;
            double px = e.X - _drag.StartX, py = e.Y - _drag.StartY;
            if (turned)
            {
                var back = -obj.RotationDeg * Math.PI / 180;
                (px, py) = (px * Math.Cos(back) - py * Math.Sin(back), px * Math.Sin(back) + py * Math.Cos(back));
            }
            var dx = _transform.ToEmuLength(px);
            var dy = _transform.ToEmuLength(py);
            var min = (long)(0.06 * SlideRect.EmuPerInch);
            long x = b.X, y = b.Y, cx = b.Cx, cy = b.Cy;
            if (handle.Contains("e")) cx = Math.Max(min, b.Cx + dx);
            if (handle.Contains("s")) cy = Math.Max(min, b.Cy + dy);
            if (handle.Contains("w")) cx = Math.Max(min, b.Cx - dx);
            if (handle.Contains("n")) cy = Math.Max(min, b.Cy - dy);
            var corner = handle.Length == 2;
            if (corner && b.Cx > 0 && b.Cy > 0 && (obj.Kind == SlideObjectKind.Picture ? !e.Shift : e.Shift))
            {
                var ratio = (double)b.Cx / b.Cy;
                if ((double)cx / b.Cx >= (double)cy / b.Cy) cy = Math.Max(min, (long)Math.Round(cx / ratio));
                else cx = Math.Max(min, (long)Math.Round(cy * ratio));
            }
            if (handle.Contains("w")) x = b.X + b.Cx - cx;
            if (handle.Contains("n")) y = b.Y + b.Cy - cy;
            if (turned)
            {
                // 对边在画面上保持不动：新中心 = 旧中心 + 把“未旋转坐标里的中心位移”转到画面方向。
                double sx = x + cx / 2.0 - (b.X + b.Cx / 2.0), sy = y + cy / 2.0 - (b.Y + b.Cy / 2.0);
                var rad = obj.RotationDeg * Math.PI / 180;
                double ncx = b.X + b.Cx / 2.0 + sx * Math.Cos(rad) - sy * Math.Sin(rad), ncy = b.Y + b.Cy / 2.0 + sx * Math.Sin(rad) + sy * Math.Cos(rad);
                x = (long)Math.Round(ncx - cx / 2.0); y = (long)Math.Round(ncy - cy / 2.0);
            }
            return new SlideRect(x, y, cx, cy);
        }

        /// <summary>拖动直线端点：另一端不动，由两个端点反推外接框与翻转。Shift 锁定到 45° 的整数倍。</summary>
        private (SlideRect Bounds, bool FlipH, bool FlipV) LineFromDrag(SlideObject obj, InputEvent e)
        {
            var b = _drag.Start.TryGetValue(obj.Id, out var start) ? start : obj.Bounds;
            double x1 = obj.FlipH ? b.X + b.Cx : b.X, x2 = obj.FlipH ? b.X : b.X + b.Cx;
            double y1 = obj.FlipV ? b.Y + b.Cy : b.Y, y2 = obj.FlipV ? b.Y : b.Y + b.Cy;
            var px = (double)_transform.ToEmuX(e.X); var py = (double)_transform.ToEmuY(e.Y);
            var moveStart = _drag.Handle == "start";
            var ax = moveStart ? x2 : x1; var ay = moveStart ? y2 : y1;
            if (e.Shift)
            {
                var ang = Math.Round(Math.Atan2(py - ay, px - ax) / (Math.PI / 4)) * (Math.PI / 4);
                var len = Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
                px = ax + Math.Cos(ang) * len; py = ay + Math.Sin(ang) * len;
            }
            if (moveStart) { x1 = px; y1 = py; } else { x2 = px; y2 = py; }
            if (Math.Abs(x2 - x1) + Math.Abs(y2 - y1) < EmuPerPixel * 2) x2 = x1 + EmuPerPixel * 2;
            return (new SlideRect((long)Math.Round(Math.Min(x1, x2)), (long)Math.Round(Math.Min(y1, y2)),
                (long)Math.Round(Math.Abs(x2 - x1)), (long)Math.Round(Math.Abs(y2 - y1))), x2 < x1, y2 < y1);
        }

        // ---------------------------------------------------------------- 右键菜单

        /// <summary>增删行列（正在编辑单元格时先提交文字；做完后回到对象选中态）。</summary>
        private void TableCommand(Guid objectId, TableEdit edit, int row, int column)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null) return;
            if (_textEdit != null) CommitTextEdit();
            var result = _extras.EditTable(slide.Id, objectId, edit, row, column);
            Note(result.Message, result.Ok);
            if (result.Ok) SelectObject(objectId);
            BuildDirty = true;
        }

        /// <summary>插入 rows × columns 的表格并选中。</summary>
        public bool InsertTable(int rows, int columns)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null || _masterView) return false;
            if (_textEdit != null) CommitTextEdit();
            _insertTool = null;
            var result = _extras.InsertTable(slide.Id, rows, columns);
            Note(result.Message, result.Ok);
            if (result.Ok && result.AffectedObjectIds != null && result.AffectedObjectIds.Count > 0) SelectObject(result.AffectedObjectIds[0]);
            BuildDirty = true;
            return result.Ok;
        }

        private void OpenCanvasMenu(double x, double y)
        {
            var obj = PrimaryObject;
            var items = new List<MenuItem>();
            if (obj != null)
            {
                items.Add(Item("cut", "剪切", () => RunAction("cut"), "Ctrl+X", true, false, "scissors"));
                items.Add(Item("copy", "复制", () => RunAction("copy"), "Ctrl+C", true, false, "copy"));
                items.Add(Item("paste", "粘贴", () => RunAction("paste"), "Ctrl+V", CanPaste, false, "clipboard"));
                items.Add(Item("duplicate", "复制一份", () => RunAction("duplicate"), "Ctrl+D"));
                items.Add(Sep());
                if (obj.IsTextBearing) items.Add(Item("editText", "编辑文字", () => { BeginTextEdit(obj.Id); BuildDirty = true; }, null, true, false, "type"));
                if (obj.Kind == SlideObjectKind.Table && obj.Table != null)
                {
                    // 表格：以右键所在的单元格为参照增删行列（右键点在表格外沿时取正在编辑的那一格，再不然取第一格）。
                    var at = CellAt(obj, x, y);
                    int row = at?.Row ?? (_textEdit != null && _textEdit.IsCell ? _textEdit.CellRow : 0);
                    int column = at?.Column ?? (_textEdit != null && _textEdit.IsCell ? _textEdit.CellColumn : 0);
                    var regular = !obj.Table.HasMergedCells;
                    items.Add(Item("cellEdit", "编辑单元格文字", () => { BeginCellEdit(obj.Id, row, column); BuildDirty = true; }, null, true, false, "type"));
                    items.Add(new MenuItem { Header = true, Label = "表格" });
                    items.Add(Item("table:rowAbove", "在上方插入行", () => TableCommand(obj.Id, TableEdit.InsertRowAbove, row, column), null, regular));
                    items.Add(Item("table:rowBelow", "在下方插入行", () => TableCommand(obj.Id, TableEdit.InsertRowBelow, row, column), null, regular));
                    items.Add(Item("table:colLeft", "在左侧插入列", () => TableCommand(obj.Id, TableEdit.InsertColumnLeft, row, column), null, regular));
                    items.Add(Item("table:colRight", "在右侧插入列", () => TableCommand(obj.Id, TableEdit.InsertColumnRight, row, column), null, regular));
                    items.Add(Item("table:rowDelete", "删除行", () => TableCommand(obj.Id, TableEdit.DeleteRow, row, column), null, regular && obj.Table.Rows.Count > 1));
                    items.Add(Item("table:colDelete", "删除列", () => TableCommand(obj.Id, TableEdit.DeleteColumn, row, column), null, regular && obj.Table.ColumnWidths.Count > 1));
                    items.Add(Sep());
                }
                items.Add(Item("order:front", "置于顶层", () => RunAction("order:front"), null, true, false, "chevrons-up"));
                items.Add(Item("order:back", "置于底层", () => RunAction("order:back"), null, true, false, "chevrons-down"));
                items.Add(Item("order:forward", "上移一层", () => RunAction("order:forward"), null, true, false, "arrow-up"));
                items.Add(Item("order:backward", "下移一层", () => RunAction("order:backward"), null, true, false, "arrow-down"));
                if (!obj.IsLine && obj.Kind != SlideObjectKind.Table)
                {
                    items.Add(Item("rotate:right", "向右旋转 90°", () => RunAction("rotate:right"), null, true, false, "rotate-cw"));
                    items.Add(Item("rotate:left", "向左旋转 90°", () => RunAction("rotate:left"), null, true, false, "rotate-ccw"));
                }
                items.Add(Sep());
                items.Add(Item("props", "设置形状格式…", () => { _showProps = true; BuildDirty = true; }, null, true, false, "panel-right"));
                items.Add(Item("delete", "删除", () => RunAction("delete"), "Delete", true, false, "trash-2"));
            }
            else
            {
                items.Add(Item("paste", "粘贴", () => RunAction("paste"), "Ctrl+V", CanPaste, false, "clipboard"));
                items.Add(Item("selectAll", "全选", () => RunAction("selectAll"), "Ctrl+A"));
                items.Add(Sep());
                items.Add(Item("newSlide", "新建幻灯片", () => RunAction("newSlide"), "Ctrl+M", true, false, "slide-plus"));
                items.Add(new MenuItem { Header = true, Label = "版式" });
                var current = CurrentSlide?.Layout;
                for (var i = 0; i < LayoutChoices.Length; i++)
                {
                    var index = i;
                    items.Add(Item("layout:" + i, LayoutChoices[i].Name, () => RunAction("layout:" + index), null, true, current == LayoutChoices[i].Kind));
                }
                items.Add(Sep());
                items.Add(Item("zoomFit", "适应窗口", () => RunAction("zoomFit"), null, true, false, "maximize"));
            }
            OpenContextMenu("canvasMenu", x, y, items);
        }

        // ---------------------------------------------------------------- 供自检与自动化使用的操作入口

        /// <summary>点击画布上的对象（命中区中心）。</summary>
        public bool ClickObject(Guid objectId) => Click("object:" + objectId);

        /// <summary>在画布上的一点按下并抬起（坐标为设计单位）；待插入状态下即按默认尺寸插入。</summary>
        public void ClickCanvasAt(double x, double y)
        {
            CanvasPointer(InputEvent.Down(x, y));
            CanvasPointer(InputEvent.Up(x, y));
            BuildDirty = true;
        }

        /// <summary>在画布上的一点按右键（打开该处的右键菜单）。</summary>
        public void RightClickCanvasAt(double x, double y)
        {
            CanvasPointer(InputEvent.RightDown(x, y));
            var up = InputEvent.Up(x, y); up.Button = 1;
            CanvasPointer(up);
            BuildDirty = true;
        }

        /// <summary>表格某个单元格在画布上的范围（供自检与自动化定位）；不存在时为空矩形。</summary>
        public Rect TableCellRect(Guid objectId, int row, int column)
        {
            foreach (var cell in TableCells(FindObject(objectId))) if (cell.Row == row && cell.Column == column) return cell.Box;
            return default;
        }

        /// <summary>在画布上从一点拖到另一点（按下、移动、抬起各一次）。</summary>
        public void DragCanvas(double x1, double y1, double x2, double y2)
        {
            CanvasPointer(InputEvent.Down(x1, y1));
            CanvasPointer(InputEvent.Move(x2, y2));
            CanvasPointer(InputEvent.Up(x2, y2));
            BuildDirty = true;
        }

        /// <summary>当前待插入的工具（动作 id）；没有待插入状态时为 null。</summary>
        public string PendingInsert => _insertTool?.Action;

        /// <summary>选中插入工具并在幻灯片的相对位置（0—1）单击一次，按默认尺寸插入；等价于“点功能区按钮，再点幻灯片”。</summary>
        public bool PlaceWithTool(string action, double fx = 0.5, double fy = 0.5)
        {
            if (_insertTool != null) _insertTool = null;
            RunAction(action);
            if (_insertTool == null) return false;
            var p = SlidePoint(fx, fy);
            ClickCanvasAt(p.X, p.Y);
            return _insertTool == null;
        }

        /// <summary>幻灯片上的相对位置（0—1）换算成画布坐标。</summary>
        public (double X, double Y) SlidePoint(double fx, double fy) =>
            (_transform.OffsetX + _transform.Width * fx, _transform.OffsetY + _transform.Height * fy);

        /// <summary>在对象中心连按两次：第一次进入对象选中态，第二次（双击间隔内）进入文本编辑。</summary>
        public bool DoubleClickObject(Guid objectId, double time)
        {
            var rect = ObjectRect(objectId);
            if (FindObject(objectId) == null) return false;
            var cx = rect.X + rect.W / 2;
            var cy = rect.Y + rect.H / 2;
            var down = InputEvent.Down(cx, cy); down.Time = time;
            CanvasPointer(down, objectId);
            var up = InputEvent.Up(cx, cy); up.Time = time + 40;
            CanvasPointer(up, objectId);
            var down2 = InputEvent.Down(cx, cy); down2.Time = time + 180;
            CanvasPointer(down2, objectId);
            var up2 = InputEvent.Up(cx, cy); up2.Time = time + 220;
            if (_drag.Mode != DragMode.None) CanvasPointer(up2, objectId);
            BuildDirty = true;
            return IsTextEditing;
        }

        /// <summary>拖动某个手柄（按命中区中心起算），抬手提交一次。</summary>
        public bool DragHandle(string key, double dx, double dy, double time)
        {
            HitTarget target = null;
            for (var i = Targets.Count - 1; i >= 0; i--)
                if (string.Equals(Targets[i].Key, key, StringComparison.Ordinal)) { target = Targets[i]; break; }
            if (target == null) return false;
            var cx = target.Rect.X + target.Rect.W / 2;
            var cy = target.Rect.Y + target.Rect.H / 2;
            var down = InputEvent.Down(cx, cy); down.Time = time;
            target.Dispatch(down);
            var move = InputEvent.Move(cx + dx, cy + dy); move.Time = time + 40;
            target.Dispatch(move);
            var up = InputEvent.Up(cx + dx, cy + dy); up.Time = time + 80;
            target.Dispatch(up);
            BuildDirty = true;
            return true;
        }

        /// <summary>把选中对象拖动一段位移（设计像素），抬手提交一次（整次拖动是一步撤销）。</summary>
        public bool DragSelectedObject(double dx, double dy, double time)
        {
            var id = SelectedObjectId;
            if (!id.HasValue || IsTextEditing) return false;
            var obj = FindObject(id);
            if (obj == null) return false;
            var rect = ObjectRect(id.Value);
            var sx = rect.X + rect.W / 2;
            var sy = rect.Y + rect.H / 2;
            // 直接进入“拖动待定”状态：不经双击判定（连续两次程序化拖动不应被当成双击进文本编辑）。
            _drag.Mode = DragMode.Pending;
            _drag.Target = id.Value;
            _drag.StartX = _drag.CurX = sx; _drag.StartY = _drag.CurY = sy;
            _drag.ToggleOnUp = false;
            _drag.Start.Clear();
            foreach (var o in SelectedObjects()) _drag.Start[o.Id] = o.Bounds;
            var move = InputEvent.Move(sx + dx, sy + dy); move.Time = time + 40;
            // 程序化拖动按给定位移原样落位，不做吸附（Alt 即关闭吸附）。
            move.Alt = true;
            CanvasMove(move);
            var up = InputEvent.Up(sx + dx, sy + dy); up.Time = time + 80;
            CanvasUp(up);
            BuildDirty = true;
            return true;
        }
    }
}
