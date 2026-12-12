using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AlwaysOnTop
{
    /// <summary>
    /// 彻底卸载：清理快捷方式、自启项、配置/日志，并用临时批处理删除 exe 自身。
    /// </summary>
    internal static class Uninstaller
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AlwaysOnTop";

        /// <summary>删除快捷方式、开机自启项、配置与日志。返回 null 表示成功。</summary>
        public static string RemoveLocalData()
        {
            List<string> errors = new List<string>();

            try
            {
                AppShortcuts.RemoveShortcuts();
            }
            catch (Exception ex)
            {
                errors.Add("删除快捷方式失败：" + ex.Message);
            }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(RunValueName, false);
                }
            }
            catch (Exception ex)
            {
                errors.Add("删除开机自启项失败：" + ex.Message);
            }

            try
            {
                if (Directory.Exists(Config.DirectoryPath))
                {
                    Directory.Delete(Config.DirectoryPath, true);
                }
            }
            catch (Exception ex)
            {
                errors.Add("删除配置和日志失败：" + ex.Message);
            }

            if (errors.Count == 0) return null;
            return string.Join("\r\n", errors.ToArray());
        }

        /// <summary>
        /// 启动一个隐藏的临时批处理：等主程序退出后删除 exe；
        /// 如果 exe 所在文件夹变空，也一并删除（rmdir 不带 /s，只删空目录）。
        /// </summary>
        public static void ScheduleSelfDelete()
        {
            string exePath = Application.ExecutablePath;
            string exeDir = Path.GetDirectoryName(exePath);
            string batchPath = Path.Combine(
                Path.GetTempPath(),
                "AlwaysOnTop-uninstall-" + Guid.NewGuid().ToString("N") + ".bat");

            // 批处理里 % 需要写成 %%
            string exeForBatch = exePath.Replace("%", "%%");
            string dirForBatch = exeDir.Replace("%", "%%");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("ping 127.0.0.1 -n 4 >nul");
            sb.AppendLine("del /f /q \"" + exeForBatch + "\"");
            sb.AppendLine("ping 127.0.0.1 -n 2 >nul");
            sb.AppendLine("del /f /q \"" + exeForBatch + "\"");
            sb.AppendLine("rmdir \"" + dirForBatch + "\" 2>nul");
            sb.AppendLine("del /f /q \"%~f0\"");

            File.WriteAllText(batchPath, sb.ToString(), Encoding.Default);

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "cmd.exe";
            psi.Arguments = "/c \"" + batchPath + "\"";
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(psi);
        }
    }
}
