using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AlwaysOnTop
{
    /// <summary>
    /// 极轻量的诊断日志，只在低频事件（启动、热键、置顶）时写一行。
    /// </summary>
    internal static class Log
    {
        private static readonly object Sync = new object();
        private const long MaxBytes = 512 * 1024;

        public static string FilePath
        {
            get { return Path.Combine(Config.DirectoryPath, "alwaysontop.log"); }
        }

        /// <summary>用于界面展示的日志路径</summary>
        public static string DisplayFilePath
        {
            get { return @"%APPDATA%\AlwaysOnTop\alwaysontop.log"; }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(Config.DirectoryPath);
                    string path = FilePath;

                    if (File.Exists(path))
                    {
                        FileInfo info = new FileInfo(path);
                        if (info.Length > MaxBytes) File.Delete(path);
                    }

                    string line = DateTime.Now.ToString(
                            "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                        + "  " + message + Environment.NewLine;
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // 日志失败不影响主功能。
            }
        }

        public static string Hwnd(IntPtr hwnd)
        {
            return "0x" + hwnd.ToInt64().ToString("X");
        }
    }
}
