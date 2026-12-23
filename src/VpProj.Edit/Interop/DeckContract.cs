using System;
using System.Collections.Generic;
using VpProj.Edit.Model;

namespace VpProj.Edit.Interop
{
    /// <summary>
    /// 契约版本。编辑模块与放映模块共同编译共享文稿模型契约（VpProj.Contracts.SharedDeckModel）中的同一个常量；
    /// 放映侧在启动阶段校验，版本不一致即拒绝，不允许“以旧字段解释新模型”。
    /// </summary>
    public static class DeckContract
    {
        public const string Version = VpProj.Contracts.SharedDeckModel.Version;

        /// <summary>
        /// 放映模型字段全量清单（"类型:属性名"，属性名首字母小写）。
        /// 增删字段必须同步改共享文稿模型契约：放映侧只允许读取此处列出的字段，编辑侧改动须先在契约中登记。
        /// 此属性只是契约的投影，不再单独维护一份清单。
        /// </summary>
        public static readonly IReadOnlyList<string> FieldDescriptors = VpProj.Contracts.SharedDeckModel.Fields;
    }

    /// <summary>放映所需的一页：顺序、身份、过渡效果、可视对象（深拷贝，不受后续编辑改动）。</summary>
    public sealed class PresentedSlide
    {
        internal PresentedSlide(Guid id, int index, string transition, string notes, List<PresentedObject> objects)
        {
            Id = id;
            Index = index;
            Transition = transition;
            Notes = notes ?? string.Empty;
            Objects = objects;
        }

        public Guid Id { get; }
        public int Index { get; }
        public string Transition { get; }

        /// <summary>演讲者备注全文（无备注时为空字符串）。放映的讲者屏只读此处。</summary>
        public string Notes { get; }
        public IReadOnlyList<PresentedObject> Objects { get; }
    }

    /// <summary>放映所需的一个可视对象。<see cref="Text"/> 与 <see cref="Paragraphs"/> 同为文本，保证放映可用任一口径。</summary>
    public sealed class PresentedObject
    {
        internal PresentedObject(Guid id, string kind, string placeholder, string geometry, SlideRect bounds,
            string fillColor, string lineColor, long lineWidthEmu, string mediaPartName,
            string text, List<TextParagraph> paragraphs)
        {
            Id = id;
            Kind = kind;
            Placeholder = placeholder;
            Geometry = geometry;
            Bounds = bounds;
            FillColor = fillColor;
            LineColor = lineColor;
            LineWidthEmu = lineWidthEmu;
            MediaPartName = mediaPartName;
            Text = text;
            Paragraphs = paragraphs;
        }

        public Guid Id { get; }
        public string Kind { get; }
        public string Placeholder { get; }
        public string Geometry { get; }
        public SlideRect Bounds { get; }
        public string FillColor { get; }
        public string LineColor { get; }
        public long LineWidthEmu { get; }
        public string MediaPartName { get; }
        public string Text { get; }
        public IReadOnlyList<TextParagraph> Paragraphs { get; }
        public bool HasText => Paragraphs.Count > 0;
    }

    public sealed class PresentedDeck
    {
        internal PresentedDeck(string contractVersion, long revision, long cx, long cy, List<PresentedSlide> slides)
        {
            ContractVersion = contractVersion;
            Revision = revision;
            SlideCx = cx;
            SlideCy = cy;
            Slides = slides;
        }

        public string ContractVersion { get; }
        /// <summary>产出时的编辑版本号；放映据此判断“画面是否对应最新一次编辑”。</summary>
        public long Revision { get; }
        public long SlideCx { get; }
        public long SlideCy { get; }
        public IReadOnlyList<PresentedSlide> Slides { get; }
    }

    /// <summary>编译期契约不符：实现方未同步契约版本或字段集合。</summary>
    public sealed class DeckContractMismatchException : Exception
    {
        public DeckContractMismatchException(string message) : base(message) { }
    }
}