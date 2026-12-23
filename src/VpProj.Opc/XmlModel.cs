using System;
using System.Collections;
using System.Collections.Generic;

namespace VpProj.Opc.Xml
{
    /// <summary>命名空间作用域：前缀绑定栈。OOXML 前缀通常 0–6 个，用 List 做后进先出扫描。</summary>
    internal sealed class NamespaceScope
    {
        private readonly List<KeyValuePair<string, string>> _bindings = new List<KeyValuePair<string, string>>(8);

        public int Count => _bindings.Count;

        public void Push(string prefix, string ns) => _bindings.Add(new KeyValuePair<string, string>(prefix, ns));

        public void PopTo(int count) => _bindings.RemoveRange(count, _bindings.Count - count);

        public string Lookup(string prefix)
        {
            for (var i = _bindings.Count - 1; i >= 0; i--)
                if (string.Equals(_bindings[i].Key, prefix, StringComparison.Ordinal))
                    return _bindings[i].Value;
            return null;
        }

        public bool IsBoundLocally(string prefix)
        {
            for (var i = _bindings.Count - 1; i >= 0; i--)
                if (string.Equals(_bindings[i].Key, prefix, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>为文本值所属命名空间前缀；OOXML 文档元素多数为无前缀，直接复用。</summary>
        public string PrefixFor(string ns)
        {
            for (var i = _bindings.Count - 1; i >= 0; i--)
                if (string.Equals(_bindings[i].Value, ns, StringComparison.Ordinal))
                    return _bindings[i].Key;
            return null;
        }
    }

    /// <summary>
    /// 内存 XML 模型（名字空间感知）。Part 1 schema 的反序序列化以本模型为输入；
    /// 只保留 OOXML 实际需要的节点类型：元素、属性、文本、CDATA 等价物（转为文本并转义）。
    /// </summary>
    public sealed class XmlElementNode
    {
        private readonly List<XmlElementNode> _children = new List<XmlElementNode>(0);
        private readonly List<XmlAttributeNode> _attributes = new List<XmlAttributeNode>(0);

        public XmlElementNode(string localName, string namespaceUri)
        {
            LocalName = localName ?? throw new ArgumentNullException(nameof(localName));
            NamespaceUri = namespaceUri ?? string.Empty;
        }

        public string LocalName { get; }
        public string NamespaceUri { get; }

        /// <summary>文本内容（混合内容模型不适用于 OOXML，元素要么有子元素要么有文本）。</summary>
        public string Text { get; set; }

        public bool HasText => !string.IsNullOrEmpty(Text);

        public IReadOnlyList<XmlElementNode> Children => _children;

        public IReadOnlyList<XmlAttributeNode> Attributes => _attributes;

        public bool HasChildren => _children.Count > 0;

        public int ChildCount => _children.Count;

        public XmlElementNode Add(XmlElementNode child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            _children.Add(child);
            return child;
        }

        public XmlElementNode AddElement(string localName, string namespaceUri) =>
            Add(new XmlElementNode(localName, namespaceUri));

        public XmlAttributeNode SetAttribute(string localName, string namespaceUri, string value)
        {
            for (var i = 0; i < _attributes.Count; i++)
            {
                var a = _attributes[i];
                if (string.Equals(a.LocalName, localName, StringComparison.Ordinal) &&
                    string.Equals(a.NamespaceUri, namespaceUri, StringComparison.Ordinal))
                {
                    a.Value = value;
                    return a;
                }
            }
            var attr = new XmlAttributeNode(localName, namespaceUri, value);
            _attributes.Add(attr);
            return attr;
        }

        public string GetAttribute(string localName, string namespaceUri = "")
        {
            for (var i = 0; i < _attributes.Count; i++)
            {
                var a = _attributes[i];
                if (string.Equals(a.LocalName, localName, StringComparison.Ordinal) &&
                    string.Equals(a.NamespaceUri, namespaceUri, StringComparison.Ordinal))
                    return a.Value;
            }
            return null;
        }

        public IEnumerable<XmlElementNode> Elements(string localName, string namespaceUri = null)
        {
            foreach (var c in _children)
            {
                if (!string.Equals(c.LocalName, localName, StringComparison.Ordinal)) continue;
                if (namespaceUri != null && !string.Equals(c.NamespaceUri, namespaceUri, StringComparison.Ordinal)) continue;
                yield return c;
            }
        }

        public XmlElementNode FirstElement(string localName, string namespaceUri = null)
        {
            foreach (var c in _children)
            {
                if (!string.Equals(c.LocalName, localName, StringComparison.Ordinal)) continue;
                if (namespaceUri != null && !string.Equals(c.NamespaceUri, namespaceUri, StringComparison.Ordinal)) continue;
                return c;
            }
            return null;
        }

        public bool IsEmptyContent => !HasText && _children.Count == 0;

        public override string ToString() =>
            string.IsNullOrEmpty(NamespaceUri) ? LocalName : "{" + NamespaceUri + "}" + LocalName;
    }

    public sealed class XmlAttributeNode
    {
        public XmlAttributeNode(string localName, string namespaceUri, string value)
        {
            LocalName = localName;
            NamespaceUri = namespaceUri ?? string.Empty;
            Value = value;
        }

        public string LocalName { get; }
        public string NamespaceUri { get; }
        public string Value { get; set; }

        public override string ToString() => LocalName + "=" + Value;
    }

    public sealed class XmlDocumentNode
    {
        public XmlDocumentNode(XmlElementNode root)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
        }

        public XmlElementNode Root { get; }

        /// <summary>XML 声明中的独立版本标记；OOXML 固定 standalone="yes"。</summary>
        public bool Standalone => true;
    }
}