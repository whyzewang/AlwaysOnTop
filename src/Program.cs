using System;
using System.Threading;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "AlwaysOnTop_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("Always On Top 已经在运行（请查看系统托盘）。",
                        "Always On Top", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }
}
