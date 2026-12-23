using System;
using System.Collections.Generic;

namespace VpProj.Edit.Model
{
    /// <summary>画布坐标与尺寸，单位 EMU（1 pt = 12700 EMU），与 OOXML a:xfrm 一致。</summary>
    public readonly struct SlideRect : IEquatable<SlideRect>
    {
        public const long EmuPerInch = 914400L;
        public const long EmuPerPoint = 12700L;

        public SlideRect(long x, long y, long cx, long cy)
        {
            X = x;
            Y = y;
            Cx = cx;
            Cy = cy;
        }

        public long X { get; }
        public long Y { get; }
        public long Cx { get; }
        public long Cy { get; }

        public bool IsEmpty => Cx <= 0 || Cy <= 0;

        public static SlideRect FromPoints(double x, double y, double cx, double cy) =>
            new SlideRect((long)Math.Round(x * EmuPerPoint), (long)Math.Round(y * EmuPerPoint),
                (long)Math.Round(cx * EmuPerPoint), (long)Math.Round(cy * EmuPerPoint));

        public bool Equals(SlideRect other) => X == other.X && Y == other.Y && Cx == other.Cx && Cy == other.Cy;
        public override bool Equals(object obj) => obj is SlideRect other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Cx, Cy);
        public override string ToString() => $"({X},{Y} {Cx}x{Cy})";
    }

    /// <summary>编辑态统一错误码。错误码是公共接口的一部分，UI 依此选择提示语。</summary>
    public enum EditErrorCode
    {
        None = 0,
        /// <summary>指令作用于不存在的页/元素（页已被删、元素已被删）。</summary>
        NotTarget,
        /// <summary>操作不受支持的枚举值（例如未知版式类型）。</summary>
        NotSupported,
        /// <summary>违反模块内约束（至少保留一页、缩进 1—5 级、版式映射越界等）。</summary>
        ConstraintViolated,
        /// <summary>文件读写失败（保存/打开）。</summary>
        IoFailed,
        /// <summary>未达到所需精度（当前值即目标值，无可用目标精度）。</summary>
        PrecisionExceeded,
    }

    /// <summary>占位符种类。对外只暴露这三类语义，其余 OOXML 枚举在模块内部归一。</summary>
    public enum PlaceholderCapability
    {
        None = 0,
        Title = 1,
        SubTitle = 2,
        Body = 3,
    }

    /// <summary>版式类型。与 PowerPoint“版式”下拉的常用项一一对应。</summary>
    public enum SlideLayoutKind
    {
        /// <summary>“标题幻灯片”版式（ctrTitle + subTitle）。</summary>
        TitleLayout = 1,
        /// <summary>“标题和内容”版式（title + body）。</summary>
        TitleAndContent = 2,
        /// <summary>“仅标题”版式（title）。</summary>
        TitleOnly = 3,
        /// <summary>“空白”版式（无占位符）。</summary>
        Blank = 4,
    }

    /// <summary>幻灯片上可编辑对象的种类。</summary>
    public enum SlideObjectKind
    {
        Placeholder = 1,
        TextBox = 2,
        Shape = 3,
        Picture = 4,
        /// <summary>表格：位置、尺寸与文字可编辑，可增删行列。</summary>
        Table = 5,
    }

    /// <summary>图形种类（插入 › 形状 的常用子集）。</summary>
    public enum ShapeGeometry
    {
        Rectangle = 1,
        Ellipse = 2,
        Line = 3,
        Arrow = 4,
    }

    /// <summary>版式切换时单个占位符的处置结果（供 UI 提示“哪些内容被转成文本框”）。</summary>
    public enum PlaceholderReconcile
    {
        /// <summary>新版式存在同类型占位符，内容原位保留。</summary>
        Reused = 1,
        /// <summary>新版式已无此占位符，内容转为普通文本框（不丢文本）。</summary>
        MaterializedAsTextBox = 2,
        /// <summary>新版式需要但旧版式没有的占位符，已按新版式插入空占位符。</summary>
        Inserted = 3,
        /// <summary>目标版式无占位符（空白版式），该占位符无内容可迁移，已移除。</summary>
        Removed = 4,
    }

    /// <summary>一条占位符对账记录。</summary>
    public sealed class PlaceholderChange
    {
        public Guid ObjectId { get; internal set; }
        public PlaceholderCapability From { get; internal set; }
        public PlaceholderCapability To { get; internal set; }
        public PlaceholderReconcile Outcome { get; internal set; }
    }

    /// <summary>查找/替换的一个命中。</summary>
    public sealed class TextMatch
    {
        public Guid SlideId { get; internal set; }
        public Guid ObjectId { get; internal set; }
        public int ParagraphIndex { get; internal set; }
        public int Start { get; internal set; }
        public int Length { get; internal set; }
        public string Text { get; internal set; }
    }

    /// <summary>撤销栈中的一个步骤（纯数据，不含行为）。</summary>
    public sealed class EditUndoStep
    {
        internal EditUndoStep(string label, Action undo, Action redo)
        {
            Label = label;
            Undo = undo;
            Redo = redo;
        }

        public string Label { get; }

        /// <summary>回到操作前；由模块内部构造，界面对其不可见。</summary>
        internal Action Undo { get; }

        /// <summary>回到操作后；合并连续操作时被替换为最新一份。</summary>
        internal Action Redo { get; set; }
    }
}