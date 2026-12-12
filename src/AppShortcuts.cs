using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    /// <summary>
    /// 创建/删除桌面和开始菜单快捷方式。
    /// 使用 Windows 自带的 WScript.Shell COM，无需管理员权限。
    /// </summary>
    internal static class AppShortcuts
    {
        public const string ShortcutFileName = "AlwaysOnTop.lnk";

        public static string DesktopPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    ShortcutFileName);
            }
        }

        public static string StartMenuPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    ShortcutFileName);
            }
        }

        public static bool CreateDesktopShortcut(out string error)
        {
            return CreateShortcut(DesktopPath, out error);
        }

        public static bool CreateStartMenuShortcut(out string error)
        {
            return CreateShortcut(StartMenuPath, out error);
        }

        private static bool CreateShortcut(string lnkPath, out string error)
        {
            error = null;
            object shell = null;
            object shortcut = null;

            try
            {
                string exePath = Application.ExecutablePath;
                string workingDir = Path.GetDirectoryName(exePath);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                {
                    error = "系统未提供 WScript.Shell，无法创建快捷方式。";
                    return false;
                }

                shell = Activator.CreateInstance(shellType);
                dynamic dynamicShell = shell;
                dynamic dynamicShortcut = dynamicShell.CreateShortcut(lnkPath);
                shortcut = dynamicShortcut;

                dynamicShortcut.TargetPath = exePath;
                dynamicShortcut.WorkingDirectory = workingDir;
                dynamicShortcut.IconLocation = exePath + ",0";
                dynamicShortcut.Description = "Always On Top - keep any window always on top";
                dynamicShortcut.Save();

                return true;
            }
            catch (Exception ex)
            {
                error = "创建快捷方式失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (shortcut != null)
                {
                    try { Marshal.ReleaseComObject(shortcut); }
                    catch { }
                }
                if (shell != null)
                {
                    try { Marshal.ReleaseComObject(shell); }
                    catch { }
                }
            }
        }

        public static void RemoveShortcuts()
        {
            TryDelete(DesktopPath);
            TryDelete(StartMenuPath);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // 删除失败时忽略；卸载流程会把错误汇总给用户。
            }
        }
    }
}
