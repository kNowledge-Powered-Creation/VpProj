using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VpProj.Opc.Xml
{
    /// <summary>
    /// ECMA-376 Part 1 写回端：把内存 XML 模型序列化为合法 XML 部件字节流。
    /// 关键规范点：
    /// ① 根元素必须声明所用命名空间前缀（§ of Part 1 schemas：所有 OOXML 元素在特定 ns 下）；
    /// ② 只对“首次使用”的前缀声明 xmlns，避免冗余声明（OOXML 校验器对重复声明宽容但会增大体积）；
    /// ③ 属性中的空白/换行以字符引用写出，保证解析端属性值规范化后与内存模型等价；
    /// ④ 输出 UTF-8 无 BOM，行尾统一 \n；不做缩进（OOXML 产物的空白本身是内容）。
    /// </summary>
    public static class XmlWriterAdapter
    {
        private const string XmlNs = "http://www.w3.org/XML/1998/namespace";

        /// <summary>把文档写为 UTF-8 字节数组（含 XML 声明）。</summary>
        public static byte[] Serialize(XmlDocumentNode document)
        {
            using (var ms = new MemoryStream(1024))
            {
                Write(document, ms);
                return ms.ToArray();
            }
        }

        public static void Write(XmlDocumentNode document, Stream output)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (output == null) throw new ArgumentNullException(nameof(output));

            using (var w = new StreamWriter(output, new UTF8Encoding(false), 4096, leaveOpen: true))
            {
                w.NewLine = "\n";
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
                var scope = new NamespaceScope();
                WriteElement(document.Root, w, scope, isRoot: true);
                w.Flush();
            }
        }

        private static void WriteElement(XmlElementNode element, TextWriter w, NamespaceScope scope, bool isRoot)
        {
            if (string.IsNullOrEmpty(element.LocalName))
                throw new XmlSerializationException("element without local name");

            var depth = scope.Count;
            var isDefaultNs = string.IsNullOrEmpty(element.NamespaceUri);
            var prefix = isDefaultNs ? string.Empty : scope.PrefixFor(element.NamespaceUri);
            var declarePrefix = prefix;

            if (prefix == null)
            {
                prefix = MakePrefixFor(element.NamespaceUri);
                scope.Push(prefix, element.NamespaceUri);
                declarePrefix = prefix;
            }
            else if (!scope.IsBoundLocally(prefix) && (isRoot || !string.Equals(prefix, string.Empty, StringComparison.Ordinal)))
            {
                // 根元素无论如何都声明；非根元素若前缀在祖先已声明则不重复。
                if (isRoot)
                {
                    scope.Push(prefix, element.NamespaceUri);
                    declarePrefix = prefix;
                }
                else
                {
                    declarePrefix = null;
                }
            }
            else
            {
                declarePrefix = null;
            }

            if (isRoot && isDefaultNs && string.IsNullOrEmpty(prefix)) declarePrefix = string.Empty;

            w.Write('<');
            WriteQualifiedName(w, prefix, element.LocalName);

            // 先写命名空间声明（XML 规范建议，且便于阅读）。
            if (declarePrefix != null)
            {
                w.Write(" xmlns");
                if (!string.IsNullOrEmpty(declarePrefix)) w.Write(':'); 
                if (!string.IsNullOrEmpty(declarePrefix)) w.Write(declarePrefix);
                w.Write("=\"");
                w.Write(XmlText.EscapeAttribute(element.NamespaceUri));
                w.Write('"');
            }

            for (var i = 0; i < element.Attributes.Count; i++)
            {
                var attr = element.Attributes[i];
                w.Write(' ');
                var attrPrefix = string.Empty;
                if (string.Equals(attr.NamespaceUri, XmlNs, StringComparison.Ordinal))
                {
                    attrPrefix = "xml";
                }
                else if (!string.IsNullOrEmpty(attr.NamespaceUri))
                {
                    attrPrefix = scope.PrefixFor(attr.NamespaceUri);
                    if (attrPrefix == null)
                        throw new XmlSerializationException(
                            "attribute namespace not declared in scope: " + attr.NamespaceUri + " on " + element);
                }
                WriteQualifiedName(w, attrPrefix, attr.LocalName);
                w.Write("=\"");
                w.Write(XmlText.EscapeAttribute(attr.Value));
                w.Write('"');
            }

            if (element.IsEmptyContent)
            {
                w.Write("/>");
                scope.PopTo(depth);
                return;
            }

            w.Write('>');
            if (element.HasText)
                w.Write(XmlText.EscapeText(element.Text));

            for (var i = 0; i < element.Children.Count; i++)
                WriteElement(element.Children[i], w, scope, isRoot: false);

            w.Write("</");
            WriteQualifiedName(w, prefix, element.LocalName);
            w.Write('>');
            scope.PopTo(depth);
        }

        private static void WriteQualifiedName(TextWriter w, string prefix, string localName)
        {
            if (!string.IsNullOrEmpty(prefix))
            {
                w.Write(prefix);
                w.Write(':');
            }
            w.Write(localName);
        }

        /// <summary>OOXML 前缀映射：主命名空间常用前缀集合固定，其余按需生成 ns1、ns2…。</summary>
        private static string MakePrefixFor(string namespaceUri)
        {
            if (Naming.Prefixes.TryGetValue(namespaceUri, out var known)) return known;
            return "ns" + (++_generatedPrefixCounter).ToString(CultureInfo.InvariantCulture);
        }

        [ThreadStatic] private static int _generatedPrefixCounter;
    }

    public sealed class XmlSerializationException : Exception
    {
        public XmlSerializationException(string message) : base(message) { }
    }
}