using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AlwaysOnTop
{
    /// <summary>
    /// 简单的 INI 配置，保存在 %APPDATA%\AlwaysOnTop\config.ini。
    /// </summary>
    internal class Config
    {
        public uint HotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_WIN;
        public uint HotkeyKey = 0x54; // 'T'
        public int BorderColor = 0x00D59B5B; // COLORREF for #5B9BD5（雾蓝）
        public bool ShowBorder = true;
        public HashSet<string> AutoPin = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "AlwaysOnTop");
            }
        }

        public static string FilePath
        {
            get { return Path.Combine(DirectoryPath, "config.ini"); }
        }

        /// <summary>用于界面展示的目录</summary>
        public static string DisplayDirectory
        {
            get { return @"%APPDATA%\AlwaysOnTop"; }
        }

        /// <summary>用于界面展示的配置路径</summary>
        public static string DisplayFilePath
        {
            get { return @"%APPDATA%\AlwaysOnTop\config.ini"; }
        }

        public string HotkeyText
        {
            get { return HotkeyTextFor(HotkeyModifiers, HotkeyKey); }
        }

        public static string HotkeyTextFor(uint modifiers, uint key)
        {
            return ModifiersText(modifiers) + VirtualKeyName(key);
        }

        public static string ModifiersText(uint modifiers)
        {
            StringBuilder sb = new StringBuilder();
            if ((modifiers & NativeMethods.MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((modifiers & NativeMethods.MOD_WIN) != 0) sb.Append("Win+");
            if ((modifiers & NativeMethods.MOD_ALT) != 0) sb.Append("Alt+");
            if ((modifiers & NativeMethods.MOD_SHIFT) != 0) sb.Append("Shift+");
            return sb.ToString();
        }

        public Config Clone()
        {
            Config copy = new Config();
            copy.HotkeyModifiers = HotkeyModifiers;
            copy.HotkeyKey = HotkeyKey;
            copy.BorderColor = BorderColor;
            copy.ShowBorder = ShowBorder;
            copy.AutoPin = new HashSet<string>(AutoPin, StringComparer.OrdinalIgnoreCase);
            return copy;
        }

        public static string NormalizeProcessName(string name)
        {
            if (name == null) return null;
            string value = name.Trim().ToLowerInvariant();
            if (value.Length == 0) return null;
            if (!value.EndsWith(".exe", StringComparison.Ordinal)) value += ".exe";
            return value;
        }

        public static Config Load()
        {
            Config cfg = new Config();
            try
            {
                if (!File.Exists(FilePath))
                {
                    cfg.Save();
                    return cfg;
                }

                string section = string.Empty;
                string[] lines = File.ReadAllLines(FilePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == ';' || line[0] == '#') continue;

                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();

                    if (section == "settings")
                    {
                        string k = key.ToLowerInvariant();
                        if (k == "hotkey") cfg.ApplyHotkey(value);
                        else if (k == "border_color") cfg.ApplyColor(value);
                        else if (k == "border_enabled") cfg.ShowBorder = IsTrue(value);
                    }
                    else if (section == "auto_pin")
                    {
                        if (key.Length > 0) cfg.AutoPin.Add(key);
                    }
                }
            }
            catch
            {
                // 配置损坏时保持默认值。
            }
            return cfg;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; AlwaysOnTop configuration");
                sb.AppendLine("; hotkey 例: Ctrl+Win+T");
                sb.AppendLine("; border_color 例: #5B9BD5");
                sb.AppendLine("; border_enabled: 1 显示高亮边框，0 不显示");
                sb.AppendLine("[settings]");
                sb.AppendLine("hotkey=" + HotkeyText);
                sb.AppendLine("border_color=" + FormatColor(BorderColor));
                sb.AppendLine("border_enabled=" + (ShowBorder ? "1" : "0"));
                sb.AppendLine("[auto_pin]");
                foreach (string name in AutoPin)
                {
                    sb.AppendLine(name + "=1");
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
                // 写入失败（只读配置目录等）时静默忽略。
            }
        }

        private static bool IsTrue(string value)
        {
            if (value == null) return false;
            string v = value.Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on";
        }

        private void ApplyHotkey(string value)
        {
            if (value == null) return;

            string[] parts = value.Split('+');
            uint modifiers = 0;
            uint key = 0;
            bool hasKey = false;

            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;

                string lower = part.ToLowerInvariant();
                if (lower == "ctrl" || lower == "control") modifiers |= NativeMethods.MOD_CONTROL;
                else if (lower == "win" || lower == "windows") modifiers |= NativeMethods.MOD_WIN;
                else if (lower == "alt") modifiers |= NativeMethods.MOD_ALT;
                else if (lower == "shift") modifiers |= NativeMethods.MOD_SHIFT;
                else
                {
                    uint vk = KeyToVirtualKey(part);
                    if (vk != 0)
                    {
                        key = vk;
                        hasKey = true;
                    }
                }
            }

            if (hasKey && modifiers != 0)
            {
                HotkeyModifiers = modifiers;
                HotkeyKey = key;
            }
        }

        private void ApplyColor(string value)
        {
            if (value == null) return;

            string hex = value.Trim();
            if (hex.StartsWith("#")) hex = hex.Substring(1);

            int rgb;
            if (hex.Length == 6 &&
                int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
            {
                int r = (rgb >> 16) & 0xFF;
                int g = (rgb >> 8) & 0xFF;
                int b = rgb & 0xFF;
                // COLORREF = 0x00BBGGRR
                BorderColor = r | (g << 8) | (b << 16);
            }
        }

        private static string FormatColor(int colorRef)
        {
            int r = colorRef & 0xFF;
            int g = (colorRef >> 8) & 0xFF;
            int b = (colorRef >> 16) & 0xFF;
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
        }

        private static uint KeyToVirtualKey(string name)
        {
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return (uint)c;
                if (c == ' ') return 0x20;
            }

            string upper = name.ToUpperInvariant();

            if (upper.Length >= 2 && upper[0] == 'F')
            {
                int number;
                if (int.TryParse(upper.Substring(1), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out number) &&
                    number >= 1 && number <= 24)
                {
                    return (uint)(0x70 + (number - 1));
                }
            }

            if (upper == "SPACE") return 0x20;
            if (upper == "TAB") return 0x09;
            if (upper == "ENTER" || upper == "RETURN") return 0x0D;
            if (upper == "ESC" || upper == "ESCAPE") return 0x1B;
            if (upper == "HOME") return 0x24;
            if (upper == "END") return 0x23;
            if (upper == "INSERT") return 0x2D;
            if (upper == "DELETE") return 0x2E;
            if (upper == "UP") return 0x26;
            if (upper == "DOWN") return 0x28;
            if (upper == "LEFT") return 0x25;
            if (upper == "RIGHT") return 0x27;

            return 0;
        }

        public static string VirtualKeyName(uint vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87)
            {
                return "F" + ((int)(vk - 0x70 + 1)).ToString(CultureInfo.InvariantCulture);
            }

            switch (vk)
            {
                case 0x20: return "Space";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x1B: return "Esc";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x26: return "Up";
                case 0x28: return "Down";
                case 0x25: return "Left";
                case 0x27: return "Right";
            }
            return "?";
        }
    }
}
