using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    /// <summary>
    /// 托盘应用主体：图标、右键菜单、菜单动作。
    /// </summary>
    internal class TrayApp : ApplicationContext
    {
        private readonly Config _config;
        private readonly WindowManager _manager;
        private readonly HotkeyWindow _hotkey;
        private readonly NotifyIcon _notifyIcon;
        private ContextMenuStrip _menu;
        private string _activeHotkeyText;
        private uint _activeHotkeyModifiers;
        private uint _activeHotkeyVk;
        private SettingsForm _settingsForm;
        private bool _exiting;

        public TrayApp()
        {
            _config = Config.Load();
            Log.Write("TrayApp starting. config=" + Config.DisplayFilePath);

            _manager = new WindowManager(_config);
            _manager.StateChanged += OnStateChanged;
            _manager.ErrorOccurred += OnError;

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = AppIcon.Load(SystemInformation.SmallIconSize);
            _notifyIcon.Text = "Always On Top";
            _notifyIcon.Visible = true;
            _notifyIcon.MouseClick += OnTrayMouseClick;

            _hotkey = new HotkeyWindow();
            _hotkey.HotkeyPressed += delegate { _manager.ToggleForeground(); };

            bool usedFallback = RegisterHotkeyWithFallback();

            RebuildMenu();
            _manager.AutoPinScan();

            if (_activeHotkeyText != null && !usedFallback)
            {
                ShowBalloon("已启动：按 " + _activeHotkeyText +
                    " 置顶/取消当前窗口。左键或右键托盘图标打开菜单。", ToolTipIcon.Info);
            }

            if (HasCommandLineArg("--settings"))
            {
                Timer timer = new Timer();
                timer.Interval = 300;
                timer.Tick += delegate
                {
                    timer.Stop();
                    timer.Dispose();
                    ShowSettings();
                };
                timer.Start();
            }
        }

        private static bool HasCommandLineArg(string arg)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void ShowSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                if (_settingsForm.WindowState == FormWindowState.Minimized)
                    _settingsForm.WindowState = FormWindowState.Normal;

                _settingsForm.Activate();
                return;
            }

            Config working = _config.Clone();
            _settingsForm = new SettingsForm(working, _manager, ApplySettings, UninstallApp,
                _activeHotkeyModifiers, _activeHotkeyVk);
            _settingsForm.FormClosed += delegate { _settingsForm = null; };
            _settingsForm.Show();
        }

        /// <summary>
        /// 应用设置窗口的改动。返回 null 表示成功，否则返回给用户看的错误信息。
        /// </summary>
        private string ApplySettings(Config newConfig)
        {
            bool hotkeyChanged = newConfig.HotkeyModifiers != _activeHotkeyModifiers ||
                                 newConfig.HotkeyKey != _activeHotkeyVk;

            if (hotkeyChanged)
            {
                if (!_hotkey.Register(newConfig.HotkeyModifiers, newConfig.HotkeyKey))
                {
                    int error = _hotkey.LastError;
                    Log.Write("Settings: hotkey apply failed. error=" + error);

                    // 恢复原来生效的热键，避免设置窗口把现有热键弄丢。
                    if (_activeHotkeyVk != 0)
                    {
                        _hotkey.Register(_activeHotkeyModifiers, _activeHotkeyVk);
                    }

                    return "热键 " + newConfig.HotkeyText + " 注册失败（错误 " + error +
                        "），可能已被其他程序占用。请换一个组合键。";
                }

                _activeHotkeyModifiers = newConfig.HotkeyModifiers;
                _activeHotkeyVk = newConfig.HotkeyKey;
                _activeHotkeyText = newConfig.HotkeyText;
                Log.Write("Settings: hotkey changed to " + _activeHotkeyText);
            }

            _config.HotkeyModifiers = newConfig.HotkeyModifiers;
            _config.HotkeyKey = newConfig.HotkeyKey;
            _config.BorderColor = newConfig.BorderColor;
            _config.ShowBorder = newConfig.ShowBorder;
            _config.Save();

            _manager.ApplyAutoPinSet(
                new HashSet<string>(newConfig.AutoPin, StringComparer.OrdinalIgnoreCase));
            _manager.ReapplyBorders();
            RebuildMenu();

            Log.Write("Settings applied. border=" + newConfig.BorderColor +
                " showBorder=" + newConfig.ShowBorder);
            ShowBalloon("设置已保存。", ToolTipIcon.Info);
            return null;
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _menu == null) return;
            try { _menu.Show(Cursor.Position); } catch { }
        }

        /// <summary>
        /// 注册热键；被占用时依次尝试备用组合。返回是否使用了备用组合。
        /// </summary>
        private bool RegisterHotkeyWithFallback()
        {
            if (_hotkey.Register(_config.HotkeyModifiers, _config.HotkeyKey))
            {
                _activeHotkeyModifiers = _config.HotkeyModifiers;
                _activeHotkeyVk = _config.HotkeyKey;
                _activeHotkeyText = _config.HotkeyText;
                Log.Write("Hotkey active: " + _activeHotkeyText);
                return false;
            }

            Log.Write("Configured hotkey failed (error " + _hotkey.LastError +
                "), trying fallbacks");

            if (_hotkey.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x54))
            {
                _activeHotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                _activeHotkeyVk = 0x54;
                _activeHotkeyText = "Ctrl+Alt+T";
                Log.Write("Hotkey fallback active: " + _activeHotkeyText);
                ShowBalloon("热键 " + _config.HotkeyText +
                    " 注册失败，已临时改用 Ctrl+Alt+T。可在 config.ini 修改。",
                    ToolTipIcon.Warning);
                return true;
            }

            if (_hotkey.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, 0x54))
            {
                _activeHotkeyModifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
                _activeHotkeyVk = 0x54;
                _activeHotkeyText = "Ctrl+Shift+T";
                Log.Write("Hotkey fallback active: " + _activeHotkeyText);
                ShowBalloon("热键 " + _config.HotkeyText +
                    " 注册失败，已临时改用 Ctrl+Shift+T。可在 config.ini 修改。",
                    ToolTipIcon.Warning);
                return true;
            }

            _activeHotkeyText = null;
            _activeHotkeyModifiers = 0;
            _activeHotkeyVk = 0;
            Log.Write("All hotkeys failed (last error " + _hotkey.LastError + ")");
            ShowBalloon("热键注册失败，请编辑 config.ini 修改 hotkey 后重启。", ToolTipIcon.Error);
            MessageBox.Show(
                "所有热键组合都注册失败（可能被其他程序占用）。\r\n\r\n" +
                "请编辑配置文件修改 hotkey 后重启：\r\n" + Config.DisplayFilePath,
                "Always On Top", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        // ---------------- 事件 ----------------

        private void OnStateChanged(object sender, EventArgs e)
        {
            // 菜单项点击会触发状态变化，延后到当前消息处理完再重建菜单，
            // 避免在菜单自己的事件里把它替换掉。
            if (_hotkey != null && _hotkey.IsHandleCreated)
            {
                try
                {
                    _hotkey.BeginInvoke(new MethodInvoker(RebuildMenu));
                    return;
                }
                catch
                {
                    // 窗口已销毁时直接重建。
                }
            }
            RebuildMenu();
        }

        private void OnError(string message)
        {
            Log.Write("Error: " + message);
            ShowBalloon(message, ToolTipIcon.Warning);
        }

        private void ShowBalloon(string message, ToolTipIcon icon)
        {
            try
            {
                _notifyIcon.ShowBalloonTip(4000, "Always On Top", message, icon);
            }
            catch
            {
            }
        }

        // ---------------- 菜单 ----------------

        private void RebuildMenu()
        {
            if (_exiting) return;

            ContextMenuStrip menu = new ContextMenuStrip();

            string hotkeyLabel = _activeHotkeyText;
            if (string.IsNullOrEmpty(hotkeyLabel)) hotkeyLabel = "热键未注册";

            ToolStripMenuItem toggle = new ToolStripMenuItem(
                "置顶/取消当前窗口  (" + hotkeyLabel + ")");
            toggle.Click += delegate { _manager.ToggleForeground(); };
            menu.Items.Add(toggle);

            ToolStripMenuItem remember = new ToolStripMenuItem("记住当前程序（自动置顶）");
            remember.Click += delegate { RememberCurrent(); };
            menu.Items.Add(remember);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem pinnedRoot = new ToolStripMenuItem("已置顶窗口");
            List<PinInfo> pins = _manager.GetPinnedSnapshot();
            if (pins.Count == 0)
            {
                pinnedRoot.Enabled = false;
            }
            else
            {
                for (int i = 0; i < pins.Count; i++)
                {
                    PinInfo info = pins[i];
                    IntPtr hwnd = info.Hwnd;
                    string label = Truncate(info.Title, 36) + "  [" + info.ProcessName + "]";
                    ToolStripMenuItem item = new ToolStripMenuItem(label);
                    item.Click += delegate { _manager.Unpin(hwnd); };
                    pinnedRoot.DropDownItems.Add(item);
                }
            }
            menu.Items.Add(pinnedRoot);

            ToolStripMenuItem autoRoot = new ToolStripMenuItem("自动置顶的程序");
            List<string> autos = _manager.GetAutoPinSnapshot();
            if (autos.Count == 0)
            {
                autoRoot.Enabled = false;
            }
            else
            {
                for (int i = 0; i < autos.Count; i++)
                {
                    string processName = autos[i];
                    ToolStripMenuItem item = new ToolStripMenuItem(processName + "  (点击移除)");
                    item.Click += delegate { ForgetProgram(processName); };
                    autoRoot.DropDownItems.Add(item);
                }
            }
            menu.Items.Add(autoRoot);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem settings = new ToolStripMenuItem("设置…");
            settings.Click += delegate { ShowSettings(); };
            menu.Items.Add(settings);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { ExitApp(); };
            menu.Items.Add(exit);

            _menu = menu;
            _notifyIcon.ContextMenuStrip = menu;
        }

        // ---------------- 动作 ----------------

        private void RememberCurrent()
        {
            string processName = _manager.RememberCurrentProgram();
            if (processName == null)
            {
                ShowBalloon("当前没有可记住的前台窗口。", ToolTipIcon.Info);
                return;
            }
            ShowBalloon("已记住 " + processName + "，之后打开该程序会继续置顶。", ToolTipIcon.Info);
        }

        private void ForgetProgram(string processName)
        {
            _manager.ForgetProgram(processName);
            ShowBalloon("已取消 " + processName + " 的自动置顶。", ToolTipIcon.Info);
        }

        // ---------------- 彻底卸载 ----------------

        /// <summary>清理配置/快捷方式/自启项并退出，随后由临时批处理删除 exe。返回 null 表示成功。</summary>
        private string UninstallApp()
        {
            string error = Uninstaller.RemoveLocalData();
            if (error != null) return error;

            _exiting = true;

            try
            {
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                    _settingsForm.Close();
            }
            catch { }

            try { _hotkey.Unregister(); } catch { }
            _notifyIcon.Visible = false;

            try { _manager.Dispose(); } catch { }
            try { _hotkey.Dispose(); } catch { }
            try { if (_menu != null) _menu.Dispose(); } catch { }
            try { _notifyIcon.Dispose(); } catch { }

            try
            {
                Uninstaller.ScheduleSelfDelete();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "无法安排自动删除程序本体，请手动删除：\r\n" +
                    Application.ExecutablePath + "\r\n\r\n" + ex.Message,
                    "Always On Top", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            ExitThread();
            return null;
        }

        private void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            Log.Write("TrayApp exiting");

            try
            {
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                    _settingsForm.Close();
            }
            catch { }

            try { _hotkey.Unregister(); } catch { }
            _notifyIcon.Visible = false;

            try { _manager.Dispose(); } catch { }
            try { _hotkey.Dispose(); } catch { }
            try { if (_menu != null) _menu.Dispose(); } catch { }
            try { _notifyIcon.Dispose(); } catch { }

            ExitThread();
        }

        // ---------------- 工具 ----------------

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "(无标题)";
            if (text.Length <= max) return text;
            return text.Substring(0, max - 1) + "…";
        }

    }
}
