using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VpProj.Opc.Packaging;
using VpProj.Opc.Xml;

namespace VpProj.Pptx.Io
{
    /// <summary>常用关系类型 URI（ECMA-376 Part 1 §13 / §14 / Part 4 §6）。</summary>
    public static class RelationshipTypes
    {
        public const string OfficeDocument = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
        public const string CoreProperties = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
        public const string ExtendedProperties = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
        public const string SlideMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
        public const string SlideLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
        public const string Slide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
        public const string NotesSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
        public const string NotesMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
        public const string Theme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
        public const string PresProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/presProps";
        public const string ViewProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/viewProps";
        public const string TableStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tableStyles";
        public const string Image = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
        public const string Hyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    }

    /// <summary>
    /// PPTX 保存管线：内存模型 → Part 1 XML 部件（经 XmlStreamWriter 序列化）→ Part 2 ZIP 容器。
    /// 次序即规范依赖次序：先在内存模型中归一化关系与内容类型（Part 2），再逐部件写 XML（Part 1），最后封装（Part 2 §10）。
    /// </summary>
    public static class PptxPackageBuilder
    {
        public const string PresentationPartName = "/ppt/presentation.xml";
        public const string PresentationContentType =
            "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";

        /// <summary>构建一个仅含骨架部件的最小 PPTX 包（用于写回管线的端到端验证与新建演示文稿）。</summary>
        public static byte[] BuildMinimal(string title, IEnumerable<SlideContent> slides)
        {
            var model = new SlideDeckModel(title ?? "Presentation");
            if (slides != null) foreach (var s in slides) model.Slides.Add(s);
            return Build(model);
        }

        /// <summary>把 SlideDeckModel 写成完整的 .pptx 字节流；返回前运行合规检查，失败直接抛异常而非产出损坏文件。</summary>
        public static byte[] Build(SlideDeckModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var package = model.Package;
            var generated = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            // 1) Part 1：逐部件序列化
            generated[PresentationPartName] = WritePresentationPart(model);
            var themeBytes = WriteThemePart(model);
            generated["/ppt/theme/theme1.xml"] = themeBytes;
            generated["/ppt/slideMasters/slideMaster1.xml"] = WriteSlideMasterPart(model);
            generated["/ppt/slideLayouts/slideLayout1.xml"] = WriteTitleLayoutPart(model);

            var deck = model.Slides;
            for (var i = 0; i < deck.Count; i++)
            {
                var slideNumber = i + 1;
                generated["/ppt/slides/slide" + slideNumber + ".xml"] = WriteSlidePart(deck[i], slideNumber);
            }

            generated["/ppt/presProps.xml"] = WritePresPropsPart();
            generated["/ppt/viewProps.xml"] = WriteViewPropsPart();
            generated["/docProps/core.xml"] = WriteCorePropsPart(model);
            generated["/docProps/app.xml"] = WriteAppPropsPart(model);

            // 2) Part 2：封装并二次校验
            using (var ms = new MemoryStream(16 * 1024))
            {
                ZipPackageWriter.Write(ms, package, generated);
                var bytes = ms.ToArray();
                var findings = new PackageComplianceChecker().Check(bytes);
                if (findings.Count > 0)
                    throw new PackagingException(PackagingError.PackageCorrupt,
                        "generated package is not ECMA-376 compliant: " + string.Join(" | ", findings.Select(f => f.ToString())));
                return bytes;
            }
        }

        // ---- Part 1 部件写出 -------------------------------------------------

        private static byte[] WritePresentationPart(SlideDeckModel model)
        {
            using (var ms = new MemoryStream(2048))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("presentation", Naming.MainNs);
                AddCompatAttrs(w);
                w.Attribute("saveSubsetFonts", "1");

                w.StartElement("sldMasterIdLst");
                foreach (var master in model.MasterRefs())
                {
                    w.StartElement("sldMasterId");
                    w.Attribute("id", master.NumericId);
                    w.AttributeNs("r", "id", Naming.RelationshipNs, master.RelationshipId);
                    w.EndElement();
                }
                w.EndElement();

                w.StartElement("sldIdLst");
                var numeric = 256;
                for (var i = 0; i < model.Slides.Count; i++)
                {
                    w.StartElement("sldId");
                    w.Attribute("id", numeric + i);
                    w.AttributeNs("r", "id", Naming.RelationshipNs, model.Slides[i].RelationshipId);
                    w.EndElement();
                }
                w.EndElement();

                w.StartElement("sldSz");
                w.Attribute("cx", model.SlideSizeCx);
                w.Attribute("cy", model.SlideSizeCy);
                w.EndElement();

                w.StartElement("notesSz");
                w.Attribute("cx", 6858000L);
                w.Attribute("cy", 9144000L);
                w.EndElement();

                w.StartElement("defaultTextStyle");
                WriteLevelDefaults(w, model.Theme.BodyTextSizesAt);
                w.EndElement();

                w.EndElement(); // presentation

                w.Complete();
                return ms.ToArray();
            }
        }

        private static void WriteLevelDefaults(XmlStreamWriter w, Func<int, int> sizeAtLevel)
        {
            for (var lvl = 1; lvl <= 9; lvl++)
            {
                w.StartElement("lvl" + lvl + "pPr", Naming.DrawingNs);
                w.Attribute("marL", 0L);
                w.Attribute("indent", 0L);
                w.Attribute("algn", "l");
                w.Attribute("defTabSz", 914400L);
                w.Attribute("rtl", "0");
                w.Attribute("eaLnBrk", "1");
                w.Attribute("latinLnBrk", "0");
                w.Attribute("hangingPunct", "1");

                // CT_TextParagraphProperties 子元素顺序：间距 → 项目符号（buFont/buChar）→ defRPr。
                // 项目符号写在 defRPr 之前，与 PowerPoint 自身产出的顺序一致。
                w.StartElement("buFont", Naming.DrawingNs);
                w.Attribute("typeface", "Arial");
                w.EndElement();
                w.StartElement("buChar", Naming.DrawingNs);
                w.Attribute("char", "•");
                w.EndElement();

                w.StartElement("defRPr", Naming.DrawingNs);
                w.Attribute("sz", sizeAtLevel(lvl));
                w.Attribute("kern", "1200");
                w.StartElement("solidFill", Naming.DrawingNs);
                w.StartElement("srgbClr", Naming.DrawingNs);
                w.Attribute("val", "000000");
                w.EndElement();
                w.EndElement();
                w.StartElement("latin", Naming.DrawingNs);
                w.Attribute("typeface", "+mn-lt");
                w.EndElement();
                w.StartElement("ea", Naming.DrawingNs);
                w.Attribute("typeface", "+mn-ea");
                w.EndElement();
                w.EndElement(); // defRPr
                w.EndElement(); // lvlNpPr
            }
        }

        private static byte[] WriteThemePart(SlideDeckModel model)
        {
            using (var ms = new MemoryStream(4096))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("theme", Naming.DrawingNs);
                w.Attribute("name", model.ThemeName);
                w.StartElement("themeElements", Naming.DrawingNs);

                w.StartElement("clrScheme", Naming.DrawingNs);
                w.Attribute("name", model.ThemeName);
                WriteColorSlot(w, "dk1", model.ColorDk1);
                WriteColorSlot(w, "lt1", model.ColorLt1);
                WriteColorSlot(w, "dk2", model.ColorDk2);
                WriteColorSlot(w, "lt2", model.ColorLt2);
                WriteColorSlot(w, "accent1", model.ColorAccent1);
                WriteColorSlot(w, "accent2", model.ColorAccent2);
                WriteColorSlot(w, "accent3", model.ColorAccent3);
                WriteColorSlot(w, "accent4", model.ColorAccent4);
                WriteColorSlot(w, "accent5", model.ColorAccent5);
                WriteColorSlot(w, "accent6", model.ColorAccent6);
                WriteColorSlot(w, "hlink", model.ColorHlink);
                WriteColorSlot(w, "folHlink", model.ColorFolHlink);
                w.EndElement();

                w.StartElement("fontScheme", Naming.DrawingNs);
                w.Attribute("name", model.FontSchemeName);
                WriteFontGroup(w, "majorFont", model.MajorLatinFont, model.MajorEastAsianFont);
                WriteFontGroup(w, "minorFont", model.MinorLatinFont, model.MinorEastAsianFont);
                w.EndElement();

                w.StartElement("fmtScheme", Naming.DrawingNs);
                w.Attribute("name", model.FontSchemeName);
                w.StartElement("fillStyleLst", Naming.DrawingNs);
                for (var i = 0; i < 3; i++)
                {
                    w.StartElement("solidFill", Naming.DrawingNs);
                    w.StartElement("schemeClr", Naming.DrawingNs);
                    w.Attribute("val", i == 0 ? "phClr" : "phClr");
                    w.EndElement();
                    w.EndElement();
                }
                w.EndElement();
                w.StartElement("lnStyleLst", Naming.DrawingNs);
                for (var i = 0; i < 3; i++)
                {
                    w.StartElement("ln", Naming.DrawingNs);
                    w.Attribute("w", new long[] { 6350, 12700, 19050 }[i]);
                    w.Attribute("cap", "flat");
                    w.Attribute("cmpd", "sng");
                    w.Attribute("algn", "ctr");
                    w.StartElement("solidFill", Naming.DrawingNs);
                    w.StartElement("schemeClr", Naming.DrawingNs);
                    w.Attribute("val", "phClr");
                    w.EndElement();
                    w.EndElement();
                    w.StartElement("prstDash", Naming.DrawingNs);
                    w.Attribute("val", "solid");
                    w.EndElement();
                    w.EndElement();
                }
                w.EndElement();
                w.StartElement("effectStyleLst", Naming.DrawingNs);
                for (var i = 0; i < 3; i++)
                {
                    w.StartElement("effectStyle", Naming.DrawingNs);
                    w.StartElement("effectLst", Naming.DrawingNs);
                    w.EndElement();
                    w.EndElement();
                }
                w.EndElement();
                w.StartElement("bgFillStyleLst", Naming.DrawingNs);
                for (var i = 0; i < 3; i++)
                {
                    w.StartElement("solidFill", Naming.DrawingNs);
                    w.StartElement("schemeClr", Naming.DrawingNs);
                    w.Attribute("val", "phClr");
                    w.EndElement();
                    w.EndElement();
                }
                w.EndElement();
                w.EndElement(); // fmtScheme

                w.EndElement(); // themeElements
                w.StartElement("objectDefaults", Naming.DrawingNs);
                w.EndElement();
                w.StartElement("extraClrSchemeLst", Naming.DrawingNs);
                w.EndElement();
                w.EndElement(); // theme
                w.Complete();
                return ms.ToArray();
            }
        }

        private static void WriteColorSlot(XmlStreamWriter w, string slot, string rgb)
        {
            w.StartElement(slot, Naming.DrawingNs);
            if (IsValidRgb(rgb))
            {
                w.StartElement("srgbClr", Naming.DrawingNs);
                w.Attribute("val", rgb);
                w.EndElement();
            }
            else
            {
                w.StartElement("sysClr", Naming.DrawingNs);
                w.Attribute("val", rgb ?? "windowText");
                w.Attribute("lastClr", "000000");
                w.EndElement();
            }
            w.EndElement();
        }

        private static bool IsValidRgb(string hex)
        {
            if (hex == null || hex.Length != 6) return false;
            foreach (var c in hex)
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        private static void WriteFontGroup(XmlStreamWriter w, string kind, string latin, string ea)
        {
            w.StartElement(kind, Naming.DrawingNs);
            w.StartElement("latin", Naming.DrawingNs);
            w.Attribute("typeface", latin);
            w.EndElement();
            w.StartElement("ea", Naming.DrawingNs);
            w.Attribute("typeface", ea);
            w.EndElement();
            w.StartElement("cs", Naming.DrawingNs);
            w.Attribute("typeface", "");
            w.EndElement();
            w.StartElement("font", Naming.DrawingNs);
            w.Attribute("script", "Hans");
            w.Attribute("typeface", ea);
            w.EndElement();
            w.EndElement();
        }

        private static byte[] WriteSlideMasterPart(SlideDeckModel model)
        {
            using (var ms = new MemoryStream(2048))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("sldMaster", Naming.MainNs);
                AddCompatAttrs(w);

                w.StartElement("cSld");
                w.StartElement("spTree");
                WriteSpTreeShell(w);
                w.EndElement();
                w.EndElement();

                WriteColorMapping(w, model);
                w.StartElement("sldLayoutIdLst");
                w.StartElement("sldLayoutId");
                w.Attribute("id", 2147483649L);
                w.AttributeNs("r", "id", Naming.RelationshipNs, model.TitleLayoutRelationshipId);
                w.EndElement();
                w.EndElement();
                w.StartElement("txStyles");
                w.StartElement("titleStyle");
                WriteLevelDefaults(w, lvl => model.Theme.TitleSizeAt(lvl));
                w.EndElement();
                w.StartElement("bodyStyle");
                WriteLevelDefaults(w, model.Theme.BodyTextSizesAt);
                w.EndElement();
                w.StartElement("otherStyle");
                WriteLevelDefaults(w, model.Theme.BodyTextSizesAt);
                w.EndElement();
                w.EndElement(); // txStyles
                w.EndElement(); // sldMaster
                w.Complete();
                return ms.ToArray();
            }
        }

        private static void AddCompatAttrs(XmlStreamWriter w)
        {
            // 本管线产出的部件会使用 r:（关系引用）与 mc:（兼容性），二者必须在根元素声明，
            // 否则序列化结果出现“未绑定前缀”，PowerPoint 直接报修复。
            w.DeclareNamespace("mc", Naming.MarkupCompatNs);
            w.DeclareNamespace("r", Naming.RelationshipNs);
        }

        internal static void WriteColorMapping(XmlStreamWriter w, SlideDeckModel model)
        {
            w.StartElement("clrMap");
            w.Attribute("bg1", "lt1");
            w.Attribute("tx1", "dk1");
            w.Attribute("bg2", "lt2");
            w.Attribute("tx2", "dk2");
            w.Attribute("accent1", "accent1");
            w.Attribute("accent2", "accent2");
            w.Attribute("accent3", "accent3");
            w.Attribute("accent4", "accent4");
            w.Attribute("accent5", "accent5");
            w.Attribute("accent6", "accent6");
            w.Attribute("hlink", "hlink");
            w.Attribute("folHlink", "folHlink");
            w.EndElement();
        }

        internal static void WriteSpTreeShell(XmlStreamWriter w)
        {
            w.StartElement("nvGrpSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", 1L);
            w.Attribute("name", "");
            w.EndElement();
            w.StartElement("cNvGrpSpPr");
            w.EndElement();
            w.StartElement("nvPr");
            w.EndElement();
            w.EndElement();
            w.StartElement("grpSpPr");
            w.StartElement("xfrm", Naming.DrawingNs);
            w.StartElement("off", Naming.DrawingNs);
            w.Attribute("x", 0L);
            w.Attribute("y", 0L);
            w.EndElement();
            w.StartElement("ext", Naming.DrawingNs);
            w.Attribute("cx", 0L);
            w.Attribute("cy", 0L);
            w.EndElement();
            w.StartElement("chOff", Naming.DrawingNs);
            w.Attribute("x", 0L);
            w.Attribute("y", 0L);
            w.EndElement();
            w.StartElement("chExt", Naming.DrawingNs);
            w.Attribute("cx", 0L);
            w.Attribute("cy", 0L);
            w.EndElement();
            w.EndElement();
            w.EndElement();
        }

        private static byte[] WriteTitleLayoutPart(SlideDeckModel model)
        {
            using (var ms = new MemoryStream(2048))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("sldLayout", Naming.MainNs);
                AddCompatAttrs(w);
                w.Attribute("type", "title");
                w.Attribute("preserve", "1");
                w.StartElement("cSld");
                w.Attribute("name", "Title Slide");
                w.StartElement("spTree");
                WriteSpTreeShell(w);
                WriteTitlePlaceholderShape(w, model);
                WriteSubtitlePlaceholderShape(w, model);
                w.EndElement();
                w.EndElement();
                w.StartElement("clrMapOvr");
                w.StartElement("masterClrMapping", Naming.DrawingNs);
                w.EndElement();
                w.EndElement();
                w.StartElement("hf");
                w.Attribute("hdr", "0");
                w.Attribute("ftr", "0");
                w.Attribute("dt", "0");
                w.Attribute("sldNum", "0");
                w.EndElement();
                w.EndElement(); // sldLayout
                w.Complete();
                return ms.ToArray();
            }
        }

        private static void WriteTitlePlaceholderShape(XmlStreamWriter w, SlideDeckModel model)
        {
            w.StartElement("sp");
            w.StartElement("nvSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", 2L);
            w.Attribute("name", "Title 1");
            w.EndElement();
            w.StartElement("cNvSpPr");
            w.EndElement();
            w.StartElement("nvPr");
            w.StartElement("ph");
            w.Attribute("type", "ctrTitle");
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("spPr");
            w.StartElement("xfrm", Naming.DrawingNs);
            w.StartElement("off", Naming.DrawingNs);
            w.Attribute("x", 838200L);
            w.Attribute("y", 1825625L);
            w.EndElement();
            w.StartElement("ext", Naming.DrawingNs);
            w.Attribute("cx", model.SlideSizeCx - 1676400L);
            w.Attribute("cy", 1325563L);
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("txBody");
            WriteTxBodyShell(w, null);
            w.EndElement();
            w.EndElement();
        }

        private static void WriteSubtitlePlaceholderShape(XmlStreamWriter w, SlideDeckModel model)
        {
            w.StartElement("sp");
            w.StartElement("nvSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", 3L);
            w.Attribute("name", "Subtitle 2");
            w.EndElement();
            w.StartElement("cNvSpPr");
            w.EndElement();
            w.StartElement("nvPr");
            w.StartElement("ph");
            w.Attribute("type", "subTitle");
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("spPr");
            w.StartElement("xfrm", Naming.DrawingNs);
            w.StartElement("off", Naming.DrawingNs);
            w.Attribute("x", 838200L);
            w.Attribute("y", 3332000L);
            w.EndElement();
            w.StartElement("ext", Naming.DrawingNs);
            w.Attribute("cx", model.SlideSizeCx - 1676400L);
            w.Attribute("cy", 1655763L);
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("txBody");
            WriteTxBodyShell(w, null);
            w.EndElement();
            w.EndElement();
        }

        internal static void WriteTxBodyShell(XmlStreamWriter w, string text)
        {
            // ECMA-376 Part 1 CT_TextBody 的子元素全部属于 DrawingML 命名空间，且必须按
            // bodyPr → lstStyle → p → endParaRPr 的顺序出现；p:bodyPr 会因 schema 不匹配被判为损坏。
            w.StartElement("bodyPr", Naming.DrawingNs);
            w.Attribute("rtlCol", "0");
            w.EndElement();
            w.StartElement("lstStyle", Naming.DrawingNs);
            w.EndElement();
            w.StartElement("p", Naming.DrawingNs);
            w.StartElement("r", Naming.DrawingNs);
            w.StartElement("rPr", Naming.DrawingNs);
            w.Attribute("lang", "zh-CN");
            w.Attribute("altLang", "en-US");
            w.EndElement();
            w.StartElement("t", Naming.DrawingNs);
            w.Text(text);
            w.EndElement();
            w.EndElement(); // a:r
            w.StartElement("endParaRPr", Naming.DrawingNs);
            w.Attribute("lang", "zh-CN");
            w.Attribute("altLang", "en-US");
            w.EndElement();
            w.EndElement(); // a:p
        }

        private static byte[] WriteSlidePart(SlideContent slide, int slideNumber)
        {
            using (var ms = new MemoryStream(4096))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("sld", Naming.MainNs);
                AddCompatAttrs(w);
                w.StartElement("cSld");
                w.StartElement("spTree");
                WriteSpTreeShell(w);
                if (slide.Title != null)
                    WriteTitlePlaceholder(w, slide.Title);
                if (slide.Subtitle != null)
                    WriteSubtitlePlaceholder(w, slide.Subtitle);
                var shapeId = 10L;
                foreach (var body in slide.BodyItems)
                    WriteTextBox(w, body, ref shapeId);
                w.EndElement();
                w.EndElement();
                w.StartElement("clrMapOvr");
                w.StartElement("masterClrMapping", Naming.DrawingNs);
                w.EndElement();
                w.EndElement();
                w.EndElement(); // sld
                w.Complete();
                return ms.ToArray();
            }
        }

        private static void WriteTitlePlaceholder(XmlStreamWriter w, string text)
        {
            w.StartElement("sp");
            w.StartElement("nvSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", 2L);
            w.Attribute("name", "Title 1");
            w.EndElement();
            w.StartElement("cNvSpPr");
            w.EndElement();
            w.StartElement("nvPr");
            w.StartElement("ph");
            w.Attribute("type", "title");
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("spPr");
            w.EndElement();
            w.StartElement("txBody");
            WriteTxBodyShell(w, text);
            w.EndElement();
            w.EndElement();
        }

        private static void WriteSubtitlePlaceholder(XmlStreamWriter w, string text)
        {
            w.StartElement("sp");
            w.StartElement("nvSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", 3L);
            w.Attribute("name", "Subtitle 2");
            w.EndElement();
            w.StartElement("cNvSpPr");
            w.EndElement();
            w.StartElement("nvPr");
            w.StartElement("ph");
            w.Attribute("type", "body");
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("spPr");
            w.EndElement();
            w.StartElement("txBody");
            WriteTxBodyShell(w, text);
            w.EndElement();
            w.EndElement();
        }

        private static void WriteTextBox(XmlStreamWriter w, string text, ref long shapeId)
        {
            w.StartElement("sp");
            w.StartElement("nvSpPr");
            w.StartElement("cNvPr");
            w.Attribute("id", shapeId);
            w.Attribute("name", "TextBox " + (shapeId - 9));
            w.EndElement();
            w.StartElement("cNvSpPr");
            w.Attribute("txBox", "1");
            w.EndElement();
            w.StartElement("nvPr");
            w.EndElement();
            w.EndElement();
            w.StartElement("spPr");
            w.StartElement("xfrm", Naming.DrawingNs);
            w.StartElement("off", Naming.DrawingNs);
            w.Attribute("x", 838200L);
            w.Attribute("y", 1524000L + (shapeId - 10) * 457200L);
            w.EndElement();
            w.StartElement("ext", Naming.DrawingNs);
            w.Attribute("cx", 4572000L);
            w.Attribute("cy", 400000L);
            w.EndElement();
            w.EndElement();
            w.StartElement("prstGeom", Naming.DrawingNs);
            w.Attribute("prst", "rect");
            w.StartElement("avLst", Naming.DrawingNs);
            w.EndElement();
            w.EndElement();
            w.EndElement();
            w.StartElement("txBody");
            WriteTxBodyShell(w, text);
            w.EndElement();
            w.EndElement();
            shapeId++;
        }

        private static byte[] WritePresPropsPart()
        {
            using (var ms = new MemoryStream(1024))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("presentationPr", Naming.MainNs);
                AddCompatAttrs(w);
                w.EndElement();
                w.Complete();
                return ms.ToArray();
            }
        }

        private static byte[] WriteViewPropsPart()
        {
            using (var ms = new MemoryStream(1024))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("viewPr", Naming.MainNs);
                AddCompatAttrs(w);
                w.StartElement("normalViewPr");
                w.Attribute("horzBarState", "maximized");
                w.StartElement("restoredLeft");
                w.Attribute("sz", 15620);
                w.EndElement();
                w.StartElement("restoredTop");
                w.Attribute("sz", 94660);
                w.EndElement();
                w.EndElement();
                w.StartElement("gridSpacing");
                w.Attribute("cx", 72008L);
                w.Attribute("cy", 72008L);
                w.EndElement();
                w.EndElement(); // viewPr
                w.Complete();
                return ms.ToArray();
            }
        }

        private static byte[] WriteCorePropsPart(SlideDeckModel model)
        {
            const string ns = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
            using (var ms = new MemoryStream(1024))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("coreProperties", ns);
                w.DeclareNamespace("dc", "http://purl.org/dc/elements/1.1/");
                w.DeclareNamespace("dcterms", "http://purl.org/dc/terms/");
                w.DeclareNamespace("xsi", "http://www.w3.org/2001/XMLSchema-instance");
                w.ElementText("title", model.Title, "http://purl.org/dc/elements/1.1/");
                w.ElementText("creator", model.Author, "http://purl.org/dc/elements/1.1/");
                w.EndElement();
                w.Complete();
                return ms.ToArray();
            }
        }

        private static byte[] WriteAppPropsPart(SlideDeckModel model)
        {
            const string ns = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
            const string vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
            using (var ms = new MemoryStream(1024))
            {
                var w = new XmlStreamWriter(ms);
                w.StartElement("Properties", ns);
                w.DeclareNamespace("vt", vt);
                w.ElementText("Application", "VP Proj", ns);
                w.ElementText("Slides", model.Slides.Count, ns);
                w.EndElement();
                w.Complete();
                return ms.ToArray();
            }
        }
    }
}