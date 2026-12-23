using System;
using System.Collections.Generic;
using System.Linq;
using VpProj.Edit.Model;

namespace VpProj.Edit.Session
{
    /// <summary>撤销栈：容量 100；位置移动类连续编辑合并为一步。</summary>
    internal sealed class UndoStack
    {
        public const int Capacity = 100;

        private readonly List<EditUndoStep> _undo = new List<EditUndoStep>(Capacity);
        private readonly List<EditUndoStep> _redo = new List<EditUndoStep>(8);

        public int Count => _undo.Count;
        public int RedoCount => _redo.Count;

        /// <summary>合并窗口键：同一键的连续指令合并为一步；null 表示不合并。</summary>
        public string MergeKey { get; private set; }

        public void Push(string label, string mergeKey, Action undo, Action redo)
        {
            _redo.Clear();
            if (mergeKey != null && MergeKey == mergeKey && _undo.Count > 0)
            {
                // 合并：保留最早的回滚点与最新的重做点，栈不增长。
                _undo[_undo.Count - 1].Redo = redo;
                return;
            }

            MergeKey = mergeKey;
            if (_undo.Count == Capacity) _undo.RemoveAt(0);
            _undo.Add(new EditUndoStep(label, undo, redo));
        }

        public void BreakMerge() => MergeKey = null;

        public string TopUndoLabel => _undo.Count == 0 ? null : _undo[_undo.Count - 1].Label;
        public string TopRedoLabel => _redo.Count == 0 ? null : _redo[_redo.Count - 1].Label;

        public EditUndoStep PopUndo()
        {
            if (_undo.Count == 0) return null;
            var step = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Add(step);
            MergeKey = null;
            return step;
        }

        public EditUndoStep PopRedo()
        {
            if (_redo.Count == 0) return null;
            var step = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            _undo.Add(step);
            MergeKey = null;
            return step;
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            MergeKey = null;
        }
    }

    /// <summary>
    /// 页面克隆/快照助手：模型是普通对象图，深拷贝即快照；回滚时用快照对象整体替换集合内容，
    /// 使既有引用（<see cref="SlideDeck"/>.Slides）继续有效。
    /// </summary>
    internal static class DeckSnapshot
    {
        public static void Restore(SlideDeck deck, IReadOnlyList<Slide> slides, Theme theme, SlideSize size, string title, string author)
        {
            deck.Slides.Clear();
            foreach (var s in slides) deck.Slides.Add(s.Clone());
            deck.Theme = theme.Clone();
            deck.Size = size;
            deck.Title = title;
            deck.Author = author;
        }

        public static List<Slide> Copy(IEnumerable<Slide> slides)
        {
            var list = new List<Slide>();
            foreach (var s in slides) list.Add(s.Clone());
            return list;
        }
    }
}