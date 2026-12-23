using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 以原包为基底的保存：从打开时读入的全部部件出发，只改动被编辑过的部分。
    /// <list type="bullet">
    /// <item>没被编辑的页、版式、母版、主题、备注、批注、图表、媒体等部件逐字节写回；</item>
    /// <item>被编辑的页在原 XML 上打补丁（见 <see cref="SlideXmlPatcher"/>）；</item>
    /// <item>关系部件、[Content_Types].xml、presentation.xml 在原件上增删条目，不重新生成。</item>
    /// </list>
    /// 打开后什么都不改就保存，只有 docProps/core.xml 的修改时间会变。
    /// </summary>
    internal static class SourcePackageSaver
    {
        private const string P = Dom.P;
        private const string A = Dom.A;
        private const string R = Dom.R;
        private const string RelBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        private const string NotesCt = "application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml";
        private const string NotesMasterCt = "application/vnd.openxmlformats-officedocument.presentationml.notesMaster+xml";
        private const string PresPart = "/ppt/presentation.xml";

        /// <returns>按写出次序排列的部件（首个是 [Content_Types].xml）。</returns>
        public static List<KeyValuePair<string, byte[]>> Build(SlideDeck deck, Func<string, byte[]> mediaBytes, string targetPath = null)
        {
            return new Run(deck, mediaBytes) { TargetPath = targetPath }.Build();
        }

        /// <summary>
        /// 主部件的内容类型由文件种类决定：演示文稿（.pptx）、放映文件（.ppsx）、模板（.potx）三者包结构相同，只差这一项。
        /// 其它扩展名返回 null（保持原文件的内容类型）。
        /// </summary>
        public static string MainContentTypeFor(string path)
        {
            switch (FileNameRules.ExtensionOf(path))
            {
                case "pptx": return "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
                case "ppsx": return "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml";
                case "potx": return "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml";
                default: return null;
            }
        }

        private sealed class Run
        {
            private readonly SlideDeck _deck;
            private readonly PackageSource _src;
            private readonly Func<string, byte[]> _media;
            private readonly Dictionary<string, byte[]> _parts;
            private readonly List<string> _order;
            private XmlDocument _ct;
            private bool _ctDirty;
            private RelsDoc _presRels;
            private XmlDocument _pres;
            private bool _presDirty;
            private readonly HashSet<string> _sourceMediaTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            /// <summary>保存到哪个文件：扩展名决定主部件的内容类型（把放映文件 / 模板另存为 .pptx 时要跟着改）。</summary>
            public string TargetPath { get; set; }

            private void PatchMainContentType()
            {
                var wanted = MainContentTypeFor(TargetPath);
                if (wanted == null) return;
                foreach (XmlNode node in _ct.DocumentElement.ChildNodes)
                {
                    if (!(node is XmlElement el) || el.LocalName != "Override") continue;
                    if (!string.Equals(el.GetAttribute("PartName"), PresPart, StringComparison.OrdinalIgnoreCase)) continue;
                    var current = el.GetAttribute("ContentType");
                    // 只在三种“同结构”的类型之间互换；启用宏等其它类型不动。
                    if (current == wanted || !current.StartsWith("application/vnd.openxmlformats-officedocument.presentationml.", StringComparison.Ordinal)
                        || !current.EndsWith(".main+xml", StringComparison.Ordinal)) return;
                    el.SetAttribute("ContentType", wanted);
                    _ctDirty = true;
                    return;
                }
            }

            public Run(SlideDeck deck, Func<string, byte[]> mediaBytes)
            {
                _deck = deck;
                _src = deck.Source;
                _media = mediaBytes;
                _parts = new Dictionary<string, byte[]>(_src.Parts, StringComparer.OrdinalIgnoreCase);
                _order = new List<string>(_src.Order);
            }

            public List<KeyValuePair<string, byte[]>> Build()
            {
                if (!_parts.ContainsKey(PackageSource.ContentTypesName)) throw new FormatException("包内缺少 [Content_Types].xml");
                if (!_parts.ContainsKey(PresPart)) throw new FormatException("包内缺少 ppt/presentation.xml");
                _ct = Dom.Load(_parts[PackageSource.ContentTypesName]);
                _pres = Dom.Load(_parts[PresPart]);
                var presRelsName = Dom.RelsNameOf(PresPart);
                _presRels = new RelsDoc(PresPart, _parts.TryGetValue(presRelsName, out var prb) ? prb : null);
                CollectMediaTargets(_sourceMediaTargets);

                SaveSlides();
                EnsureTableStyle();
                PatchSlideSize();
                PatchTheme();
                PatchDocProps();
                PatchMainContentType();
                CollectGarbageMedia();

                if (_presDirty) Put(PresPart, Dom.Save(_pres));
                if (_presRels.Dirty) Put(presRelsName, _presRels.ToBytes());
                if (_ctDirty) Put(PackageSource.ContentTypesName, Dom.Save(_ct));

                var result = new List<KeyValuePair<string, byte[]>>(_parts.Count);
                result.Add(new KeyValuePair<string, byte[]>(PackageSource.ContentTypesName, _parts[PackageSource.ContentTypesName]));
                foreach (var name in _order)
                {
                    if (string.Equals(name, PackageSource.ContentTypesName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (_parts.TryGetValue(name, out var bytes)) result.Add(new KeyValuePair<string, byte[]>(name, bytes));
                }
                return result;
            }

            // -------------------------------------------------------------- 部件表

            private void Put(string name, byte[] bytes)
            {
                if (!_parts.ContainsKey(name)) _order.Add(name);
                _parts[name] = bytes;
            }

            private void Drop(string name)
            {
                if (name == null || !_parts.Remove(name)) return;
                RemoveOverride(name);
            }

            private RelsDoc RelsOf(string part) =>
                new RelsDoc(part, _parts.TryGetValue(Dom.RelsNameOf(part), out var bytes) ? bytes : null);

            private void StoreRels(RelsDoc rels)
            {
                if (rels.Dirty) Put(Dom.RelsNameOf(rels.BasePart), rels.ToBytes());
            }

            private string FreeName(string prefix, string suffix)
            {
                var max = 0;
                foreach (var name in _parts.Keys.Concat(_src.Parts.Keys))
                {
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    var digits = name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length);
                    if (digits.Length > 0 && digits.Length < 9 && int.TryParse(digits, out var n) && n > max) max = n;
                }
                return prefix + (max + 1).ToString(CultureInfo.InvariantCulture) + suffix;
            }

            // -------------------------------------------------------------- 表格样式

            /// <summary>
            /// 页里用到了默认表格样式、而包里没有它的定义时，把定义补进 tableStyles.xml（没有这个部件就新建）。
            /// 原有的样式定义一条不动。
            /// </summary>
            private void EnsureTableStyle()
            {
                if (!SlidePartWriter.HasTables(_deck)) return;
                var id = Encoding.ASCII.GetBytes(SlidePartWriter.DefaultTableStyleId);
                var used = false;
                foreach (var kv in _parts)
                {
                    if (!kv.Key.StartsWith("/ppt/slides/slide", StringComparison.OrdinalIgnoreCase) || !kv.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IndexOf(kv.Value, id) >= 0) { used = true; break; }
                }
                if (!used) return;

                var rel = _presRels.FirstOfType("tableStyles");
                var part = rel == null ? null : _presRels.TargetPart(rel);
                if (part != null && _parts.TryGetValue(part, out var existing))
                {
                    // 只认 styleId="…"：根元素的 def 属性里也会出现同一个编号，那不算定义。
                    if (IndexOf(existing, Encoding.ASCII.GetBytes("styleId=\"" + SlidePartWriter.DefaultTableStyleId + "\"")) >= 0) return;
                    XmlDocument doc;
                    try { doc = Dom.Load(existing); } catch (XmlException) { return; }
                    if (doc.DocumentElement == null || doc.DocumentElement.LocalName != "tblStyleLst") return;
                    var holder = new XmlDocument();
                    holder.LoadXml("<a:x xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" + SlidePartWriter.DefaultTableStyleXml() + "</a:x>");
                    doc.DocumentElement.AppendChild(doc.ImportNode(holder.DocumentElement.FirstChild, true));
                    Put(part, Dom.Save(doc));
                    return;
                }
                if (rel != null) return; // 关系指向包外或缺失的部件：不猜。
                var name = _parts.ContainsKey(SlidePartWriter.TableStylesPart) ? FreeName("/ppt/tableStyles", ".xml") : SlidePartWriter.TableStylesPart;
                Put(name, SlidePartWriter.WriteTableStyles());
                EnsureOverride(name, SlidePartWriter.TableStylesContentType);
                _presRels.Add(SlidePartWriter.TableStylesRelType, name);
            }

            private static int IndexOf(byte[] hay, byte[] needle)
            {
                for (var i = 0; i + needle.Length <= hay.Length; i++)
                {
                    var j = 0;
                    while (j < needle.Length && hay[i + j] == needle[j]) j++;
                    if (j == needle.Length) return i;
                }
                return -1;
            }

            // -------------------------------------------------------------- 内容类型

            private const string CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

            private void EnsureOverride(string partName, string contentType)
            {
                foreach (var el in Dom.Elements(_ct.DocumentElement))
                    if (el.LocalName == "Override" && string.Equals(el.GetAttribute("PartName"), partName, StringComparison.OrdinalIgnoreCase)) return;
                var created = _ct.CreateElement("Override", CtNs);
                created.SetAttribute("PartName", partName);
                created.SetAttribute("ContentType", contentType);
                _ct.DocumentElement.AppendChild(created);
                _ctDirty = true;
            }

            private void RemoveOverride(string partName)
            {
                foreach (var el in Dom.Elements(_ct.DocumentElement))
                {
                    if (el.LocalName != "Override" || !string.Equals(el.GetAttribute("PartName"), partName, StringComparison.OrdinalIgnoreCase)) continue;
                    _ct.DocumentElement.RemoveChild(el);
                    _ctDirty = true;
                }
            }

            private void EnsureDefault(string extension, string contentType)
            {
                XmlElement lastDefault = null;
                foreach (var el in Dom.Elements(_ct.DocumentElement))
                {
                    if (el.LocalName != "Default") continue;
                    lastDefault = el;
                    if (string.Equals(el.GetAttribute("Extension"), extension, StringComparison.OrdinalIgnoreCase)) return;
                }
                var created = _ct.CreateElement("Default", CtNs);
                created.SetAttribute("Extension", extension);
                created.SetAttribute("ContentType", contentType);
                if (lastDefault != null) _ct.DocumentElement.InsertAfter(created, lastDefault);
                else Dom.InsertFirst(_ct.DocumentElement, created);
                _ctDirty = true;
            }

            // -------------------------------------------------------------- 页

            private enum Mode { Existing, Copy, New }

            private void SaveSlides()
            {
                // presentation.xml 里原有的页条目：关系 Id → 页部件。
                var sldIdLst = Dom.Child(_pres.DocumentElement, "sldIdLst", P);
                var entryOfPart = new Dictionary<string, XmlElement>(StringComparer.OrdinalIgnoreCase);
                var originalSequence = new List<XmlElement>();
                long maxSlideId = 255;
                if (sldIdLst != null)
                {
                    foreach (var el in Dom.Children(sldIdLst, "sldId", P))
                    {
                        originalSequence.Add(el);
                        if (long.TryParse(el.GetAttribute("id"), out var id) && id > maxSlideId) maxSlideId = id;
                        var rel = _presRels.ById(el.GetAttribute("id", R));
                        var target = rel == null ? null : _presRels.TargetPart(rel);
                        if (target != null && !entryOfPart.ContainsKey(target)) entryOfPart[target] = el;
                    }
                }

                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var modes = new Mode[_deck.Slides.Count];
                var names = new string[_deck.Slides.Count];
                for (var i = 0; i < _deck.Slides.Count; i++)
                {
                    var sp = _deck.Slides[i].SourcePartName;
                    var known = sp != null && _src.Slides.ContainsKey(sp) && _src.Parts.ContainsKey(sp);
                    if (known && entryOfPart.ContainsKey(sp) && used.Add(sp)) { modes[i] = Mode.Existing; names[i] = sp; }
                    else modes[i] = known ? Mode.Copy : Mode.New;
                }

                // 被删掉的页：页部件、它的关系、它的备注页一并移除，presentation.xml 里的登记同步去掉。
                var removedSlideIds = new List<string>();
                var removedRelIds = new List<string>();
                foreach (var kv in entryOfPart)
                {
                    if (used.Contains(kv.Key)) continue;
                    RemoveSlidePart(kv.Key);
                    removedSlideIds.Add(kv.Value.GetAttribute("id"));
                    var rid = kv.Value.GetAttribute("id", R);
                    removedRelIds.Add(rid);
                    var rel = _presRels.ById(rid);
                    if (rel != null) _presRels.Remove(rel);
                }

                var sequence = new List<XmlElement>(_deck.Slides.Count);
                var addedSlideIds = new List<string>();
                for (var i = 0; i < _deck.Slides.Count; i++)
                {
                    var slide = _deck.Slides[i];
                    if (modes[i] == Mode.Existing)
                    {
                        SaveExistingSlide(slide, names[i]);
                        sequence.Add(entryOfPart[names[i]]);
                        continue;
                    }
                    var name = FreeName("/ppt/slides/slide", ".xml");
                    if (modes[i] == Mode.Copy) SaveCopiedSlide(slide, name);
                    else SaveNewSlide(slide, name);
                    EnsureOverride(name, SlidePartWriter.SlideContentType);
                    var relId = _presRels.Add(RelBase + "slide", name);
                    var entry = Dom.Create(_pres.DocumentElement, "p", "sldId", P);
                    entry.SetAttribute("id", (++maxSlideId).ToString(CultureInfo.InvariantCulture));
                    SetRelAttr(entry, "id", relId);
                    addedSlideIds.Add(entry.GetAttribute("id"));
                    sequence.Add(entry);
                }

                var unchanged = sequence.Count == originalSequence.Count;
                for (var i = 0; unchanged && i < sequence.Count; i++) unchanged = ReferenceEquals(sequence[i], originalSequence[i]);
                if (unchanged) return;

                if (sldIdLst == null)
                {
                    sldIdLst = Dom.Create(_pres.DocumentElement, "p", "sldIdLst", P);
                    Dom.InsertBeforeAny(_pres.DocumentElement, sldIdLst, "sldSz", "notesSz", "smartTags", "embeddedFontLst", "custShowLst",
                        "photoAlbum", "custDataLst", "kinsoku", "defaultTextStyle", "modifyVerifier", "extLst");
                }
                foreach (var el in originalSequence) sldIdLst.RemoveChild(el);
                foreach (var el in sequence) sldIdLst.AppendChild(el);
                _presDirty = true;
                PatchSlideReferences(removedSlideIds, removedRelIds, addedSlideIds);
            }

            private static void SetRelAttr(XmlElement el, string local, string value)
            {
                var prefix = el.GetPrefixOfNamespace(R);
                var attr = el.OwnerDocument.CreateAttribute(string.IsNullOrEmpty(prefix) ? "r" : prefix, local, R);
                attr.Value = value;
                el.SetAttributeNode(attr);
            }

            /// <summary>分节与自定义放映里对页的引用跟着增删：删掉的页摘除，新增的页并入最后一节。</summary>
            private void PatchSlideReferences(List<string> removedIds, List<string> removedRelIds, List<string> addedIds)
            {
                // 先取出来再改：边遍历文档边增删节点会让遍历失效。
                var sectionLists = new List<XmlElement>();
                foreach (XmlNode node in _pres.GetElementsByTagName("*"))
                    if (node is XmlElement candidate && candidate.LocalName == "sectionLst" && candidate.NamespaceURI != P) sectionLists.Add(candidate);
                foreach (var el in sectionLists)
                {
                    {
                        XmlElement lastList = null;
                        foreach (var section in Dom.Elements(el))
                        {
                            var list = Dom.Child(section, "sldIdLst", el.NamespaceURI);
                            if (list == null) continue;
                            lastList = list;
                            foreach (var id in Dom.Elements(list))
                                if (removedIds.Contains(id.GetAttribute("id"))) list.RemoveChild(id);
                        }
                        if (lastList == null) continue;
                        foreach (var id in addedIds)
                        {
                            var entry = _pres.CreateElement(el.Prefix, "sldId", el.NamespaceURI);
                            entry.SetAttribute("id", id);
                            lastList.AppendChild(entry);
                        }
                    }
                }
                var stale = new List<XmlElement>();
                foreach (XmlNode node in _pres.GetElementsByTagName("sld", P))
                    if (node is XmlElement el && removedRelIds.Contains(el.GetAttribute("id", R))) stale.Add(el);
                foreach (var el in stale) el.ParentNode.RemoveChild(el);
            }

            private void RemoveSlidePart(string part)
            {
                var rels = RelsOf(part);
                foreach (var rel in rels.All().ToList())
                {
                    if (!RelsDoc.IsType(rel, "notesSlide")) continue;
                    var notes = rels.TargetPart(rel);
                    Drop(notes);
                    if (notes != null) _parts.Remove(Dom.RelsNameOf(notes));
                }
                Drop(part);
                _parts.Remove(Dom.RelsNameOf(part));
            }

            private void SaveExistingSlide(Slide slide, string part)
            {
                var snapshot = _src.Slides[part];
                var rels = RelsOf(part);
                if (!SlideXmlPatcher.SameContent(snapshot, slide))
                {
                    var xml = SlideXmlPatcher.Patch(_parts[part], snapshot, slide, part, _deck.Theme, media => RelIdFor(rels, media));
                    Put(part, xml);
                    DropUnusedImageRels(rels, xml);
                }
                if (slide.Layout != snapshot.Layout) RetargetLayout(rels, slide.Layout);
                if (!string.Equals(slide.Notes ?? string.Empty, snapshot.Notes ?? string.Empty, StringComparison.Ordinal))
                    SaveNotes(slide, part, rels);
                StoreRels(rels);
            }

            /// <summary>复制出来的页：以源页的 XML 与关系为骨架（动画、表格等一并带上），备注与批注各页独有，不共用。</summary>
            private void SaveCopiedSlide(Slide slide, string part)
            {
                var sourcePart = slide.SourcePartName;
                var snapshot = _src.Slides[sourcePart];
                var sourceRels = _src.Parts.TryGetValue(Dom.RelsNameOf(sourcePart), out var rb) ? rb : null;
                var rels = new RelsDoc(part, sourceRels);
                foreach (var rel in rels.All().ToList())
                    if (RelsDoc.IsType(rel, "notesSlide") || RelsDoc.IsType(rel, "comments")) rels.Remove(rel);
                var xml = _src.Parts[sourcePart];
                if (!SlideXmlPatcher.SameContent(snapshot, slide))
                {
                    xml = SlideXmlPatcher.Patch(xml, snapshot, slide, sourcePart, _deck.Theme, media => RelIdFor(rels, media));
                    DropUnusedImageRels(rels, xml);
                }
                Put(part, xml);
                if (slide.Layout != snapshot.Layout) RetargetLayout(rels, slide.Layout);
                if (!string.IsNullOrEmpty(slide.Notes)) SaveNotes(slide, part, rels);
                Put(Dom.RelsNameOf(part), rels.ToBytes());
            }

            private void SaveNewSlide(Slide slide, string part)
            {
                var rels = new RelsDoc(part, null);
                var layout = FindLayout(slide.Layout) ?? FirstPart("/ppt/slideLayouts/slideLayout");
                if (layout == null) throw new FormatException("原文件里没有可用的版式部件");
                rels.Add(RelBase + "slideLayout", layout);
                Put(part, SlidePartWriter.WriteSlide(slide, _deck.Theme, media => RelIdFor(rels, media)));
                if (!string.IsNullOrEmpty(slide.Notes)) SaveNotes(slide, part, rels);
                Put(Dom.RelsNameOf(part), rels.ToBytes());
            }

            private string FirstPart(string prefix)
            {
                string best = null;
                foreach (var name in _parts.Keys)
                    if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                        && (best == null || name.Length < best.Length || name.Length == best.Length && string.CompareOrdinal(name, best) < 0)) best = name;
                return best;
            }

            /// <summary>原文件里类型相符的版式部件（按部件名次序取第一个）；没有时返回 null。</summary>
            private string FindLayout(SlideLayoutKind kind)
            {
                var wanted = SlidePartWriter.LayoutTypeName(kind);
                string best = null;
                foreach (var kv in _parts)
                {
                    if (!kv.Key.StartsWith("/ppt/slideLayouts/slideLayout", StringComparison.OrdinalIgnoreCase)
                        || !kv.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
                    string type;
                    try { type = Dom.Load(kv.Value).DocumentElement.GetAttribute("type"); }
                    catch (XmlException) { continue; }
                    if (!string.Equals(type, wanted, StringComparison.Ordinal)) continue;
                    if (best == null || kv.Key.Length < best.Length || kv.Key.Length == best.Length && string.CompareOrdinal(kv.Key, best) < 0) best = kv.Key;
                }
                return best;
            }

            private void RetargetLayout(RelsDoc rels, SlideLayoutKind kind)
            {
                var layout = FindLayout(kind);
                var rel = rels.FirstOfType("slideLayout");
                // 原文件里没有这种版式时保持原版式关系：页上的占位符已按新版式调整，文件仍然合法。
                if (layout == null || rel == null) return;
                if (!string.Equals(rels.TargetPart(rel), layout, StringComparison.OrdinalIgnoreCase)) rels.Retarget(rel, layout);
            }

            // -------------------------------------------------------------- 图片

            /// <summary>媒体部件在本页的关系 Id：已有指向它的图片关系就复用，否则新建关系（必要时把图片字节并入包）。</summary>
            private string RelIdFor(RelsDoc rels, string mediaPart)
            {
                if (string.IsNullOrEmpty(mediaPart)) throw new FormatException("图片对象缺少媒体部件名");
                foreach (var rel in rels.All())
                    if (RelsDoc.IsType(rel, "image") && string.Equals(rels.TargetPart(rel), mediaPart, StringComparison.OrdinalIgnoreCase))
                        return rel.GetAttribute("Id");
                if (!_parts.ContainsKey(mediaPart))
                {
                    var bytes = _media == null ? null : _media(mediaPart);
                    if (bytes == null) throw new FormatException("找不到图片内容：" + mediaPart);
                    Put(mediaPart, bytes);
                }
                var ext = mediaPart.Substring(mediaPart.LastIndexOf('.') + 1);
                var type = SlidePartWriter.ImageContentType(ext);
                if (type != null) EnsureDefault(ext.ToLowerInvariant(), type);
                return rels.Add(RelBase + "image", mediaPart);
            }

            /// <summary>页里不再出现的图片关系摘掉（对应的图片被删了）；别的关系不动。</summary>
            private static void DropUnusedImageRels(RelsDoc rels, byte[] slideXml)
            {
                var text = Encoding.UTF8.GetString(slideXml);
                foreach (var rel in rels.All().ToList())
                {
                    if (!RelsDoc.IsType(rel, "image")) continue;
                    var id = rel.GetAttribute("Id");
                    if (text.IndexOf("\"" + id + "\"", StringComparison.Ordinal) < 0 && text.IndexOf("'" + id + "'", StringComparison.Ordinal) < 0)
                        rels.Remove(rel);
                }
            }

            private void CollectMediaTargets(HashSet<string> sink)
            {
                foreach (var kv in _parts)
                {
                    if (!kv.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
                    // 关系部件 /a/_rels/b.xml.rels 属于部件 /a/b.xml。
                    var marker = kv.Key.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase);
                    if (marker < 0) continue;
                    var owner = kv.Key.Substring(0, marker + 1) + kv.Key.Substring(marker + 7, kv.Key.Length - marker - 7 - 5);
                    RelsDoc rels;
                    try { rels = new RelsDoc(owner, kv.Value); }
                    catch (XmlException) { continue; }
                    foreach (var rel in rels.All())
                    {
                        var target = rels.TargetPart(rel);
                        if (target != null) sink.Add(target);
                    }
                }
            }

            /// <summary>删图后没人再引用的媒体部件不留在文件里（原文件里本来就没人引用的部件不动）。</summary>
            private void CollectGarbageMedia()
            {
                var now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectMediaTargets(now);
                foreach (var name in _parts.Keys.ToList())
                {
                    if (!name.StartsWith("/ppt/media/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (now.Contains(name)) continue;
                    if (_src.Parts.ContainsKey(name) && !_sourceMediaTargets.Contains(name)) continue;
                    _parts.Remove(name);
                }
            }

            // -------------------------------------------------------------- 备注

            private void SaveNotes(Slide slide, string slidePart, RelsDoc slideRels)
            {
                var rel = slideRels.FirstOfType("notesSlide");
                var notesPart = rel == null ? null : slideRels.TargetPart(rel);
                if (notesPart != null && _parts.TryGetValue(notesPart, out var existing))
                {
                    Put(notesPart, PatchNotesXml(existing, slide.Notes));
                    return;
                }
                if (rel != null) slideRels.Remove(rel);
                if (string.IsNullOrEmpty(slide.Notes)) return;

                var master = EnsureNotesMaster();
                notesPart = FreeName("/ppt/notesSlides/notesSlide", ".xml");
                Put(notesPart, SlidePartWriter.WriteNotes(slide.Notes));
                EnsureOverride(notesPart, NotesCt);
                var notesRels = new RelsDoc(notesPart, null);
                notesRels.Add(RelBase + "notesMaster", master);
                notesRels.Add(RelBase + "slide", slidePart);
                Put(Dom.RelsNameOf(notesPart), notesRels.ToBytes());
                slideRels.Add(RelBase + "notesSlide", notesPart);
            }

            /// <summary>改备注：只换正文占位符里的段落，备注页上的其他内容（页眉页脚、页码、缩略图位置）不动。</summary>
            private static byte[] PatchNotesXml(byte[] xml, string notes)
            {
                var doc = Dom.Load(xml);
                var tree = Dom.Child(Dom.Child(doc.DocumentElement, "cSld", P), "spTree", P);
                if (tree == null) return SlidePartWriter.WriteNotes(notes);
                XmlElement body = null;
                foreach (var sp in Dom.Children(tree, "sp", P))
                {
                    var ph = Dom.Child(Dom.Child(Dom.Child(sp, "nvSpPr", P), "nvPr", P), "ph", P);
                    if (ph != null && ph.GetAttribute("type") == "body") { body = sp; break; }
                }
                var lines = string.IsNullOrEmpty(notes) ? new[] { string.Empty } : notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                var paragraphs = new StringBuilder();
                foreach (var line in lines)
                {
                    if (line.Length == 0) paragraphs.Append("<a:p><a:endParaRPr lang=\"zh-CN\" dirty=\"0\"/></a:p>");
                    else paragraphs.Append("<a:p><a:r><a:rPr lang=\"zh-CN\" dirty=\"0\"/><a:t>").Append(DataEscaper.Text(line)).Append("</a:t></a:r></a:p>");
                }
                if (body == null)
                {
                    long max = 1;
                    foreach (XmlNode node in doc.GetElementsByTagName("cNvPr", P))
                        if (node is XmlElement el && long.TryParse(el.GetAttribute("id"), out var id) && id > max) max = id;
                    var created = Dom.Import(doc, "<p:sp><p:nvSpPr><p:cNvPr id=\"" + (max + 1) + "\" name=\"备注占位符\"/>"
                        + "<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/>"
                        + "<p:txBody><a:bodyPr/><a:lstStyle/>" + paragraphs + "</p:txBody></p:sp>")[0];
                    Dom.InsertBeforeAny(tree, created, "extLst");
                    return Dom.Save(doc);
                }
                var txBody = Dom.Child(body, "txBody", P);
                if (txBody == null)
                {
                    txBody = Dom.Import(doc, "<p:txBody><a:bodyPr/><a:lstStyle/></p:txBody>")[0];
                    Dom.InsertBeforeAny(body, txBody, "extLst");
                }
                foreach (var p in Dom.Children(txBody, "p", A)) txBody.RemoveChild(p);
                foreach (var p in Dom.Import(doc, paragraphs.ToString())) txBody.AppendChild(p);
                return Dom.Save(doc);
            }

            private string EnsureNotesMaster()
            {
                var rel = _presRels.FirstOfType("notesMaster");
                var existing = rel == null ? null : _presRels.TargetPart(rel);
                if (existing != null && _parts.ContainsKey(existing)) return existing;

                var master = FreeName("/ppt/notesMasters/notesMaster", ".xml");
                Put(master, SlidePartWriter.WriteNotesMaster());
                EnsureOverride(master, NotesMasterCt);
                var theme = FirstPart("/ppt/theme/theme");
                var masterRels = new RelsDoc(master, null);
                if (theme != null) masterRels.Add(RelBase + "theme", theme);
                Put(Dom.RelsNameOf(master), masterRels.ToBytes());
                var relId = _presRels.Add(RelBase + "notesMaster", master);

                // 登记到 presentation.xml：p:notesMasterIdLst 必须排在 p:sldMasterIdLst 之后、p:sldIdLst 之前。
                var root = _pres.DocumentElement;
                var list = Dom.Child(root, "notesMasterIdLst", P);
                if (list == null)
                {
                    list = Dom.Create(root, "p", "notesMasterIdLst", P);
                    Dom.InsertBeforeAny(root, list, "handoutMasterIdLst", "sldIdLst", "sldSz", "notesSz", "smartTags", "embeddedFontLst",
                        "custShowLst", "photoAlbum", "custDataLst", "kinsoku", "defaultTextStyle", "modifyVerifier", "extLst");
                }
                var entry = Dom.Create(root, "p", "notesMasterId", P);
                SetRelAttr(entry, "id", relId);
                list.AppendChild(entry);
                _presDirty = true;
                return master;
            }

            // -------------------------------------------------------------- 页面设置 / 主题 / 文档属性

            private void PatchSlideSize()
            {
                if (_deck.Size.Cx == _src.Size.Cx && _deck.Size.Cy == _src.Size.Cy) return;
                var root = _pres.DocumentElement;
                var size = Dom.Ensure(root, "p", "sldSz", P, "notesSz", "smartTags", "embeddedFontLst", "custShowLst",
                    "photoAlbum", "custDataLst", "kinsoku", "defaultTextStyle", "modifyVerifier", "extLst");
                size.SetAttribute("cx", _deck.Size.Cx.ToString(CultureInfo.InvariantCulture));
                size.SetAttribute("cy", _deck.Size.Cy.ToString(CultureInfo.InvariantCulture));
                size.RemoveAttribute("type");
                _presDirty = true;
            }

            private void PatchTheme()
            {
                var now = _deck.Theme;
                var was = _src.Theme;
                if (now == null || was == null) return;

                const string themePart = "/ppt/theme/theme1.xml";
                var colorChanged = now.Accent1 != was.Accent1 || now.Accent2 != was.Accent2 || now.Accent3 != was.Accent3
                    || now.Dk2 != was.Dk2 || now.Lt2 != was.Lt2 || now.Hlink != was.Hlink;
                var fontChanged = now.MajorFont != was.MajorFont || now.MinorFont != was.MinorFont;
                if ((colorChanged || fontChanged) && _parts.TryGetValue(themePart, out var themeBytes))
                {
                    var doc = Dom.Load(themeBytes);
                    if (now.Accent1 != was.Accent1) SetSchemeColor(doc, "accent1", now.Accent1);
                    if (now.Accent2 != was.Accent2) SetSchemeColor(doc, "accent2", now.Accent2);
                    if (now.Accent3 != was.Accent3) SetSchemeColor(doc, "accent3", now.Accent3);
                    if (now.Dk2 != was.Dk2) SetSchemeColor(doc, "dk2", now.Dk2);
                    if (now.Lt2 != was.Lt2) SetSchemeColor(doc, "lt2", now.Lt2);
                    if (now.Hlink != was.Hlink) SetSchemeColor(doc, "hlink", now.Hlink);
                    if (now.MajorFont != was.MajorFont) SetSchemeFont(doc, "majorFont", now.MajorFont);
                    if (now.MinorFont != was.MinorFont) SetSchemeFont(doc, "minorFont", now.MinorFont);
                    Put(themePart, Dom.Save(doc));
                }

                const string masterPart = "/ppt/slideMasters/slideMaster1.xml";
                var masterChanged = now.MasterTitleSizePt != was.MasterTitleSizePt || now.MasterBodySizePt != was.MasterBodySizePt
                    || now.DarkBackground != was.DarkBackground;
                if (masterChanged && _parts.TryGetValue(masterPart, out var masterBytes))
                {
                    var doc = Dom.Load(masterBytes);
                    var styles = Dom.Child(doc.DocumentElement, "txStyles", P);
                    if (now.MasterTitleSizePt != was.MasterTitleSizePt)
                        SetLevelSize(Dom.Child(styles, "titleStyle", P), 1, now.MasterTitleSizePt);
                    if (now.MasterBodySizePt != was.MasterBodySizePt)
                        for (var level = 1; level <= 5; level++)
                            SetLevelSize(Dom.Child(styles, "bodyStyle", P), level, now.BodyLevelPoints(level));
                    if (now.DarkBackground != was.DarkBackground)
                    {
                        var map = Dom.Child(doc.DocumentElement, "clrMap", P);
                        if (map != null)
                        {
                            map.SetAttribute("bg1", now.DarkBackground ? "dk1" : "lt1");
                            map.SetAttribute("tx1", now.DarkBackground ? "lt1" : "dk1");
                            map.SetAttribute("bg2", now.DarkBackground ? "dk2" : "lt2");
                            map.SetAttribute("tx2", now.DarkBackground ? "lt2" : "dk2");
                        }
                    }
                    Put(masterPart, Dom.Save(doc));
                }
            }

            private static void SetSchemeColor(XmlDocument theme, string slot, string rgb)
            {
                if (string.IsNullOrEmpty(rgb)) return;
                foreach (XmlNode node in theme.GetElementsByTagName(slot, A))
                {
                    if (!(node is XmlElement el) || !(el.ParentNode is XmlElement parent) || parent.LocalName != "clrScheme") continue;
                    foreach (var child in Dom.Elements(el)) el.RemoveChild(child);
                    var clr = Dom.Create(el, "a", "srgbClr", A);
                    clr.SetAttribute("val", rgb.ToUpperInvariant());
                    el.AppendChild(clr);
                    return;
                }
            }

            private static void SetSchemeFont(XmlDocument theme, string kind, string typeface)
            {
                if (string.IsNullOrEmpty(typeface)) return;
                foreach (XmlNode node in theme.GetElementsByTagName(kind, A))
                {
                    if (!(node is XmlElement el)) continue;
                    foreach (var script in new[] { "latin", "ea" })
                    {
                        var face = Dom.Child(el, script, A);
                        if (face != null) face.SetAttribute("typeface", typeface);
                    }
                    return;
                }
            }

            private static void SetLevelSize(XmlElement style, int level, double points)
            {
                if (style == null) return;
                var pPr = Dom.Child(style, "lvl" + level + "pPr", A);
                if (pPr == null) return;
                var def = Dom.Child(pPr, "defRPr", A);
                if (def == null)
                {
                    def = Dom.Create(pPr, "a", "defRPr", A);
                    Dom.InsertBeforeAny(pPr, def, "extLst");
                }
                def.SetAttribute("sz", ((int)Math.Round(points * 100)).ToString(CultureInfo.InvariantCulture));
            }

            private void PatchDocProps()
            {
                const string corePart = "/docProps/core.xml";
                if (_parts.TryGetValue(corePart, out var coreBytes))
                {
                    try
                    {
                        var doc = Dom.Load(coreBytes);
                        var root = doc.DocumentElement;
                        const string dcterms = "http://purl.org/dc/terms/";
                        const string dc = "http://purl.org/dc/elements/1.1/";
                        var modified = Dom.Child(root, "modified", dcterms);
                        if (modified == null)
                        {
                            modified = doc.CreateElement("dcterms", "modified", dcterms);
                            var type = doc.CreateAttribute("xsi", "type", "http://www.w3.org/2001/XMLSchema-instance");
                            type.Value = "dcterms:W3CDTF";
                            modified.SetAttributeNode(type);
                            root.AppendChild(modified);
                        }
                        modified.InnerText = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                        if (!string.Equals(_deck.Title ?? string.Empty, _src.Title ?? string.Empty, StringComparison.Ordinal))
                        {
                            var title = Dom.Child(root, "title", dc);
                            if (title == null)
                            {
                                title = doc.CreateElement("dc", "title", dc);
                                root.AppendChild(title);
                            }
                            title.InnerText = SlidePartWriter.Clean(_deck.Title);
                        }
                        Put(corePart, Dom.Save(doc));
                    }
                    catch (XmlException) { /* 文档属性损坏不妨碍保存正文 */ }
                }

                const string appPart = "/docProps/app.xml";
                if (_deck.Slides.Count != _src.Slides.Count && _parts.TryGetValue(appPart, out var appBytes))
                {
                    try
                    {
                        var doc = Dom.Load(appBytes);
                        var slides = Dom.Child(doc.DocumentElement, "Slides", doc.DocumentElement.NamespaceURI);
                        if (slides != null)
                        {
                            slides.InnerText = _deck.Slides.Count.ToString(CultureInfo.InvariantCulture);
                            Put(appPart, Dom.Save(doc));
                        }
                    }
                    catch (XmlException) { }
                }
            }
        }
    }
}
