using System;
using System.Collections.Generic;

namespace VpProj.Edit
{
    using VpProj.Edit.Model;

    /// <summary>文本编辑的一次提交：整对象文本与格式的完整目标状态。</summary>
    public sealed class TextEditRequest
    {
        public Guid SlideId { get; set; }
        public Guid ObjectId { get; set; }
        public IReadOnlyList<TextParagraph> Paragraphs { get; set; }

        /// <summary>
        /// 不与先前的文本编辑合并为一步撤销。格式类改动（加粗 / 对齐 / 字号）应置为 true：
        /// 它们与连续键入不同，用户期望每按一次快捷键就是一个独立的撤销步。
        /// </summary>
        public bool NoMerge { get; set; }
    }

    /// <summary>图形属性修改：只改给出的字段，未给出的保持原值。</summary>
    public sealed class ObjectStyleRequest
    {
        public Guid SlideId { get; set; }
        public Guid ObjectId { get; set; }
        public SlideRect? Bounds { get; set; }
        public string FillColor { get; set; }
        public bool ClearFill { get; set; }
        public string LineColor { get; set; }
        public bool ClearLine { get; set; }
        public long? LineWidthEmu { get; set; }
    }

    /// <summary>改一个单元格的文字。</summary>
    public sealed class TableCellRequest
    {
        public Guid SlideId { get; set; }
        public Guid ObjectId { get; set; }
        public int Row { get; set; }
        public int Column { get; set; }
        public IReadOnlyList<TextParagraph> Paragraphs { get; set; }
        /// <summary>界面量出的“这一行放下文字至少要多高”（EMU）；大于现有行高时行与表格框一起长高。不给则不动行高。</summary>
        public long? NeededRowHeightEmu { get; set; }
        public bool NoMerge { get; set; }
    }

    public enum TableEdit { InsertRowAbove, InsertRowBelow, InsertColumnLeft, InsertColumnRight, DeleteRow, DeleteColumn }

    /// <summary>插入图片：由界面提供已读取的图片字节与像素尺寸。</summary>
    public sealed class SlideBackgroundRequest
    {
        public Guid SlideId { get; set; }
        /// <summary>纯色背景（6 位十六进制）。与图片二选一。</summary>
        public string Color { get; set; }
        /// <summary>背景图片的文件内容；铺满整页。</summary>
        public byte[] ImageContent { get; set; }
        public ImageFormat ImageFormat { get; set; }
        /// <summary>true = 去掉页自己的背景，回到版式 / 母版的背景。</summary>
        public bool Reset { get; set; }
        /// <summary>应用到全部幻灯片。</summary>
        public bool ApplyToAll { get; set; }
    }

    public sealed class InsertPictureRequest
    {
        public Guid SlideId { get; set; }
        public byte[] Content { get; set; }
        public ImageFormat Format { get; set; }
        public long PixelCx { get; set; }
        public long PixelCy { get; set; }
        /// <summary>是否按版心等比缩放并居中；false 时按像素尺寸换算插入。</summary>
        public bool FitToCanvas { get; set; } = true;
    }

    public enum ImageFormat
    {
        Png = 1,
        Jpeg = 2,
        Gif = 3,
        Bmp = 4,
        Svg = 5,
    }

    public sealed class ThemeRequest
    {
        public string Accent1 { get; set; }
        public string Accent2 { get; set; }
        public string Accent3 { get; set; }
        public string MajorFont { get; set; }
        public string MinorFont { get; set; }
    }

    public sealed class PageSetupRequest
    {
        public long Cx { get; set; }
        public long Cy { get; set; }
    }

    /// <summary>查找条件。范围固定为“幻灯片正文对象”，不含母版与版式文本。</summary>
    public sealed class FindRequest
    {
        public string Needle { get; set; }
        public bool MatchCase { get; set; }
        /// <summary>null 表示全部页；给出时只查该页。</summary>
        public Guid? SlideId { get; set; }
        public bool WholeDocument => SlideId == null;
    }

    public sealed class ReplaceRequest
    {
        public string Needle { get; set; }
        public string Replacement { get; set; }
        public bool MatchCase { get; set; }
        public Guid? SlideId { get; set; }
    }

    /// <summary>一次编辑指令的执行结果。失败与成功用同一结构，界面无需分支读不同字段。</summary>
    public sealed class EditResult
    {
        internal EditResult(bool ok, EditErrorCode code, string message)
        {
            Ok = ok;
            Code = code;
            Message = message;
        }

        public bool Ok { get; }
        public EditErrorCode Code { get; }
        /// <summary>面向用户的提示语（可直接显示）。成功时为操作摘要。</summary>
        public string Message { get; }

        /// <summary>指令后的页面快照（新页 id、顺序变化后的顺序）。</summary>
        public IReadOnlyList<Guid> SlideOrder { get; internal set; } = Array.Empty<Guid>();

        /// <summary>受影响对象的稳定 id；用于界面刷新选中态。</summary>
        public IReadOnlyList<Guid> AffectedObjectIds { get; internal set; } = Array.Empty<Guid>();

        /// <summary>新状态版本号；失败时为调用前的值。</summary>
        public long Revision { get; internal set; }

        public IReadOnlyList<PlaceholderChange> PlaceholderChanges { get; internal set; } = Array.Empty<PlaceholderChange>();

        internal static EditResult Fail(EditErrorCode code, string message) => new EditResult(false, code, message);
        internal static EditResult Success(string message) => new EditResult(true, EditErrorCode.None, message);
    }

    public sealed class FindResult
    {
        internal FindResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }

        public bool Ok { get; }
        public string Message { get; }
        public IReadOnlyList<TextMatch> Matches { get; internal set; } = Array.Empty<TextMatch>();
    }

    public sealed class ReplaceResult
    {
        internal ReplaceResult(bool ok, string message, int replaced)
        {
            Ok = ok;
            Message = message;
            Replaced = replaced;
        }

        public bool Ok { get; }
        public string Message { get; }
        public int Replaced { get; }
        public long Revision { get; internal set; }
    }

    public sealed class SaveResult
    {
        internal SaveResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }

        public bool Ok { get; }
        public string Message { get; }
        public long SavedRevision { get; internal set; }
    }

    public sealed class OpenResult
    {
        internal OpenResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }

        public bool Ok { get; }
        public string Message { get; }
        public string Title { get; internal set; }
        public int SlideCount { get; internal set; }
        public long Revision { get; internal set; }
    }

    /// <summary>
    /// 编辑能力的公共接口：UI 层与协作模块只经由此接口操作文稿。
    /// 所有方法同步、无回调：实现方完成计算即返回，界面刷新由调用方按返回值触发。
    /// </summary>
    public interface ISlideEditor
    {
        /// <summary>只读视图；每次指令成功后同一实例反映最新状态。</summary>
        SlideDeck Deck { get; }

        EditResult AddSlide(Guid? afterSlideId, SlideLayoutKind layout);
        EditResult DeleteSlide(Guid slideId);
        EditResult MoveSlide(Guid slideId, int targetIndex);
        EditResult DuplicateSlide(Guid slideId);

        EditResult SetText(TextEditRequest request);
        EditResult InsertObject(Guid slideId, SlideObjectKind kind, ShapeGeometry? geometry, SlideRect bounds);
        EditResult InsertPicture(InsertPictureRequest request);
        EditResult SetObjectStyle(ObjectStyleRequest request);
        EditResult DeleteObject(Guid slideId, Guid objectId);

        EditResult ApplyLayout(Guid slideId, SlideLayoutKind layout);
        EditResult ApplyTheme(ThemeRequest request);
        EditResult ApplyPageSetup(PageSetupRequest request);
        EditResult SetTransition(Guid slideId, string transition);

        /// <summary>设置演讲者备注（空字符串或 null 表示清除）。备注只进放映的讲者屏，不改变页面内容。</summary>
        EditResult SetNotes(Guid slideId, string notes);

        FindResult Find(FindRequest request);
        ReplaceResult ReplaceAll(ReplaceRequest request);

        /// <summary>撤销最后一步；返回提示与是否成功（栈空时 Ok=false，Code=NotTarget）。</summary>
        EditResult Undo();
        EditResult Redo();

        OpenResult Open(string path);
        SaveResult Save(string path);
    }

    /// <summary>
    /// 文件读写能力（由文件读写模块实现，编辑模块只依赖此接口，不依赖其实现类型）。
    /// </summary>
    public interface IPresentationStore
    {
        SlideDeck Load(string path, out string title, out string author, out SlideSize size);
        void Save(SlideDeck deck, string path);
    }

    /// <summary>
    /// 撤销/恢复栈的可观测状态：只供自检与界面提示读取，不是编辑指令面。
    /// 界面层通过下面的 <see cref="Extensions"/> 调用，不依赖编辑模块的实现类型。
    /// </summary>
    public interface IEditHistory
    {
        /// <summary>可撤销的步数。</summary>
        int UndoDepth { get; }

        /// <summary>可恢复的步数。</summary>
        int RedoDepth { get; }
    }

    /// <summary>编辑能力的附加观测入口：按能力探测，不改变 ISlideEditor 的 20 项指令面。</summary>
    public static class EditHistory
    {
        /// <summary>取撤销/恢复栈状态；当前实现不支持时返回 null。</summary>
        public static IEditHistory For(ISlideEditor editor) => editor as IEditHistory;
    }

    /// <summary>对象叠放次序的调整方向。</summary>
    public enum ZOrderMove
    {
        ToFront = 1,
        ToBack = 2,
        Forward = 3,
        Backward = 4,
    }

    /// <summary>母版样式修改（基线 B-R26：只改标题 / 正文字号与配色映射）。未给出的字段保持原值。</summary>
    public sealed class MasterStyleRequest
    {
        public double? TitleSizePt { get; set; }
        public double? BodySizePt { get; set; }
        public bool? DarkBackground { get; set; }
    }

    /// <summary>剪贴板里的一页幻灯片（深拷贝快照）：粘贴时页与对象身份全部换新。</summary>
    public sealed class SlideClip
    {
        internal SlideClip(Slide snapshot, Guid sourceId) { Snapshot = snapshot; SourceId = sourceId; }
        internal Slide Snapshot { get; }
        /// <summary>来源页 id：剪切后粘贴时据此移除源页。</summary>
        public Guid SourceId { get; }
    }

    /// <summary>
    /// 编辑能力的扩展指令：对象批量操作、叠放次序、幻灯片剪贴、文档属性与母版样式。
    /// 与 <see cref="IEditHistory"/> 相同，按能力探测取得（<see cref="EditExtras.For"/>），不改变 ISlideEditor 的指令面。
    /// 每条指令都是一步撤销。
    /// </summary>
    public interface ISlideEditorExtras
    {
        /// <summary>一次设置多个对象的位置尺寸（拖动 / 微移 / 对齐 / 分布）。mergeKey 相同的连续调用合并为一步撤销。</summary>
        EditResult SetObjectsBounds(Guid slideId, IReadOnlyList<KeyValuePair<Guid, SlideRect>> bounds, string mergeKey = null);

        /// <summary>删除多个对象。有文字的占位符只清空内容，空占位符不删除（基线 7.2）。</summary>
        EditResult DeleteObjects(Guid slideId, IReadOnlyList<Guid> objectIds);

        /// <summary>把对象副本（含图片、文字与格式）插入到指定页：复制粘贴与 Ctrl+D 使用。占位符副本转为文本框。</summary>
        EditResult InsertObjectCopies(Guid slideId, IReadOnlyList<SlideObject> templates, long offsetX, long offsetY);

        EditResult ReorderObject(Guid slideId, Guid objectId, ZOrderMove move);

        /// <summary>设置直线 / 箭头的方向与范围，或对象的翻转。</summary>
        EditResult SetObjectFlip(Guid slideId, Guid objectId, SlideRect bounds, bool flipH, bool flipV);

        /// <summary>取一页的剪贴快照；页不存在时返回 null。</summary>
        SlideClip CaptureSlide(Guid slideId);

        /// <summary>粘贴一页到指定页之后（null 表示末尾）。removeSource 为 true 时同时移除来源页（剪切后粘贴），整体一步撤销。</summary>
        EditResult PasteSlide(SlideClip clip, Guid? afterSlideId, bool removeSource);

        /// <summary>文档属性：只写标题与作者（基线 B-R29）。</summary>
        EditResult SetDocumentProperties(string title, string author);

        EditResult SetMasterStyle(MasterStyleRequest request);

        /// <summary>切换效果应用到全部幻灯片（null / 空表示全部取消）。</summary>
        EditResult SetTransitionForAll(string transition);

        /// <summary>隐藏 / 取消隐藏一页：隐藏的页放映时跳过。</summary>
        EditResult SetSlideHidden(Guid slideId, bool hidden);

        /// <summary>插入一张 rows × columns 的表格（首行为标题行、隔行底色）；bounds 不给时按页面宽度居中放置。</summary>
        EditResult InsertTable(Guid slideId, int rows, int columns, SlideRect? bounds = null);

        /// <summary>改表格里一个单元格的文字。</summary>
        EditResult SetTableCell(TableCellRequest request);

        /// <summary>在指定行 / 列处增删行列（row、column 为参照单元格的位置）。</summary>
        EditResult EditTable(Guid slideId, Guid objectId, TableEdit edit, int row, int column);

        /// <summary>设置对象的旋转角（度，顺时针，绕对象框中心；归一到 0—360）。</summary>
        EditResult SetObjectRotation(Guid slideId, Guid objectId, double degrees);

        /// <summary>设置页面背景（纯色或图片），或恢复为版式 / 母版的背景；可一次应用到全部幻灯片。</summary>
        EditResult SetSlideBackground(SlideBackgroundRequest request);

        /// <summary>替换单处命中（查找替换面板的“替换”）。</summary>
        EditResult ReplaceOne(TextMatch match, string replacement);

        /// <summary>撤销 / 恢复栈顶步骤的名称（用于按钮提示）；栈空时为 null。</summary>
        string UndoLabel { get; }
        string RedoLabel { get; }
    }

    public static class EditExtras
    {
        public static ISlideEditorExtras For(ISlideEditor editor) => editor as ISlideEditorExtras;
    }

    /// <summary>创建编辑能力的入口；UI 层只拿到 ISlideEditor。</summary>
    public static class SlideEditorFactory
    {
        public static ISlideEditor Create(IPresentationStore store) => new Session.SlideEditorSession(store);
    }
}