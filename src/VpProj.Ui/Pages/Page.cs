using System;
using System.Collections.Generic;
using VpProj.Ui.Core;
using VpProj.Ui.Design;

namespace VpProj.Ui.Pages
{
    /// <summary>
    /// 页面公共骨架：内容区、提示浮窗、弹窗队列、聚焦键。
    /// 页面不直接读平台 API；窗口把输入翻译成 <see cref="InputEvent"/> 交到 <see cref="Handle"/>。
    /// </summary>
    public abstract class Page
    {
        private readonly List<(string Message, int Ticks)> _toasts = new List<(string, int)>(4);
        protected readonly InputLayer Layer = new InputLayer();

        public abstract string Title { get; }

        public string FocusKey { get; protected set; }

        /// <summary>当前指针形状（<see cref="Cursors"/> 的取值）：页面按悬停区域更新，窗口层据此设置系统光标。</summary>
        public string Cursor { get; protected set; } = Cursors.Arrow;

        /// <summary>输入法候选窗应贴近的位置（设计单位）；不在输入文字时为空矩形。</summary>
        public virtual Rect TextCaret => default;

        /// <summary>叠加在当前页面之上的弹窗（确认、未保存提示、错误详情）。</summary>
        public Components.Dialog ActiveDialog { get; protected set; }

        public IReadOnlyList<Components.Dialog> DialogStack => _dialogStack;
        private readonly List<Components.Dialog> _dialogStack = new List<Components.Dialog>(2);

        public IReadOnlyList<(string Message, int Ticks)> Toasts => _toasts;

        public Action<string> DialogClosed { get; set; }

        /// <summary>每个提示浮窗显示时长（帧；60 帧/秒 ≈ 3 秒）。</summary>
        protected const int ToastFrames = 180;

        protected void Toast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            _toasts.Add((message, ToastFrames));
            if (_toasts.Count > 3) _toasts.RemoveAt(0);
        }

        protected void Dialog(Components.Dialog dialog)
        {
            if (dialog == null) return;
            _dialogStack.Add(dialog);
            ActiveDialog = dialog;
            Layer.Clear();
        }

        protected void CloseDialog(string actionId)
        {
            if (_dialogStack.Count == 0) return;
            _dialogStack.RemoveAt(_dialogStack.Count - 1);
            ActiveDialog = _dialogStack.Count > 0 ? _dialogStack[_dialogStack.Count - 1] : null;
            Layer.Clear();
            RebuildTargets();
            DialogClosed?.Invoke(actionId);
        }

        public bool HasDialog => _dialogStack.Count > 0;

        /// <summary>命中层（自检与系统层注入事件时读取）。</summary>
        public IReadOnlyList<HitTarget> Targets => Layer.Targets;

        /// <summary>有未保存更改时的确认框入口（由装配层登记）。</summary>
        public void ShowDialogPublic(Components.Dialog dialog) => Dialog(dialog);

        /// <summary>按动作编号关闭当前弹窗（等价于用户点击对应按钮）。</summary>
        public void CloseDialogById(string id) => CloseDialog(id);

        /// <summary>当前可点击区域的键集合。</summary>
        public IReadOnlyList<string> ClickableKeys()
        {
            var keys = new List<string>(Targets.Count);
            foreach (var t in Targets) keys.Add(t.Key);
            return keys;
        }

        /// <summary>按可见性点击：取最上层命中该键的区域，注入一次指针按下与抬起（同一点）。</summary>
        public bool Click(string key)
        {
            for (var i = Targets.Count - 1; i >= 0; i--)
            {
                var t = Targets[i];
                if (!string.Equals(t.Key, key, StringComparison.Ordinal)) continue;
                var x = t.Rect.X + t.Rect.W / 2; var y = t.Rect.Y + t.Rect.H / 2;
                t.Dispatch(InputEvent.Down(x, y));
                t.Dispatch(InputEvent.Up(x, y));
                BuildDirty = true;
                return true;
            }
            return false;
        }

        /// <summary>为当前聚焦键追加 1px 描边（绘制在区域内部，不改变尺寸、不显示光晕）。</summary>
        public void DrawFocus(Surface s)
        {
            if (string.IsNullOrEmpty(FocusKey)) return;
            for (var i = Layer.Targets.Count - 1; i >= 0; i--)
            {
                var t = Layer.Targets[i];
                if (!string.Equals(t.Key, FocusKey, StringComparison.Ordinal)) continue;
                if (t.FocusRing.HasValue) s.Stroke(t.Rect.Inflate(-0.5), t.FocusRing.Value, 1, Tokens.RadiusButton);
                break;
            }
        }

        /// <summary>构建一次：登记命中区域并产出绘制指令。</summary>
        public abstract void Build(Surface s, Rect viewport);

        /// <summary>没有交互区域的绘制（用于重新登记命中区）。组件每次重建都是幂等的。</summary>
        protected abstract void RebuildTargets();

        public bool Handle(InputEvent e)
        {
            if (e == null) return false;
            if (_toasts.Count > 0 && e.Kind == InputEventKind.Key) { /* 提示在下一帧自然消失 */ }

            if (HasDialog)
            {
                var consumed = Layer.Dispatch(e);
                NoteHover(e);
                if (e.Kind == InputEventKind.Key && !consumed)
                {
                    if (e.Key == "Escape") { CloseDialog("cancel"); return true; }
                    if (e.Key == "Enter") { CloseDialog(ActiveDialog.Actions.Count > 0 ? ActiveDialog.Actions[ActiveDialog.Actions.Count - 1].Id : "ok"); return true; }
                }
                return true;
            }

            // 文字编辑中：按键先交给页面（回车分段、退格、方向键移动光标、Ctrl+B 等格式快捷键），
            // 不再让「键盘激活聚焦按钮」抢走回车——否则在文本框里按回车会触发别的控件而不是换段。
            var handled = e.Kind == InputEventKind.Key && CapturesKeys ? OnKey(e) : Layer.Dispatch(e);
            if (!handled && e.Kind == InputEventKind.Key) handled = OnKey(e);
            if (!handled && e.Kind == InputEventKind.Scroll) handled = OnScroll(e);
            if (handled && e.Kind != InputEventKind.PointerMove && e.Kind != InputEventKind.Scroll)
                BuildDirty = true;
            NoteHover(e);
            return handled;
        }

        private string _lastHover;

        /// <summary>悬停区域变了就要重画一帧（按钮的悬浮底色、指针形状都跟着悬停走）。</summary>
        private void NoteHover(InputEvent e)
        {
            if (e.Kind != InputEventKind.PointerMove && e.Kind != InputEventKind.PointerLeave
                && e.Kind != InputEventKind.PointerDown && e.Kind != InputEventKind.PointerUp) return;
            if (!string.Equals(Layer.HoverKey, _lastHover, StringComparison.Ordinal))
            {
                _lastHover = Layer.HoverKey;
                BuildDirty = true;
            }
            OnPointerMoved(e);
        }

        /// <summary>指针事件处理完之后的回调（更新指针形状等）。</summary>
        protected virtual void OnPointerMoved(InputEvent e) { }

        /// <summary>没有命中区消费的滚轮事件。</summary>
        protected virtual bool OnScroll(InputEvent e) => false;

        /// <summary>页面级键盘处理（幻灯片导航、删除、撤销等）。</summary>
        protected virtual bool OnKey(InputEvent e) => false;

        /// <summary>页面处于文字编辑等「键盘全部交给页面」的状态时为 true：按键不再先交给命中区。</summary>
        protected virtual bool CapturesKeys => false;

        /// <summary>需要重绘。</summary>
        public bool BuildDirty { get; set; } = true;

        /// <summary>每帧推进提示浮窗计时；返回是否仍有提示显示。</summary>
        public bool Tick()
        {
            var alive = false;
            for (var i = _toasts.Count - 1; i >= 0; i--)
            {
                var t = (_toasts[i].Message, _toasts[i].Ticks - 1);
                if (t.Item2 <= 0) _toasts.RemoveAt(i);
                else { _toasts[i] = t; alive = true; }
            }
            return alive;
        }

        /// <summary>绘制提示浮窗（右下角，多条纵向排列、间隔 8px）。</summary>
        protected void DrawToasts(Surface s, Rect viewport)
        {
            if (_toasts.Count == 0) return;
            var y = viewport.Bottom - Tokens.Space6;
            for (var i = _toasts.Count - 1; i >= 0; i--)
            {
                var msg = _toasts[i].Message;
                var w = Components.Toast.WidthFor(msg);
                var h = Components.Toast.HeightFor(msg, w);
                y -= h;
                var r = new Rect(viewport.Right - Tokens.Space6 - w, y, w, h);
                Components.Toast.Draw(s, r, msg);
                y -= Tokens.Space2;
            }
        }

        /// <summary>绘制弹窗（最后绘制，位于最上层）。</summary>
        protected void DrawDialog(Surface s, Rect viewport)
        {
            ActiveDialog?.Draw(s, viewport);
        }

        /// <summary>登记弹窗按钮的命中区。</summary>
        protected void RegisterDialogTargets(Rect viewport)
        {
            if (ActiveDialog == null) return;
            var box = ActiveDialog.Layout(viewport);
            Layer.Add(box, "dialog:body", _ => { });
            if (ActiveDialog.DimBackdrop)
                Layer.Add(viewport, "dialog:backdrop", __ => { });
            foreach (var (rect, id) in ActiveDialog.ActionRects(viewport))
            {
                var action = id;
                AddClick(rect, "dialog:" + action, () => CloseDialog(action));
            }
        }

        /// <summary>按下中的点击键：按下与抬起必须命中同一键、且抬起时指针仍在区域内，才算一次点击。</summary>
        private string _pressedClick;

        /// <summary>
        /// 登记“点击即执行”的区域：按下后在同一区域内抬起才执行一次。
        /// 不能把动作直接挂到命中区：命中区收到 PointerMove 也会调用回调，鼠标只是经过就会执行命令
        /// （掠过“矩形”插入形状、掠过“不保存”丢弃文稿）。
        /// </summary>
        protected void AddClick(Rect rect, string key, Action action)
        {
            Layer.Add(rect, key, e =>
            {
                if (e.Kind == InputEventKind.PointerDown) _pressedClick = key;
                else if (e.Kind == InputEventKind.PointerUp)
                {
                    // 指针捕获会把抬起送给按下时的区域，所以这里要自检抬起位置：移出后抬起不算点击（与系统按钮一致）。
                    var inside = _pressedClick == key && rect.Contains(e.X, e.Y);
                    _pressedClick = null;
                    if (inside) action();
                }
            });
        }

        /// <summary>把聚焦键移到一个新的区域（Tab / 方向键）。</summary>
        protected void MoveFocus(int delta)
        {
            if (Layer.Targets.Count == 0) { FocusKey = null; return; }
            var index = -1;
            for (var i = 0; i < Layer.Targets.Count; i++)
                if (string.Equals(Layer.Targets[i].Key, FocusKey, StringComparison.Ordinal)) { index = i; break; }
            if (index < 0) index = delta >= 0 ? -1 : 0;
            var next = ((index + delta) % Layer.Targets.Count + Layer.Targets.Count) % Layer.Targets.Count;
            FocusKey = Layer.Targets[next].Key;
        }
    }
}