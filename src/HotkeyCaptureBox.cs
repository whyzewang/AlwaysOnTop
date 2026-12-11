using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    /// <summary>
    /// 点击后按下组合键即可录制的文本框。录制期间临时安装低层键盘钩子
    /// 避免 Win/Alt 等组合键触发系统行为
    /// </summary>
    internal class HotkeyCaptureBox : TextBox
    {
        private const string PromptText = "请按下组合键…";

        private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
        private IntPtr _hook;
        private bool _capturing;
        private uint _heldModifiers;
        private uint _modifiers;
        private uint _key;

        public event EventHandler HotkeyChanged;

        public HotkeyCaptureBox()
        {
            _hookProc = HookCallback;
            ReadOnly = true;
            Cursor = Cursors.Hand;
            TextAlign = HorizontalAlignment.Center;
            BackColor = SystemColors.Window;
        }

        public uint HotkeyModifiers
        {
            get { return _modifiers; }
        }

        public uint HotkeyKey
        {
            get { return _key; }
        }

        public void SetHotkey(uint modifiers, uint key)
        {
            _modifiers = modifiers;
            _key = key;
            Text = Config.HotkeyTextFor(modifiers, key);
        }

        /// <summary>外部（失焦/关闭窗口）强制结束录制并卸载钩子</summary>
        public void CancelCapture()
        {
            StopCapture();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            StartCapture();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            StopCapture();
            base.OnLostFocus(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!_capturing && Focus()) StartCapture();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // 低层键盘钩子不可用时的退化路径（不支持 Win 组合）
            if (_capturing && _hook == IntPtr.Zero)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                HandleFallbackKey(e.KeyCode, e.Modifiers);
            }
            base.OnKeyDown(e);
        }

        protected override void Dispose(bool disposing)
        {
            StopCapture();
            base.Dispose(disposing);
        }

        private void StartCapture()
        {
            if (_capturing) return;

            _capturing = true;
            _heldModifiers = 0;
            Text = PromptText;

            try
            {
                IntPtr module = NativeMethods.GetModuleHandle(null);
                _hook = NativeMethods.SetWindowsHookEx(
                    NativeMethods.WH_KEYBOARD_LL, _hookProc, module, 0);
            }
            catch
            {
                _hook = IntPtr.Zero;
            }

            if (_hook == IntPtr.Zero)
            {
                Log.Write("HotkeyCaptureBox: low-level hook unavailable (error " +
                    Marshal.GetLastWin32Error() + "), using KeyDown fallback");
            }
        }

        private void StopCapture()
        {
            if (!_capturing) return;

            _capturing = false;
            _heldModifiers = 0;

            if (_hook != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWindowsHookEx(_hook); }
                catch { }
                _hook = IntPtr.Zero;
            }

            if (Text == PromptText)
            {
                Text = Config.HotkeyTextFor(_modifiers, _key);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                return ProcessKey(nCode, wParam, lParam);
            }
            catch
            {
                return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
            }
        }

        private IntPtr ProcessKey(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int message = wParam.ToInt32();
                NativeMethods.KBDLLHOOKSTRUCT info =
                    (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(
                        lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                int vk = (int)info.vkCode;

                bool isDown = message == NativeMethods.WM_KEYDOWN ||
                              message == NativeMethods.WM_SYSKEYDOWN;
                bool isUp = message == NativeMethods.WM_KEYUP ||
                            message == NativeMethods.WM_SYSKEYUP;

                uint flag = ModifierFlag(vk);
                if (flag != 0)
                {
                    if (isDown) _heldModifiers |= flag;
                    else if (isUp) _heldModifiers &= ~flag;
                    return new IntPtr(1);
                }

                if (isDown)
                {
                    if (vk == NativeMethods.VK_ESCAPE)
                    {
                        StopCapture();
                        return new IntPtr(1);
                    }

                    // 单独按 Tab 时放行，避免键盘导航被卡住
                    if (vk == NativeMethods.VK_TAB && _heldModifiers == 0)
                    {
                        StopCapture();
                        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                    }

                    if (_heldModifiers != 0)
                    {
                        _modifiers = _heldModifiers;
                        _key = (uint)vk;
                        Text = Config.HotkeyTextFor(_modifiers, _key);

                        EventHandler handler = HotkeyChanged;
                        StopCapture();
                        if (handler != null) handler(this, EventArgs.Empty);
                    }
                }

                // 录制期间吞掉所有按键，避免触发系统 Win/Alt 行为
                return new IntPtr(1);
            }

            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private static uint ModifierFlag(int vk)
        {
            if (vk == NativeMethods.VK_CONTROL || vk == NativeMethods.VK_LCONTROL ||
                vk == NativeMethods.VK_RCONTROL)
            {
                return NativeMethods.MOD_CONTROL;
            }

            if (vk == NativeMethods.VK_MENU || vk == NativeMethods.VK_LMENU ||
                vk == NativeMethods.VK_RMENU)
            {
                return NativeMethods.MOD_ALT;
            }

            if (vk == NativeMethods.VK_SHIFT || vk == NativeMethods.VK_LSHIFT ||
                vk == NativeMethods.VK_RSHIFT)
            {
                return NativeMethods.MOD_SHIFT;
            }

            if (vk == NativeMethods.VK_LWIN || vk == NativeMethods.VK_RWIN)
            {
                return NativeMethods.MOD_WIN;
            }

            return 0;
        }

        private void HandleFallbackKey(Keys keyCode, Keys modifiers)
        {
            if (keyCode == Keys.ControlKey || keyCode == Keys.ShiftKey ||
                keyCode == Keys.Menu || keyCode == Keys.LWin || keyCode == Keys.RWin)
            {
                return;
            }

            if (keyCode == Keys.Escape)
            {
                StopCapture();
                return;
            }

            uint mods = 0;
            if ((modifiers & Keys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
            if ((modifiers & Keys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
            if ((modifiers & Keys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
            if (mods == 0) return;

            uint vk = (uint)keyCode;
            if (vk == 0) return;

            _modifiers = mods;
            _key = vk;
            Text = Config.HotkeyTextFor(_modifiers, _key);

            EventHandler handler = HotkeyChanged;
            StopCapture();
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
