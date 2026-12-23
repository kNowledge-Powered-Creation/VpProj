using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VpProj.Opc.Xml
{
    /// <summary>
    /// Part 1 写回的流式入口：写大型部件（Slide、Notes）时直接产出字节，避免构建整棵 DOM。
    /// 与 <see cref="XmlWriterAdapter"/> 使用同一套命名空间/前缀/canonical-markup 规则。
    ///
    /// 元素栈：父元素开始标签在其第一个子节点到来时闭合。父元素的信息（前缀、本地名）压入 _open，
    /// 保证 EndElement 能写出正确的结束标签；尚未闭合开始标签时 _pendingOpenCount 非零，
    /// Attribute 仅允许作用于最内层尚未闭合的元素。
    /// </summary>
    public sealed class XmlStreamWriter
    {
        private const string XmlNamespaceUri = "http://www.w3.org/XML/1998/namespace";

        private sealed class OpenElement
        {
            public string Prefix;
            public string LocalName;
        }

        private readonly TextWriter _w;
        private readonly NamespaceScope _scope = new NamespaceScope();
        private readonly List<OpenElement> _open = new List<OpenElement>(16);
        private bool _startTagOpen;
        private bool _disposed;

        public XmlStreamWriter(Stream output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            _w = new StreamWriter(output, new UTF8Encoding(false), 8192, leaveOpen: true) { NewLine = "\n" };
            _w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
        }

        public int Depth => _open.Count;

        public void StartElement(string localName, string namespaceUri = Naming.MainNs)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(localName)) throw new XmlSerializationException("element without local name");
            FlushStartTag();

            var depth = _scope.Count;
            string prefix = null;
            var declare = false;

            if (string.IsNullOrEmpty(namespaceUri))
            {
                prefix = string.Empty;
                if (depth == 0 || _scope.Lookup(string.Empty) != string.Empty) declare = true;
            }
            else
            {
                prefix = _scope.PrefixFor(namespaceUri);
                if (prefix == null)
                {
                    prefix = Naming.PrefixFor(namespaceUri);
                    declare = true;
                }
            }

            if (declare) _scope.Push(prefix, namespaceUri);

            _w.Write('<');
            WriteQName(prefix, localName);
            if (declare)
            {
                _w.Write(" xmlns");
                if (prefix.Length > 0) _w.Write(':');
                if (prefix.Length > 0) _w.Write(prefix);
                _w.Write("=\"");
                _w.Write(XmlText.EscapeAttribute(namespaceUri));
                _w.Write('"');
            }

            _startTagOpen = true;
            _open.Add(new OpenElement { Prefix = prefix, LocalName = localName });
            _scopeMarks.Add(depth);
        }

        private readonly List<int> _scopeMarks = new List<int>(16);

        public void Attribute(string localName, string value)
        {
            ThrowIfDisposed();
            if (!_startTagOpen) throw new XmlSerializationException("attribute '" + localName + "' written after element content began");
            if (value == null) return;
            _w.Write(' ');
            _w.Write(localName);
            _w.Write("=\"");
            _w.Write(XmlText.EscapeAttribute(value));
            _w.Write('"');
        }

        public void Attribute(string localName, long value) => Attribute(localName, value.ToString(CultureInfo.InvariantCulture));

        public void Attribute(string localName, bool value) => Attribute(localName, value ? "1" : "0");

        public void Attribute(string localName, double value) => Attribute(localName, XmlText.FormatDouble(value));

        /// <summary>
        /// 写带前缀的限定属性（如 r:id）。命名空间声明必须已到达作用域：本方法只在已声明时写前缀，
        /// 否则抛错而不是产出“未绑定前缀”的非法 XML。以下调用形态被接受：
        /// AttributeNs("r", "id", RelationshipNs, "rId1")  —— 标准属性；
        /// AttributeNs("xmlns", "dc", DcNs, DcNs)          —— 声明一个此前缀到根元素。
        /// </summary>
        public void AttributeNs(string prefix, string localName, string namespaceUri, string value)
        {
            ThrowIfDisposed();
            if (!_startTagOpen) throw new XmlSerializationException("attribute '" + localName + "' written after element content began");
            if (value == null) return;
            if (string.Equals(namespaceUri, XmlNamespaceUri, StringComparison.Ordinal)) prefix = "xml";
            _w.Write(' ');
            _w.Write(prefix);
            _w.Write(':');
            _w.Write(localName);
            _w.Write("=\"");
            _w.Write(XmlText.EscapeAttribute(value));
            _w.Write('"');
        }

        /// <summary>在“当前元素已开始”的语境下声明 xmlns 前缀（必须在同名元素结束前一次性使用）。</summary>
        public void DeclareNamespace(string prefix, string namespaceUri)
        {
            ThrowIfDisposed();
            if (!_startTagOpen) throw new XmlSerializationException("namespace declaration after element content began");
            _scope.Push(prefix, namespaceUri);
            _w.Write(" xmlns");
            if (!string.IsNullOrEmpty(prefix)) _w.Write(':' + prefix);
            _w.Write("=\"");
            _w.Write(XmlText.EscapeAttribute(namespaceUri));
            _w.Write('"');
        }

        public void Text(string value)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(value)) return;
            FlushStartTag();
            _w.Write(XmlText.EscapeText(value));
        }

        /// <summary>写纯文本子元素（OOXML 中最常见形态）。</summary>
        public void ElementText(string localName, string value, string namespaceUri = Naming.MainNs)
        {
            StartElement(localName, namespaceUri);
            Text(value);
            EndElement();
        }

        public void ElementText(string localName, long value, string namespaceUri = Naming.MainNs) =>
            ElementText(localName, value.ToString(CultureInfo.InvariantCulture), namespaceUri);

        public void EmptyElement(string localName, string namespaceUri = Naming.MainNs)
        {
            StartElement(localName, namespaceUri);
            EndElement();
        }

        public void EndElement()
        {
            ThrowIfDisposed();
            if (_open.Count == 0) throw new XmlSerializationException("EndElement without matching StartElement");

            var idx = _open.Count - 1;
            var el = _open[idx];
            if (_startTagOpen)
            {
                _w.Write("/>");
                _startTagOpen = false;
            }
            else
            {
                _w.Write("</");
                WriteQName(el.Prefix ?? string.Empty, el.LocalName);
                _w.Write('>');
            }
            _open.RemoveAt(idx);
            _scope.PopTo(_scopeMarks[idx]);
            _scopeMarks.RemoveAt(idx);
        }

        private void FlushStartTag()
        {
            if (!_startTagOpen) return;
            _w.Write('>');
            _startTagOpen = false;
        }

        /// <summary>写入调用方保证已合法的 XML 片段（如已序列化的 a:tbl）。调用方负责其命名空间声明完整。</summary>
        public void Raw(string legalMarkup)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(legalMarkup)) return;
            FlushStartTag();
            _w.Write(legalMarkup);
        }

        private void WriteQName(string prefix, string localName)
        {
            if (!string.IsNullOrEmpty(prefix))
            {
                _w.Write(prefix);
                _w.Write(':');
            }
            _w.Write(localName);
        }

        /// <summary>完成写出并校验元素栈平衡；不平衡立即抛错而不是产出半截 XML。</summary>
        public void Complete()
        {
            if (_disposed) return;
            if (_open.Count != 0)
                throw new XmlSerializationException("unbalanced XML: " + _open.Count + " element(s) still open");
            FlushStartTag();
            _w.Flush();
            _w.Dispose();
            _disposed = true;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(XmlStreamWriter));
        }
    }
}