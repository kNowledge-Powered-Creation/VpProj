using System;
using System.Collections.Generic;
using VpProj.Opc.Packaging;
using VpProj.Pptx.Io;

namespace VpProj.Pptx.Io
{
    /// <summary>幻灯片上的一个文本内容块（VP Proj 编辑模块的最小可写模型）。</summary>
    public sealed class SlideContent
    {
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public List<string> BodyItems { get; } = new List<string>(4);

        /// <summary>由装配期分配；写入 presentation.xml 的 sldId/@r:id。</summary>
        public string RelationshipId { get; internal set; }
    }

    /// <summary>主题（theme1.xml）的颜色/字体/字号定义：驱动 Part 1 的主题部件与默认文字样式。</summary>
    public sealed class ThemeDefinition
    {
        public string Name = "VP Proj";
        public string ColorDk1 = "windowText";
        public string ColorLt1 = "window";
        public string ColorDk2 = "1F2329";
        public string ColorLt2 = "F7F8FA";
        public string ColorAccent1 = "9F67D2";
        public string ColorAccent2 = "8752B7";
        public string ColorAccent3 = "6F3F95";
        public string ColorAccent4 = "2563EB";
        public string ColorAccent5 = "16A34A";
        public string ColorAccent6 = "F59E0B";
        public string ColorHlink = "8752B7";
        public string ColorFolHlink = "6F3F95";
        public string MajorLatinFont = "Alibaba PuHuiTi";
        public string MajorEastAsianFont = "Alibaba PuHuiTi";
        public string MinorLatinFont = "Alibaba PuHuiTi";
        public string MinorEastAsianFont = "Alibaba PuHuiTi";

        /// <summary>母版标题字号（1/100 pt），与 PowerPoint 内置标题样式一致：44/40/36/32/32…。</summary>
        public int TitleSizeAt(int level) => level switch
        {
            1 => 4400,
            2 => 4000,
            3 => 3600,
            4 => 3200,
            5 => 3200,
            _ => 3200,
        };

        /// <summary>正文缩进级别字号：28/24/20/18/18…。</summary>
        public int BodyTextSizesAt(int level) => level switch
        {
            1 => 2800,
            2 => 2400,
            3 => 2000,
            4 => 1800,
            5 => 1800,
            _ => 1800,
        };
    }

    /// <summary>母版引用（presentation.xml 的 sldMasterId）。</summary>
    public sealed class MasterReference
    {
        public uint NumericId = 2147483648u;
        public string RelationshipId = "rId1";
    }

    /// <summary>
    /// 演示文稿内存模型：Part 2 的 Package 视图 + Part 1 部件级的语义字段。
    /// 关系图在这里一次性建立（装配期），保存期只做序列化，不重新推导拓扑。
    /// </summary>
    public sealed class SlideDeckModel
    {
        public const long DefaultSlideCx = 12192000L; // 16:9 13.333in
        public const long DefaultSlideCy = 6858000L;

        private readonly MasterReference _master = new MasterReference();

        public SlideDeckModel(string title)
        {
            Title = title;
            Package = new Package(bytes => new System.IO.MemoryStream(bytes));
            Theme = new ThemeDefinition();
            BuildRelationshipGraph();
        }

        public string Title { get; set; }
        public string Author { get; set; } = "VP Proj";
        public string ThemeName => Theme.Name;
        public string FontSchemeName => Theme.Name;
        public ThemeDefinition Theme { get; }
        public Package Package { get; }
        public List<SlideContent> Slides { get; } = new List<SlideContent>(8);

        public long SlideSizeCx { get; set; } = DefaultSlideCx;
        public long SlideSizeCy { get; set; } = DefaultSlideCy;

        public string ColorDk1 => Theme.ColorDk1;
        public string ColorLt1 => Theme.ColorLt1;
        public string ColorDk2 => Theme.ColorDk2;
        public string ColorLt2 => Theme.ColorLt2;
        public string ColorAccent1 => Theme.ColorAccent1;
        public string ColorAccent2 => Theme.ColorAccent2;
        public string ColorAccent3 => Theme.ColorAccent3;
        public string ColorAccent4 => Theme.ColorAccent4;
        public string ColorAccent5 => Theme.ColorAccent5;
        public string ColorAccent6 => Theme.ColorAccent6;
        public string ColorHlink => Theme.ColorHlink;
        public string ColorFolHlink => Theme.ColorFolHlink;
        public string MajorLatinFont => Theme.MajorLatinFont;
        public string MajorEastAsianFont => Theme.MajorEastAsianFont;
        public string MinorLatinFont => Theme.MinorLatinFont;
        public string MinorEastAsianFont => Theme.MinorEastAsianFont;

        internal string TitleLayoutRelationshipId { get; private set; } = "rId1";

        internal IEnumerable<MasterReference> MasterRefs()
        {
            yield return _master;
        }

        /// <summary>
        /// 建立 Part 2 关系图的固定骨架：包级 officeDocument/core/app → presentation →
        /// master/layout/theme/presProps/viewProps → slide*。必须在装配期调用一次。
        /// </summary>
        private void BuildRelationshipGraph()
        {
            var pkg = Package;
            pkg.Relationships.AddAutoId(RelationshipTypes.OfficeDocument, "/ppt/presentation.xml");
            pkg.Relationships.AddAutoId(RelationshipTypes.CoreProperties, "/docProps/core.xml");
            pkg.Relationships.AddAutoId(RelationshipTypes.ExtendedProperties, "/docProps/app.xml");

            var presentation = pkg.CreatePart(PptxPackageBuilder.PresentationPartName, PptxPackageBuilder.PresentationContentType);
            presentation.Relationships.AddAutoId(RelationshipTypes.SlideMaster, "slideMasters/slideMaster1.xml");
            presentation.Relationships.AddAutoId(RelationshipTypes.Theme, "theme/theme1.xml");
            presentation.Relationships.AddAutoId(RelationshipTypes.PresProps, "presProps.xml");
            presentation.Relationships.AddAutoId(RelationshipTypes.ViewProps, "viewProps.xml");

            var master = pkg.CreatePart("/ppt/slideMasters/slideMaster1.xml",
                "application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml");
            TitleLayoutRelationshipId = master.Relationships.AddAutoId(RelationshipTypes.SlideLayout, "../slideLayouts/slideLayout1.xml").Id;
            master.Relationships.AddAutoId(RelationshipTypes.Theme, "../theme/theme1.xml");

            var layout = pkg.CreatePart("/ppt/slideLayouts/slideLayout1.xml",
                "application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml");
            layout.Relationships.AddAutoId(RelationshipTypes.SlideMaster, "../slideMasters/slideMaster1.xml");

            pkg.CreatePart("/ppt/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
            pkg.CreatePart("/ppt/presProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.presProps+xml");
            pkg.CreatePart("/ppt/viewProps.xml", "application/vnd.openxmlformats-officedocument.presentationml.viewProps+xml");
            pkg.CreatePart("/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            pkg.CreatePart("/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        }

        /// <summary>新增一页幻灯片：同步创建部件、关系与 presentation 引用（Part 2 图与 Part 1 sldId 同步）。</summary>
        public SlideContent AddSlide(SlideContent content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            var n = Slides.Count + 1;
            var partName = "/ppt/slides/slide" + n + ".xml";
            Package.CreatePart(partName, "application/vnd.openxmlformats-officedocument.presentationml.slide+xml");
            var presentation = Package.GetPart(PptxPackageBuilder.PresentationPartName);
            content.RelationshipId = presentation.Relationships.AddAutoId(RelationshipTypes.Slide,
                "slides/slide" + n + ".xml").Id;
            Slides.Add(content);
            return content;
        }

        /// <summary>
        /// 删除一页幻灯片：删除部件及其关系、sldId 引用，并把后续页依次重编号为连续名称。
        /// 重编号采用“同目录临时名”两阶段改名，避免 slide3→slide2 与已有 slide2 冲突。
        /// </summary>
        public bool RemoveSlideAt(int index)
        {
            if (index < 0 || index >= Slides.Count) return false;
            var presentation = Package.GetPart(PptxPackageBuilder.PresentationPartName);
            presentation.Relationships.Remove(Slides[index].RelationshipId);

            var doomed = "/ppt/slides/slide" + (index + 1) + ".xml";
            Package.DeletePart(doomed);
            Slides.RemoveAt(index);

            // 阶段一：把剩余页改到临时名，规避目标名占用。
            for (var i = index; i < Slides.Count; i++)
            {
                var from = "/ppt/slides/slide" + (i + 2) + ".xml";
                var temp = "/ppt/slides/~tmp" + (i + 1) + ".xml";
                if (Package.ContainsPart(from)) Package.RenamePart(from, temp);
            }
            // 阶段二：临时名 → 目标名，并重建 presentation 关系目标。
            for (var i = index; i < Slides.Count; i++)
            {
                var temp = "/ppt/slides/~tmp" + (i + 1) + ".xml";
                var to = "/ppt/slides/slide" + (i + 1) + ".xml";
                if (Package.ContainsPart(temp)) Package.RenamePart(temp, to);
                var rel = presentation.Relationships.GetById(Slides[i].RelationshipId);
                presentation.Relationships.Remove(rel.Id);
                presentation.Relationships.Add(rel.Id, rel.Type, "slides/slide" + (i + 1) + ".xml", rel.Mode);
            }
            return true;
        }
    }
}