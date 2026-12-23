using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Model;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>命令与键盘：功能区、菜单、快捷键最终都落到 <see cref="RunAction"/>。</summary>
    public sealed partial class EditorPage
    {
        // ================================================================ 剪贴板与格式刷

        private SlideClip _slideClip;
        private bool _slideClipCut;
        private readonly List<SlideObject> _objectClip = new List<SlideObject>(4);
        private int _pasteCount;
        /// <summary>内部复制时写进系统剪贴板的文字：粘贴时若系统剪贴板已是别的内容，说明用户又在别处复制过。</summary>
        private string _clipStamp;
        private enum ClipKind { None, Objects, Slide }
        private ClipKind _clipKind;

        private sealed class PainterState
        {
            public bool HasShape;
            public string Fill, Line;
            public long LineWidth;
            public TextParagraph Text;
        }

        private PainterState _painter;

        /// <summary>内部剪贴板里是否有对象或幻灯片。</summary>
        public bool HasClipboard => _objectClip.Count > 0 || _slideClip != null;

        /// <summary>执行一条命令（与点击功能区按钮等价；自检与自动化使用）。</summary>
        public void RunCommand(string id) => RunAction(id);

        /// <summary>把编辑中的文字与输入框内容写进文稿（保存、放映之前调用）；不退出编辑。</summary>
        public void FlushTextEdit()
        {
            CommitField();
            FlushText(false);
        }

        // ================================================================ 键盘

        protected override bool OnKey(InputEvent e)
        {
            var k = e.Key ?? string.Empty;
            if (k.StartsWith("Alt+", StringComparison.Ordinal) && k.Length > 4)
                e = new InputEvent { Kind = e.Kind, Key = k = k.Substring(4), PrimaryModifier = e.PrimaryModifier, Shift = e.Shift, Alt = true, Time = e.Time };
            if (_tipShown) { _tipShown = false; }
            _tipKey = null;
            BuildDirty = true;

            if (_popup != null)
            {
                _popup = null;
                if (k == "Escape") return true;
            }
            if (_form != null)
            {
                if (k == "Escape") { _field = null; _form = null; return true; }
                if (k == "Enter") { SubmitForm(); return true; }
                if (_field != null) FieldKey(e);
                return true;
            }
            if (_field != null && FieldKey(e)) return true;
            if (_backstage)
            {
                if (k == "Escape") { CloseBackstage(); return true; }
                if (!e.PrimaryModifier && !IsFunctionKey(k)) return true;
            }
            if (_textEdit != null && HandleTextKey(e)) return true;
            return GlobalKey(e);
        }

        private static bool IsFunctionKey(string k) => k.Length >= 2 && k.Length <= 3 && k[0] == 'F' && char.IsDigit(k[1]);

        private bool GlobalKey(InputEvent e)
        {
            var k = e.Key ?? string.Empty;
            if (e.PrimaryModifier)
            {
                switch (k.ToLowerInvariant())
                {
                    case "s": RunAction(e.Shift ? "saveas" : "save"); return true;
                    case "p": RunAction("print"); return true;
                    case "o": RunAction("open"); return true;
                    case "n": RunAction("newDeck"); return true;
                    case "m": RunAction("newSlide"); return true;
                    case "z": RunAction(e.Shift ? "redo" : "undo"); return true;
                    case "y": RunAction("redo"); return true;
                    case "f": OpenFind(false); return true;
                    case "h": OpenFind(true); return true;
                    case "a": RunAction("selectAll"); return true;
                    case "c": RunAction("copy"); return true;
                    case "x": RunAction("cut"); return true;
                    case "v": RunAction("paste"); return true;
                    case "d": RunAction("duplicate"); return true;
                    case "b": RunAction("format:bold"); return true;
                    case "i": RunAction("format:italic"); return true;
                    case "u": RunAction("format:underline"); return true;
                    case "l": RunAction("format:alignLeft"); return true;
                    case "e": RunAction("format:alignCenter"); return true;
                    case "r": RunAction("format:alignRight"); return true;
                    case "]": case ">": case ".": RunAction("format:grow"); return true;
                    case "[": case "<": case ",": RunAction("format:shrink"); return true;
                    case "=": case "+": RunAction("zoomIn"); return true;
                    case "-": RunAction("zoomOut"); return true;
                    case "0": RunAction("zoomFit"); return true;
                    case "home": if (_textEdit == null) { GoToSlide(0); return true; } break;
                    case "end": if (_textEdit == null) { GoToSlide(_editor.Deck.Slides.Count - 1); return true; } break;
                    case "arrowup": if (_textEdit == null && !HasSel) { MoveSelectedSlide(-1); return true; } break;
                    case "arrowdown": if (_textEdit == null && !HasSel) { MoveSelectedSlide(1); return true; } break;
                }
                return false;
            }

            switch (k)
            {
                case "F5":
                    RunAction(e.Alt ? "presentPresenter" : e.Shift ? "presentCurrent" : "presentStart");
                    return true;
                case "F2":
                    if (_textEdit != null) CommitTextEdit();
                    else if (PrimaryObject != null && PrimaryObject.IsTextBearing) { BeginTextEdit(PrimaryObject.Id); SelectAllText(); }
                    else if (PrimaryObject != null && PrimaryObject.Kind == SlideObjectKind.Table && BeginCellEdit(PrimaryObject.Id, 0, 0)) SelectAllText();
                    return true;
                case "Escape":
                    // 逐级退出：待插入 → 格式刷 → 查找面板 → 对象选中 → 无选中。
                    if (_insertTool != null) { _insertTool = null; _drag.Mode = DragMode.None; Note("已取消插入"); }
                    else if (_drag.Mode != DragMode.None) { _drag.Mode = DragMode.None; _preview.Clear(); _previewRotation.Clear(); _drag.GuideX = _drag.GuideY = null; }
                    else if (_painter != null) { _painter = null; Note("已取消格式刷"); }
                    else if (_find.Open) CloseFind();
                    else if (_selection.Count > 0) { _selection.Clear(); FocusKey = "canvas"; }
                    else if (_masterView) RunAction("masterClose");
                    return true;
            }
            if (_masterView || _backstage) return false;

            if (e.Alt)
            {
                // 缩略图顺序调整（基线 B-R05）：Alt+↑ / Alt+↓ 把当前页上移 / 下移一位。
                if (k == "ArrowUp") { MoveSelectedSlide(-1); return true; }
                if (k == "ArrowDown") { MoveSelectedSlide(1); return true; }
                return false;
            }

            switch (k)
            {
                case "Delete":
                case "Backspace":
                    if (_selection.Count > 0) RunAction("delete");
                    else if (IsThumbFocused) RunAction("deleteSlide");
                    return true;
                case "ArrowLeft": case "ArrowRight": case "ArrowUp": case "ArrowDown":
                    if (_selection.Count > 0)
                    {
                        // 方向键微移：1 像素；按住 Shift 为 10 像素（基线 B-R11）。连续微移合并为一步撤销。
                        var step = EmuPerPixel * (e.Shift ? 10 : 1);
                        Nudge(k == "ArrowLeft" ? -step : k == "ArrowRight" ? step : 0, k == "ArrowUp" ? -step : k == "ArrowDown" ? step : 0);
                    }
                    else GoToSlide(_selectedSlideIndex + (k == "ArrowLeft" || k == "ArrowUp" ? -1 : 1));
                    return true;
                case "PageUp": GoToSlide(_selectedSlideIndex - 1); return true;
                case "PageDown": GoToSlide(_selectedSlideIndex + 1); return true;
                case "Home": if (_selection.Count == 0) { GoToSlide(0); return true; } return false;
                case "End": if (_selection.Count == 0) { GoToSlide(_editor.Deck.Slides.Count - 1); return true; } return false;
                case "Enter":
                    if (_selection.Count == 1 && PrimaryObject != null && PrimaryObject.IsTextBearing) { BeginTextEdit(PrimaryObject.Id); return true; }
                    if (_selection.Count == 1 && PrimaryObject != null && PrimaryObject.Kind == SlideObjectKind.Table && BeginCellEdit(PrimaryObject.Id, 0, 0)) return true;
                    return false;
                case "Tab":
                    CycleSelection(e.Shift ? -1 : 1);
                    return true;
            }

            // 选中一个带文字的对象后直接打字：进入编辑并输入（新建文稿后标题占位符可直接键入，基线 B-P01）。
            var text = k == "Space" ? " " : k;
            if ((text.Length == 1 && !char.IsControl(text[0])) || (text.Length > 1 && !IsNamedKey(text)))
            {
                if (_selection.Count == 1 && PrimaryObject != null && PrimaryObject.IsTextBearing) return TypeText(text);
            }
            return false;
        }

        private void GoToSlide(int index)
        {
            var count = _editor.Deck.Slides.Count;
            if (count == 0) return;
            index = Math.Max(0, Math.Min(count - 1, index));
            if (index == _selectedSlideIndex) return;
            var domain = _domain;
            SelectSlide(index);
            _domain = domain;
            if (domain == Domain.Thumbs) FocusKey = "thumb:" + _selectedSlideIndex;
        }

        private void CycleSelection(int delta)
        {
            var slide = CurrentSlide;
            if (slide == null || slide.Objects.Count == 0) return;
            var index = PrimaryObject == null ? (delta > 0 ? -1 : 0) : slide.Objects.IndexOf(PrimaryObject);
            index = ((index + delta) % slide.Objects.Count + slide.Objects.Count) % slide.Objects.Count;
            SelectObject(slide.Objects[index].Id);
        }

        private void Nudge(long dx, long dy)
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            var list = new List<KeyValuePair<Guid, SlideRect>>();
            foreach (var o in SelectedObjects())
                list.Add(new KeyValuePair<Guid, SlideRect>(o.Id, new SlideRect(o.Bounds.X + dx, o.Bounds.Y + dy, o.Bounds.Cx, o.Bounds.Cy)));
            if (list.Count == 0) return;
            CommitBounds(slide, list, "nudge:" + string.Join(",", list.Select(kv => kv.Key.ToString("N"))));
        }

        protected override bool OnScroll(InputEvent e) => false;

        // ================================================================ 命令

        /// <summary>执行一条命令：功能区按钮、菜单项与快捷键共用（自检与自动化也经这里触发）。</summary>
        public void RunAction(string id)
        {
            _popup = null;
            BuildDirty = true;
            var slide = CurrentSlide;
            if (id == null) return;

            if (id.StartsWith("format:", StringComparison.Ordinal)) { RunFormat(id.Substring(7)); return; }
            if (id.StartsWith("transition:", StringComparison.Ordinal)) { SetTransition(id.Substring(11)); return; }
            if (id.StartsWith("layout:", StringComparison.Ordinal)) { ApplyLayoutChoice(ParseIndex(id, 7)); return; }
            if (id.StartsWith("theme:", StringComparison.Ordinal)) { ApplyThemeChoice(ParseIndex(id, 6)); return; }
            if (id.StartsWith("size:", StringComparison.Ordinal)) { ApplySlideSize(id.Substring(5)); return; }
            if (id.StartsWith("master:", StringComparison.Ordinal)) { ApplyMaster(id.Substring(7)); return; }
            if (id.StartsWith("order:", StringComparison.Ordinal)) { Reorder(id.Substring(6)); return; }
            if (id == "insertTable") { OpenTableGrid("insertTable"); return; }
            if (id.StartsWith("insertTable:", StringComparison.Ordinal))
            {
                var parts = id.Split(':');
                if (parts.Length == 3 && int.TryParse(parts[1], out var tableRows) && int.TryParse(parts[2], out var tableColumns)) InsertTable(tableRows, tableColumns);
                return;
            }
            if (id == "rotate:right" || id == "rotate:left") { RotateSelected(id == "rotate:right" ? 90 : -90); return; }
            if (id.StartsWith("align:", StringComparison.Ordinal)) { AlignSelected(id.Substring(6)); return; }
            if (id.StartsWith("distribute:", StringComparison.Ordinal)) { Distribute(id.Substring(11) == "h"); return; }

            switch (id)
            {
                case "open":
                case "newDeck":
                case "save":
                case "saveas":
                case "exportPdf":
                case "print":
                    FileCommand(id);
                    return;
                case "close":
                    CloseRequested?.Invoke();
                    return;
                case "undo":
                case "redo":
                    History(id == "undo");
                    return;
                case "newSlide":
                {
                    // 新页追加到末尾，版式为“标题和内容”（基线 B-R02）。
                    if (_textEdit != null) CommitTextEdit();
                    var domain = _domain;
                    var result = _editor.AddSlide(null, SlideLayoutKind.TitleAndContent);
                    Note(result.Message, result.Ok);
                    if (result.Ok) { SelectSlide(_editor.Deck.Slides.Count - 1); _domain = domain; }
                    return;
                }
                case "duplicateSlide":
                {
                    if (slide == null) return;
                    if (_textEdit != null) CommitTextEdit();
                    var domain = _domain;
                    var before = _editor.Deck.Slides.Select(sl => sl.Id).ToList();
                    var result = _editor.DuplicateSlide(slide.Id);
                    Note(result.Message, result.Ok);
                    if (result.Ok)
                    {
                        var created = _editor.Deck.Slides.FindIndex(sl => !before.Contains(sl.Id));
                        SelectSlide(created >= 0 ? created : _selectedSlideIndex + 1);
                        _domain = domain;
                    }
                    return;
                }
                case "deleteSlide":
                    DeleteCurrentSlide();
                    return;
                case "delete":
                    if (_textEdit != null) { HandleTextKey(InputEvent.KeyPress("Delete")); return; }
                    if (_selection.Count == 0) { if (IsThumbFocused) DeleteCurrentSlide(); else Hint("请先选中要删除的对象"); return; }
                    DeleteSelectedObjects();
                    return;
                case "duplicate":
                    if (_selection.Count == 0) { RunAction("duplicateSlide"); return; }
                    if (_textEdit != null) CommitTextEdit();
                    PasteObjects(SelectedObjects(), 1);
                    return;
                case "insertText": ToggleInsert(id, "文本框", SlideObjectKind.TextBox, null); return;
                case "insertRect": ToggleInsert(id, "矩形", SlideObjectKind.Shape, ShapeGeometry.Rectangle); return;
                case "insertEllipse": ToggleInsert(id, "椭圆", SlideObjectKind.Shape, ShapeGeometry.Ellipse); return;
                case "insertLine": ToggleInsert(id, "直线", SlideObjectKind.Shape, ShapeGeometry.Line); return;
                case "insertArrow": ToggleInsert(id, "箭头", SlideObjectKind.Shape, ShapeGeometry.Arrow); return;
                case "insertPicture":
                {
                    InsertPictureFromFile();
                    return;
                }
                case "copy": Copy(false); return;
                case "cut": Copy(true); return;
                case "paste": Paste(); return;
                case "selectAll":
                    if (_field != null) { _field.Anchor = 0; _field.Caret = _field.Text.Length; return; }
                    if (_textEdit != null) { SelectAllText(); return; }
                    if (slide == null) return;
                    _selection.Clear();
                    foreach (var o in slide.Objects) _selection.Add(o.Id);
                    _domain = Domain.Canvas;
                    if (_selection.Count > 0) FocusKey = "object:" + _selection[_selection.Count - 1];
                    return;
                case "indent": ChangeLevel(1); return;
                case "outdent": ChangeLevel(-1); return;
                case "formatPainter": TogglePainter(); return;
                case "transitionAll":
                {
                    if (slide == null || _extras == null) return;
                    var result = _extras.SetTransitionForAll(slide.Transition);
                    Note(result.Message, result.Ok);
                    return;
                }
                case "hideSlide":
                {
                    if (slide == null || _extras == null) return;
                    if (_textEdit != null) CommitTextEdit();
                    var r = _extras.SetSlideHidden(slide.Id, !slide.Hidden);
                    Note(r.Message, r.Ok);
                    return;
                }
                case "slideBgImage":
                {
                    if (slide == null || _extras == null) return;
                    if (_textEdit != null) CommitTextEdit();
                    if (FilePicker == null) { Hint("未接入系统文件对话框"); return; }
                    var picked = FilePicker("openImage", null);
                    if (picked.Canceled || string.IsNullOrEmpty(picked.Path)) { Note("已取消设置背景图片"); return; }
                    SetBackgroundImage(picked.Path);
                    return;
                }
                case "slideBgAll":
                {
                    if (slide == null || _extras == null) return;
                    if (_textEdit != null) CommitTextEdit();
                    var own = slide.OwnBackgroundView;
                    SlideBackgroundRequest request;
                    if (own == null) request = new SlideBackgroundRequest { SlideId = slide.Id, Reset = true, ApplyToAll = true };
                    else if (own.MediaPartName != null && Media().TryGetValue(own.MediaPartName, out var bgBytes) && ImageFormatOf(bgBytes).HasValue)
                        request = new SlideBackgroundRequest { SlideId = slide.Id, ImageContent = bgBytes, ImageFormat = ImageFormatOf(bgBytes).Value, ApplyToAll = true };
                    else if (own.Color != null) request = new SlideBackgroundRequest { SlideId = slide.Id, Color = own.Color, ApplyToAll = true };
                    else { Hint("当前幻灯片的背景无法应用到全部"); return; }
                    var r = _extras.SetSlideBackground(request);
                    Note(r.Message, r.Ok);
                    return;
                }
                case "presentStart": Present(0, false); return;
                case "presentCurrent": Present(_selectedSlideIndex, false); return;
                case "presentPresenter": Present(0, true); return;
                case "find":
                    if (_find.Open && !_find.Replace) CloseFind(); else OpenFind(false);
                    return;
                case "replace":
                    if (_find.Open && _find.Replace) CloseFind(); else OpenFind(true);
                    return;
                case "applyTheme": ApplyCustomTheme(); return;
                case "master":
                    if (_textEdit != null) CommitTextEdit();
                    CommitField();
                    _masterView = true;
                    _selection.Clear();
                    _insertTool = null;
                    _find.Open = false;
                    Note("幻灯片母版：可调整标题 / 正文字号与配色映射");
                    return;
                case "masterClose":
                    if (_masterView) { _masterView = false; Note("已返回普通视图"); }
                    return;
                case "zoomIn": SetZoom((Math.Floor(EffectiveZoom * 10 + 1e-6) + 1) / 10); return;
                case "zoomOut": SetZoom((Math.Ceiling(EffectiveZoom * 10 - 1e-6) - 1) / 10); return;
                case "zoom100": SetZoom(1); return;
                case "zoomFit": _zoom = 0; _scrollX = _scrollY = 0; return;
                case "notes": _showNotes = !_showNotes; if (!_showNotes) CommitField(); return;
                case "props": _showProps = !_showProps; if (!_showProps) CommitField(); return;
            }
        }

        private static int ParseIndex(string id, int prefix) =>
            int.TryParse(id.Substring(prefix), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;

        // ---------------------------------------------------------------- 文件

        private void FileCommand(string id)
        {
            CommitField();
            if (id == "save" || id == "saveas") FlushText(false);
            else if (_textEdit != null) CommitTextEdit();
            if (id == "save" && !HasPendingEdits && !string.IsNullOrEmpty(FilePath))
            {
                // 保存后按钮置灰（基线 B-P16）：没有新更改时点它只给出说明。
                Note("所有更改都已保存");
                return;
            }
            if (FileIo == null) { Hint("当前环境未接入文件读写"); return; }
            var before = LastMessage;
            var message = FileIo(id, FilePath);
            // 装配层通常已经登记过结果；它没登记（例如取消了对话框）时由这里补上。
            if (!string.IsNullOrEmpty(message) && ReferenceEquals(before, LastMessage) && message != LastMessage)
                Note(message, message.IndexOf("失败", StringComparison.Ordinal) < 0);
            if (id == "open" || id == "newDeck") AfterHistory();
        }

        // ---------------------------------------------------------------- 撤销 / 恢复

        private void History(bool undo)
        {
            CommitField();
            if (_textEdit != null) FlushText(false);
            if (_history != null && (undo ? _history.UndoDepth : _history.RedoDepth) == 0)
            {
                // 栈空：按钮为禁用外观，按了给出原因（基线 B-P17 / B-D12）。
                Hint(undo ? "没有可撤销的操作" : "没有可恢复的操作");
                return;
            }
            var result = undo ? _editor.Undo() : _editor.Redo();
            if (!result.Ok) { Hint(string.IsNullOrEmpty(result.Message) ? (undo ? "没有可撤销的操作" : "没有可恢复的操作") : result.Message); return; }
            Note(result.Message);
            AfterHistory();
        }

        /// <summary>文稿被整体改写（撤销、恢复、打开）之后，让界面状态重新对齐文稿。</summary>
        private void AfterHistory()
        {
            var count = _editor.Deck.Slides.Count;
            _selectedSlideIndex = Math.Max(0, Math.Min(count - 1, _selectedSlideIndex));
            _preview.Clear();
            ReloadTextEdit();
            PruneSelection();
            if (_find.Open) RunFind(false);
            UpdateTransform();
            EnsureThumbVisible();
            BuildDirty = true;
        }

        // ---------------------------------------------------------------- 幻灯片

        private void DeleteCurrentSlide()
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            if (_editor.Deck.Slides.Count <= 1)
            {
                // 至少保留一张（基线 B-R03）：入口禁用，按键被吞掉并说明原因。
                Hint("演示文稿至少保留一张幻灯片，无法删除");
                return;
            }
            if (_textEdit != null) CommitTextEdit();
            var index = _selectedSlideIndex;
            var result = _editor.DeleteSlide(slide.Id);
            Note(result.Message, result.Ok);
            if (!result.Ok) return;
            // 删除后选中下一张；删的是最后一张则选中上一张。
            var domain = _domain;
            SelectSlide(Math.Min(index, _editor.Deck.Slides.Count - 1));
            _domain = domain;
            if (domain == Domain.Thumbs) FocusKey = "thumb:" + _selectedSlideIndex;
        }

        private void SetTransition(string id)
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            if (id == "none") id = string.Empty;
            var result = _editor.SetTransition(slide.Id, id);
            if (!result.Ok) { Note(result.Message, false); return; }
            var name = TransitionChoices.FirstOrDefault(t => t.Id == id).Name ?? id;
            Note(id.Length == 0 ? "已取消当前幻灯片的切换效果" : "切换效果已设为“" + name + "”");
        }

        private void ApplyLayoutChoice(int index)
        {
            var slide = CurrentSlide;
            if (slide == null || index < 0 || index >= LayoutChoices.Length) return;
            if (_textEdit != null) CommitTextEdit();
            var result = _editor.ApplyLayout(slide.Id, LayoutChoices[index].Kind);
            Note(result.Ok ? "版式已设为“" + LayoutChoices[index].Name + "”" : result.Message, result.Ok);
            PruneSelection();
        }

        private void Present(int index, bool presenter)
        {
            if (_editor.Deck.Slides.Count == 0) { Hint("没有可放映的幻灯片"); return; }
            if (_textEdit != null) CommitTextEdit();
            CommitField();
            _insertTool = null;
            var start = Math.Max(0, Math.Min(_editor.Deck.Slides.Count - 1, index));
            var handler = presenter ? PresenterViewRequested ?? PresentRequested : PresentRequested;
            if (handler == null) { Hint("当前环境未接入放映"); return; }
            handler(start);
        }

        // ---------------------------------------------------------------- 主题、页面、母版

        private void ApplyThemeChoice(int index)
        {
            if (index < 0 || index >= ThemeChoices.Length) return;
            var t = ThemeChoices[index];
            var result = _editor.ApplyTheme(new ThemeRequest { Accent1 = t.Accent1, Accent2 = t.Accent2, Accent3 = t.Accent3 });
            Note(result.Ok ? "已应用“" + t.Name + "”主题" : result.Message, result.Ok);
        }

        private static string Shade(string hex, double factor)
        {
            var r = (int)Math.Round(int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) * factor);
            var g = (int)Math.Round(int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) * factor);
            var b = (int)Math.Round(int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) * factor);
            return r.ToString("X2", CultureInfo.InvariantCulture) + g.ToString("X2", CultureInfo.InvariantCulture) + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        private static bool IsHex6(string s)
        {
            if (s == null || s.Length != 6) return false;
            foreach (var c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        private void ApplyCustomTheme()
        {
            CommitField();
            var accent = (_accentText ?? string.Empty).Trim().TrimStart('#').ToUpperInvariant();
            var font = (_fontText ?? string.Empty).Trim();
            if (accent.Length == 0 && font.Length == 0) { Hint("请先填写主色（#RRGGBB）或字体名称"); return; }
            if (accent.Length > 0 && !IsHex6(accent)) { Hint("主色须为 6 位十六进制颜色，例如 #2563EB"); return; }
            var request = new ThemeRequest();
            if (accent.Length > 0) { request.Accent1 = accent; request.Accent2 = Shade(accent, 0.85); request.Accent3 = Shade(accent, 0.7); }
            if (font.Length > 0) { request.MajorFont = font; request.MinorFont = font; }
            var result = _editor.ApplyTheme(request);
            Note(result.Ok ? "已应用自定义主题" : result.Message, result.Ok);
            if (result.Ok) { _accentText = string.Empty; _fontText = string.Empty; }
        }

        private void ApplySlideSize(string which)
        {
            if (_textEdit != null) CommitTextEdit();
            if (which == "custom")
            {
                var size = _editor.Deck.Size;
                CommitField();
                _form = new FormState
                {
                    Title = "幻灯片大小", Hint = "单位：厘米。调整后对象保持原位置与大小（按左上角锚定）。",
                    Ok = values =>
                    {
                        if (!TryParseNumber(values["width"], out var w) || !TryParseNumber(values["height"], out var h)
                            || w < 2.54 || h < 2.54 || w > 142.24 || h > 142.24)
                        {
                            Hint("宽度与高度须在 2.54 到 142.24 厘米之间");
                            return;
                        }
                        SetSlideSize((long)Math.Round(w * 360000), (long)Math.Round(h * 360000));
                    },
                };
                _form.Fields.Add(("width", "宽度（厘米）"));
                _form.Fields.Add(("height", "高度（厘米）"));
                _form.Values["width"] = (size.Cx / 360000.0).ToString("0.##", CultureInfo.InvariantCulture);
                _form.Values["height"] = (size.Cy / 360000.0).ToString("0.##", CultureInfo.InvariantCulture);
                return;
            }
            if (which == "4x3") SetSlideSize(9144000, 6858000);
            else if (which == "16x9") SetSlideSize(12192000, 6858000);
        }

        private void SetSlideSize(long cx, long cy)
        {
            var result = _editor.ApplyPageSetup(new PageSetupRequest { Cx = cx, Cy = cy });
            Note(result.Ok ? "幻灯片大小已设为 " + Cm(cx).Replace(" 厘米", string.Empty) + " × " + Cm(cy) : result.Message, result.Ok);
            _scrollX = _scrollY = 0;
            UpdateTransform();
        }

        private void ApplyMaster(string what)
        {
            if (_extras == null) { Hint("当前环境不支持修改母版"); return; }
            var theme = _editor.Deck.Theme;
            var request = new MasterStyleRequest();
            switch (what)
            {
                case "titleUp": request.TitleSizePt = theme.MasterTitleSizePt + 2; break;
                case "titleDown": request.TitleSizePt = theme.MasterTitleSizePt - 2; break;
                case "bodyUp": request.BodySizePt = theme.MasterBodySizePt + 2; break;
                case "bodyDown": request.BodySizePt = theme.MasterBodySizePt - 2; break;
                case "light": request.DarkBackground = false; break;
                case "dark": request.DarkBackground = true; break;
                default: return;
            }
            if ((request.TitleSizePt.HasValue && (request.TitleSizePt < 12 || request.TitleSizePt > 96))
                || (request.BodySizePt.HasValue && (request.BodySizePt < 8 || request.BodySizePt > 72)))
            {
                Hint("母版字号已到可调范围的边界");
                return;
            }
            var result = _extras.SetMasterStyle(request);
            Note(result.Message, result.Ok);
        }

        // ---------------------------------------------------------------- 对象：删除、样式、排列

        private void DeleteSelectedObjects()
        {
            var slide = CurrentSlide;
            if (slide == null || _selection.Count == 0) return;
            EditResult result = null;
            if (_extras != null) result = _extras.DeleteObjects(slide.Id, _selection.ToList());
            else foreach (var id in _selection.ToList()) result = _editor.DeleteObject(slide.Id, id);
            if (result != null) Note(result.Message, result.Ok);
            PruneSelection();
            if (_selection.Count == 0) FocusKey = "canvas";
        }

        private void StyleSelected(Func<SlideObject, ObjectStyleRequest> build, string done)
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            var any = false;
            foreach (var obj in SelectedObjects())
            {
                var request = build(obj);
                if (request == null) continue;
                request.SlideId = slide.Id;
                request.ObjectId = obj.Id;
                var result = _editor.SetObjectStyle(request);
                if (!result.Ok) { Note(result.Message, false); return; }
                any = true;
            }
            if (any) Note(done); else Hint("所选对象不支持此设置");
        }

        private static string NormalizeHex(string hex) => string.IsNullOrEmpty(hex) ? null : hex.TrimStart('#').ToUpperInvariant();

        private void ApplyFill(string hex)
        {
            hex = NormalizeHex(hex);
            StyleSelected(o => o.Kind == SlideObjectKind.Picture || o.IsLine ? null
                : hex == null ? new ObjectStyleRequest { ClearFill = true } : new ObjectStyleRequest { FillColor = hex },
                hex == null ? "已设为无填充" : "填充颜色已设为 #" + hex);
        }

        /// <summary>设置当前幻灯片的背景颜色；hex 为 null 表示恢复默认背景。</summary>
        private void ApplyBackground(string hex, bool all)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null) return;
            if (_textEdit != null) CommitTextEdit();
            hex = NormalizeHex(hex);
            var r = _extras.SetSlideBackground(hex == null
                ? new SlideBackgroundRequest { SlideId = slide.Id, Reset = true, ApplyToAll = all }
                : new SlideBackgroundRequest { SlideId = slide.Id, Color = hex, ApplyToAll = all });
            Note(r.Message, r.Ok);
        }

        /// <summary>用图片文件作当前幻灯片的背景。</summary>
        public bool SetBackgroundImage(string path)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null) return false;
            byte[] bytes;
            try { bytes = System.IO.File.ReadAllBytes(path); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Note("无法读取图片：" + ex.Message, false);
                return false;
            }
            var format = ImageFormatOf(bytes);
            if (!format.HasValue) { Note("不支持的图片格式（支持 PNG、JPEG、GIF、BMP）", false); return false; }
            var r = _extras.SetSlideBackground(new SlideBackgroundRequest { SlideId = slide.Id, ImageContent = bytes, ImageFormat = format.Value });
            Note(r.Message, r.Ok);
            return r.Ok;
        }

        private void ApplyLine(string hex)
        {
            hex = NormalizeHex(hex);
            StyleSelected(o => hex == null ? (o.IsLine ? null : new ObjectStyleRequest { ClearLine = true }) : new ObjectStyleRequest { LineColor = hex },
                hex == null ? "已设为无线条" : "线条颜色已设为 #" + hex);
        }

        private void ApplyLineWidth(long emu)
        {
            var accent = _editor.Deck.Theme.Accent1;
            StyleSelected(o => new ObjectStyleRequest { LineWidthEmu = emu, LineColor = o.LineColor == null ? accent : null },
                "线条宽度已设为 " + FormatNumber(emu / 12700.0) + " 磅");
        }

        private void ApplyGeometry(SlideObject obj, long? x = null, long? y = null, long? cx = null, long? cy = null)
        {
            var slide = CurrentSlide;
            if (slide == null || obj == null || slide.Objects.All(o => o.Id != obj.Id)) return;
            var b = obj.Bounds;
            var minW = obj.IsLine ? 0 : EmuPerPixel;
            if ((cx.HasValue && cx.Value < minW) || (cy.HasValue && cy.Value < minW)) { Hint("宽度与高度必须大于 0"); return; }
            var next = new SlideRect(x ?? b.X, y ?? b.Y, cx ?? b.Cx, cy ?? b.Cy);
            if (next.Equals(b)) return;
            CommitBounds(slide, new List<KeyValuePair<Guid, SlideRect>> { new KeyValuePair<Guid, SlideRect>(obj.Id, next) }, null);
        }

        private void ApplySize(string width, string height)
        {
            var obj = PrimaryObject;
            if (obj == null) return;
            long? cx = null, cy = null;
            if (width != null) { if (!TryParseNumber(width, out var w)) { Hint("请输入以厘米为单位的数值"); return; } cx = (long)Math.Round(w * 360000); }
            if (height != null) { if (!TryParseNumber(height, out var h)) { Hint("请输入以厘米为单位的数值"); return; } cy = (long)Math.Round(h * 360000); }
            ApplyGeometry(obj, null, null, cx, cy);
        }

        private void ApplyDocProps(string title, string author)
        {
            var deck = _editor.Deck;
            if (_extras == null) { if (title != null) deck.Title = title.Trim(); BuildDirty = true; return; }
            var result = _extras.SetDocumentProperties(title ?? deck.Title, author ?? deck.Author);
            Note(result.Message, result.Ok);
        }

        private void Reorder(string how)
        {
            var slide = CurrentSlide;
            if (slide == null || _extras == null) return;
            if (_selection.Count == 0) { Hint("请先选中对象"); return; }
            var move = how == "front" ? ZOrderMove.ToFront : how == "back" ? ZOrderMove.ToBack : how == "forward" ? ZOrderMove.Forward : ZOrderMove.Backward;
            var objects = SelectedObjects();
            // 多个对象一起上移 / 置顶时从最上面的开始处理，彼此的相对次序不变。
            if (move == ZOrderMove.ToBack || move == ZOrderMove.Forward) objects.Reverse();
            EditResult result = null;
            foreach (var o in objects) result = _extras.ReorderObject(slide.Id, o.Id, move);
            if (result != null) Note(result.Message, result.Ok);
        }

        private void AlignSelected(string how)
        {
            var slide = CurrentSlide;
            var objects = SelectedObjects();
            if (slide == null || objects.Count == 0) { Hint("请先选中对象"); return; }
            if (_textEdit != null) CommitTextEdit();
            long left, top, right, bottom;
            if (objects.Count == 1)
            {
                // 只选中一个对象：相对幻灯片对齐。
                left = 0; top = 0; right = _editor.Deck.Size.Cx; bottom = _editor.Deck.Size.Cy;
            }
            else
            {
                left = objects.Min(o => o.Bounds.X); top = objects.Min(o => o.Bounds.Y);
                right = objects.Max(o => o.Bounds.X + o.Bounds.Cx); bottom = objects.Max(o => o.Bounds.Y + o.Bounds.Cy);
            }
            var list = new List<KeyValuePair<Guid, SlideRect>>();
            foreach (var o in objects)
            {
                var b = o.Bounds;
                long x = b.X, y = b.Y;
                switch (how)
                {
                    case "left": x = left; break;
                    case "center": x = left + (right - left - b.Cx) / 2; break;
                    case "right": x = right - b.Cx; break;
                    case "top": y = top; break;
                    case "middle": y = top + (bottom - top - b.Cy) / 2; break;
                    case "bottom": y = bottom - b.Cy; break;
                }
                if (x != b.X || y != b.Y) list.Add(new KeyValuePair<Guid, SlideRect>(o.Id, new SlideRect(x, y, b.Cx, b.Cy)));
            }
            if (list.Count > 0) CommitBounds(slide, list, null);
            Note(objects.Count == 1 ? "已相对幻灯片对齐" : "已对齐所选对象");
        }

        private void Distribute(bool horizontal)
        {
            var slide = CurrentSlide;
            var objects = SelectedObjects();
            if (slide == null || objects.Count < 3) { Hint("请至少选中 3 个对象再分布"); return; }
            objects = horizontal ? objects.OrderBy(o => o.Bounds.X).ToList() : objects.OrderBy(o => o.Bounds.Y).ToList();
            var first = objects[0].Bounds;
            var last = objects[objects.Count - 1].Bounds;
            var total = objects.Sum(o => horizontal ? o.Bounds.Cx : o.Bounds.Cy);
            var span = horizontal ? last.X + last.Cx - first.X : last.Y + last.Cy - first.Y;
            var gap = (span - total) / (double)(objects.Count - 1);
            var list = new List<KeyValuePair<Guid, SlideRect>>();
            double pos = horizontal ? first.X : first.Y;
            foreach (var o in objects)
            {
                var b = o.Bounds;
                var at = (long)Math.Round(pos);
                var next = horizontal ? new SlideRect(at, b.Y, b.Cx, b.Cy) : new SlideRect(b.X, at, b.Cx, b.Cy);
                if (!next.Equals(b)) list.Add(new KeyValuePair<Guid, SlideRect>(o.Id, next));
                pos += (horizontal ? b.Cx : b.Cy) + gap;
            }
            if (list.Count > 0) CommitBounds(slide, list, null);
            Note(horizontal ? "已横向分布" : "已纵向分布");
        }

        // ---------------------------------------------------------------- 插入

        private void ToggleInsert(string action, string label, SlideObjectKind kind, ShapeGeometry? geometry)
        {
            if (_insertTool != null && _insertTool.Action == action) { _insertTool = null; Note("已取消插入"); return; }
            if (CurrentSlide == null) return;
            if (_textEdit != null) CommitTextEdit();
            CommitField();
            _painter = null;
            _masterView = false;
            _insertTool = new InsertTool { Action = action, Label = label, Kind = kind, Geometry = geometry };
            _domain = Domain.Canvas;
            Note("在幻灯片上单击或拖动以绘制" + label + "；按 Esc 取消");
        }

        /// <summary>经系统文件对话框选一张图片并插入。</summary>
        public bool InsertPictureFromFile()
        {
            if (_textEdit != null) CommitTextEdit();
            if (FilePicker == null) { Hint("未接入系统文件对话框"); return false; }
            var picked = FilePicker("openImage", null);
            if (picked.Canceled || string.IsNullOrEmpty(picked.Path)) { Note("已取消插入图片"); return false; }
            return InsertPictureFromFile(picked.Path);
        }

        /// <summary>从文件插入图片：按画布等比缩放并居中（基线 B-R15）。</summary>
        public bool InsertPictureFromFile(string path)
        {
            var slide = CurrentSlide;
            if (slide == null) return false;
            byte[] bytes;
            try { bytes = System.IO.File.ReadAllBytes(path); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Note("无法读取图片：" + ex.Message, false);
                return false;
            }
            return InsertPictureBytes(bytes, null);
        }

        /// <summary>把一张图片（文件字节）插入当前页：按画布等比缩放并居中，插入后选中。</summary>
        private bool InsertPictureBytes(byte[] bytes, string doneMessage)
        {
            var slide = CurrentSlide;
            if (slide == null) return false;
            var format = ImageFormatOf(bytes);
            if (!format.HasValue) { Note("不支持的图片格式（支持 PNG、JPEG、GIF、BMP）", false); return false; }
            if (!TryReadPixelSize(bytes, format.Value, out var w, out var h)) { Note("图片文件已损坏或无法识别尺寸", false); return false; }
            var result = _editor.InsertPicture(new InsertPictureRequest { SlideId = slide.Id, Content = bytes, Format = format.Value, PixelCx = w, PixelCy = h, FitToCanvas = true });
            Note(result.Ok && doneMessage != null ? doneMessage : result.Message, result.Ok);
            if (!result.Ok) return false;
            if (result.AffectedObjectIds.Count > 0) SelectObject(result.AffectedObjectIds[0]);
            return true;
        }

        /// <summary>
        /// 粘贴系统剪贴板里的图片（截图、别的程序复制的图片、复制的图片文件）。
        /// 剪贴板给的是未压缩位图（BMP）时先转成 PNG 再存，文件小得多。
        /// </summary>
        private bool PasteImage()
        {
            var bytes = SystemClipboard.Image;
            if (bytes == null || bytes.Length == 0) return false;
            if (_textEdit != null) CommitTextEdit();
            if (ImageFormatOf(bytes) == ImageFormat.Bmp)
            {
                var png = Rendering.PngEncoder.Encode(Rendering.SlideImages.Get(bytes));
                if (png != null) bytes = png;
            }
            InsertPictureBytes(bytes, "已粘贴图片");
            return true;
        }

        private static ImageFormat? ImageFormatOf(byte[] b)
        {
            if (b == null || b.Length < 12) return null;
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ImageFormat.Png;
            if (b[0] == 0xFF && b[1] == 0xD8) return ImageFormat.Jpeg;
            if (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) return ImageFormat.Gif;
            if (b[0] == 0x42 && b[1] == 0x4D) return ImageFormat.Bmp;
            return null;
        }

        private static bool TryReadPixelSize(byte[] b, ImageFormat format, out long w, out long h)
        {
            w = h = 0;
            switch (format)
            {
                case ImageFormat.Png:
                    if (b.Length < 24) return false;
                    w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
                    h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
                    break;
                case ImageFormat.Gif:
                    w = b[6] | (b[7] << 8);
                    h = b[8] | (b[9] << 8);
                    break;
                case ImageFormat.Bmp:
                    if (b.Length < 26) return false;
                    w = BitConverter.ToInt32(b, 18);
                    h = Math.Abs(BitConverter.ToInt32(b, 22));
                    break;
                case ImageFormat.Jpeg:
                {
                    var i = 2;
                    while (i + 9 < b.Length)
                    {
                        if (b[i] != 0xFF) { i++; continue; }
                        var marker = b[i + 1];
                        if (marker == 0xFF) { i++; continue; }
                        if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0x01) { i += 2; continue; }
                        var len = (b[i + 2] << 8) | b[i + 3];
                        if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                        {
                            h = (b[i + 5] << 8) | b[i + 6];
                            w = (b[i + 7] << 8) | b[i + 8];
                            break;
                        }
                        if (len < 2) return false;
                        i += 2 + len;
                    }
                    break;
                }
                default: return false;
            }
            return w > 0 && h > 0 && w <= 65535 && h <= 65535;
        }

        // ---------------------------------------------------------------- 复制 / 剪切 / 粘贴

        private void Stamp(string text)
        {
            SystemClipboard.Text = text ?? string.Empty;
            _clipStamp = SystemClipboard.Text;
        }

        private void Copy(bool cut)
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            if (_field != null) { FieldKey(InputEvent.KeyPress(cut ? "x" : "c", true)); return; }
            if (_textEdit != null)
            {
                if (!_textEdit.HasSelection) { Hint("请先选中要" + (cut ? "剪切" : "复制") + "的文字"); return; }
                HandleTextKey(InputEvent.KeyPress(cut ? "x" : "c", true));
                _clipKind = ClipKind.None;
                return;
            }
            if (_selection.Count > 0)
            {
                _objectClip.Clear();
                foreach (var o in SelectedObjects()) _objectClip.Add(o.Clone());
                _pasteCount = 0;
                _clipKind = ClipKind.Objects;
                Stamp(string.Join("\n", _objectClip.Select(o => o.PlainText).Where(t => t.Length > 0)));
                if (cut) { DeleteSelectedObjects(); _pasteCount = -1; Note("已剪切 " + _objectClip.Count + " 个对象"); }
                else Note("已复制 " + _objectClip.Count + " 个对象");
                return;
            }
            // 没有选中对象：复制 / 剪切的是当前幻灯片（缩略图域，基线 B-P14）。
            if (_extras == null) { Hint("当前环境不支持复制幻灯片"); return; }
            if (cut && _editor.Deck.Slides.Count <= 1) { Hint("演示文稿至少保留一张幻灯片，无法剪切"); return; }
            _slideClip = _extras.CaptureSlide(slide.Id);
            _slideClipCut = cut && _slideClip != null;
            _clipKind = _slideClip != null ? ClipKind.Slide : ClipKind.None;
            Stamp(string.Join("\n", slide.Objects.Select(o => o.PlainText).Where(t => t.Length > 0)));
            Note(cut ? "已剪切幻灯片：在目标位置粘贴后移走" : "已复制幻灯片");
        }

        private void Paste()
        {
            var slide = CurrentSlide;
            if (slide == null) return;
            var system = SystemClipboard.Text ?? string.Empty;
            if (_field != null) { FieldInsert(system); return; }
            // 剪贴板里是图片（没有文字）：贴成图片。别处新复制的图片比本软件之前复制的对象 / 幻灯片新，以它为准；
            // 本软件自己复制时会改写系统剪贴板，所以这时图片还在就说明它是后来的。
            if (system.Length == 0 && SystemClipboard.HasImage && PasteImage()) return;
            if (_textEdit != null)
            {
                if (system.Length == 0) { Hint("剪贴板里没有可粘贴的文字"); return; }
                InsertText(system);
                return;
            }
            // 系统剪贴板的文字已不是我们写的那份：用户在别处复制了新内容，以它为准。
            var external = system.Length > 0 && !string.Equals(system, _clipStamp, StringComparison.Ordinal);
            if (!external && _clipKind == ClipKind.Objects && _objectClip.Count > 0)
            {
                _pasteCount++;
                PasteObjects(_objectClip, _pasteCount);
                return;
            }
            if (!external && _clipKind == ClipKind.Slide && _slideClip != null && _extras != null)
            {
                var before = _editor.Deck.Slides.Select(sl => sl.Id).ToList();
                var domain = _domain;
                var result = _extras.PasteSlide(_slideClip, slide.Id, _slideClipCut);
                Note(result.Message, result.Ok);
                if (!result.Ok) return;
                _slideClipCut = false;
                var created = _editor.Deck.Slides.FindIndex(sl => !before.Contains(sl.Id));
                SelectSlide(created >= 0 ? created : Math.Min(_selectedSlideIndex + 1, _editor.Deck.Slides.Count - 1));
                _domain = domain;
                return;
            }
            if (system.Length == 0) { Hint("剪贴板里没有可粘贴的内容"); return; }
            // 外部文字：选中了带文字的对象就接着写进去，否则新建一个文本框。
            if (_selection.Count == 1 && PrimaryObject != null && PrimaryObject.IsTextBearing) { TypeText(system); return; }
            var size = _editor.Deck.Size;
            var w = Math.Min(size.Cx * 2 / 3, 7200000L);
            var made = _editor.InsertObject(slide.Id, SlideObjectKind.TextBox, null, new SlideRect((size.Cx - w) / 2, size.Cy / 3, w, 461665));
            if (!made.Ok || made.AffectedObjectIds.Count == 0) { Note(made.Message, false); return; }
            SelectObject(made.AffectedObjectIds[0]);
            TypeText(system);
            CommitTextEdit();
            Note("已粘贴文字");
        }

        private void PasteObjects(IReadOnlyList<SlideObject> templates, int step)
        {
            var slide = CurrentSlide;
            if (slide == null || templates.Count == 0) return;
            if (_extras == null) { Hint("当前环境不支持复制对象"); return; }
            // 每粘贴一次向右下错开一点，副本不会正好盖住原件（剪切后的第一次粘贴落回原位）。
            var offset = 180000L * Math.Max(0, step);
            var result = _extras.InsertObjectCopies(slide.Id, templates.ToList(), offset, offset);
            Note(result.Message, result.Ok);
            if (!result.Ok) return;
            _selection.Clear();
            _selection.AddRange(result.AffectedObjectIds);
            _domain = Domain.Canvas;
            if (_selection.Count > 0) FocusKey = "object:" + _selection[_selection.Count - 1];
        }

        // ---------------------------------------------------------------- 格式刷与文字格式

        private void TogglePainter()
        {
            if (_painter != null) { _painter = null; Note("已取消格式刷"); return; }
            var obj = _textEdit != null ? EditObject() : PrimaryObject;
            if (obj == null) { Hint("请先选中要复制格式的对象"); return; }
            var text = _textEdit != null ? Para(_textEdit.ParagraphIndex) : obj.Paragraphs.FirstOrDefault();
            if (_textEdit != null) CommitTextEdit();
            _painter = new PainterState
            {
                HasShape = obj.Kind != SlideObjectKind.Picture,
                Fill = obj.FillColor, Line = obj.LineColor, LineWidth = obj.LineWidthEmu,
                Text = text?.Clone(),
            };
            Note("格式刷：单击要套用格式的对象；按 Esc 取消");
        }

        private void ApplyPainter(SlideObject target)
        {
            var slide = CurrentSlide;
            var painter = _painter;
            _painter = null;
            if (slide == null || painter == null || target == null) return;
            if (painter.HasShape && target.Kind != SlideObjectKind.Picture)
            {
                var request = new ObjectStyleRequest { SlideId = slide.Id, ObjectId = target.Id };
                if (!target.IsLine) { if (painter.Fill == null) request.ClearFill = true; else request.FillColor = painter.Fill; }
                if (painter.Line == null) { if (!target.IsLine) request.ClearLine = true; }
                else { request.LineColor = painter.Line; request.LineWidthEmu = painter.LineWidth; }
                var styled = _editor.SetObjectStyle(request);
                if (!styled.Ok) { Note(styled.Message, false); return; }
            }
            if (painter.Text != null && target.IsTextBearing && target.Paragraphs.Count > 0)
            {
                var list = target.Paragraphs.Select(p => p.Clone()).ToList();
                foreach (var p in list) p.CopyFormatFrom(painter.Text);
                var r = _editor.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = target.Id, Paragraphs = list, NoMerge = true });
                if (!r.Ok) { Note(r.Message, false); return; }
            }
            SelectObject(target.Id);
            Note("已套用格式");
        }

        private void RunFormat(string what)
        {
            if (!HasTextTarget) { Hint("请先选中带文字的对象"); return; }
            var fmt = CurrentFormat();
            if (what.StartsWith("font:", StringComparison.Ordinal)) { ApplyFont(what.Substring(5)); TouchCaret(); return; }
            if (what.StartsWith("spacing:", StringComparison.Ordinal))
            {
                if (TryParseNumber(what.Substring(8), out var multiple)) ApplyLineSpacing(multiple);
                TouchCaret();
                return;
            }
            switch (what)
            {
                case "bold": { var on = !fmt.Bold; FormatChars((ref CharFormat f) => f.Bold = on); break; }
                case "italic": { var on = !fmt.Italic; FormatChars((ref CharFormat f) => f.Italic = on); break; }
                case "underline": { var on = !fmt.Underline; FormatChars((ref CharFormat f) => f.Underline = on); break; }
                case "strike": { var on = !fmt.Strike; FormatChars((ref CharFormat f) => f.Strike = on); break; }
                case "bullet": { var on = !fmt.Bullet; FormatSelectedParagraphs((p, _) => p.Bullet = on); break; }
                case "alignLeft": FormatSelectedParagraphs((p, _) => p.Alignment = ParagraphAlignment.Left); break;
                case "alignCenter": FormatSelectedParagraphs((p, _) => p.Alignment = ParagraphAlignment.Center); break;
                case "alignRight": FormatSelectedParagraphs((p, _) => p.Alignment = ParagraphAlignment.Right); break;
                case "grow": StepFontSize(1); break;
                case "shrink": StepFontSize(-1); break;
            }
            TouchCaret();
        }
    }
}
