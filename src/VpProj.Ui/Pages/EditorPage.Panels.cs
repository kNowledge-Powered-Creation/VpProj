using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using VpProj.Edit;
using VpProj.Edit.Model;
using VpProj.Ui.Components;
using VpProj.Ui.Core;
using VpProj.Ui.Design;
using VpProj.Ui.Rendering;

namespace VpProj.Ui.Pages
{
    /// <summary>界面里的输入框（查找、属性、字号、备注…）、备注窗格、属性面板、查找替换面板与小型表单。</summary>
    public sealed partial class EditorPage
    {
        // ================================================================ 通用输入框

        private sealed class FieldState
        {
            public string Id, Text, Original;
            public int Caret;
            public int Anchor = -1;
            public bool Multiline;
            public Action<string> Commit, Changed;
            public Action Enter;
            public Rect Rect;
            public TextStyle Style;
            public bool Dragging;
            public bool HasSelection => Anchor >= 0 && Anchor != Caret;
        }

        private FieldState _field;

        /// <summary>当前聚焦的输入框标识（无则为 null）。</summary>
        public string ActiveFieldId => _field?.Id;

        /// <summary>
        /// 画一个输入框并登记命中区。未聚焦时显示 <paramref name="value"/>；聚焦后编辑的是自己的缓冲区，
        /// 回车 / Tab / 点击别处时把结果交给 <paramref name="commit"/>（内容没变就不提交），Esc 放弃。
        /// </summary>
        private void TextField(Surface s, Rect r, string id, string value, Action<string> commit, string placeholder = null,
            Action<string> changed = null, bool multiline = false, bool disabled = false, Action onEnter = null)
        {
            var key = "field:" + id;
            var focused = _field != null && _field.Id == id;
            var style = (r.H < 26 && !multiline ? TextStyle.Caption : TextStyle.Body).WithColor(C(disabled ? Tokens.TextPlaceholder : Tokens.TextPrimary));
            if (focused)
            {
                // 每帧刷新回调与位置：闭包里捕获的对象（当前页、所选对象）始终是最新的。
                _field.Commit = commit; _field.Changed = changed; _field.Enter = onEnter; _field.Rect = r; _field.Style = style;
            }
            s.Fill(r, C(disabled ? Tokens.HoverNeutral : Tokens.Surface), Tokens.RadiusTag);
            s.Stroke(r, C(focused ? Tokens.Action : Hover(key) && !disabled ? Tokens.TextPlaceholder : Tokens.Border), 1, Tokens.RadiusTag);
            var inner = new Rect(r.X + 6, r.Y + (multiline ? 4 : 0), Math.Max(1, r.W - 12), r.H - (multiline ? 8 : 0));
            var text = focused ? _field.Text : value ?? string.Empty;
            s.ClipPush(new Rect(r.X + 2, r.Y + 1, r.W - 4, r.H - 2));
            if (text.Length == 0 && !string.IsNullOrEmpty(placeholder) && !(focused && multiline))
                s.Label(placeholder, multiline ? new Rect(inner.X, inner.Y, inner.W, style.Size * 1.5) : inner, style.WithColor(C(Tokens.TextPlaceholder)));
            var lineH = style.Size * 1.5;
            if (multiline)
            {
                var lines = FieldLines(text, style, inner.W);
                for (var i = 0; i < lines.Count; i++)
                {
                    var (start, len) = lines[i];
                    var y = inner.Y + i * lineH;
                    if (y > r.Bottom) break;
                    if (focused && _field.HasSelection)
                    {
                        var a = Math.Min(_field.Anchor, _field.Caret); var b = Math.Max(_field.Anchor, _field.Caret);
                        var s0 = Math.Max(a, start); var s1 = Math.Min(b, start + len);
                        if (s1 > s0)
                            s.Fill(new Rect(inner.X + TextMeasure.Width(text.Substring(start, s0 - start), style), y,
                                TextMeasure.Width(text.Substring(s0, s1 - s0), style), lineH), C(Tokens.BrandBorder));
                    }
                    if (len > 0) s.TextLine(text.Substring(start, len), inner.X, y + (lineH - style.Size * style.LineHeight) / 2, inner.W, style);
                }
                if (focused && _caretOn)
                {
                    var li = FieldLineOf(lines, _field.Caret);
                    var (start, _) = lines[li];
                    var cx = inner.X + TextMeasure.Width(text.Substring(start, Math.Max(0, Math.Min(_field.Caret, text.Length) - start)), style);
                    s.Fill(new Rect(cx, inner.Y + li * lineH + 2, 1.2, lineH - 4), C(Tokens.TextPrimary));
                }
            }
            else
            {
                var caretX = focused ? TextMeasure.Width(text.Substring(0, Math.Min(_field.Caret, text.Length)), style) : 0;
                var scroll = Math.Max(0, caretX - inner.W + 2);
                var top = r.Y + (r.H - style.Size * style.LineHeight) / 2;
                if (focused && _field.HasSelection)
                {
                    var a = Math.Min(_field.Anchor, _field.Caret); var b = Math.Max(_field.Anchor, _field.Caret);
                    var x0 = inner.X - scroll + TextMeasure.Width(text.Substring(0, a), style);
                    s.Fill(new Rect(x0, r.Y + 3, TextMeasure.Width(text.Substring(a, b - a), style), r.H - 6), C(Tokens.BrandBorder));
                }
                if (text.Length > 0) s.TextLine(text, inner.X - scroll, top, Math.Max(inner.W, TextMeasure.Width(text, style) + 4), style);
                if (focused && _caretOn) s.Fill(new Rect(inner.X - scroll + caretX, r.Y + 4, 1.2, r.H - 8), C(Tokens.TextPrimary));
            }
            s.ClipPop();
            if (disabled) { Block(r, key); return; }
            Hit(r, key, e => FieldPointer(id, value ?? string.Empty, r, inner, style, multiline, commit, changed, onEnter, e));
        }

        /// <summary>多行输入框的行表：每行在全文里的 (起点, 长度)；换行符不属于任何一行。</summary>
        private static List<(int Start, int Length)> FieldLines(string text, TextStyle style, double width)
        {
            var lines = new List<(int, int)>(4);
            var pos = 0;
            foreach (var para in (text ?? string.Empty).Split('\n'))
            {
                foreach (var (start, len) in SlideTextLayout.Wrap(para, style, Math.Max(20, width)))
                    lines.Add((pos + start, len));
                pos += para.Length + 1;
            }
            if (lines.Count == 0) lines.Add((0, 0));
            return lines;
        }

        private static int FieldLineOf(List<(int Start, int Length)> lines, int caret)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var end = lines[i].Start + lines[i].Length;
                var nextStart = i + 1 < lines.Count ? lines[i + 1].Start : int.MaxValue;
                // 行尾位置归本行，除非下一行紧接着从这里开始（自动折行处归下一行）。
                if (caret < end || (caret == end && nextStart != end)) return i;
            }
            return lines.Count - 1;
        }

        private static int FieldOffsetAt(string text, TextStyle style, double x)
        {
            var cx = 0.0;
            for (var i = 0; i < text.Length; i++)
            {
                var a = TextMeasure.Advance(text[i], style.Size, style.Weight);
                if (x < cx + a / 2) return i;
                cx += a;
            }
            return text.Length;
        }

        private int FieldCaretFromPoint(FieldState f, Rect inner, double x, double y)
        {
            if (!f.Multiline)
            {
                var caretX = TextMeasure.Width(f.Text.Substring(0, Math.Min(f.Caret, f.Text.Length)), f.Style);
                var scroll = Math.Max(0, caretX - inner.W + 2);
                return FieldOffsetAt(f.Text, f.Style, x - inner.X + scroll);
            }
            var lines = FieldLines(f.Text, f.Style, inner.W);
            var li = Math.Max(0, Math.Min(lines.Count - 1, (int)Math.Floor((y - inner.Y) / (f.Style.Size * 1.5))));
            var (start, len) = lines[li];
            return start + FieldOffsetAt(f.Text.Substring(start, len), f.Style, x - inner.X);
        }

        private void FieldPointer(string id, string value, Rect r, Rect inner, TextStyle style, bool multiline,
            Action<string> commit, Action<string> changed, Action onEnter, InputEvent e)
        {
            if (e.Kind == InputEventKind.PointerDown && e.Button == 0)
            {
                _popup = null;
                if (_field == null || _field.Id != id)
                {
                    CommitField();
                    if (_textEdit != null && id != "fontSize") CommitTextEdit();
                    _field = new FieldState
                    {
                        Id = id, Text = value, Original = value, Multiline = multiline,
                        Commit = commit, Changed = changed, Enter = onEnter, Rect = r, Style = style,
                    };
                    if (multiline) { _field.Caret = FieldCaretFromPoint(_field, inner, e.X, e.Y); }
                    else { _field.Anchor = 0; _field.Caret = value.Length; }     // 单行框首次点入：全选，直接打字即替换
                    FocusKey = "field:" + id;
                }
                else
                {
                    _field.Caret = FieldCaretFromPoint(_field, inner, e.X, e.Y);
                    _field.Anchor = _field.Caret;
                    _field.Dragging = true;
                }
                TouchCaret();
                BuildDirty = true;
            }
            else if (e.Kind == InputEventKind.PointerMove && _field != null && _field.Id == id && _field.Dragging)
            {
                _field.Caret = FieldCaretFromPoint(_field, inner, e.X, e.Y);
                BuildDirty = true;
            }
            else if (e.Kind == InputEventKind.PointerUp && _field != null)
            {
                _field.Dragging = false;
                if (_field.Anchor == _field.Caret) _field.Anchor = -1;
            }
        }

        /// <summary>提交当前输入框（内容有变化才回调）并取消聚焦。</summary>
        private void CommitField()
        {
            if (_field == null) return;
            var f = _field;
            _field = null;
            if (FocusKey == "field:" + f.Id) FocusKey = null;
            BuildDirty = true;
            if (f.Text != f.Original) f.Commit?.Invoke(f.Text);
        }

        private void CancelField()
        {
            if (_field == null) return;
            var f = _field;
            _field = null;
            if (f.Text != f.Original) f.Changed?.Invoke(f.Original);
            BuildDirty = true;
        }

        private void FieldInsert(string text)
        {
            var f = _field;
            if (f == null || string.IsNullOrEmpty(text)) return;
            if (!f.Multiline) text = text.Replace("\r", string.Empty).Replace("\n", " ");
            else text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            FieldDeleteSelection();
            f.Caret = Math.Max(0, Math.Min(f.Caret, f.Text.Length));
            f.Text = f.Text.Insert(f.Caret, text);
            f.Caret += text.Length;
            f.Changed?.Invoke(f.Text);
        }

        private bool FieldDeleteSelection()
        {
            var f = _field;
            if (f == null || !f.HasSelection) { if (f != null) f.Anchor = -1; return false; }
            var a = Math.Min(f.Anchor, f.Caret); var b = Math.Max(f.Anchor, f.Caret);
            f.Text = f.Text.Remove(a, b - a);
            f.Caret = a;
            f.Anchor = -1;
            return true;
        }

        /// <summary>输入框聚焦时的按键。返回 false 表示这个键不归输入框管（交给全局快捷键）。</summary>
        private bool FieldKey(InputEvent e)
        {
            var f = _field;
            var k = e.Key ?? string.Empty;
            TouchCaret();
            BuildDirty = true;
            if (e.PrimaryModifier)
            {
                switch (k.ToLowerInvariant())
                {
                    case "a": f.Anchor = 0; f.Caret = f.Text.Length; return true;
                    case "c":
                    case "x":
                        if (f.HasSelection)
                        {
                            var a = Math.Min(f.Anchor, f.Caret); var b = Math.Max(f.Anchor, f.Caret);
                            SystemClipboard.Text = f.Text.Substring(a, b - a);
                            if (k.ToLowerInvariant() == "x") { FieldDeleteSelection(); f.Changed?.Invoke(f.Text); }
                        }
                        return true;
                    case "v": FieldInsert(SystemClipboard.Text); return true;
                    case "z": case "y": return true;      // 输入框内不触发文稿级撤销
                }
                // 其它组合键（保存、查找…）：先确认输入，再按全局快捷键处理。
                CommitField();
                return false;
            }
            void Move(int to)
            {
                if (e.Shift) { if (f.Anchor < 0) f.Anchor = f.Caret; }
                else f.Anchor = -1;
                f.Caret = Math.Max(0, Math.Min(f.Text.Length, to));
            }
            switch (k)
            {
                case "Escape":
                    CancelField();
                    if (f.Id == "findQuery" || f.Id == "findReplace") CloseFind();
                    return true;
                case "Enter":
                    if (f.Multiline) { FieldInsert("\n"); return true; }
                    if (f.Enter != null)
                    {
                        // 查找框：回车 = 定位下一处，焦点留在框里可以继续按。
                        if (f.Text != f.Original) { f.Original = f.Text; f.Commit?.Invoke(f.Text); }
                        f.Enter();
                        return true;
                    }
                    CommitField();
                    return true;
                case "Tab": CommitField(); return true;
                case "Backspace":
                    if (!FieldDeleteSelection() && f.Caret > 0) { f.Text = f.Text.Remove(f.Caret - 1, 1); f.Caret--; }
                    f.Changed?.Invoke(f.Text);
                    return true;
                case "Delete":
                    if (!FieldDeleteSelection() && f.Caret < f.Text.Length) f.Text = f.Text.Remove(f.Caret, 1);
                    f.Changed?.Invoke(f.Text);
                    return true;
                case "ArrowLeft": Move(!e.Shift && f.HasSelection ? Math.Min(f.Anchor, f.Caret) : f.Caret - 1); return true;
                case "ArrowRight": Move(!e.Shift && f.HasSelection ? Math.Max(f.Anchor, f.Caret) : f.Caret + 1); return true;
                case "Home": Move(FieldLineBound(f, true)); return true;
                case "End": Move(FieldLineBound(f, false)); return true;
                case "ArrowUp":
                case "ArrowDown":
                    if (!f.Multiline) { Move(k == "ArrowUp" ? 0 : f.Text.Length); return true; }
                    {
                        var inner = new Rect(f.Rect.X + 6, f.Rect.Y + 4, Math.Max(1, f.Rect.W - 12), f.Rect.H - 8);
                        var lines = FieldLines(f.Text, f.Style, inner.W);
                        var li = FieldLineOf(lines, f.Caret);
                        var target = li + (k == "ArrowUp" ? -1 : 1);
                        if (target < 0) { Move(0); return true; }
                        if (target >= lines.Count) { Move(f.Text.Length); return true; }
                        var x = TextMeasure.Width(f.Text.Substring(lines[li].Start, f.Caret - lines[li].Start), f.Style);
                        var (ts, tl) = lines[target];
                        Move(ts + FieldOffsetAt(f.Text.Substring(ts, tl), f.Style, x));
                    }
                    return true;
            }
            if (k.Length == 1 && !char.IsControl(k[0])) { FieldInsert(k); return true; }
            // 多字符的输入（输入法整串上屏）。
            if (k.Length > 1 && !IsNamedKey(k)) { FieldInsert(k); return true; }
            return true;
        }

        private static int FieldLineBound(FieldState f, bool start)
        {
            if (!f.Multiline) return start ? 0 : f.Text.Length;
            var inner = Math.Max(1, f.Rect.W - 12);
            var lines = FieldLines(f.Text, f.Style, inner);
            var li = FieldLineOf(lines, f.Caret);
            return start ? lines[li].Start : lines[li].Start + lines[li].Length;
        }

        private static bool IsNamedKey(string k) =>
            k.StartsWith("Arrow", StringComparison.Ordinal) || k.StartsWith("Alt+", StringComparison.Ordinal)
            || k.StartsWith("Page", StringComparison.Ordinal) || (k.Length <= 3 && k[0] == 'F' && char.IsDigit(k[1]))
            || k == "Home" || k == "End" || k == "Enter" || k == "Escape" || k == "Tab" || k == "Backspace" || k == "Delete"
            || k == "Insert" || k == "Space";

        /// <summary>把聚焦输入框内的文本整体替换（自检用它构造输入）。</summary>
        public void ReplaceTextOnFocus(string text)
        {
            if (_field != null)
            {
                _field.Text = text ?? string.Empty;
                _field.Caret = _field.Text.Length;
                _field.Anchor = -1;
                _field.Changed?.Invoke(_field.Text);
            }
            else if (FocusKey == "accentInput") _accentText = text ?? string.Empty;
            else if (FocusKey == "fontInput") _fontText = text ?? string.Empty;
            BuildDirty = true;
        }

        /// <summary>聚焦一个输入框并填入内容（自检与自动化使用；等价于点进输入框后输入）。</summary>
        public bool FocusField(string id)
        {
            var before = _field?.Id;
            if (!Click("field:" + id)) return false;
            return _field != null && _field.Id == id || before == id;
        }

        // ================================================================ 备注窗格

        private void DrawNotes(Surface s)
        {
            if (_notesPane.H <= 0) return;
            s.Fill(_notesPane, C(Tokens.Surface));
            Block(_notesPane, "notesPane");
            s.Fill(new Rect(_notesPane.X, _notesPane.Y, _notesPane.W, 1), C(Tokens.Border));
            var slide = CurrentSlide;
            if (slide == null) return;
            var r = new Rect(_notesPane.X + 8, _notesPane.Y + 6, _notesPane.W - 16, _notesPane.H - 12);
            var slideId = slide.Id;
            TextField(s, r, "notes", slide.Notes ?? string.Empty, v =>
            {
                var result = _editor.SetNotes(slideId, v);
                if (!result.Ok) Note(result.Message, false);
            }, "单击此处添加备注", null, true);
        }

        // ================================================================ 属性面板（基线 B-F10：位置尺寸、填充、描边）

        private void DrawProps(Surface s)
        {
            if (_rightPane.W <= 0) return;
            s.Fill(_rightPane, C(Tokens.Surface));
            Block(_rightPane, "propsPane");
            s.Fill(new Rect(_rightPane.X, _rightPane.Y, 1, _rightPane.H), C(Tokens.Border));
            var x = _rightPane.X + Tokens.Space4;
            var w = _rightPane.W - Tokens.Space4 * 2;
            var y = _rightPane.Y + Tokens.Space3;
            s.Label("设置形状格式", new Rect(x, y, w - 28, 24), TextStyle.Section.WithColor(C(Tokens.TextStrong)));
            var close = new Rect(_rightPane.Right - 36, y - 1, 26, 26);
            if (Hover("props:close")) s.Fill(close, C(Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Icon("x", new Rect(close.X + 6, close.Y + 6, 14, 14), C(Tokens.TextSecondary), 1.6);
            OnClick(close, "props:close", () => { _showProps = false; BuildDirty = true; }, "关闭");
            y += 36;

            var obj = PrimaryObject;
            var slide = CurrentSlide;
            if (obj == null || slide == null)
            {
                s.Text("选择幻灯片上的一个对象，即可在这里查看和修改它的位置、大小、填充与线条。",
                    new Rect(x, y, w, 60), TextStyle.Caption.WithColor(C(Tokens.TextCaption)), TextAlign.Left, TextVerticalAlign.Top);
                return;
            }

            var kind = obj.Kind == SlideObjectKind.Placeholder ? "占位符" : obj.Kind == SlideObjectKind.Picture ? "图片"
                : obj.Kind == SlideObjectKind.TextBox ? "文本框" : obj.IsLine ? (obj.Geometry == ShapeGeometry.Arrow ? "箭头" : "直线") : "形状";
            s.Label(_selection.Count > 1 ? $"已选中 {_selection.Count} 个对象（以最后选中的{kind}为准）" : kind, new Rect(x, y, w, 20),
                TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
            y += 28;

            PropHeader(s, x, ref y, w, "大小与位置");
            var half = (w - 12) / 2;
            PropNumber(s, x, y, half, "水平位置", "propX", obj.Bounds.X, v => ApplyGeometry(obj, x: v));
            PropNumber(s, x + half + 12, y, half, "垂直位置", "propY", obj.Bounds.Y, v => ApplyGeometry(obj, y: v));
            y += 54;
            PropNumber(s, x, y, half, "宽度", "propW", obj.Bounds.Cx, v => ApplyGeometry(obj, cx: v));
            PropNumber(s, x + half + 12, y, half, "高度", "propH", obj.Bounds.Cy, v => ApplyGeometry(obj, cy: v));
            y += 62;

            if (obj.Kind != SlideObjectKind.Picture && !obj.IsLine)
            {
                PropHeader(s, x, ref y, w, "填充");
                PropColor(s, x, y, w, "props:fill", obj.FillColor, "无填充", () => OpenPalette("props:fill", "形状填充", true, hex => ApplyFill(hex)));
                y += 44;
            }
            PropHeader(s, x, ref y, w, "线条");
            PropColor(s, x, y, w, "props:line", obj.LineColor, "无线条", () => OpenPalette("props:line", "形状轮廓", true, hex => ApplyLine(hex)));
            y += 40;
            s.Label("宽度", new Rect(x, y, 40, 26), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x + 44, y, 90, 26), "propLineW",
                obj.LineColor == null ? string.Empty : FormatNumber(obj.LineWidthEmu / 12700.0) + " 磅",
                v => { if (TryParseNumber(v, out var pt) && pt > 0 && pt <= 100) ApplyLineWidth((long)Math.Round(pt * 12700)); else Hint("线条宽度须为 0 到 100 磅之间的数值"); },
                "磅", null, false, obj.LineColor == null);
        }

        private void PropHeader(Surface s, double x, ref double y, double w, string title)
        {
            s.Label(title, new Rect(x, y, w, 22), TextStyle.Body.WithWeight(Tokens.WeightMedium).WithColor(C(Tokens.TextPrimary)));
            y += 26;
        }

        private void PropNumber(Surface s, double x, double y, double w, string label, string id, long emu, Action<long> apply)
        {
            s.Label(label, new Rect(x, y, w, 18), TextStyle.Caption.WithColor(C(Tokens.TextSecondary)));
            TextField(s, new Rect(x, y + 20, w, 26), id, Cm(emu), v =>
            {
                if (TryParseNumber(v, out var cm)) apply((long)Math.Round(cm * 360000));
                else Hint("请输入以厘米为单位的数值");
            }, "厘米");
        }

        private void PropColor(Surface s, double x, double y, double w, string key, string hex, string noneText, Action open)
        {
            var r = new Rect(x, y, w, 30);
            s.Stroke(r, C(Hover(key) ? Tokens.TextPlaceholder : Tokens.Border), 1, Tokens.RadiusTag);
            var sw = new Rect(r.X + 6, r.Y + 6, 28, 18);
            var color = SlideRenderer.ParseColor(hex);
            if (color.HasValue) s.Fill(sw, color.Value, 2);
            else { s.Fill(sw, C(Tokens.Surface), 2); s.Path(new[] { (sw.X, sw.Bottom), (sw.Right, sw.Y) }, C(Tokens.StatusRed), 1.2); }
            s.Stroke(sw, C(Tokens.Border), 1, 2);
            s.Label(color.HasValue ? "#" + hex.ToUpperInvariant() : noneText, new Rect(sw.Right + 8, r.Y, r.W - 70, r.H), TextStyle.Body.WithColor(C(Tokens.TextPrimary)));
            s.Icon("chevron-down", new Rect(r.Right - 22, r.Y + 8, 14, 14), C(Tokens.TextSecondary), 1.5);
            OnClick(r, key, open, "选择颜色");
        }

        private static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var t = text.Trim().Replace("厘米", string.Empty).Replace("磅", string.Empty).Replace("cm", string.Empty)
                .Replace("pt", string.Empty).Replace("，", ".").Replace(",", ".").Trim();
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // ================================================================ 查找与替换（基线 B-P18）

        private sealed class FindState
        {
            public bool Open, Replace;
            public string Query = string.Empty, Replacement = string.Empty;
            public IReadOnlyList<TextMatch> Matches = Array.Empty<TextMatch>();
            public int Index = -1;
        }

        private readonly FindState _find = new FindState();

        public bool FindPanelOpen => _find.Open;
        public int FindMatchCount => _find.Matches.Count;
        public int FindCurrentIndex => _find.Index;

        private void OpenFind(bool replace)
        {
            if (_textEdit != null) CommitTextEdit();
            CommitField();
            _backstage = false;
            _find.Open = true;
            _find.Replace = replace;
            _popup = null;
            // 打开即聚焦查找框（保留上次的查找词并全选，直接输入即可替换）。
            _field = new FieldState { Id = "findQuery", Text = _find.Query, Original = _find.Query, Anchor = 0, Caret = _find.Query.Length };
            FocusKey = "field:findQuery";
            RunFind(false);
            BuildDirty = true;
        }

        private void CloseFind()
        {
            if (_field != null && (_field.Id == "findQuery" || _field.Id == "findReplace")) _field = null;
            _find.Open = false;
            BuildDirty = true;
        }

        /// <summary>按当前查找词重新检索全部幻灯片；保留当前位置（尽量停在同一处命中上）。</summary>
        private void RunFind(bool jump)
        {
            if (string.IsNullOrEmpty(_find.Query))
            {
                _find.Matches = Array.Empty<TextMatch>();
                _find.Index = -1;
                BuildDirty = true;
                return;
            }
            var result = _editor.Find(new FindRequest { Needle = _find.Query });
            _find.Matches = result.Ok && result.Matches != null ? result.Matches : Array.Empty<TextMatch>();
            if (_find.Matches.Count == 0) _find.Index = -1;
            else
            {
                // 从当前页开始往后找第一处命中：查找从“现在看着的地方”开始，而不是总跳回第一页。
                var order = _editor.Deck.Slides.Select(sl => sl.Id).ToList();
                var index = 0;
                for (var i = 0; i < _find.Matches.Count; i++)
                    if (order.IndexOf(_find.Matches[i].SlideId) >= _selectedSlideIndex) { index = i; break; }
                _find.Index = index;
                if (jump) GoToMatch();
            }
            BuildDirty = true;
        }

        private void FindStep(int delta)
        {
            if (_field != null && _field.Id == "findQuery") _find.Query = _field.Text;
            if (string.IsNullOrEmpty(_find.Query)) { Hint("请输入要查找的内容"); return; }
            if (_find.Matches.Count == 0)
            {
                RunFind(true);
                if (_find.Matches.Count == 0) Note("未找到“" + _find.Query + "”");
                return;
            }
            _find.Index = ((_find.Index + delta) % _find.Matches.Count + _find.Matches.Count) % _find.Matches.Count;
            GoToMatch();
        }

        private void GoToMatch()
        {
            if (_find.Index < 0 || _find.Index >= _find.Matches.Count) return;
            var m = _find.Matches[_find.Index];
            var page = _editor.Deck.Slides.FindIndex(sl => sl.Id == m.SlideId);
            if (page < 0) return;
            if (page != _selectedSlideIndex)
            {
                var field = _field;
                if (_textEdit != null) CommitTextEdit();
                _selectedSlideIndex = page;
                _selection.Clear();
                _scrollX = _scrollY = 0;
                EnsureThumbVisible();
                _field = field;
            }
            _selection.Clear();
            _selection.Add(m.ObjectId);
            Note($"第 {_find.Index + 1} 处，共 {_find.Matches.Count} 处（第 {page + 1} 张幻灯片）");
        }

        private void ReplaceCurrent()
        {
            SyncFindFields();
            if (string.IsNullOrEmpty(_find.Query)) { Hint("请输入要查找的内容"); return; }
            if (_find.Matches.Count == 0 || _find.Index < 0) { RunFind(true); if (_find.Matches.Count == 0) Note("未找到“" + _find.Query + "”"); return; }
            if (_extras == null) { Hint("当前环境不支持逐处替换，请使用“全部替换”"); return; }
            var index = _find.Index;
            var result = _extras.ReplaceOne(_find.Matches[index], _find.Replacement);
            if (!result.Ok) { Note(result.Message, false); return; }
            var res = _editor.Find(new FindRequest { Needle = _find.Query });
            _find.Matches = res.Ok && res.Matches != null ? res.Matches : Array.Empty<TextMatch>();
            if (_find.Matches.Count == 0) { _find.Index = -1; Note("已替换 1 处，没有更多匹配项"); return; }
            _find.Index = Math.Min(index, _find.Matches.Count - 1);
            GoToMatch();
            Note($"已替换 1 处，还有 {_find.Matches.Count} 处");
        }

        private void ReplaceAllMatches()
        {
            SyncFindFields();
            if (string.IsNullOrEmpty(_find.Query)) { Hint("请输入要查找的内容"); return; }
            var result = _editor.ReplaceAll(new ReplaceRequest { Needle = _find.Query, Replacement = _find.Replacement });
            Note(result.Ok ? (result.Replaced > 0 ? $"已替换 {result.Replaced} 处" : "未找到“" + _find.Query + "”") : result.Message, result.Ok);
            RunFind(false);
        }

        private void SyncFindFields()
        {
            if (_field == null) return;
            if (_field.Id == "findQuery") { _find.Query = _field.Text; _field.Original = _field.Text; }
            else if (_field.Id == "findReplace") { _find.Replacement = _field.Text; _field.Original = _field.Text; }
        }

        private void DrawFindPanel(Surface s)
        {
            if (!_find.Open) return;
            const double w = 380;
            var h = _find.Replace ? 118 : 78;
            var box = new Rect(Math.Max(_canvasArea.X + 8, _canvasArea.Right - w - 20), _canvasArea.Y + 10, Math.Min(w, _canvasArea.W - 16), h);
            s.Shadow(box, Tokens.FloatingShadow, Tokens.RadiusCard);
            s.Fill(box, C(Tokens.Surface), Tokens.RadiusCard);
            s.Stroke(box, C(Tokens.Border), 1, Tokens.RadiusCard);
            Block(box, "findPanel");
            var x = box.X + 12;
            var y = box.Y + 10;
            var fieldW = box.W - 24 - 96;
            TextField(s, new Rect(x, y, fieldW, 28), "findQuery", _find.Query, v => { _find.Query = v; RunFind(false); }, "查找内容",
                v => { _find.Query = v; RunFind(false); }, false, false, () => FindStep(1));
            var bx = x + fieldW + 4;
            PanelIcon(s, new Rect(bx, y, 28, 28), "find:prev", "arrow-up", () => FindStep(-1), "上一处");
            PanelIcon(s, new Rect(bx + 30, y, 28, 28), "find:next", "arrow-down", () => FindStep(1), "下一处 (Enter)");
            PanelIcon(s, new Rect(bx + 64, y, 28, 28), "find:close", "x", CloseFind, "关闭 (Esc)");
            y += 34;
            if (_find.Replace)
            {
                TextField(s, new Rect(x, y, fieldW, 28), "findReplace", _find.Replacement, v => _find.Replacement = v, "替换为", v => _find.Replacement = v);
                y += 34;
            }
            // 命中处数与当前定位页；范围固定为幻灯片正文对象（不含母版与版式）。
            string status;
            if (string.IsNullOrEmpty(_find.Query)) status = "在全部幻灯片的文字中查找";
            else if (_find.Matches.Count == 0) status = "无结果";
            else
            {
                var m = _find.Matches[Math.Max(0, Math.Min(_find.Index, _find.Matches.Count - 1))];
                var page = _editor.Deck.Slides.FindIndex(sl => sl.Id == m.SlideId) + 1;
                status = $"第 {_find.Index + 1} 处，共 {_find.Matches.Count} 处 · 第 {page} 张幻灯片";
            }
            var statusColor = !string.IsNullOrEmpty(_find.Query) && _find.Matches.Count == 0 ? Tokens.StatusRed : Tokens.TextCaption;
            if (_find.Replace)
            {
                var all = new Rect(box.Right - 12 - 84, y, 84, 26);
                var one = new Rect(all.X - 6 - 60, y, 60, 26);
                PanelButton(s, one, "find:replaceOne", "替换", ReplaceCurrent, false);
                PanelButton(s, all, "find:replaceAll", "全部替换", ReplaceAllMatches, true);
                s.Label(status, new Rect(x, y, one.X - x - 6, 26), TextStyle.Caption.WithColor(C(statusColor)));
            }
            else
            {
                var toggle = new Rect(box.Right - 12 - 60, y, 60, 26);
                PanelButton(s, toggle, "find:toReplace", "替换…", () => { _find.Replace = true; BuildDirty = true; }, false);
                s.Label(status, new Rect(x, y, toggle.X - x - 6, 26), TextStyle.Caption.WithColor(C(statusColor)));
            }
        }

        private void PanelIcon(Surface s, Rect r, string key, string icon, Action action, string tip)
        {
            if (Hover(key)) s.Fill(r, C(Tokens.HoverNeutral), Tokens.RadiusTag);
            s.Icon(icon, new Rect(r.X + (r.W - 16) / 2, r.Y + (r.H - 16) / 2, 16, 16), C(Tokens.TextSecondary), 1.6);
            OnClick(r, key, action, tip);
        }

        private void PanelButton(Surface s, Rect r, string key, string text, Action action, bool primary)
        {
            if (primary) s.Fill(r, C(Hover(key) ? Tokens.ActionHover : Tokens.Action), Tokens.RadiusTag);
            else
            {
                s.Fill(r, C(Hover(key) ? Tokens.HoverNeutral : Tokens.Surface), Tokens.RadiusTag);
                s.Stroke(r, C(Tokens.Border), 1, Tokens.RadiusTag);
            }
            s.Label(text, r, TextStyle.Caption.WithColor(primary ? Argb.FromHex("#FFFFFF") : C(Tokens.TextPrimary)), TextAlign.Center);
            OnClick(r, key, action);
        }

        /// <summary>当前命中处在画布上的高亮（只画在界面上）。</summary>
        private void DrawFindHighlight(Surface s, Slide slide)
        {
            if (!_find.Open || _find.Matches.Count == 0) return;
            var theme = _editor.Deck.Theme;
            for (var i = 0; i < _find.Matches.Count; i++)
            {
                var m = _find.Matches[i];
                if (m.SlideId != slide.Id) continue;
                var obj = slide.Objects.FirstOrDefault(o => o.Id == m.ObjectId);
                if (obj == null || (_textEdit != null && _textEdit.ObjectId == obj.Id)) continue;
                var layout = SlideTextLayout.Build(_transform.Map(BoundsOf(obj)), obj.Kind, obj.Placeholder, obj.Paragraphs, theme, _transform.Scale);
                foreach (var line in layout.Lines)
                {
                    if (line.Paragraph != m.ParagraphIndex) continue;
                    var s0 = Math.Max(m.Start, line.Start); var s1 = Math.Min(m.Start + m.Length, line.Start + line.Length);
                    if (s1 <= s0) continue;
                    var x0 = line.X + line.WidthTo(s0 - line.Start);
                    var x1 = line.X + line.WidthTo(s1 - line.Start);
                    s.Fill(new Rect(x0, line.Top, x1 - x0, line.Height), Argb.WithAlpha(Argb.FromHex(i == _find.Index ? "#FF9F1A" : "#FFD84D"), i == _find.Index ? 0.55 : 0.35));
                }
            }
        }

        // ================================================================ 小型表单（自定义幻灯片大小）

        private sealed class FormState
        {
            public string Title, Hint;
            public List<(string Id, string Label)> Fields = new List<(string, string)>();
            public Dictionary<string, string> Values = new Dictionary<string, string>();
            public Action<Dictionary<string, string>> Ok;
        }

        private FormState _form;

        public bool FormOpen => _form != null;

        private void DrawForm(Surface s)
        {
            if (_form == null) return;
            var f = _form;
            Hit(_viewport, "form:backdrop", _ => { });
            s.Fill(_viewport, Argb.WithAlpha(Argb.FromHex("#000000"), 0.28));
            var h = 64 + f.Fields.Count * 40 + (string.IsNullOrEmpty(f.Hint) ? 0 : 28) + 60;
            var box = new Rect(_viewport.X + (_viewport.W - 360) / 2, _viewport.Y + (_viewport.H - h) / 2, 360, h);
            s.Shadow(box, Tokens.WindowShadow, Tokens.RadiusDialog);
            s.Fill(box, C(Tokens.Surface), Tokens.RadiusDialog);
            Block(box, "form:body");
            s.Label(f.Title, new Rect(box.X + 24, box.Y + 18, box.W - 48, 26), TextStyle.DialogTitle.WithColor(C(Tokens.TextStrong)));
            var y = box.Y + 60;
            foreach (var (id, label) in f.Fields)
            {
                s.Label(label, new Rect(box.X + 24, y, 96, 30), TextStyle.Body.WithColor(C(Tokens.TextSecondary)));
                var fid = id;
                TextField(s, new Rect(box.X + 124, y, box.W - 148, 30), "form:" + id, f.Values[id], v => f.Values[fid] = v, null, v => f.Values[fid] = v);
                y += 40;
            }
            if (!string.IsNullOrEmpty(f.Hint))
            {
                s.Label(f.Hint, new Rect(box.X + 24, y, box.W - 48, 20), TextStyle.Caption.WithColor(C(Tokens.TextCaption)));
                y += 28;
            }
            var ok = new Rect(box.Right - 24 - 80, box.Bottom - 20 - 32, 80, 32);
            var cancel = new Rect(ok.X - 8 - 80, ok.Y, 80, 32);
            s.Fill(cancel, C(Hover("form:cancel") ? Tokens.HoverNeutral : Tokens.Surface), Tokens.RadiusButton);
            s.Stroke(cancel, C(Tokens.Border), 1, Tokens.RadiusButton);
            s.Label("取消", cancel, TextStyle.Body.WithColor(C(Tokens.TextPrimary)), TextAlign.Center);
            OnClick(cancel, "form:cancel", () => { _field = null; _form = null; BuildDirty = true; });
            s.Fill(ok, C(Hover("form:ok") ? Tokens.ActionHover : Tokens.Action), Tokens.RadiusButton);
            s.Label("确定", ok, TextStyle.Body.WithColor(Argb.FromHex("#FFFFFF")), TextAlign.Center);
            OnClick(ok, "form:ok", SubmitForm);
        }

        private void SubmitForm()
        {
            var f = _form;
            if (f == null) return;
            CommitField();
            _form = null;
            BuildDirty = true;
            f.Ok?.Invoke(f.Values);
        }

        /// <summary>给打开着的表单填值（自检与自动化使用）。</summary>
        public bool SetFormValue(string id, string value)
        {
            if (_form == null || !_form.Values.ContainsKey(id)) return false;
            if (_field != null && _field.Id == "form:" + id) _field = null;
            _form.Values[id] = value ?? string.Empty;
            BuildDirty = true;
            return true;
        }
    }
}
