using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    /// <summary>
    /// 一个不显示的窗口，用来接收全局热键消息（WM_HOTKEY）。
    /// </summary>
    internal class HotkeyWindow : Form
    {
        private const int HotkeyId = 0xB001;
        private bool _registered;

        public event Action HotkeyPressed;

        /// <summary>最近一次 RegisterHotKey 失败的系统错误码（0 表示成功）。</summary>
        public int LastError { get; private set; }

        public HotkeyWindow()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(-10000, -10000, 1, 1);

            // 强制创建窗口句柄，RegisterHotKey 需要一个有效的 HWND。
            if (Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建热键窗口。");
            }
        }

        public bool Register(uint modifiers, uint vk)
        {
            Unregister();
            _registered = NativeMethods.RegisterHotKey(
                Handle, HotkeyId, modifiers | NativeMethods.MOD_NOREPEAT, vk);
            LastError = _registered ? 0 : Marshal.GetLastWin32Error();

            Log.Write("RegisterHotKey mods=0x" + modifiers.ToString("X") +
                " vk=0x" + vk.ToString("X") + " ok=" + _registered +
                " error=" + LastError);

            return _registered;
        }

        public void Unregister()
        {
            if (_registered)
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyId);
                _registered = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                Log.Write("WM_HOTKEY received");
                Action handler = HotkeyPressed;
                if (handler != null) handler();
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Unregister();
            base.Dispose(disposing);
        }
    }
}
