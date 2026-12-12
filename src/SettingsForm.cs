using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AlwaysOnTop
{
    /// <summary>
    /// 图形化设置窗口（非模态，按需创建）。
    /// </summary>
    internal class SettingsForm : Form
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AlwaysOnTop";

        private readonly Config _working;
        private readonly WindowManager _manager;
        private readonly Func<Config, string> _apply;
        private readonly Func<string> _uninstall;

        private HotkeyCaptureBox _hotkeyBox;
        private CheckBox _showBorderCheck;
        private Panel _colorPreview;
        private CheckBox _startupCheck;
        private ListBox _autoPinList;
        private TextBox _manualNameBox;

        private int _borderColor;

        private static readonly Color[] PresetColors = new Color[]
        {
            Color.FromArgb(0x5B, 0x9B, 0xD5), // 雾蓝
            Color.FromArgb(0x4D, 0xB6, 0xAC), // 青绿
            Color.FromArgb(0xE0, 0xA9, 0x6D), // 琥珀
            Color.FromArgb(0xE0, 0x8B, 0x7A), // 珊瑚
            Color.FromArgb(0x9A, 0xA0, 0xA6)  // 灰
        };

        public SettingsForm(Config workingCopy, WindowManager manager,
            Func<Config, string> apply, Func<string> uninstall,
            uint activeModifiers, uint activeKey)
        {
            _working = workingCopy;
            _manager = manager;
            _apply = apply;
            _uninstall = uninstall;

            // 启动时若用了备用热键，设置窗口显示实际生效的组合。
            if (activeKey != 0)
            {
                _working.HotkeyModifiers = activeModifiers;
                _working.HotkeyKey = activeKey;
            }

            _borderColor = workingCopy.BorderColor;

            Text = "Always On Top 设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(492, 544);
            Font = new Font("Microsoft YaHei UI", 9f);
            Icon = AppIcon.Load(new Size(32, 32));

            BuildUi();
            LoadStartupState();

            // 安全兜底：窗口失焦或关闭时，确保录制钩子被卸载，避免全局吞键。
            Deactivate += delegate { _hotkeyBox.CancelCapture(); };
            FormClosing += delegate { _hotkeyBox.CancelCapture(); };
        }

        // ---------------- 界面构建 ----------------

        private void BuildUi()
        {
            TabControl tabs = new TabControl();
            tabs.SetBounds(12, 12, 468, 480);

            TabPage generalPage = new TabPage("常规");
            BuildGeneralTab(generalPage);

            TabPage autoPage = new TabPage("自动置顶");
            BuildAutoTab(autoPage);

            TabPage helpPage = new TabPage("帮助");
            BuildHelpTab(helpPage);

            tabs.TabPages.Add(generalPage);
            tabs.TabPages.Add(autoPage);
            tabs.TabPages.Add(helpPage);
            Controls.Add(tabs);

            Button save = new Button();
            save.Text = "保存";
            save.SetBounds(340, 502, 64, 28);
            save.Click += delegate { HandleSave(); };
            Controls.Add(save);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(410, 502, 64, 28);
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            AcceptButton = save;
            CancelButton = cancel;
        }

        private void BuildGeneralTab(TabPage page)
        {
            GroupBox hotkeyGroup = new GroupBox();
            hotkeyGroup.Text = "热键";
            hotkeyGroup.SetBounds(10, 10, 440, 104);
            page.Controls.Add(hotkeyGroup);

            Label hotkeyLabel = new Label();
            hotkeyLabel.Text = "点击下面的框，然后按下新的组合键：";
            hotkeyLabel.AutoSize = true;
            hotkeyLabel.Location = new Point(12, 22);
            hotkeyGroup.Controls.Add(hotkeyLabel);

            _hotkeyBox = new HotkeyCaptureBox();
            _hotkeyBox.SetBounds(12, 46, 300, 24);
            _hotkeyBox.SetHotkey(_working.HotkeyModifiers, _working.HotkeyKey);
            hotkeyGroup.Controls.Add(_hotkeyBox);

            Label hint = new Label();
            hint.Text = "至少需要一个修饰键（Ctrl / Alt / Shift / Win）。";
            hint.AutoSize = true;
            hint.ForeColor = SystemColors.GrayText;
            hint.Location = new Point(12, 76);
            hotkeyGroup.Controls.Add(hint);

            GroupBox borderGroup = new GroupBox();
            borderGroup.Text = "高亮边框";
            borderGroup.SetBounds(10, 120, 440, 120);
            page.Controls.Add(borderGroup);

            _showBorderCheck = new CheckBox();
            _showBorderCheck.Text = "显示高亮边框（Windows 11）";
            _showBorderCheck.AutoSize = true;
            _showBorderCheck.Location = new Point(12, 22);
            _showBorderCheck.Checked = _working.ShowBorder;
            _showBorderCheck.CheckedChanged += delegate { UpdateBorderPreview(); };
            borderGroup.Controls.Add(_showBorderCheck);

            FlowLayoutPanel colorRow = new FlowLayoutPanel();
            colorRow.SetBounds(12, 48, 420, 32);
            colorRow.FlowDirection = FlowDirection.LeftToRight;
            colorRow.WrapContents = false;
            colorRow.AutoSize = false;
            borderGroup.Controls.Add(colorRow);

            Label colorLabel = new Label();
            colorLabel.Text = "颜色：";
            colorLabel.AutoSize = true;
            colorLabel.Margin = new Padding(0, 8, 8, 0);
            colorRow.Controls.Add(colorLabel);

            _colorPreview = new Panel();
            _colorPreview.Size = new Size(42, 24);
            _colorPreview.Margin = new Padding(0, 4, 8, 0);
            _colorPreview.BorderStyle = BorderStyle.FixedSingle;
            _colorPreview.BackColor = ColorFromRef(_borderColor);
            colorRow.Controls.Add(_colorPreview);

            Button choose = new Button();
            choose.Text = "选择颜色…";
            choose.AutoSize = true;
            choose.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            choose.Margin = new Padding(0, 1, 0, 0);
            choose.Click += delegate { ChooseColor(); };
            colorRow.Controls.Add(choose);

            FlowLayoutPanel presets = new FlowLayoutPanel();
            presets.SetBounds(12, 86, 420, 30);
            presets.FlowDirection = FlowDirection.LeftToRight;
            presets.WrapContents = false;
            AddPresets(presets);
            borderGroup.Controls.Add(presets);

            GroupBox startupGroup = new GroupBox();
            startupGroup.Text = "启动";
            startupGroup.SetBounds(10, 248, 440, 54);
            page.Controls.Add(startupGroup);

            _startupCheck = new CheckBox();
            _startupCheck.Text = "开机自动启动（登录后自动运行本工具）";
            _startupCheck.AutoSize = true;
            _startupCheck.Location = new Point(12, 26);
            startupGroup.Controls.Add(_startupCheck);

            // 按复选框的实际高度撑开分组框，保证底边线始终在其下方留有间距，
            // 同时能适应不同 DPI / 字体。
            startupGroup.Height = _startupCheck.Bottom + 18;

            GroupBox maintenanceGroup = new GroupBox();
            maintenanceGroup.Text = "快捷方式与卸载";
            maintenanceGroup.SetBounds(10, 318, 440, 120);
            page.Controls.Add(maintenanceGroup);

            // 用分组标题的字体高度自适应下移内容，避免标题与内容重叠。
            int maintenanceTop = maintenanceGroup.Font.Height + 10;

            Label maintenanceHint = new Label();
            maintenanceHint.Text = "创建后可在 Windows 搜索和桌面找到本程序。";
            maintenanceHint.AutoSize = true;
            maintenanceHint.Location = new Point(12, maintenanceTop);
            maintenanceGroup.Controls.Add(maintenanceHint);

            FlowLayoutPanel shortcutRow = new FlowLayoutPanel();
            shortcutRow.AutoSize = true;
            shortcutRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            shortcutRow.FlowDirection = FlowDirection.LeftToRight;
            shortcutRow.WrapContents = false;
            shortcutRow.Location = new Point(12, maintenanceTop + 24);
            maintenanceGroup.Controls.Add(shortcutRow);

            Button desktopShortcut = new Button();
            desktopShortcut.Text = "桌面快捷方式";
            desktopShortcut.AutoSize = true;
            desktopShortcut.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            desktopShortcut.Margin = new Padding(0, 0, 8, 0);
            desktopShortcut.Click += delegate { CreateShortcut(true); };
            shortcutRow.Controls.Add(desktopShortcut);

            Button startMenuShortcut = new Button();
            startMenuShortcut.Text = "开始菜单快捷方式";
            startMenuShortcut.AutoSize = true;
            startMenuShortcut.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            startMenuShortcut.Margin = new Padding(0);
            startMenuShortcut.Click += delegate { CreateShortcut(false); };
            shortcutRow.Controls.Add(startMenuShortcut);

            Button uninstallButton = new Button();
            uninstallButton.Text = "彻底卸载应用程序…";
            uninstallButton.AutoSize = true;
            uninstallButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            uninstallButton.Location = new Point(12, maintenanceTop + 58);
            uninstallButton.ForeColor = Color.Firebrick;
            uninstallButton.Click += delegate { UninstallApplication(); };
            maintenanceGroup.Controls.Add(uninstallButton);

            maintenanceGroup.Height = maintenanceTop + 92;

            UpdateBorderPreview();
        }

        private void BuildAutoTab(TabPage page)
        {
            Label label = new Label();
            label.Text = "这些程序打开时会自动置顶：";
            label.AutoSize = true;
            label.Location = new Point(12, 12);
            page.Controls.Add(label);

            _autoPinList = new ListBox();
            _autoPinList.SetBounds(12, 36, 440, 176);
            _autoPinList.Sorted = true;

            List<string> names = new List<string>(_working.AutoPin);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Count; i++)
            {
                _autoPinList.Items.Add(names[i]);
            }
            page.Controls.Add(_autoPinList);

            FlowLayoutPanel actionRow = new FlowLayoutPanel();
            actionRow.SetBounds(12, 216, 416, 34);
            actionRow.FlowDirection = FlowDirection.LeftToRight;
            actionRow.WrapContents = false;
            page.Controls.Add(actionRow);

            Button addCurrent = new Button();
            addCurrent.Text = "添加当前前台程序";
            addCurrent.AutoSize = true;
            addCurrent.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            addCurrent.Margin = new Padding(0, 0, 8, 0);
            addCurrent.Click += delegate { AddCurrentProgram(); };
            actionRow.Controls.Add(addCurrent);

            Button remove = new Button();
            remove.Text = "移除所选";
            remove.AutoSize = true;
            remove.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            remove.Margin = new Padding(0);
            remove.Click += delegate { RemoveSelectedProgram(); };
            actionRow.Controls.Add(remove);

            FlowLayoutPanel manualRow = new FlowLayoutPanel();
            manualRow.SetBounds(12, 254, 416, 34);
            manualRow.FlowDirection = FlowDirection.LeftToRight;
            manualRow.WrapContents = false;
            page.Controls.Add(manualRow);

            Label manualLabel = new Label();
            manualLabel.Text = "手动添加 exe：";
            manualLabel.AutoSize = true;
            manualLabel.Margin = new Padding(0, 8, 6, 0);
            manualRow.Controls.Add(manualLabel);

            _manualNameBox = new TextBox();
            _manualNameBox.Width = 220;
            _manualNameBox.Margin = new Padding(0, 4, 6, 0);
            manualRow.Controls.Add(_manualNameBox);

            Button addManual = new Button();
            addManual.Text = "添加";
            addManual.AutoSize = true;
            addManual.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            addManual.Margin = new Padding(0, 2, 0, 0);
            addManual.Click += delegate { AddManualProgram(); };
            manualRow.Controls.Add(addManual);
        }

        private void BuildHelpTab(TabPage page)
        {
            TextBox help = new TextBox();
            help.Multiline = true;
            help.ReadOnly = true;
            help.ScrollBars = ScrollBars.Vertical;
            help.SetBounds(12, 12, 440, 210);
            help.BackColor = SystemColors.Window;
            help.Text = BuildHelpText();
            page.Controls.Add(help);

            FlowLayoutPanel helpButtons = new FlowLayoutPanel();
            helpButtons.SetBounds(12, 228, 420, 34);
            helpButtons.FlowDirection = FlowDirection.LeftToRight;
            helpButtons.WrapContents = false;
            page.Controls.Add(helpButtons);

            Button openLog = new Button();
            openLog.Text = "打开日志";
            openLog.AutoSize = true;
            openLog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            openLog.Margin = new Padding(0, 0, 8, 0);
            openLog.Click += delegate { OpenPath(Log.FilePath, true, Log.DisplayFilePath); };
            helpButtons.Controls.Add(openLog);

            Button openConfig = new Button();
            openConfig.Text = "打开配置目录";
            openConfig.AutoSize = true;
            openConfig.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            openConfig.Margin = new Padding(0, 0, 0, 0);
            openConfig.Click += delegate { OpenPath(Config.DirectoryPath, false, Config.DisplayDirectory); };
            helpButtons.Controls.Add(openConfig);
        }

        // ---------------- 边框颜色 ----------------

        private void AddPresets(FlowLayoutPanel panel)
        {
            for (int i = 0; i < PresetColors.Length; i++)
            {
                Color color = PresetColors[i];

                Button button = new Button();
                button.Width = 24;
                button.Height = 24;
                button.Margin = new Padding(2);
                button.BackColor = color;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 1;
                button.Tag = color;
                button.Click += delegate(object sender, EventArgs e)
                {
                    Button clicked = (Button)sender;
                    SetBorderColor((Color)clicked.Tag);
                    _showBorderCheck.Checked = true;
                };
                panel.Controls.Add(button);
            }
        }

        private void ChooseColor()
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                dialog.FullOpen = true;
                dialog.Color = ColorFromRef(_borderColor);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    SetBorderColor(dialog.Color);
                    _showBorderCheck.Checked = true;
                }
            }
        }

        private void SetBorderColor(Color color)
        {
            _borderColor = RefFromColor(color);
            _colorPreview.BackColor = color;
            _colorPreview.Enabled = true;
        }

        private void UpdateBorderPreview()
        {
            if (_showBorderCheck.Checked)
            {
                _colorPreview.BackColor = ColorFromRef(_borderColor);
                _colorPreview.Enabled = true;
            }
            else
            {
                _colorPreview.BackColor = SystemColors.Control;
                _colorPreview.Enabled = false;
            }
        }

        private static Color ColorFromRef(int colorRef)
        {
            int r = colorRef & 0xFF;
            int g = (colorRef >> 8) & 0xFF;
            int b = (colorRef >> 16) & 0xFF;
            return Color.FromArgb(r, g, b);
        }

        private static int RefFromColor(Color color)
        {
            return color.R | (color.G << 8) | (color.B << 16);
        }

        // ---------------- 自动置顶 ----------------

        private void AddCurrentProgram()
        {
            string name = _manager.GetTargetProcessName();
            if (name == null)
            {
                MessageBox.Show(this, "没有找到可添加的前台窗口。", "Always On Top",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            AddAutoPinItem(name);
        }

        private void AddManualProgram()
        {
            string name = Config.NormalizeProcessName(_manualNameBox.Text);
            if (name == null || name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0)
            {
                MessageBox.Show(this, "请输入程序的 exe 名称，例如 chrome.exe。", "Always On Top",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            AddAutoPinItem(name);
            _manualNameBox.Clear();
        }

        private void AddAutoPinItem(string processName)
        {
            string normalized = Config.NormalizeProcessName(processName);
            if (normalized == null) return;

            for (int i = 0; i < _autoPinList.Items.Count; i++)
            {
                string existing = Convert.ToString(_autoPinList.Items[i]);
                if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _autoPinList.Items.Add(normalized);
        }

        private void RemoveSelectedProgram()
        {
            if (_autoPinList.SelectedIndex >= 0)
            {
                _autoPinList.Items.RemoveAt(_autoPinList.SelectedIndex);
            }
        }

        private HashSet<string> CollectAutoPin()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _autoPinList.Items.Count; i++)
            {
                string name = Config.NormalizeProcessName(
                    Convert.ToString(_autoPinList.Items[i]));
                if (name != null) set.Add(name);
            }
            return set;
        }

        // ---------------- 保存 ----------------

        private void HandleSave()
        {
            _working.HotkeyModifiers = _hotkeyBox.HotkeyModifiers;
            _working.HotkeyKey = _hotkeyBox.HotkeyKey;

            if (_working.HotkeyKey == 0 || _working.HotkeyModifiers == 0)
            {
                MessageBox.Show(this, "请先在热键框中录制一个组合键（至少包含一个修饰键）。",
                    "Always On Top", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _working.BorderColor = _borderColor;
            _working.ShowBorder = _showBorderCheck.Checked;
            _working.AutoPin = CollectAutoPin();

            string error = _apply(_working);
            if (error != null)
            {
                MessageBox.Show(this, error, "Always On Top",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ApplyStartupSetting();
            Close();
        }

        // ---------------- 快捷方式与卸载 ----------------

        private void CreateShortcut(bool desktop)
        {
            string error;
            bool ok = desktop
                ? AppShortcuts.CreateDesktopShortcut(out error)
                : AppShortcuts.CreateStartMenuShortcut(out error);

            if (!ok)
            {
                MessageBox.Show(this, error, "创建快捷方式",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string path = desktop ? AppShortcuts.DesktopPath : AppShortcuts.StartMenuPath;
            MessageBox.Show(this,
                "已创建快捷方式：\r\n" + path +
                "\r\n\r\n如果 Windows 搜索没有立即显示，请稍等几秒或重启资源管理器。",
                "创建快捷方式", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void UninstallApplication()
        {
            DialogResult result = MessageBox.Show(this,
                "确定要彻底卸载 AlwaysOnTop 吗？\r\n\r\n" +
                "将删除：\r\n" +
                "· 配置文件和日志（%APPDATA%\\AlwaysOnTop）\r\n" +
                "· 桌面和开始菜单快捷方式\r\n" +
                "· 开机自启设置\r\n" +
                "· 程序本体（AlwaysOnTop.exe）；如果所在文件夹为空也一并删除\r\n\r\n" +
                "此操作不可撤销。",
                "彻底卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (result != DialogResult.Yes) return;

            string error = _uninstall();
            if (error != null)
            {
                MessageBox.Show(this, error, "卸载失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            // 成功时 TrayApp 会关闭本窗口并退出，由临时批处理删除 exe。
        }

        // ---------------- 开机自启 ----------------

        private void LoadStartupState()
        {
            bool enabled = false;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key != null)
                    {
                        enabled = key.GetValue(RunValueName) != null;
                    }
                }
            }
            catch
            {
            }
            _startupCheck.Checked = enabled;
        }

        private void ApplyStartupSetting()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return;

                    if (_startupCheck.Checked)
                    {
                        string exePath = "\"" + Application.ExecutablePath + "\"";
                        key.SetValue(RunValueName, exePath);
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("Startup setting failed: " + ex.Message);
                MessageBox.Show(this, "设置开机自启失败：" + ex.Message, "Always On Top",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------------- 帮助 ----------------

        private static string BuildHelpText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Always On Top 使用帮助");
            sb.AppendLine();
            sb.AppendLine("· 置顶/取消：切到目标窗口，按热键（托盘菜单里显示当前热键），");
            sb.AppendLine("  或在托盘菜单点“置顶/取消当前窗口”。");
            sb.AppendLine("· 左键或右键托盘图标都会打开菜单。");
            sb.AppendLine("· 自动置顶：在“自动置顶”页添加程序后，该程序打开时自动置顶。");
            sb.AppendLine("· 高亮边框：仅 Windows 11 可用；可在“常规”页换色或关闭。");
            sb.AppendLine("· 限制：目标程序以管理员身份运行时，本工具也需以管理员运行；");
            sb.AppendLine("  独占全屏游戏、部分 UWP/无边框窗口的边框可能不显示。");
            sb.AppendLine();
            sb.AppendLine("日志文件：" + Log.DisplayFilePath);
            sb.AppendLine("配置文件：" + Config.DisplayFilePath);
            sb.AppendLine();
            Version version = Assembly.GetExecutingAssembly().GetName().Version;
            sb.AppendLine("版本 " + (version != null ? version.ToString(3) : "1.1.0"));
            return sb.ToString();
        }

        private void OpenPath(string path, bool isFile, string displayPath)
        {
            try
            {
                if (isFile)
                {
                    if (!File.Exists(path))
                    {
                        MessageBox.Show(this, "文件还不存在：\r\n" + displayPath, "Always On Top",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    Process.Start("notepad.exe", "\"" + path + "\"");
                }
                else
                {
                    Directory.CreateDirectory(path);
                    Process.Start("explorer.exe", "\"" + path + "\"");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开：" + ex.Message, "Always On Top",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
