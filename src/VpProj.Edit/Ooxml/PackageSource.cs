using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using VpProj.Edit.Model;

namespace VpProj.Edit.Ooxml
{
    /// <summary>
    /// 打开的原文件：全部部件的原始字节（含本软件不解析的部件）、部件在包内的原始次序，
    /// 以及读入那一刻的模型快照。保存时拿当前模型与快照比对，只改确实被编辑过的地方。
    /// 内容在打开后不再变化，可在撤销快照之间共享同一个实例。
    /// </summary>
    internal sealed class PackageSource
    {
        public const string ContentTypesName = "/[Content_Types].xml";

        /// <summary>部件名（以 / 开头）→ 原始字节。</summary>
        public Dictionary<string, byte[]> Parts { get; } = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>部件在原包里的次序：写回时沿用。</summary>
        public List<string> Order { get; } = new List<string>();

        /// <summary>页部件名 → 读入时的页模型（未经任何编辑）。</summary>
        public Dictionary<string, Slide> Slides { get; } = new Dictionary<string, Slide>(StringComparer.OrdinalIgnoreCase);

        /// <summary>版式部件名 → 该版式的衬底（已与它的母版合成）。只用于显示。</summary>
        public Dictionary<string, SlideBackdrop> LayoutBackdrops { get; } = new Dictionary<string, SlideBackdrop>(StringComparer.OrdinalIgnoreCase);

        /// <summary>版式部件名 → 版式类型名（p:sldLayout@type）。</summary>
        public Dictionary<string, string> LayoutTypes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 某种版式在原文件里对应的版式部件：类型相符的里面部件名最短、同长取字典序最小的一个；没有时返回 null。
        /// 保存时新页 / 换版式的页也按这条规则挂到版式上，所以画布上看到的衬底与保存后的文件一致。
        /// </summary>
        public string LayoutPartOfType(string typeName)
        {
            string best = null;
            foreach (var kv in LayoutTypes)
            {
                if (!string.Equals(kv.Value, typeName, StringComparison.Ordinal)) continue;
                if (best == null || kv.Key.Length < best.Length || kv.Key.Length == best.Length && string.CompareOrdinal(kv.Key, best) < 0) best = kv.Key;
            }
            return best;
        }

        /// <summary>部件名最短（同长取字典序最小）的版式部件：原文件里没有相符类型时，新页挂到它上面。</summary>
        public string FirstLayoutPart()
        {
            string best = null;
            foreach (var name in LayoutTypes.Keys)
                if (best == null || name.Length < best.Length || name.Length == best.Length && string.CompareOrdinal(name, best) < 0) best = name;
            return best;
        }

        /// <summary>版式衬底与页自己的背景合成：页的背景盖过版式的；页声明不显示母版图形时去掉装饰。</summary>
        public SlideBackdrop Compose(string layoutPart, SlideBackdrop own, bool hideMasterShapes)
        {
            SlideBackdrop layout = null;
            if (layoutPart != null) LayoutBackdrops.TryGetValue(layoutPart, out layout);
            if (own == null && !hideMasterShapes) return layout;
            if (own == null && layout == null) return null;
            var result = new SlideBackdrop();
            if (own != null) { result.Color = own.Color; result.MediaPartName = own.MediaPartName; }
            else { result.Color = layout.Color; result.MediaPartName = layout.MediaPartName; }
            if (!hideMasterShapes && layout != null) result.Visuals = layout.Visuals;
            return result;
        }

        public Theme Theme { get; set; }
        public SlideSize Size { get; set; }
        public string Title { get; set; }

        public static string KeyOf(string partName, int index) => partName + "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>来源标识 → 形状序号；不属于给定页部件时返回 -1。</summary>
        public static int IndexOf(string key, string partName)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(partName)) return -1;
            if (key.Length <= partName.Length + 1 || key[partName.Length] != '#') return -1;
            if (!key.StartsWith(partName, StringComparison.OrdinalIgnoreCase)) return -1;
            return int.TryParse(key.Substring(partName.Length + 1), out var index) && index >= 0 ? index : -1;
        }
    }

    /// <summary>补丁与保存共用的 XML 小工具：保留空白地读入、按原样写出、在 schema 规定的位置插入子元素。</summary>
    internal static class Dom
    {
        public const string A = SlidePartWriter.DrawingNs;
        public const string P = SlidePartWriter.MainNs;
        public const string R = SlidePartWriter.RelNs;
        public const string PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static XmlDocument Load(byte[] xml)
        {
            var doc = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var ms = new MemoryStream(xml))
            using (var reader = XmlReader.Create(ms, settings)) doc.Load(reader);
            return doc;
        }

        public static byte[] Save(XmlDocument doc)
        {
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.None };
            using (var ms = new MemoryStream())
            {
                using (var writer = XmlWriter.Create(ms, settings)) doc.Save(writer);
                return ms.ToArray();
            }
        }

        public static XmlElement Child(XmlNode parent, string local, string ns)
        {
            if (parent == null) return null;
            foreach (XmlNode node in parent.ChildNodes)
                if (node is XmlElement el && el.LocalName == local && el.NamespaceURI == ns) return el;
            return null;
        }

        public static List<XmlElement> Children(XmlNode parent, string local, string ns)
        {
            var list = new List<XmlElement>();
            if (parent == null) return list;
            foreach (XmlNode node in parent.ChildNodes)
                if (node is XmlElement el && el.LocalName == local && el.NamespaceURI == ns) list.Add(el);
            return list;
        }

        public static List<XmlElement> Elements(XmlNode parent)
        {
            var list = new List<XmlElement>();
            if (parent == null) return list;
            foreach (XmlNode node in parent.ChildNodes)
                if (node is XmlElement el) list.Add(el);
            return list;
        }

        /// <summary>新建元素，前缀沿用文档里该命名空间已绑定的前缀（没有时用给定的默认前缀）。</summary>
        public static XmlElement Create(XmlNode context, string defaultPrefix, string local, string ns)
        {
            var doc = context as XmlDocument ?? context.OwnerDocument;
            var prefix = context is XmlDocument ? null : context.GetPrefixOfNamespace(ns);
            if (string.IsNullOrEmpty(prefix))
            {
                // 默认命名空间就是它时不必加前缀。
                prefix = context is XmlDocument || context.GetNamespaceOfPrefix(string.Empty) != ns ? defaultPrefix : string.Empty;
            }
            return doc.CreateElement(prefix, local, ns);
        }

        /// <summary>
        /// 取子元素，没有就新建并放到 schema 次序规定的位置：排在 <paramref name="before"/> 列出的任何兄弟之前
        /// （这些是 schema 里排在它后面的元素）；一个都没有时放到末尾。
        /// </summary>
        public static XmlElement Ensure(XmlElement parent, string defaultPrefix, string local, string ns, params string[] before)
        {
            var found = Child(parent, local, ns);
            if (found != null) return found;
            var created = Create(parent, defaultPrefix, local, ns);
            InsertBeforeAny(parent, created, before);
            return created;
        }

        public static void InsertBeforeAny(XmlElement parent, XmlNode node, params string[] before)
        {
            if (before != null && before.Length > 0)
            {
                foreach (XmlNode sibling in parent.ChildNodes)
                {
                    if (!(sibling is XmlElement el)) continue;
                    if (Array.IndexOf(before, el.LocalName) >= 0)
                    {
                        parent.InsertBefore(node, el);
                        return;
                    }
                }
            }
            parent.AppendChild(node);
        }

        public static void InsertFirst(XmlElement parent, XmlNode node)
        {
            if (parent.FirstChild == null) parent.AppendChild(node);
            else parent.InsertBefore(node, parent.FirstChild);
        }

        public static void RemoveChildren(XmlElement parent, params string[] locals)
        {
            foreach (var el in Elements(parent))
                if (Array.IndexOf(locals, el.LocalName) >= 0) parent.RemoveChild(el);
        }

        /// <summary>把一段用 p/a/r 前缀写成的 XML 片段解析后导入目标文档（片段可含多个并列元素）。</summary>
        public static List<XmlElement> Import(XmlDocument target, string fragment)
        {
            var temp = new XmlDocument { XmlResolver = null };
            temp.LoadXml("<w xmlns:p=\"" + P + "\" xmlns:a=\"" + A + "\" xmlns:r=\"" + R + "\">" + fragment + "</w>");
            var list = new List<XmlElement>();
            foreach (XmlNode node in temp.DocumentElement.ChildNodes)
                if (node is XmlElement) list.Add((XmlElement)target.ImportNode(node, true));
            return list;
        }

        public static void SetAttr(XmlElement el, string name, string value)
        {
            if (value == null) el.RemoveAttribute(name);
            else el.SetAttribute(name, value);
        }

        /// <summary>部件的关系部件名：/ppt/slides/slide1.xml → /ppt/slides/_rels/slide1.xml.rels。</summary>
        public static string RelsNameOf(string partName)
        {
            var slash = partName.LastIndexOf('/');
            return partName.Substring(0, slash + 1) + "_rels/" + partName.Substring(slash + 1) + ".rels";
        }

        /// <summary>把相对某部件的关系目标解析成包内部件名（处理 ../ 与 ./）。</summary>
        public static string Resolve(string basePart, string target)
        {
            if (string.IsNullOrEmpty(target)) return target;
            if (target.StartsWith("/", StringComparison.Ordinal)) return target;
            var segments = new List<string>(basePart.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries));
            if (segments.Count > 0) segments.RemoveAt(segments.Count - 1);
            foreach (var seg in target.Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                {
                    if (segments.Count > 0) segments.RemoveAt(segments.Count - 1);
                    continue;
                }
                segments.Add(seg);
            }
            return "/" + string.Join("/", segments);
        }

        /// <summary>从一个部件指向另一个部件的相对目标：/ppt/slides/slide1.xml → /ppt/media/a.png 得 ../media/a.png。</summary>
        public static string Relative(string basePart, string targetPart)
        {
            var from = new List<string>(basePart.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries));
            var to = new List<string>(targetPart.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries));
            if (from.Count > 0) from.RemoveAt(from.Count - 1);
            var common = 0;
            while (common < from.Count && common < to.Count - 1
                && string.Equals(from[common], to[common], StringComparison.OrdinalIgnoreCase)) common++;
            var sb = new StringBuilder();
            for (var i = common; i < from.Count; i++) sb.Append("../");
            for (var i = common; i < to.Count; i++)
            {
                if (i > common) sb.Append('/');
                sb.Append(to[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>一个关系部件：在原有关系上增删，新 Id 取“已有最大序号 + 1”，不重建、不重排。</summary>
    internal sealed class RelsDoc
    {
        private readonly XmlDocument _doc;
        public string BasePart { get; }
        public bool Dirty { get; private set; }

        public RelsDoc(string basePart, byte[] bytes)
        {
            BasePart = basePart;
            if (bytes != null) _doc = Dom.Load(bytes);
            else
            {
                _doc = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
                _doc.LoadXml("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"" + Dom.PkgRel + "\"/>");
                Dirty = true;
            }
        }

        public IEnumerable<XmlElement> All()
        {
            foreach (var el in Dom.Elements(_doc.DocumentElement))
                if (el.LocalName == "Relationship") yield return el;
        }

        public static bool IsType(XmlElement rel, string suffix) =>
            rel.GetAttribute("Type").EndsWith("/" + suffix, StringComparison.Ordinal);

        public static bool IsExternal(XmlElement rel) =>
            string.Equals(rel.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

        public string TargetPart(XmlElement rel) => IsExternal(rel) ? null : Dom.Resolve(BasePart, rel.GetAttribute("Target"));

        public XmlElement FirstOfType(string suffix)
        {
            foreach (var rel in All()) if (IsType(rel, suffix)) return rel;
            return null;
        }

        public XmlElement ById(string id)
        {
            foreach (var rel in All()) if (rel.GetAttribute("Id") == id) return rel;
            return null;
        }

        public string Add(string type, string targetPart)
        {
            var max = 0;
            foreach (var rel in All())
            {
                var id = rel.GetAttribute("Id");
                if (id.StartsWith("rId", StringComparison.Ordinal) && int.TryParse(id.Substring(3), out var n) && n > max) max = n;
            }
            var newId = "rId" + (max + 1);
            while (ById(newId) != null) newId = "rId" + (++max + 1);
            var el = _doc.CreateElement("Relationship", Dom.PkgRel);
            el.SetAttribute("Id", newId);
            el.SetAttribute("Type", type);
            el.SetAttribute("Target", Dom.Relative(BasePart, targetPart));
            _doc.DocumentElement.AppendChild(el);
            Dirty = true;
            return newId;
        }

        public void Remove(XmlElement rel)
        {
            rel.ParentNode.RemoveChild(rel);
            Dirty = true;
        }

        public void Retarget(XmlElement rel, string targetPart)
        {
            rel.SetAttribute("Target", Dom.Relative(BasePart, targetPart));
            Dirty = true;
        }

        public byte[] ToBytes() => Dom.Save(_doc);
    }
}
