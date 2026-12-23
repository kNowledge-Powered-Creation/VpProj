using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit.Model;

namespace VpProj.Edit.Session
{
    /// <summary>
    /// 扩展指令（<see cref="ISlideEditorExtras"/>）：与基础指令同一套规矩——先拍快照、成功后入撤销栈、版本号 +1。
    /// 全部显式实现：实现类的公开成员面仍只有 ISlideEditor 那 21 项，扩展能力只能经 <see cref="EditExtras.For"/> 取得。
    /// </summary>
    public sealed partial class SlideEditorSession
    {
        string ISlideEditorExtras.UndoLabel => _undo.TopUndoLabel;
        string ISlideEditorExtras.RedoLabel => _undo.TopRedoLabel;

        private static bool ValidBounds(SlideObject obj, SlideRect b) =>
            obj.IsLine ? (b.Cx >= 0 && b.Cy >= 0 && b.Cx + b.Cy > 0) : !b.IsEmpty;

        private EditResult Done(string message, Slide slide = null, IEnumerable<Guid> affected = null)
        {
            var result = EditResult.Success(message);
            result.SlideOrder = Order();
            if (affected != null) result.AffectedObjectIds = affected.ToArray();
            result.Revision = BumpRevision();
            return result;
        }

        EditResult ISlideEditorExtras.SetObjectsBounds(Guid slideId, IReadOnlyList<KeyValuePair<Guid, SlideRect>> bounds, string mergeKey = null)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (bounds == null || bounds.Count == 0) return EditResult.Fail(EditErrorCode.NotSupported, "没有要调整的对象");
            var changed = false;
            foreach (var kv in bounds)
            {
                var obj = slide.Objects.FirstOrDefault(o => o.Id == kv.Key);
                if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
                if (!ValidBounds(obj, kv.Value)) return EditResult.Fail(EditErrorCode.ConstraintViolated, "对象尺寸必须大于 0");
                if (!obj.Bounds.Equals(kv.Value)) changed = true;
            }
            if (!changed)
            {
                var noop = EditResult.Success("位置未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }

            var snapshot = TakeSnapshot();
            foreach (var kv in bounds) slide.Objects.First(o => o.Id == kv.Key).Bounds = kv.Value;
            Commit(bounds.Count > 1 ? "移动对象" : "移动或调整对象", mergeKey == null ? RollbackKey(snapshot) : "bounds:" + mergeKey, snapshot);
            return Done("已调整对象位置", slide, bounds.Select(b => b.Key));
        }

        EditResult ISlideEditorExtras.DeleteObjects(Guid slideId, IReadOnlyList<Guid> objectIds)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (objectIds == null || objectIds.Count == 0) return EditResult.Fail(EditErrorCode.NotTarget, "没有选中的对象");
            var targets = slide.Objects.Where(o => objectIds.Contains(o.Id)).ToList();
            if (targets.Count == 0) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            // 占位符属于版式：有内容时只清空内容；已经为空的占位符不删除。
            if (targets.All(o => o.Kind == SlideObjectKind.Placeholder && o.Paragraphs.Count == 0))
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "占位符属于版式，不能删除；如不需要可切换为其他版式");

            var snapshot = TakeSnapshot();
            int removed = 0, cleared = 0;
            foreach (var obj in targets)
            {
                if (obj.Kind == SlideObjectKind.Placeholder)
                {
                    if (obj.Paragraphs.Count > 0) { obj.Paragraphs.Clear(); cleared++; }
                    continue;
                }
                slide.Objects.Remove(obj);
                removed++;
                if (obj.Kind == SlideObjectKind.Picture && !MediaStillReferenced(obj.MediaPartName))
                    _media.Remove(obj.MediaPartName);
            }
            Commit("删除对象", RollbackKey(snapshot), snapshot);
            var message = removed > 0 && cleared > 0 ? $"已删除 {removed} 个对象，并清空 {cleared} 个占位符的内容"
                : removed > 0 ? (removed == 1 ? "已删除对象" : $"已删除 {removed} 个对象")
                : "已清空占位符内容（占位符本身属于版式，予以保留）";
            return Done(message, slide, targets.Select(o => o.Id));
        }

        EditResult ISlideEditorExtras.InsertObjectCopies(Guid slideId, IReadOnlyList<SlideObject> templates, long offsetX, long offsetY)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (templates == null || templates.Count == 0) return EditResult.Fail(EditErrorCode.NotSupported, "剪贴板为空");
            foreach (var t in templates)
                if (t.Kind == SlideObjectKind.Picture && !((Collaboration.ISessionMediaSource)this).TryGetMedia(t.MediaPartName, out _))
                    return EditResult.Fail(EditErrorCode.NotTarget, "图片内容已不存在，无法粘贴");

            var snapshot = TakeSnapshot();
            var ids = new List<Guid>(templates.Count);
            foreach (var t in templates)
            {
                // 占位符的副本是自由对象（文本框）：一页里同类占位符只有一个。字号按原占位符的显示字号固定下来。
                var kind = t.Kind == SlideObjectKind.Placeholder ? SlideObjectKind.TextBox : t.Kind;
                var copy = new SlideObject(Guid.NewGuid(), kind)
                {
                    Geometry = t.Geometry,
                    Bounds = new SlideRect(t.Bounds.X + offsetX, t.Bounds.Y + offsetY, t.Bounds.Cx, t.Bounds.Cy),
                    FlipH = t.FlipH,
                    FlipV = t.FlipV,
                    FillColor = t.FillColor,
                    LineColor = t.LineColor,
                    LineWidthEmu = t.LineWidthEmu,
                    MediaPartName = t.MediaPartName,
                    PixelCx = t.PixelCx,
                    PixelCy = t.PixelCy,
                    // 预设形状名与旋转角跟着副本走：副本保存时按它们写出，仍是原来的形状。
                    PresetShape = t.PresetShape,
                    RotationDeg = t.RotationDeg,
                    CustomOutline = t.CustomOutline,
                    Table = t.Table?.Clone(),
                };
                foreach (var p in t.Paragraphs)
                {
                    var clone = p.Clone();
                    // 副本带着段内各段文字的格式走；保存时按这些分段写出。
                    if (t.Kind == SlideObjectKind.Placeholder)
                    {
                        if (clone.SizePt <= 0) clone.SizePt = Deck.Theme.DefaultPoints(t.Kind, t.Placeholder, clone.Level);
                        if (t.Placeholder == PlaceholderCapability.Title) clone.Bold = true;
                    }
                    copy.Paragraphs.Add(clone);
                }
                slide.Objects.Add(copy);
                ids.Add(copy.Id);
            }
            Commit("粘贴", RollbackKey(snapshot), snapshot);
            return Done(ids.Count == 1 ? "已粘贴对象" : $"已粘贴 {ids.Count} 个对象", slide, ids);
        }

        EditResult ISlideEditorExtras.ReorderObject(Guid slideId, Guid objectId, ZOrderMove move)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var idx = slide.Objects.FindIndex(o => o.Id == objectId);
            if (idx < 0) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            var last = slide.Objects.Count - 1;
            var target = move == ZOrderMove.ToFront ? last
                : move == ZOrderMove.ToBack ? 0
                : move == ZOrderMove.Forward ? Math.Min(last, idx + 1)
                : Math.Max(0, idx - 1);
            if (target == idx)
            {
                var noop = EditResult.Success(move == ZOrderMove.ToFront || move == ZOrderMove.Forward ? "对象已在最上层" : "对象已在最下层");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            var obj = slide.Objects[idx];
            slide.Objects.RemoveAt(idx);
            slide.Objects.Insert(target, obj);
            Commit("调整叠放次序", RollbackKey(snapshot), snapshot);
            return Done(move == ZOrderMove.ToFront ? "已置于顶层" : move == ZOrderMove.ToBack ? "已置于底层"
                : move == ZOrderMove.Forward ? "已上移一层" : "已下移一层", slide, new[] { objectId });
        }

        EditResult ISlideEditorExtras.SetObjectFlip(Guid slideId, Guid objectId, SlideRect bounds, bool flipH, bool flipV)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var obj = slide.Objects.FirstOrDefault(o => o.Id == objectId);
            if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            if (!ValidBounds(obj, bounds)) return EditResult.Fail(EditErrorCode.ConstraintViolated, "对象尺寸必须大于 0");
            if (obj.Bounds.Equals(bounds) && obj.FlipH == flipH && obj.FlipV == flipV)
            {
                var noop = EditResult.Success("位置未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            obj.Bounds = bounds;
            obj.FlipH = flipH;
            obj.FlipV = flipV;
            Commit("移动或调整对象", RollbackKey(snapshot), snapshot);
            return Done("已调整对象", slide, new[] { objectId });
        }

        // ------------------------------------------------------------------ 表格

        /// <summary>PowerPoint 新建表格的默认行高（0.41 英寸）。</summary>
        private const long DefaultRowHeightEmu = 370840;
        private const int MaxTableRows = 75, MaxTableColumns = 75;

        EditResult ISlideEditorExtras.InsertTable(Guid slideId, int rows, int columns, SlideRect? bounds)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (rows < 1 || columns < 1 || rows > MaxTableRows || columns > MaxTableColumns)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "表格的行数与列数必须在 1 到 " + MaxTableRows + " 之间");
            SlideRect box;
            if (bounds.HasValue)
            {
                if (bounds.Value.IsEmpty) return EditResult.Fail(EditErrorCode.ConstraintViolated, "插入尺寸必须大于 0");
                box = bounds.Value;
            }
            else
            {
                // 默认：宽为页面的三分之二，水平居中；高按默认行高，纵向居中（放不下时贴近上边）。
                var width = Deck.Size.Cx * 2 / 3;
                var height = Math.Min(DefaultRowHeightEmu * rows, Deck.Size.Cy * 9 / 10);
                box = new SlideRect((Deck.Size.Cx - width) / 2, Math.Max(Deck.Size.Cy / 20, (Deck.Size.Cy - height) / 2), width, height);
            }
            var table = new TableVisual { HeaderRow = true, BandedRows = true };
            for (var c = 0; c < columns; c++) table.ColumnWidths.Add(box.Cx / columns);
            for (var r = 0; r < rows; r++)
            {
                var row = new TableRowVisual { Height = box.Cy / rows };
                for (var c = 0; c < columns; c++) row.Cells.Add(new TableCellVisual());
                table.Rows.Add(row);
            }
            var snapshot = TakeSnapshot();
            var obj = new SlideObject(Guid.NewGuid(), SlideObjectKind.Table) { Bounds = box, Table = table };
            slide.Objects.Add(obj);
            Commit("插入表格", RollbackKey(snapshot), snapshot);
            return Done("已插入 " + rows + " 行 " + columns + " 列的表格", slide, new[] { obj.Id });
        }

        private EditResult FindTable(Guid slideId, Guid objectId, out Slide slide, out SlideObject obj)
        {
            obj = null;
            slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            obj = slide.Objects.FirstOrDefault(o => o.Id == objectId);
            if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            if (obj.Kind != SlideObjectKind.Table || obj.Table == null) return EditResult.Fail(EditErrorCode.NotSupported, "所选对象不是表格");
            return null;
        }

        EditResult ISlideEditorExtras.SetTableCell(TableCellRequest request)
        {
            if (request?.Paragraphs == null) return EditResult.Fail(EditErrorCode.NotSupported, "文本内容不能为空");
            var missing = FindTable(request.SlideId, request.ObjectId, out var slide, out var obj);
            if (missing != null) return missing;
            var table = obj.Table;
            if (request.Row < 0 || request.Row >= table.Rows.Count || request.Column < 0 || request.Column >= table.Rows[request.Row].Cells.Count)
                return EditResult.Fail(EditErrorCode.NotTarget, "单元格不存在");
            var cell = table.Rows[request.Row].Cells[request.Column];
            if (cell.Merged) return EditResult.Fail(EditErrorCode.NotSupported, "这个单元格已并入相邻的合并单元格");
            foreach (var p in request.Paragraphs)
                if (p == null) return EditResult.Fail(EditErrorCode.NotSupported, "段落不能为 null");
            // 单元格里没有分级：全部按第 1 级存。空白单元格存成“没有段落”。
            var incoming = new List<TextParagraph>();
            foreach (var p in request.Paragraphs) { var c = p.Clone(); c.Level = 1; c.Bullet = false; incoming.Add(c); }
            if (incoming.All(p => string.IsNullOrEmpty(p.Text))) incoming.Clear();
            var grow = request.NeededRowHeightEmu.HasValue && request.NeededRowHeightEmu.Value > RowHeightOnPage(obj, request.Row);
            if (!grow && StructurallyEqual(cell.Paragraphs, incoming))
            {
                var noop = EditResult.Success("文本未变化");
                noop.AffectedObjectIds = new[] { obj.Id };
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            cell.Paragraphs.Clear();
            cell.Paragraphs.AddRange(incoming);
            if (grow)
            {
                // 行高按“页面上的实际高度”记：先把各行换算到当前对象框，再把这一行加高，表格框跟着长。
                NormalizeTable(obj);
                var extra = request.NeededRowHeightEmu.Value - table.Rows[request.Row].Height;
                table.Rows[request.Row].Height += extra;
                obj.Bounds = new SlideRect(obj.Bounds.X, obj.Bounds.Y, obj.Bounds.Cx, obj.Bounds.Cy + extra);
            }
            Commit("编辑表格文字", request.NoMerge ? null : MergeKeyOfText(request.ObjectId) + ":" + request.Row + ":" + request.Column, snapshot);
            return Done("已更新单元格", slide, new[] { obj.Id });
        }

        /// <summary>某一行在页面上的实际高度：行高按比例铺满对象框。</summary>
        private static long RowHeightOnPage(SlideObject obj, int row)
        {
            long total = 0;
            foreach (var r in obj.Table.Rows) total += Math.Max(0, r.Height);
            return total <= 0 ? obj.Bounds.Cy / Math.Max(1, obj.Table.Rows.Count) : (long)Math.Round((double)obj.Bounds.Cy * Math.Max(0, obj.Table.Rows[row].Height) / total);
        }

        /// <summary>把行高、列宽换算成“加起来正好等于对象框”的实际尺寸（增删行列前先做，之后的加减才是页面上的真实尺寸）。</summary>
        internal static void NormalizeTable(SlideObject obj)
        {
            var table = obj.Table;
            long total = 0;
            foreach (var r in table.Rows) total += Math.Max(0, r.Height);
            long used = 0;
            for (var i = 0; i < table.Rows.Count; i++)
            {
                var h = i == table.Rows.Count - 1 ? obj.Bounds.Cy - used
                    : total <= 0 ? obj.Bounds.Cy / table.Rows.Count : (long)Math.Round((double)obj.Bounds.Cy * Math.Max(0, table.Rows[i].Height) / total);
                table.Rows[i].Height = Math.Max(1, h);
                used += table.Rows[i].Height;
            }
            long totalW = 0;
            foreach (var w in table.ColumnWidths) totalW += Math.Max(0, w);
            long usedW = 0;
            for (var i = 0; i < table.ColumnWidths.Count; i++)
            {
                var w = i == table.ColumnWidths.Count - 1 ? obj.Bounds.Cx - usedW
                    : totalW <= 0 ? obj.Bounds.Cx / table.ColumnWidths.Count : (long)Math.Round((double)obj.Bounds.Cx * Math.Max(0, table.ColumnWidths[i]) / totalW);
                table.ColumnWidths[i] = Math.Max(1, w);
                usedW += table.ColumnWidths[i];
            }
        }

        EditResult ISlideEditorExtras.EditTable(Guid slideId, Guid objectId, TableEdit edit, int row, int column)
        {
            var missing = FindTable(slideId, objectId, out var slide, out var obj);
            if (missing != null) return missing;
            var table = obj.Table;
            var columns = table.ColumnWidths.Count;
            if (row < 0 || row >= table.Rows.Count || column < 0 || column >= columns) return EditResult.Fail(EditErrorCode.NotTarget, "单元格不存在");
            if (table.HasMergedCells) return EditResult.Fail(EditErrorCode.NotSupported, "含合并单元格的表格暂不支持增删行列");
            foreach (var r in table.Rows)
                if (r.Cells.Count != columns) return EditResult.Fail(EditErrorCode.NotSupported, "表格结构不规整，暂不支持增删行列");
            var insertRow = edit == TableEdit.InsertRowAbove || edit == TableEdit.InsertRowBelow;
            var insertColumn = edit == TableEdit.InsertColumnLeft || edit == TableEdit.InsertColumnRight;
            if (insertRow && table.Rows.Count >= MaxTableRows) return EditResult.Fail(EditErrorCode.ConstraintViolated, "表格最多 " + MaxTableRows + " 行");
            if (insertColumn && columns >= MaxTableColumns) return EditResult.Fail(EditErrorCode.ConstraintViolated, "表格最多 " + MaxTableColumns + " 列");
            if (edit == TableEdit.DeleteRow && table.Rows.Count <= 1) return EditResult.Fail(EditErrorCode.ConstraintViolated, "表格至少保留一行；要去掉整张表格请选中后按 Delete");
            if (edit == TableEdit.DeleteColumn && columns <= 1) return EditResult.Fail(EditErrorCode.ConstraintViolated, "表格至少保留一列；要去掉整张表格请选中后按 Delete");

            var snapshot = TakeSnapshot();
            NormalizeTable(obj);
            var b = obj.Bounds;
            string done;
            switch (edit)
            {
                case TableEdit.InsertRowAbove:
                case TableEdit.InsertRowBelow:
                {
                    // 新行照参照行的样子：同样的高度、各格同样的底色（不带文字）。
                    var like = table.Rows[row];
                    var fresh = new TableRowVisual { Height = like.Height };
                    foreach (var cell in like.Cells) fresh.Cells.Add(new TableCellVisual { FillColor = cell.FillColor });
                    table.Rows.Insert(edit == TableEdit.InsertRowAbove ? row : row + 1, fresh);
                    obj.Bounds = new SlideRect(b.X, b.Y, b.Cx, b.Cy + like.Height);
                    done = "已插入一行";
                    break;
                }
                case TableEdit.InsertColumnLeft:
                case TableEdit.InsertColumnRight:
                {
                    var width = table.ColumnWidths[column];
                    var at = edit == TableEdit.InsertColumnLeft ? column : column + 1;
                    foreach (var r in table.Rows) r.Cells.Insert(at, new TableCellVisual { FillColor = r.Cells[column].FillColor });
                    table.ColumnWidths.Insert(at, width);
                    obj.Bounds = new SlideRect(b.X, b.Y, b.Cx + width, b.Cy);
                    done = "已插入一列";
                    break;
                }
                case TableEdit.DeleteRow:
                {
                    var height = table.Rows[row].Height;
                    table.Rows.RemoveAt(row);
                    obj.Bounds = new SlideRect(b.X, b.Y, b.Cx, Math.Max(1, b.Cy - height));
                    done = "已删除一行";
                    break;
                }
                default:
                {
                    var width = table.ColumnWidths[column];
                    table.ColumnWidths.RemoveAt(column);
                    foreach (var r in table.Rows) r.Cells.RemoveAt(column);
                    obj.Bounds = new SlideRect(b.X, b.Y, Math.Max(1, b.Cx - width), b.Cy);
                    done = "已删除一列";
                    break;
                }
            }
            Commit("调整表格", RollbackKey(snapshot), snapshot);
            return Done(done, slide, new[] { obj.Id });
        }

        EditResult ISlideEditorExtras.SetObjectRotation(Guid slideId, Guid objectId, double degrees)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            var obj = slide.Objects.FirstOrDefault(o => o.Id == objectId);
            if (obj == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标对象不存在");
            if (double.IsNaN(degrees) || double.IsInfinity(degrees)) return EditResult.Fail(EditErrorCode.ConstraintViolated, "旋转角无效");
            if (obj.Kind == SlideObjectKind.Table) return EditResult.Fail(EditErrorCode.NotSupported, "表格不能旋转");
            // 归一到 [0, 360)，精确到 1/60000 度（文件里的单位）。
            var deg = Math.Round((degrees % 360 + 360) % 360 * 60000) / 60000;
            if (deg >= 360) deg = 0;
            if (obj.RotationDeg == deg)
            {
                var noop = EditResult.Success("旋转角未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            obj.RotationDeg = deg;
            Commit("旋转对象", RollbackKey(snapshot), snapshot);
            return Done("已旋转对象", slide, new[] { objectId });
        }

        SlideClip ISlideEditorExtras.CaptureSlide(Guid slideId)
        {
            var slide = Deck.FindSlide(slideId);
            return slide == null ? null : new SlideClip(slide.Clone(), slideId);
        }

        EditResult ISlideEditorExtras.PasteSlide(SlideClip clip, Guid? afterSlideId, bool removeSource)
        {
            if (clip == null) return EditResult.Fail(EditErrorCode.NotSupported, "剪贴板里没有幻灯片");
            if (afterSlideId.HasValue && Deck.IndexOf(afterSlideId.Value) < 0)
                return EditResult.Fail(EditErrorCode.NotTarget, "插入位置所在页不存在");
            foreach (var o in clip.Snapshot.Objects)
                if (o.Kind == SlideObjectKind.Picture && !((Collaboration.ISessionMediaSource)this).TryGetMedia(o.MediaPartName, out _))
                    return EditResult.Fail(EditErrorCode.NotTarget, "图片内容已不存在，无法粘贴");

            var snapshot = TakeSnapshot();
            // 深拷贝为新页：页与页内对象身份全部换新（基线 B-P14）。
            var copy = clip.Snapshot.CloneAsNew(Guid.NewGuid());
            var insertAt = afterSlideId.HasValue ? Deck.IndexOf(afterSlideId.Value) + 1 : Deck.Slides.Count;
            Deck.Slides.Insert(insertAt, copy);
            var removed = false;
            if (removeSource)
            {
                // 剪切：源页到粘贴这一刻才移除，与新页的插入合成一步撤销。
                var src = Deck.IndexOf(clip.SourceId);
                if (src >= 0 && Deck.Slides.Count > 1) { Deck.Slides.RemoveAt(src); removed = true; }
            }
            Commit(removed ? "移动幻灯片" : "粘贴幻灯片", RollbackKey(snapshot), snapshot);
            var at = Deck.IndexOf(copy.Id);
            return Done($"已粘贴为第 {at + 1} 页", null, new[] { copy.Id });
        }

        EditResult ISlideEditorExtras.SetDocumentProperties(string title, string author)
        {
            var newTitle = (title ?? string.Empty).Trim();
            var newAuthor = (author ?? string.Empty).Trim();
            if (newTitle.Length > 255 || newAuthor.Length > 255)
                return EditResult.Fail(EditErrorCode.ConstraintViolated, "标题与作者最多 255 个字符");
            if (newTitle == (Deck.Title ?? string.Empty) && newAuthor == (Deck.Author ?? string.Empty))
            {
                var noop = EditResult.Success("文档属性未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            Deck.Title = newTitle;
            Deck.Author = newAuthor;
            Commit("修改文档属性", RollbackKey(snapshot), snapshot);
            return Done("已更新文档属性");
        }

        EditResult ISlideEditorExtras.SetMasterStyle(MasterStyleRequest request)
        {
            if (request == null) return EditResult.Fail(EditErrorCode.NotSupported, "母版样式请求为空");
            foreach (var size in new[] { request.TitleSizePt, request.BodySizePt })
                if (size.HasValue && (size.Value < 8 || size.Value > 96))
                    return EditResult.Fail(EditErrorCode.ConstraintViolated, "字号须在 8 到 96 磅之间");
            var theme = Deck.Theme;
            var title = request.TitleSizePt ?? theme.MasterTitleSizePt;
            var body = request.BodySizePt ?? theme.MasterBodySizePt;
            var dark = request.DarkBackground ?? theme.DarkBackground;
            if (title == theme.MasterTitleSizePt && body == theme.MasterBodySizePt && dark == theme.DarkBackground)
            {
                var noop = EditResult.Success("母版样式未变化");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            theme.MasterTitleSizePt = title;
            theme.MasterBodySizePt = body;
            theme.DarkBackground = dark;
            theme.Revision++;
            // 同一项连续微调（点了几次增大字号）合并为一步撤销（基线 B-P13）。
            Commit("修改母版样式", "master", snapshot);
            return Done("已更新母版样式，作用于全部幻灯片");
        }

        EditResult ISlideEditorExtras.SetTransitionForAll(string transition)
        {
            if (!string.IsNullOrEmpty(transition) && !Transitions.IsKnown(transition))
                return EditResult.Fail(EditErrorCode.NotSupported, $"不支持的切换效果：{transition}");
            var value = string.IsNullOrEmpty(transition) ? null : transition;
            if (Deck.Slides.All(s => s.Transition == value))
            {
                var noop = EditResult.Success("全部幻灯片已是该切换效果");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            foreach (var s in Deck.Slides) s.Transition = value;
            Commit("应用切换到全部幻灯片", RollbackKey(snapshot), snapshot);
            return Done(value == null ? "已取消全部幻灯片的切换效果" : $"已将“{Transitions.DisplayName(value)}”应用到全部 {Deck.Slides.Count} 张幻灯片");
        }

        EditResult ISlideEditorExtras.SetSlideHidden(Guid slideId, bool hidden)
        {
            var slide = Deck.FindSlide(slideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");
            if (slide.Hidden == hidden)
            {
                var noop = EditResult.Success(hidden ? "该幻灯片已隐藏" : "该幻灯片未隐藏");
                noop.SlideOrder = Order();
                noop.Revision = _revision;
                return noop;
            }
            var snapshot = TakeSnapshot();
            slide.Hidden = hidden;
            Commit(hidden ? "隐藏幻灯片" : "取消隐藏幻灯片", RollbackKey(snapshot), snapshot);
            return Done(hidden ? "已隐藏幻灯片：放映时跳过" : "已取消隐藏幻灯片", slide);
        }

        EditResult ISlideEditorExtras.SetSlideBackground(SlideBackgroundRequest request)
        {
            if (request == null) return EditResult.Fail(EditErrorCode.NotSupported, "背景设置为空");
            var slide = Deck.FindSlide(request.SlideId);
            if (slide == null) return EditResult.Fail(EditErrorCode.NotTarget, "目标幻灯片不存在");

            string color = null;
            string ext = null;
            var hasImage = !request.Reset && request.ImageContent != null && request.ImageContent.Length > 0;
            if (hasImage)
            {
                if (!MediaFormats.TryGet(request.ImageFormat, out ext)) return EditResult.Fail(EditErrorCode.NotSupported, "不支持的图片格式");
            }
            else if (!request.Reset)
            {
                color = (request.Color ?? string.Empty).TrimStart('#').ToUpperInvariant();
                if (color.Length != 6 || !color.All(Uri.IsHexDigit))
                    return EditResult.Fail(EditErrorCode.ConstraintViolated, "背景颜色应为 6 位十六进制（如 1F4E79）");
            }

            var snapshot = TakeSnapshot();
            SlideBackdrop background = null;
            if (hasImage)
            {
                var partName = FindSameMedia(request.ImageContent, ext);
                if (partName == null)
                {
                    _mediaCounter = Math.Max(_mediaCounter + 1, NextFreeMediaIndex());
                    partName = "/ppt/media/image" + _mediaCounter + "." + ext;
                    _media[partName] = (byte[])request.ImageContent.Clone();
                }
                background = new SlideBackdrop { MediaPartName = partName };
            }
            else if (color != null) background = new SlideBackdrop { Color = color };

            var targets = request.ApplyToAll ? Deck.Slides.ToList() : new List<Slide> { slide };
            foreach (var target in targets)
            {
                target.OwnBackground = background;
                ApplyBackdrop(target, false);
            }
            Commit("设置背景", RollbackKey(snapshot), snapshot);
            var what = request.Reset ? "已恢复默认背景" : hasImage ? "已设置背景图片" : "已设置背景颜色";
            return Done(request.ApplyToAll ? what + "（全部幻灯片）" : what, slide);
        }

        EditResult ISlideEditorExtras.ReplaceOne(TextMatch match, string replacement)
        {
            if (match == null) return EditResult.Fail(EditErrorCode.NotTarget, "没有可替换的命中");
            var slide = Deck.FindSlide(match.SlideId);
            var obj = slide?.Objects.FirstOrDefault(o => o.Id == match.ObjectId);
            if (obj == null || match.ParagraphIndex < 0 || match.ParagraphIndex >= obj.Paragraphs.Count)
                return EditResult.Fail(EditErrorCode.NotTarget, "命中的文字已不存在");
            var text = obj.Paragraphs[match.ParagraphIndex].Text ?? string.Empty;
            if (match.Start < 0 || match.Start + match.Length > text.Length)
                return EditResult.Fail(EditErrorCode.NotTarget, "命中的文字已不存在");
            var snapshot = TakeSnapshot();
            obj.Paragraphs[match.ParagraphIndex].Text = text.Substring(0, match.Start) + (replacement ?? string.Empty)
                + text.Substring(match.Start + match.Length);
            Commit("替换", RollbackKey(snapshot), snapshot);
            return Done("已替换 1 处", slide, new[] { obj.Id });
        }
    }
}
