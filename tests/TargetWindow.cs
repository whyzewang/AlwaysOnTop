using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AotTest
{
    /// <summary>
    /// 端到端热键测试用的目标窗口（由 hotkey-test.ps1 启动并结束）。
    /// 启动时自己尝试抢到前台，便于测试脚本稳定发送热键。
    /// </summary>
    internal static class TargetWindowProgram
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();

            Form form = new Form();
            form.Text = "AOT Hotkey Test Target";
            form.Width = 520;
            form.Height = 340;
            form.StartPosition = FormStartPosition.CenterScreen;

            form.Shown += delegate
            {
                ShowWindow(form.Handle, 5); // SW_SHOW
                BringWindowToTop(form.Handle);
                form.Activate();
                SetForegroundWindow(form.Handle);
            };

            Application.Run(form);
        }
    }
}
