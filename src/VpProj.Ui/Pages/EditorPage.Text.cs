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
    /// <summary>画布内的文本编辑：光标、选区、分段与列表级别、文字格式。</summary>
    public sealed partial class EditorPage
    {
        private sealed class TextEditState
        {
            public Guid SlideId, ObjectId;
            public int ParagraphIndex, Caret;
            public int AnchorParagraph = -1, AnchorCaret;
            /// <summary>上下移动光标时记住的横坐标（连续按 ↑ / ↓ 不会越走越偏）。</summary>
            public double GoalX = double.NaN;
            /// <summary>正在编辑表格的哪个单元格；编辑普通对象时为 -1。</summary>
            public int CellRow = -1, CellColumn = -1;
            public bool IsCell => CellRow >= 0;
            public bool HasSelection => AnchorParagraph >= 0 && (AnchorParagraph != ParagraphIndex || AnchorCaret != Caret);
            public void ClearSelection() => AnchorParagraph = -1;
        }

        private TextEditState _textEdit;
        private List<TextParagraph> _editingParagraphs;
        private double _lastTextClickAt = double.MinValue;
        private double _lastTextClickX, _lastTextClickY;

        /// <summary>文字级别上限（基线 B-R12：1—5 级）。</summary>
        private const int MaxLevel = 5;

        private static readonly double[] FontSizes =
        {
            8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 40, 44, 48, 54, 60, 66, 72, 80, 88, 96,
        };

        /// <summary>编辑缓冲区（编辑中对象的段落）；不在编辑时为空表。</summary>
        public IReadOnlyList<TextParagraph> EditingParagraphs =>
            _editingParagraphs ?? (IReadOnlyList<TextParagraph>)Array.Empty<TextParagraph>();

        /// <summary>光标位置（段序号、段内字符下标）；不在编辑时为 (-1, -1)。</summary>
        public (int Paragraph, int Offset) CaretPosition => _textEdit == null ? (-1, -1) : (_textEdit.ParagraphIndex, _textEdit.Caret);

        private SlideObject EditObject()
        {
            if (_textEdit == null) return null;
            foreach (var slide in _editor.Deck.Slides)
                if (slide.Id == _textEdit.SlideId)
                    return slide.Objects.FirstOrDefault(o => o.Id == _textEdit.ObjectId);
            return null;
        }

        /// <summary>编辑缓冲区对应的文稿段落：对象自己的文字，或表格里正在编辑的那个单元格的文字。</summary>
        private List<TextParagraph> EditSource(SlideObject obj)
        {
            if (obj == null || _textEdit == null) return null;
            if (!_textEdit.IsCell) return obj.Paragraphs;
            var table = obj.Table;
            if (table == null || _textEdit.CellRow >= table.Rows.Count || _textEdit.CellColumn >= table.Rows[_textEdit.CellRow].Cells.Count) return null;
            return table.Rows[_textEdit.CellRow].Cells[_textEdit.CellColumn].Paragraphs;
        }

        /// <summary>正在编辑的单元格位置；不在编辑单元格时为 (-1, -1)。</summary>
        public (int Row, int Column) EditingCell => _textEdit != null && _textEdit.IsCell ? (_textEdit.CellRow, _textEdit.CellColumn) : (-1, -1);

        /// <summary>表格各单元格在画布上的范围（正在编辑的单元格按编辑缓冲区排）。</summary>
        private List<SlideRenderer.TableCellBox> TableCells(SlideObject obj)
        {
            if (obj?.Table == null) return new List<SlideRenderer.TableCellBox>();
            var editing = _textEdit != null && _textEdit.IsCell && _textEdit.ObjectId == obj.Id;
            return SlideRenderer.LayoutTable(_transform.Map(BoundsOf(obj)), obj.Table, _editor.Deck.Theme, _transform.Scale,
                editing ? _textEdit.CellRow : -1, editing ? _textEdit.CellColumn : -1, editing ? _editingParagraphs : null);
        }

        /// <summary>画布上一点落在表格的哪个单元格；不在任何单元格里时返回 null。</summary>
        private SlideRenderer.TableCellBox CellAt(SlideObject obj, double x, double y)
        {
            foreach (var cell in TableCells(obj)) if (cell.Box.Contains(x, y)) return cell;
            return null;
        }

        /// <summary>进入表格某个单元格的文字编辑；光标落在文末。</summary>
        public bool BeginCellEdit(Guid objectId, int row, int column)
        {
            var slide = CurrentSlide;
            var obj = FindObject(objectId);
            if (slide == null || obj?.Table == null || _masterView) return false;
            if (row < 0 || row >= obj.Table.Rows.Count || column < 0 || column >= obj.Table.Rows[row].Cells.Count || obj.Table.Rows[row].Cells[column].Merged) return false;
            if (_textEdit != null)
            {
                if (_textEdit.ObjectId == objectId && _textEdit.CellRow == row && _textEdit.CellColumn == column) return true;
                CommitTextEdit();
                obj = FindObject(objectId);
                if (obj?.Table == null || row >= obj.Table.Rows.Count || column >= obj.Table.Rows[row].Cells.Count) return false;
            }
            CommitField();
            _popup = null;
            _insertTool = null;
            _editingParagraphs = obj.Table.Rows[row].Cells[column].Paragraphs.Select(p => p.Clone()).ToList();
            if (_editingParagraphs.Count == 0) _editingParagraphs.Add(new TextParagraph(string.Empty));
            _textEdit = new TextEditState
            {
                SlideId = slide.Id, ObjectId = objectId, CellRow = row, CellColumn = column,
                ParagraphIndex = _editingParagraphs.Count - 1,
                Caret = (_editingParagraphs[_editingParagraphs.Count - 1].Text ?? string.Empty).Length,
            };
            _selection.Clear();
            _selection.Add(objectId);
            _domain = Domain.Canvas;
            FocusKey = "textedit";
            _drag.Mode = DragMode.None;
            TouchCaret();
            BuildDirty = true;
            return true;
        }

        /// <summary>Tab / Shift+Tab：移到下一个 / 上一个单元格（跳过被合并掉的）；在最后一格按 Tab 时加一行。</summary>
        private void MoveCell(int dir)
        {
            var st = _textEdit;
            var obj = EditObject();
            if (st == null || !st.IsCell || obj?.Table == null) return;
            var id = obj.Id; var slideId = st.SlideId;
            int row = st.CellRow, column = st.CellColumn;
            for (var guard = 0; guard < 10000; guard++)
            {
                column += dir;
                if (column >= obj.Table.Rows[row].Cells.Count) { row++; column = 0; }
                else if (column < 0) { row--; if (row >= 0) column = obj.Table.Rows[row].Cells.Count - 1; }
                if (row < 0) return;
                if (row >= obj.Table.Rows.Count)
                {
                    CommitTextEdit();
                    var added = _extras?.EditTable(slideId, id, TableEdit.InsertRowBelow, row - 1, 0);
                    if (added == null || !added.Ok) { if (added != null) Note(added.Message, false); BeginCellEdit(id, st.CellRow, st.CellColumn); return; }
                    BeginCellEdit(id, row, 0);
                    SelectAllText();
                    return;
                }
                if (!obj.Table.Rows[row].Cells[column].Merged) break;
            }
            BeginCellEdit(id, row, column);
            SelectAllText();
        }

        private static bool AllEmpty(IReadOnlyList<TextParagraph> paragraphs)
        {
            foreach (var p in paragraphs) if (!string.IsNullOrEmpty(p.Text)) return false;
            return true;
        }

        private static bool SameText(IReadOnlyList<TextParagraph> a, IReadOnlyList<TextParagraph> b)
        {
            // 两边都没有文字：视为相同（进入编辑时给空对象补的那一段不算改动）。
            if (AllEmpty(a) && AllEmpty(b)) return true;
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!a[i].StructurallyEquals(b[i])) return false;
            return true;
        }

        /// <summary>编辑缓冲区里有还没写进文稿的改动。</summary>
        public bool HasUncommittedTextEdit
        {
            get
            {
                if (_textEdit == null || _editingParagraphs == null) return false;
                var source = EditSource(EditObject());
                return source != null && !SameText(source, _editingParagraphs);
            }
        }

        // ================================================================ 进入 / 退出编辑

        /// <summary>进入对象的文本编辑（双击、或选中对象后直接打字）；光标落在文末。</summary>
        public bool BeginTextEdit(Guid objectId)
        {
            var slide = CurrentSlide;
            var obj = FindObject(objectId);
            if (slide == null || obj == null || !obj.IsTextBearing || _masterView) return false;
            if (_textEdit != null)
            {
                if (_textEdit.ObjectId == objectId) return true;
                CommitTextEdit();
            }
            CommitField();
            _popup = null;
            _insertTool = null;
            _editingParagraphs = obj.Paragraphs.Select(p => p.Clone()).ToList();
            if (_editingParagraphs.Count == 0) _editingParagraphs.Add(new TextParagraph(string.Empty));
            if (obj.PlainText.Length == 0)
            {
                // 空对象的起始格式：正文占位符带项目符号，形状里的文字居中（与 PowerPoint 的默认一致）。
                var first = _editingParagraphs[0];
                if (obj.Kind == SlideObjectKind.Placeholder)
                {
                    if (obj.Placeholder == PlaceholderCapability.Body) first.Bullet = true;
                    first.Alignment = TextMetrics.PlaceholderAlignment(slide.Layout, obj.Placeholder);
                }
                else if (obj.Kind == SlideObjectKind.Shape) first.Alignment = ParagraphAlignment.Center;
            }
            _textEdit = new TextEditState
            {
                SlideId = slide.Id, ObjectId = objectId,
                ParagraphIndex = _editingParagraphs.Count - 1,
                Caret = (_editingParagraphs[_editingParagraphs.Count - 1].Text ?? string.Empty).Length,
            };
            _selection.Clear();
            _selection.Add(objectId);
            _domain = Domain.Canvas;
            FocusKey = "textedit";
            _drag.Mode = DragMode.None;
            TouchCaret();
            BuildDirty = true;
            return true;
        }

        /// <summary>把编辑缓冲区写进文稿（有改动才写）。连续键入在编辑模块里按时间窗合并为一步撤销。</summary>
        private bool FlushText(bool noMerge = false)
        {
            // 本次编辑里设出的段内格式跟上刚改过的文字（新键入的字并入光标前那一段）。
            if (_textEdit == null || _editingParagraphs == null) return true;
            foreach (var q in _editingParagraphs) TextRuns.Rebase(q);
            if (!HasUncommittedTextEdit) return true;
            if (_textEdit.IsCell)
            {
                if (_extras == null) return false;
                // 这一行放下文字至少要多高：按编辑缓冲区排一遍，量到文字底边。行不够高时行与表格框一起长高。
                long? needed = null;
                var table = EditObject();
                foreach (var cell in TableCells(table))
                    if (cell.Row == _textEdit.CellRow && cell.Column == _textEdit.CellColumn && cell.Layout != null)
                        needed = (long)Math.Ceiling((cell.Layout.ContentBottom - cell.Box.Y) / _transform.Scale) + TextMetrics.InsetYEmu;
                var cellResult = _extras.SetTableCell(new TableCellRequest
                {
                    SlideId = _textEdit.SlideId, ObjectId = _textEdit.ObjectId, Row = _textEdit.CellRow, Column = _textEdit.CellColumn,
                    Paragraphs = _editingParagraphs.Select(p => p.Clone()).ToList(), NeededRowHeightEmu = needed, NoMerge = noMerge,
                });
                if (!cellResult.Ok) Note(cellResult.Message, false);
                BuildDirty = true;
                return cellResult.Ok;
            }
            var result = _editor.SetText(new TextEditRequest
            {
                SlideId = _textEdit.SlideId, ObjectId = _textEdit.ObjectId,
                Paragraphs = _editingParagraphs.Select(p => p.Clone()).ToList(), NoMerge = noMerge,
            });
            if (!result.Ok) Note(result.Message, false);
            BuildDirty = true;
            return result.Ok;
        }

        /// <summary>结束文本编辑，回到对象选中态（基线：第一级 Esc）。</summary>
        private void CommitTextEdit()
        {
            if (_textEdit == null) return;
            FlushText();
            var id = _textEdit.ObjectId;
            _textEdit = null;
            _editingParagraphs = null;
            if (_drag.Mode == DragMode.TextSelect) _drag.Mode = DragMode.None;
            if (_field != null && _field.Id == "fontSize") _field = null;
            FocusKey = "object:" + id;
            BuildDirty = true;
        }

        /// <summary>结束文本编辑并提交（等价于点击对象外部）。</summary>
        public void CommitTextEditing() => CommitTextEdit();

        public void CommitTextForTest() => CommitTextEdit();

        /// <summary>撤销 / 恢复之后让编辑缓冲区重新对齐文稿。</summary>
        private void ReloadTextEdit()
        {
            if (_textEdit == null) return;
            var obj = EditObject();
            var source = EditSource(obj);
            if (obj == null || source == null || CurrentSlide == null || CurrentSlide.Id != _textEdit.SlideId)
            {
                _textEdit = null;
                _editingParagraphs = null;
                return;
            }
            _editingParagraphs = source.Select(p => p.Clone()).ToList();
            if (_editingParagraphs.Count == 0) _editingParagraphs.Add(new TextParagraph(string.Empty));
            _textEdit.ClearSelection();
            _textEdit.ParagraphIndex = Math.Max(0, Math.Min(_editingParagraphs.Count - 1, _textEdit.ParagraphIndex));
            _textEdit.Caret = Math.Max(0, Math.Min(Para(_textEdit.ParagraphIndex).Text.Length, _textEdit.Caret));
        }

        private TextParagraph Para(int index)
        {
            var p = _editingParagraphs[index];
            if (p.Text == null) p.Text = string.Empty;
            return p;
        }

        // ================================================================ 输入

        /// <summary>输入一段文字（键盘字符、输入法上屏、粘贴）。选中对象但未进入编辑时，直接打字即开始编辑。</summary>
        public bool TypeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (_field != null) { FieldInsert(text); TouchCaret(); BuildDirty = true; return true; }
            if (_textEdit == null)
            {
                var obj = PrimaryObject;
                if (obj == null || _selection.Count != 1) return false;
                // 选中表格直接打字：从第一个单元格开始。
                if (obj.Kind == SlideObjectKind.Table) { if (!BeginCellEdit(obj.Id, 0, 0)) return false; SelectAllText(); }
                else if (!obj.IsTextBearing || !BeginTextEdit(obj.Id)) return false;
            }
            InsertText(text);
            return true;
        }

        /// <summary>输入法整串上屏。</summary>
        public bool CommitComposition(string text) => TypeText(text);

        private void InsertText(string text)
        {
            var st = _textEdit;
            DeleteSelection();
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
            var parts = text.Split('\n');
            var p = Para(st.ParagraphIndex);
            st.Caret = Math.Max(0, Math.Min(p.Text.Length, st.Caret));
            if (parts.Length == 1)
            {
                p.Text = p.Text.Substring(0, st.Caret) + parts[0] + p.Text.Substring(st.Caret);
                st.Caret += parts[0].Length;
                AfterTextChange();
                return;
            }
            // 多行文字：光标后的那半段（连同它的文字格式）挪到最后一行后面。
            var tail = TextRuns.Split(p, st.Caret);
            p.Text += parts[0];
            TextRuns.Rebase(p);
            for (var i = 1; i < parts.Length; i++)
            {
                var next = new TextParagraph(parts[i], p.Level, p.Bullet);
                next.CopyFormatFrom(p);
                _editingParagraphs.Insert(st.ParagraphIndex + 1, next);
                st.ParagraphIndex++;
                st.Caret = parts[i].Length;
            }
            var lastInserted = Para(st.ParagraphIndex);
            TextRuns.Join(lastInserted, lastInserted.Text.Length, tail, 0);
            AfterTextChange();
        }

        private void AfterTextChange()
        {
            _textEdit.GoalX = double.NaN;
            _textEdit.ClearSelection();
            FlushText();
            TouchCaret();
            BuildDirty = true;
        }

        private (int P0, int O0, int P1, int O1) SelectionRange()
        {
            var st = _textEdit;
            if (!st.HasSelection) return (st.ParagraphIndex, st.Caret, st.ParagraphIndex, st.Caret);
            var anchorFirst = st.AnchorParagraph < st.ParagraphIndex || (st.AnchorParagraph == st.ParagraphIndex && st.AnchorCaret <= st.Caret);
            return anchorFirst ? (st.AnchorParagraph, st.AnchorCaret, st.ParagraphIndex, st.Caret)
                : (st.ParagraphIndex, st.Caret, st.AnchorParagraph, st.AnchorCaret);
        }

        private string SelectedText()
        {
            if (_textEdit == null || !_textEdit.HasSelection) return string.Empty;
            var (p0, o0, p1, o1) = SelectionRange();
            if (p0 == p1) return Para(p0).Text.Substring(o0, o1 - o0);
            var parts = new List<string> { Para(p0).Text.Substring(o0) };
            for (var i = p0 + 1; i < p1; i++) parts.Add(Para(i).Text);
            parts.Add(Para(p1).Text.Substring(0, o1));
            return string.Join("\n", parts);
        }

        /// <summary>删掉选区内的文字（不提交）；没有选区时返回 false。</summary>
        private bool DeleteSelection()
        {
            var st = _textEdit;
            if (!st.HasSelection) { st.ClearSelection(); return false; }
            var (p0, o0, p1, o1) = SelectionRange();
            var first = Para(p0);
            var last = Para(p1);
            o0 = Math.Min(o0, first.Text.Length);
            o1 = Math.Min(o1, last.Text.Length);
            if (p1 > p0)
            {
                // 跨段删除：后一段剩下的文字带着自己的格式接到前一段后面。
                TextRuns.Join(first, o0, last, o1);
                _editingParagraphs.RemoveRange(p0 + 1, p1 - p0);
            }
            else first.Text = first.Text.Substring(0, o0) + first.Text.Substring(o1);
            st.ParagraphIndex = p0;
            st.Caret = o0;
            st.ClearSelection();
            return true;
        }

        private void SelectAllText()
        {
            var st = _textEdit;
            st.AnchorParagraph = 0;
            st.AnchorCaret = 0;
            st.ParagraphIndex = _editingParagraphs.Count - 1;
            st.Caret = Para(st.ParagraphIndex).Text.Length;
            BuildDirty = true;
        }

        private void MoveCaret(int paragraph, int offset, bool extend, bool keepGoal = false)
        {
            var st = _textEdit;
            if (extend) { if (st.AnchorParagraph < 0) { st.AnchorParagraph = st.ParagraphIndex; st.AnchorCaret = st.Caret; } }
            else st.ClearSelection();
            st.ParagraphIndex = Math.Max(0, Math.Min(_editingParagraphs.Count - 1, paragraph));
            st.Caret = Math.Max(0, Math.Min(Para(st.ParagraphIndex).Text.Length, offset));
            if (!keepGoal) st.GoalX = double.NaN;
            TouchCaret();
            BuildDirty = true;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'';

        private int WordBoundary(string text, int from, int dir)
        {
            var i = from;
            if (dir < 0)
            {
                while (i > 0 && !IsWordChar(text[i - 1])) i--;
                while (i > 0 && IsWordChar(text[i - 1])) i--;
            }
            else
            {
                while (i < text.Length && IsWordChar(text[i])) i++;
                while (i < text.Length && !IsWordChar(text[i])) i++;
            }
            return i;
        }

        /// <summary>文本编辑中的按键。返回 false 表示交给全局快捷键（保存、撤销、加粗…）。</summary>
        private bool HandleTextKey(InputEvent e)
        {
            var st = _textEdit;
            var k = e.Key ?? string.Empty;
            var p = Para(st.ParagraphIndex);
            if (e.Alt) return false;
            if (e.PrimaryModifier)
            {
                switch (k.ToLowerInvariant())
                {
                    case "a": SelectAllText(); return true;
                    case "c": if (st.HasSelection) SystemClipboard.Text = SelectedText(); return true;
                    case "x":
                        if (st.HasSelection) { SystemClipboard.Text = SelectedText(); DeleteSelection(); AfterTextChange(); }
                        return true;
                    case "v":
                    {
                        var clip = SystemClipboard.Text;
                        if (!string.IsNullOrEmpty(clip)) InsertText(clip);
                        // 正在编辑文字时粘贴图片：结束文字编辑，把图片贴到页面上。
                        else if (SystemClipboard.HasImage) Paste();
                        return true;
                    }
                    case "home": MoveCaret(0, 0, e.Shift); return true;
                    case "end": MoveCaret(_editingParagraphs.Count - 1, int.MaxValue, e.Shift); return true;
                    case "arrowleft":
                        if (st.Caret == 0 && st.ParagraphIndex > 0) MoveCaret(st.ParagraphIndex - 1, int.MaxValue, e.Shift);
                        else MoveCaret(st.ParagraphIndex, WordBoundary(p.Text, st.Caret, -1), e.Shift);
                        return true;
                    case "arrowright":
                        if (st.Caret >= p.Text.Length && st.ParagraphIndex < _editingParagraphs.Count - 1) MoveCaret(st.ParagraphIndex + 1, 0, e.Shift);
                        else MoveCaret(st.ParagraphIndex, WordBoundary(p.Text, st.Caret, 1), e.Shift);
                        return true;
                    case "backspace":
                        if (!DeleteSelection())
                        {
                            var to = WordBoundary(p.Text, st.Caret, -1);
                            p.Text = p.Text.Remove(to, st.Caret - to);
                            st.Caret = to;
                        }
                        AfterTextChange();
                        return true;
                    case "delete":
                        if (!DeleteSelection())
                        {
                            var to = WordBoundary(p.Text, st.Caret, 1);
                            p.Text = p.Text.Remove(st.Caret, to - st.Caret);
                        }
                        AfterTextChange();
                        return true;
                }
                return false;
            }

            switch (k)
            {
                case "Escape":
                    CommitTextEdit();
                    return true;
                case "Enter":
                    if (!st.HasSelection && p.Text.Length == 0 && (p.Bullet || p.Level > 1) && _editingParagraphs.Count > 1)
                    {
                        // 空的列表项上回车：先退一级，退到头再取消项目符号（结束列表）。
                        if (p.Level > 1) p.Level--;
                        else p.Bullet = false;
                        AfterTextChange();
                        return true;
                    }
                    DeleteSelection();
                    p = Para(st.ParagraphIndex);
                    {
                        var next = TextRuns.Split(p, st.Caret);
                        _editingParagraphs.Insert(st.ParagraphIndex + 1, next);
                        st.ParagraphIndex++;
                        st.Caret = 0;
                    }
                    AfterTextChange();
                    return true;
                case "Tab":
                    if (st.IsCell) MoveCell(e.Shift ? -1 : 1);
                    else ChangeLevel(e.Shift ? -1 : 1);
                    return true;
                case "Backspace":
                    if (DeleteSelection()) { AfterTextChange(); return true; }
                    if (st.Caret > 0)
                    {
                        p.Text = p.Text.Remove(st.Caret - 1, 1);
                        st.Caret--;
                    }
                    else if (p.Bullet) p.Bullet = false;          // 段首退格：先去掉项目符号
                    else if (p.Level > 1) p.Level--;
                    else if (st.ParagraphIndex > 0)
                    {
                        var prev = Para(st.ParagraphIndex - 1);
                        var at = prev.Text.Length;
                        TextRuns.Join(prev, at, p, 0);
                        _editingParagraphs.RemoveAt(st.ParagraphIndex);
                        st.ParagraphIndex--;
                        st.Caret = at;
                    }
                    AfterTextChange();
                    return true;
                case "Delete":
                    if (DeleteSelection()) { AfterTextChange(); return true; }
                    if (st.Caret < p.Text.Length) p.Text = p.Text.Remove(st.Caret, 1);
                    else if (st.ParagraphIndex < _editingParagraphs.Count - 1)
                    {
                        TextRuns.Join(p, p.Text.Length, Para(st.ParagraphIndex + 1), 0);
                        _editingParagraphs.RemoveAt(st.ParagraphIndex + 1);
                    }
                    AfterTextChange();
                    return true;
                case "ArrowLeft":
                    if (!e.Shift && st.HasSelection) { var (p0, o0, _, _) = SelectionRange(); MoveCaret(p0, o0, false); }
                    else if (st.Caret > 0) MoveCaret(st.ParagraphIndex, st.Caret - 1, e.Shift);
                    else if (st.ParagraphIndex > 0) MoveCaret(st.ParagraphIndex - 1, int.MaxValue, e.Shift);
                    else MoveCaret(st.ParagraphIndex, st.Caret, e.Shift);
                    return true;
                case "ArrowRight":
                    if (!e.Shift && st.HasSelection) { var (_, _, p1, o1) = SelectionRange(); MoveCaret(p1, o1, false); }
                    else if (st.Caret < p.Text.Length) MoveCaret(st.ParagraphIndex, st.Caret + 1, e.Shift);
                    else if (st.ParagraphIndex < _editingParagraphs.Count - 1) MoveCaret(st.ParagraphIndex + 1, 0, e.Shift);
                    else MoveCaret(st.ParagraphIndex, st.Caret, e.Shift);
                    return true;
                case "ArrowUp":
                case "ArrowDown":
                {
                    var layout = EditLayout(out _);
                    if (layout == null) return true;
                    var li = layout.LineIndexOf(st.ParagraphIndex, st.Caret);
                    if (double.IsNaN(st.GoalX)) st.GoalX = layout.Caret(st.ParagraphIndex, st.Caret).X;
                    var target = li + (k == "ArrowUp" ? -1 : 1);
                    if (target < 0) MoveCaret(0, 0, e.Shift, true);
                    else if (target >= layout.Lines.Count) MoveCaret(_editingParagraphs.Count - 1, int.MaxValue, e.Shift, true);
                    else
                    {
                        var line = layout.Lines[target];
                        MoveCaret(line.Paragraph, SlideTextLayout.OffsetAt(line, st.GoalX), e.Shift, true);
                    }
                    return true;
                }
                case "Home":
                case "End":
                {
                    var layout = EditLayout(out _);
                    var li = layout?.LineIndexOf(st.ParagraphIndex, st.Caret) ?? -1;
                    if (li < 0) { MoveCaret(st.ParagraphIndex, k == "Home" ? 0 : int.MaxValue, e.Shift); return true; }
                    var line = layout.Lines[li];
                    if (k == "Home") MoveCaret(st.ParagraphIndex, line.Start, e.Shift);
                    else MoveCaret(st.ParagraphIndex, line.LastOfParagraph ? line.Start + line.Length : line.Start + line.Text.TrimEnd(' ').Length, e.Shift);
                    return true;
                }
                case "PageUp": MoveCaret(0, 0, e.Shift); return true;
                case "PageDown": MoveCaret(_editingParagraphs.Count - 1, int.MaxValue, e.Shift); return true;
                case "Space": InsertText(" "); return true;
            }
            if (k.Length == 1 && !char.IsControl(k[0])) { InsertText(k); return true; }
            if (k.Length > 1 && !IsNamedKey(k)) { InsertText(k); return true; }
            // 功能键（F5 等）交给全局处理；其余按键在编辑中吞掉。
            return !(k.Length >= 2 && k[0] == 'F' && char.IsDigit(k[1]));
        }

        // ================================================================ 段落级别与格式

        private (int From, int To) TargetParagraphs()
        {
            var (p0, _, p1, _) = SelectionRange();
            return (p0, p1);
        }

        /// <summary>提高 / 降低列表级别（Tab / Shift+Tab）；到达 1 级或 5 级时保持不变并提示。</summary>
        private void ChangeLevel(int delta)
        {
            if (_textEdit != null)
            {
                var (from, to) = TargetParagraphs();
                var changed = false;
                for (var i = from; i <= to; i++)
                {
                    var p = Para(i);
                    var level = Math.Max(1, Math.Min(MaxLevel, p.Level + delta));
                    if (level != p.Level) { p.Level = level; changed = true; }
                }
                if (!changed) { Hint(delta > 0 ? $"已是最低级别（最多 {MaxLevel} 级）" : "已是最高级别（第 1 级）"); return; }
                var sel = (_textEdit.AnchorParagraph, _textEdit.AnchorCaret);
                FlushText(true);
                (_textEdit.AnchorParagraph, _textEdit.AnchorCaret) = sel;
                TouchCaret();
                BuildDirty = true;
                return;
            }
            var any = false; var moved = false;
            foreach (var obj in SelectedObjects())
            {
                if (!obj.IsTextBearing || obj.Paragraphs.Count == 0) continue;
                any = true;
                var list = obj.Paragraphs.Select(p => p.Clone()).ToList();
                var changed = false;
                foreach (var p in list)
                {
                    var level = Math.Max(1, Math.Min(MaxLevel, p.Level + delta));
                    if (level != p.Level) { p.Level = level; changed = true; }
                }
                if (!changed) continue;
                moved = true;
                var r = _editor.SetText(new TextEditRequest { SlideId = CurrentSlide.Id, ObjectId = obj.Id, Paragraphs = list, NoMerge = true });
                if (!r.Ok) Note(r.Message, false);
            }
            if (!any) Hint("请先选中带文字的对象");
            else if (!moved) Hint(delta > 0 ? $"已是最低级别（最多 {MaxLevel} 级）" : "已是最高级别（第 1 级）");
            BuildDirty = true;
        }

        private struct TextFormat
        {
            public double Size;
            public bool Bold, Italic, Underline, Strike, Bullet;
            public string Color;
            /// <summary>字体名；null = 主题字体。</summary>
            public string Font;
            /// <summary>行距倍数；0 = 没指定（单倍）。</summary>
            public double LineSpacing;
            public ParagraphAlignment Align;
        }

        /// <summary>
        /// 当前文字格式（功能区按钮的按下态、字号框与字体框的显示）：编辑中有选区取选区第一个字，没有选区取光标前一个字；
        /// 不在编辑时取主选对象的第一个字。
        /// </summary>
        private TextFormat CurrentFormat()
        {
            SlideObject obj;
            TextParagraph p = null;
            var at = 1;
            if (_textEdit != null)
            {
                obj = EditObject();
                if (_editingParagraphs.Count > 0)
                {
                    var (p0, o0, _, _) = SelectionRange();
                    p0 = Math.Max(0, Math.Min(p0, _editingParagraphs.Count - 1));
                    p = _editingParagraphs[p0];
                    at = _textEdit.HasSelection ? o0 + 1 : o0;
                }
            }
            else
            {
                obj = SelectedObjects().LastOrDefault(o => o.IsTextBearing);
                p = obj?.Paragraphs.FirstOrDefault();
            }
            if (obj == null) return default;
            p ??= new TextParagraph(string.Empty);
            var f = TextRuns.FormatAt(p, at);
            return new TextFormat
            {
                Size = f.SizePt > 0 ? f.SizePt : DefaultPoints(obj, p),
                Bold = f.Bold, Italic = f.Italic, Underline = f.Underline, Strike = f.Strike, Bullet = p.Bullet, Color = f.Color, Font = f.Font,
                LineSpacing = p.LineSpacing, Align = p.Alignment,
            };
        }

        /// <summary>这个对象里这一级段落的默认字号（磅）。</summary>
        private double DefaultPoints(SlideObject obj, TextParagraph p) =>
            _editor.Deck.Theme.DefaultPoints(obj.Kind == SlideObjectKind.Table ? SlideObjectKind.TextBox : obj.Kind, obj.Placeholder, p.Level);

        /// <summary>
        /// 改文字格式（加粗、字号、颜色、字体这类“字”的属性）。编辑中有选区：只改选中的那些字；
        /// 没有选区：改光标所在的整段；不在编辑：改所选对象的全部文字。每次调用是一步撤销。
        /// </summary>
        private bool FormatChars(Func<TextParagraph, SlideObject, CharFormatChange> changeFor)
        {
            if (_textEdit == null || !_textEdit.HasSelection)
                return FormatSelectedParagraphs((p, obj) => TextRuns.ApplyWhole(p, changeFor(p, obj)));
            var target = EditObject();
            if (target == null) return false;
            var (p0, o0, p1, o1) = SelectionRange();
            for (var i = p0; i <= p1; i++)
            {
                var p = Para(i);
                var from = i == p0 ? Math.Min(o0, p.Text.Length) : 0;
                var to = i == p1 ? Math.Min(o1, p.Text.Length) : p.Text.Length;
                var change = changeFor(p, target);
                // 整段都在选区里：按整段改（文件里原有的文字段只改这一项）；只选了一部分：逐字改。
                if (from == 0 && to == p.Text.Length) { if (i != p1 || to > 0 || p0 == p1) TextRuns.ApplyWhole(p, change); }
                else TextRuns.ApplyRange(p, from, to - from, change);
            }
            var sel = (_textEdit.AnchorParagraph, _textEdit.AnchorCaret);
            FlushText(true);
            (_textEdit.AnchorParagraph, _textEdit.AnchorCaret) = sel;
            BuildDirty = true;
            return true;
        }

        private bool FormatChars(CharFormatChange change) => FormatChars((_, __) => change);

        /// <summary>这台机器上可选的字体（都是本软件画得出来的）；当前文字用的字体即使不在常用表里也列出来。</summary>
        private List<string> FontChoices(string current)
        {
            var list = new List<string>();
            foreach (var pair in KnownFonts)
            {
                if (list.Count >= 18) break;
                var name = FontBook.IsInstalled(pair[0]) ? pair[0] : pair.Length > 1 && FontBook.IsInstalled(pair[1]) ? pair[1] : null;
                if (name != null && !list.Contains(name)) list.Add(name);
            }
            if (!string.IsNullOrEmpty(current) && !list.Exists(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase))) list.Insert(0, current);
            return list;
        }

        // 常用字体（中文名在前，装的是英文名时用英文名）。
        private static readonly string[][] KnownFonts =
        {
            new[] { "微软雅黑", "Microsoft YaHei" }, new[] { "宋体", "SimSun" }, new[] { "黑体", "SimHei" }, new[] { "楷体", "KaiTi" },
            new[] { "仿宋", "FangSong" }, new[] { "等线", "DengXian" }, new[] { "新宋体", "NSimSun" },
            new[] { "文泉驿正黑", "WenQuanYi Zen Hei" }, new[] { "文泉驿微米黑", "WenQuanYi Micro Hei" },
            new[] { "Arial" }, new[] { "Calibri" }, new[] { "Times New Roman" }, new[] { "Cambria" }, new[] { "Verdana" }, new[] { "Tahoma" },
            new[] { "Georgia" }, new[] { "Courier New" }, new[] { "Consolas" }, new[] { "Segoe UI" }, new[] { "Trebuchet MS" }, new[] { "Comic Sans MS" }, new[] { "Impact" },
            new[] { "DejaVu Sans" }, new[] { "DejaVu Serif" }, new[] { "DejaVu Sans Mono" },
            new[] { "Liberation Sans" }, new[] { "Liberation Serif" }, new[] { "Liberation Mono" }, new[] { "Ubuntu" }, new[] { "Noto Sans" }, new[] { "Noto Serif" },
        };

        private static readonly double[] LineSpacings = { 1.0, 1.15, 1.5, 2.0, 2.5, 3.0 };

        private void ApplyFont(string name)
        {
            var font = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            if (!FormatChars((ref CharFormat f) => f.Font = font)) return;
            if (font == null) Note("已改回主题字体");
            else if (FontBook.IsInstalled(font)) Note("字体已设为 " + font);
            else Note("字体已设为 " + font + "（这台电脑没有装这个字体，这里用默认字体显示）");
        }

        private void ApplyLineSpacing(double multiple)
        {
            if (multiple < 0.5 || multiple > 10) { Hint("行距须在 0.5 到 10 倍之间"); return; }
            if (FormatSelectedParagraphs((p, _) => p.LineSpacing = multiple)) Note("行距已设为 " + multiple.ToString("0.##", CultureInfo.InvariantCulture) + " 倍");
        }

        /// <summary>
        /// 对目标段落套用格式：编辑中作用于选区覆盖的段（无选区即光标所在段），否则作用于所选对象的全部段落。每次调用是一步撤销。
        /// </summary>
        private bool FormatSelectedParagraphs(Action<TextParagraph, SlideObject> mutate)
        {
            if (_textEdit != null)
            {
                var obj = EditObject();
                if (obj == null) return false;
                var (from, to) = TargetParagraphs();
                for (var i = from; i <= to; i++) mutate(Para(i), obj);
                var sel = (_textEdit.AnchorParagraph, _textEdit.AnchorCaret);
                FlushText(true);
                (_textEdit.AnchorParagraph, _textEdit.AnchorCaret) = sel;
                BuildDirty = true;
                return true;
            }
            var slide = CurrentSlide;
            var any = false;
            if (slide != null)
                foreach (var obj in SelectedObjects())
                {
                    if (!obj.IsTextBearing) continue;
                    any = true;
                    var list = obj.Paragraphs.Select(p => p.Clone()).ToList();
                    if (list.Count == 0) list.Add(new TextParagraph(string.Empty));
                    foreach (var p in list) mutate(p, obj);
                    var r = _editor.SetText(new TextEditRequest { SlideId = slide.Id, ObjectId = obj.Id, Paragraphs = list, NoMerge = true });
                    if (!r.Ok) Note(r.Message, false);
                }
            if (!any) Hint("请先选中带文字的对象");
            BuildDirty = true;
            return any;
        }

        private void ApplyFontSize(string text)
        {
            if (!TryParseNumber(text, out var pt) || pt < 1 || pt > 400) { Hint("字号须为 1 到 400 之间的数值"); return; }
            pt = Math.Round(pt * 2) / 2;
            if (FormatChars((ref CharFormat f) => f.SizePt = pt)) Note("字号已设为 " + FormatNumber(pt) + " 磅");
        }

        private void StepFontSize(int dir)
        {
            // 每个字在自己当前字号的基础上进一档（混排字号时大小关系保持不变）。
            FormatChars((p, obj) =>
            {
                var basePoints = DefaultPoints(obj, p);
                return (ref CharFormat f) =>
                {
                    var cur = f.SizePt > 0 ? f.SizePt : basePoints;
                    var next = cur;
                    if (dir > 0) { foreach (var s in FontSizes) if (s > cur + 0.01) { next = s; break; } }
                    else { for (var i = FontSizes.Length - 1; i >= 0; i--) if (FontSizes[i] < cur - 0.01) { next = FontSizes[i]; break; } }
                    f.SizePt = next;
                };
            });
        }

        private void ApplyTextColor(string hex)
        {
            var color = string.IsNullOrEmpty(hex) ? null : hex.TrimStart('#').ToUpperInvariant();
            FormatChars((ref CharFormat f) => f.Color = color);
        }

        // ================================================================ 光标定位与绘制

        private SlideTextLayout EditLayout(out SlideObject obj)
        {
            obj = _textEdit == null ? null : FindObject(_textEdit.ObjectId);
            if (obj == null || _editingParagraphs == null) return null;
            if (_textEdit.IsCell)
            {
                foreach (var cell in TableCells(obj))
                    if (cell.Row == _textEdit.CellRow && cell.Column == _textEdit.CellColumn) return cell.Layout;
                return null;
            }
            return SlideTextLayout.Build(_transform.Map(BoundsOf(obj)), obj.Kind, obj.Placeholder, _editingParagraphs,
                _editor.Deck.Theme, _transform.Scale);
        }

        private void PlaceCaretAt(double x, double y, bool extend)
        {
            if (_textEdit == null) return;
            var layout = EditLayout(out _);
            if (layout == null) return;
            var (para, offset) = layout.Hit(x, y);
            MoveCaret(para, offset, extend);
        }

        private void SelectWordAt(double x, double y)
        {
            var layout = EditLayout(out _);
            if (layout == null) return;
            var (para, offset) = layout.Hit(x, y);
            var text = Para(para).Text;
            int a = offset, b = offset;
            if (text.Length > 0)
            {
                var probe = Math.Min(offset, text.Length - 1);
                bool Same(char c) => IsWordChar(text[probe]) ? IsWordChar(c) : !IsWordChar(c) && !char.IsWhiteSpace(c) == !char.IsWhiteSpace(text[probe]);
                a = probe; b = probe + 1;
                while (a > 0 && Same(text[a - 1])) a--;
                while (b < text.Length && Same(text[b])) b++;
            }
            var st = _textEdit;
            st.AnchorParagraph = para; st.AnchorCaret = a;
            st.ParagraphIndex = para; st.Caret = b;
            TouchCaret();
            BuildDirty = true;
        }

        private void DrawTextEditor(Surface s)
        {
            var layout = EditLayout(out var obj);
            if (layout == null) return;
            var st = _textEdit;
            var box = _transform.Map(BoundsOf(obj));
            // 编辑态边框：虚线（对象选中态是实线 + 手柄，两种状态一眼可分）。
            SlideRenderer.DashedRect(s, box.Inflate(0.5), C(Tokens.TextCaption), 4, 3);
            Rect? cellBox = null;
            if (st.IsCell)
            {
                // 单元格编辑：表格其余单元格登记成“点一下就换到那一格”，当前格描一圈强调色。
                foreach (var cell in TableCells(obj))
                {
                    if (cell.Row == st.CellRow && cell.Column == st.CellColumn) { cellBox = cell.Box; continue; }
                    int row = cell.Row, column = cell.Column; var id = obj.Id;
                    Hit(cell.Box, "cell:" + row + ":" + column, e =>
                    {
                        if (e.Kind == InputEventKind.Scroll) { CanvasScroll(e); return; }
                        if (e.Kind != InputEventKind.PointerDown) return;
                        if (e.Button != 0) { CanvasPointer(e, id); return; }
                        if (BeginCellEdit(id, row, column)) PlaceCaretAt(e.X, e.Y, false);
                    });
                }
                if (cellBox.HasValue) s.Stroke(cellBox.Value.Inflate(-0.5), C(Tokens.Action), 1.5);
            }

            if (st.HasSelection)
            {
                var (p0, o0, p1, o1) = SelectionRange();
                var color = Argb.WithAlpha(C(Tokens.Action), 0.28);
                foreach (var line in layout.Lines)
                {
                    if (line.Paragraph < p0 || line.Paragraph > p1) continue;
                    var from = line.Paragraph == p0 ? Math.Max(o0, line.Start) : line.Start;
                    var to = line.Paragraph == p1 ? Math.Min(o1, line.Start + line.Length) : line.Start + line.Length;
                    if (to < from) continue;
                    var x0 = line.X + line.WidthTo(from - line.Start);
                    var x1 = line.X + line.WidthTo(to - line.Start);
                    // 选区跨到下一段时，在行尾多画一小段表示换段符也被选中。
                    var tail = line.LastOfParagraph && line.Paragraph < p1 ? Math.Max(4, line.Style.Size * 0.3) : 0;
                    if (x1 + tail - x0 > 0.01) s.Fill(new Rect(x0, line.Top, x1 + tail - x0, line.Height), color);
                }
            }
            SlideRenderer.DrawLayout(s, layout);
            if (_caretOn && !st.HasSelection)
            {
                var c = layout.Caret(st.ParagraphIndex, st.Caret);
                var p = Para(st.ParagraphIndex);
                var caretColor = SlideRenderer.ParseColor(p.Color) ?? C(_editor.Deck.Theme.TextColor);
                s.Fill(new Rect(c.X - 0.5, c.Top + c.Height * 0.08, Math.Max(1.2, c.Height / 28), c.Height * 0.84), caretColor);
            }

            // 边框留给“点边框 = 选中对象 / 拖动”，内部才是文字区。
            var inner = cellBox ?? (box.W > 16 && box.H > 16 ? box.Inflate(-4) : box);
            Hit(inner, "textedit", TextEditPointer);
        }

        private void TextEditPointer(InputEvent e)
        {
            if (_textEdit == null) return;
            switch (e.Kind)
            {
                case InputEventKind.Scroll:
                    CanvasScroll(e);
                    return;
                case InputEventKind.PointerDown:
                    _popup = null;
                    FocusKey = "textedit";
                    if (e.Button != 0) return;
                    var dbl = e.IsDoubleClick || (e.Time - _lastTextClickAt <= DoubleClickInterval
                        && Math.Abs(e.X - _lastTextClickX) < 5 && Math.Abs(e.Y - _lastTextClickY) < 5);
                    _lastTextClickAt = dbl ? double.MinValue : e.Time;
                    _lastTextClickX = e.X; _lastTextClickY = e.Y;
                    if (dbl) { SelectWordAt(e.X, e.Y); _drag.Mode = DragMode.None; return; }
                    PlaceCaretAt(e.X, e.Y, e.Shift);
                    _drag.Mode = DragMode.TextSelect;
                    return;
                case InputEventKind.PointerMove:
                    if (_drag.Mode == DragMode.TextSelect) PlaceCaretAt(e.X, e.Y, true);
                    return;
                case InputEventKind.PointerUp:
                    if (_drag.Mode == DragMode.TextSelect) _drag.Mode = DragMode.None;
                    if (e.Button == 1) OpenTextMenu(e.X, e.Y);
                    return;
            }
        }

        private void OpenTextMenu(double x, double y)
        {
            var has = _textEdit != null && _textEdit.HasSelection;
            OpenContextMenu("textMenu", x, y, new[]
            {
                Item("cut", "剪切", () => RunAction("cut"), "Ctrl+X", has, false, "scissors"),
                Item("copy", "复制", () => RunAction("copy"), "Ctrl+C", has, false, "copy"),
                Item("paste", "粘贴", () => RunAction("paste"), "Ctrl+V", !string.IsNullOrEmpty(SystemClipboard.Text) || SystemClipboard.HasImage, false, "clipboard"),
                Sep(),
                Item("selectAll", "全选", () => RunAction("selectAll"), "Ctrl+A"),
                Item("exitText", "退出文字编辑", CommitTextEdit, "Esc"),
            });
        }

        /// <summary>把光标放到指定段与下标（自检与自动化使用）。</summary>
        public bool SetCaret(int paragraph, int offset, bool extend = false)
        {
            if (_textEdit == null) return false;
            MoveCaret(paragraph, offset, extend);
            return true;
        }
    }
}
