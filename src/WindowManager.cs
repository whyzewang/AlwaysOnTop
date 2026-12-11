using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    internal class PinInfo
    {
        public IntPtr Hwnd;
        public string Title;
        public string ProcessName;
    }

    /// <summary>
    /// 负责置顶状态、窗口事件监听、自动置顶与周期重申。
    /// 所有方法都在 UI 线程上调用。
    /// </summary>
    internal class WindowManager : IDisposable
    {
        private readonly Config _config;
        private readonly Dictionary<IntPtr, PinInfo> _pinned = new Dictionary<IntPtr, PinInfo>();
        private readonly HashSet<IntPtr> _suppressed = new HashSet<IntPtr>();
        private readonly NativeMethods.WinEventDelegate _winEventDelegate;
        private readonly IntPtr _foregroundHook;
        private readonly IntPtr _showHook;
        private readonly IntPtr _destroyHook;
        private readonly Timer _reassertTimer;
        private readonly uint _ownPid;
        private IntPtr _lastForeground;
        private bool _disposed;

        public event EventHandler StateChanged;
        public event Action<string> ErrorOccurred;

        public WindowManager(Config config)
        {
            _config = config;
            _ownPid = (uint)Process.GetCurrentProcess().Id;
            _winEventDelegate = OnWinEvent;

            IntPtr initialForeground = NativeMethods.GetForegroundWindow();
            if (IsUsableTarget(initialForeground)) _lastForeground = initialForeground;

            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _showHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_SHOW, NativeMethods.EVENT_OBJECT_SHOW,
                IntPtr.Zero, _winEventDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _destroyHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_DESTROY, NativeMethods.EVENT_OBJECT_DESTROY,
                IntPtr.Zero, _winEventDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _reassertTimer = new Timer();
            _reassertTimer.Interval = 5000;
            _reassertTimer.Tick += OnReassertTick;

            Log.Write("WindowManager started. foregroundHook=" + Log.Hwnd(_foregroundHook) +
                " showHook=" + Log.Hwnd(_showHook) +
                " destroyHook=" + Log.Hwnd(_destroyHook) +
                " initialForeground=" + Log.Hwnd(_lastForeground));
        }

        // ---------------- 公共接口 ----------------

        public List<PinInfo> GetPinnedSnapshot()
        {
            return new List<PinInfo>(_pinned.Values);
        }

        public List<string> GetAutoPinSnapshot()
        {
            return new List<string>(_config.AutoPin);
        }

        /// <summary>置顶或取消前台窗口。</summary>
        public void ToggleForeground()
        {
            IntPtr hwnd = GetTargetWindow();
            if (hwnd == IntPtr.Zero)
            {
                Log.Write("Toggle: no usable target window");
                return;
            }

            Log.Write("Toggle: hwnd=" + Log.Hwnd(hwnd) +
                " class=" + GetClassName(hwnd) +
                " title=\"" + GetTitle(hwnd) + "\"" +
                " process=" + GetProcessName(hwnd));

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            bool isTopMost = (exStyle & NativeMethods.WS_EX_TOPMOST) != 0;

            if (isTopMost || _pinned.ContainsKey(hwnd)) Unpin(hwnd);
            else Pin(hwnd);
        }

        public bool Pin(IntPtr hwnd)
        {
            bool ok = PinCore(hwnd, true);
            Log.Write("Pin: hwnd=" + Log.Hwnd(hwnd) + " ok=" + ok);
            if (ok)
            {
                UpdateTimer();
                RaiseStateChanged();
            }
            return ok;
        }

        public void Unpin(IntPtr hwnd)
        {
            bool tracked = _pinned.ContainsKey(hwnd);
            bool ok = SetTopMostQuiet(hwnd, false);
            Log.Write("Unpin: hwnd=" + Log.Hwnd(hwnd) + " tracked=" + tracked + " ok=" + ok);

            if (tracked)
            {
                PinInfo info = _pinned[hwnd];
                _pinned.Remove(hwnd);
                SetBorder(hwnd, NativeMethods.DWMWA_COLOR_DEFAULT);

                // 如果该程序在自动置顶清单里，记录本次手动取消，
                // 避免它再次被自动钉住（窗口关闭后自动解除记录）。
                if (info.ProcessName != null && _config.AutoPin.Contains(info.ProcessName))
                {
                    _suppressed.Add(hwnd);
                }

                UpdateTimer();
                RaiseStateChanged();
            }
        }

        /// <summary>把前台窗口所属程序加入自动置顶清单并立即置顶。</summary>
        public string RememberCurrentProgram()
        {
            IntPtr hwnd = GetTargetWindow();
            if (hwnd == IntPtr.Zero)
            {
                Log.Write("Remember: no usable target window");
                return null;
            }

            string processName = GetProcessName(hwnd);
            if (processName == null) return null;

            Log.Write("Remember: process=" + processName + " hwnd=" + Log.Hwnd(hwnd) +
                " title=\"" + GetTitle(hwnd) + "\"");

            _config.AutoPin.Add(processName);
            _config.Save();
            _suppressed.Remove(hwnd);

            if (!_pinned.ContainsKey(hwnd))
            {
                if (PinCore(hwnd, true)) UpdateTimer();
            }
            RaiseStateChanged();
            return processName;
        }

        public void ForgetProgram(string processName)
        {
            if (processName == null) return;

            _config.AutoPin.Remove(processName);
            _config.Save();

            List<IntPtr> toUnpin = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, PinInfo> pair in _pinned)
            {
                string name = pair.Value.ProcessName;
                if (name != null &&
                    string.Equals(name, processName, StringComparison.OrdinalIgnoreCase))
                {
                    toUnpin.Add(pair.Key);
                }
            }
            for (int i = 0; i < toUnpin.Count; i++)
            {
                Unpin(toUnpin[i]);
            }
            RaiseStateChanged();
        }

        /// <summary>启动时扫描一次，把已经打开的匹配程序置顶。</summary>
        public void AutoPinScan()
        {
            if (_config.AutoPin.Count == 0) return;

            List<IntPtr> windows = new List<IntPtr>();
            NativeMethods.EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                windows.Add(hwnd);
                return true;
            }, IntPtr.Zero);

            bool changed = false;
            for (int i = 0; i < windows.Count; i++)
            {
                if (MaybeAutoPinCore(windows[i])) changed = true;
            }

            if (changed)
            {
                UpdateTimer();
                RaiseStateChanged();
            }
        }

        /// <summary>按当前配置重刷所有已置顶窗口的边框（颜色/开关变更后调用）。</summary>
        public void ReapplyBorders()
        {
            uint color = _config.ShowBorder
                ? unchecked((uint)_config.BorderColor)
                : NativeMethods.DWMWA_COLOR_DEFAULT;

            List<IntPtr> handles = new List<IntPtr>(_pinned.Keys);
            for (int i = 0; i < handles.Count; i++)
            {
                IntPtr hwnd = handles[i];
                if (NativeMethods.IsWindow(hwnd)) SetBorder(hwnd, color);
            }
        }

        /// <summary>取“当前目标窗口”的进程名，供设置窗口“添加当前前台程序”使用。</summary>
        public string GetTargetProcessName()
        {
            IntPtr hwnd = GetTargetWindow();
            if (hwnd == IntPtr.Zero) return null;
            return GetProcessName(hwnd);
        }

        /// <summary>整体替换自动置顶清单：移除不再需要的程序并置顶新增程序。</summary>
        public void ApplyAutoPinSet(HashSet<string> newSet)
        {
            HashSet<string> oldSet = new HashSet<string>(
                _config.AutoPin, StringComparer.OrdinalIgnoreCase);

            _config.AutoPin.Clear();
            if (newSet != null)
            {
                foreach (string name in newSet)
                {
                    string normalized = Config.NormalizeProcessName(name);
                    if (normalized != null) _config.AutoPin.Add(normalized);
                }
            }
            _config.Save();

            // 设置窗口的改动视为用户明确意图，清掉此前的手动取消记录。
            _suppressed.Clear();

            List<IntPtr> toUnpin = new List<IntPtr>();
            foreach (KeyValuePair<IntPtr, PinInfo> pair in _pinned)
            {
                string processName = pair.Value.ProcessName;
                if (processName != null &&
                    oldSet.Contains(processName) &&
                    !_config.AutoPin.Contains(processName))
                {
                    toUnpin.Add(pair.Key);
                }
            }
            for (int i = 0; i < toUnpin.Count; i++)
            {
                Unpin(toUnpin[i]);
            }

            AutoPinScan();
            RaiseStateChanged();
        }

        /// <summary>退出时恢复所有置顶窗口与边框。</summary>
        public void Shutdown()
        {
            List<IntPtr> handles = new List<IntPtr>(_pinned.Keys);
            for (int i = 0; i < handles.Count; i++)
            {
                IntPtr hwnd = handles[i];
                if (NativeMethods.IsWindow(hwnd))
                {
                    SetTopMostQuiet(hwnd, false);
                    SetBorder(hwnd, NativeMethods.DWMWA_COLOR_DEFAULT);
                }
            }
            _pinned.Clear();
            _suppressed.Clear();
            UpdateTimer();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Shutdown();

            _reassertTimer.Stop();
            _reassertTimer.Dispose();

            if (_foregroundHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_foregroundHook);
            if (_showHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_showHook);
            if (_destroyHook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_destroyHook);

            GC.SuppressFinalize(this);
        }

        // ---------------- 内部实现 ----------------

        private bool PinCore(IntPtr hwnd, bool reportError)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (!NativeMethods.IsWindow(hwnd)) return false;
            if (_pinned.ContainsKey(hwnd)) return false;

            bool ok = reportError ? SetTopMost(hwnd, true) : SetTopMostQuiet(hwnd, true);
            if (!ok) return false;

            _suppressed.Remove(hwnd);

            PinInfo info = new PinInfo();
            info.Hwnd = hwnd;
            info.Title = GetTitle(hwnd);
            info.ProcessName = GetProcessName(hwnd);
            _pinned[hwnd] = info;

            if (_config.ShowBorder)
            {
                SetBorder(hwnd, unchecked((uint)_config.BorderColor));
            }
            else
            {
                SetBorder(hwnd, NativeMethods.DWMWA_COLOR_DEFAULT);
            }
            return true;
        }

        private bool MaybeAutoPinCore(IntPtr hwnd)
        {
            if (_config.AutoPin.Count == 0) return false;
            if (hwnd == IntPtr.Zero) return false;
            if (_pinned.ContainsKey(hwnd) || _suppressed.Contains(hwnd)) return false;
            if (IsOwnWindow(hwnd)) return false;
            if (!NativeMethods.IsWindowVisible(hwnd)) return false;
            if (NativeMethods.GetWindowTextLength(hwnd) == 0) return false;

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return false;

            // 只处理顶层窗口，排除按钮、标签等子控件窗口。
            int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
            if ((style & NativeMethods.WS_CHILD) != 0) return false;

            string processName = GetProcessName(hwnd);
            if (processName == null) return false;
            if (!_config.AutoPin.Contains(processName)) return false;

            return PinCore(hwnd, false);
        }

        private bool SetTopMost(IntPtr hwnd, bool topMost)
        {
            bool ok = SetTopMostQuiet(hwnd, topMost);
            if (!ok)
            {
                int error = Marshal.GetLastWin32Error();
                Log.Write("SetWindowPos failed: hwnd=" + Log.Hwnd(hwnd) +
                    " topMost=" + topMost + " error=" + error);
                ReportError("无法" + (topMost ? "置顶" : "取消置顶") +
                    "该窗口（错误代码 " + error +
                    "）。若目标程序以管理员身份运行，请也以管理员身份运行本工具。");
            }
            return ok;
        }

        private static bool SetTopMostQuiet(IntPtr hwnd, bool topMost)
        {
            if (!NativeMethods.IsWindow(hwnd)) return false;

            IntPtr insertAfter = topMost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST;
            return NativeMethods.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        private static void SetBorder(IntPtr hwnd, uint color)
        {
            try
            {
                int value = unchecked((int)color);
                NativeMethods.DwmSetWindowAttribute(
                    hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref value, 4);
            }
            catch
            {
                // 旧系统或不支持 DWM 边框的窗口：忽略。
            }
        }

        private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;

            if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
            {
                if (IsUsableTarget(hwnd)) _lastForeground = hwnd;
            }

            if (eventType == NativeMethods.EVENT_OBJECT_DESTROY)
            {
                if (_lastForeground == hwnd) _lastForeground = IntPtr.Zero;

                bool removedPinned = _pinned.Remove(hwnd);
                _suppressed.Remove(hwnd);
                if (removedPinned)
                {
                    UpdateTimer();
                    RaiseStateChanged();
                }
                return;
            }

            if (_config.AutoPin.Count == 0) return;
            if (MaybeAutoPinCore(hwnd))
            {
                UpdateTimer();
                RaiseStateChanged();
            }
        }

        private void OnReassertTick(object sender, EventArgs e)
        {
            bool changed = false;
            List<IntPtr> handles = new List<IntPtr>(_pinned.Keys);

            for (int i = 0; i < handles.Count; i++)
            {
                IntPtr hwnd = handles[i];

                if (!NativeMethods.IsWindow(hwnd))
                {
                    _pinned.Remove(hwnd);
                    _suppressed.Remove(hwnd);
                    changed = true;
                    continue;
                }

                int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                if ((exStyle & NativeMethods.WS_EX_TOPMOST) == 0)
                {
                    SetTopMostQuiet(hwnd, true);
                }
            }

            if (changed) RaiseStateChanged();
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            if (_pinned.Count > 0)
            {
                if (!_reassertTimer.Enabled) _reassertTimer.Start();
            }
            else
            {
                if (_reassertTimer.Enabled) _reassertTimer.Stop();
            }
        }

        private bool IsOwnWindow(IntPtr hwnd)
        {
            uint pid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            return pid == _ownPid;
        }

        /// <summary>
        /// 获取要操作的目标窗口：优先当前前台窗口；若前台是本工具的菜单/任务栏等，
        /// 则回退到最近一次正常的外部前台窗口。
        /// </summary>
        public IntPtr GetTargetWindow()
        {
            IntPtr current = NativeMethods.GetForegroundWindow();
            if (IsUsableTarget(current)) return current;

            if (_lastForeground != IntPtr.Zero && NativeMethods.IsWindow(_lastForeground))
                return _lastForeground;

            return IntPtr.Zero;
        }

        private bool IsUsableTarget(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (IsOwnWindow(hwnd)) return false;
            if (IsShellWindow(hwnd)) return false;
            if (NativeMethods.GetWindowTextLength(hwnd) == 0) return false;
            return true;
        }

        private static bool IsShellWindow(IntPtr hwnd)
        {
            string className = GetClassName(hwnd);
            return className == "Shell_TrayWnd" ||
                   className == "Shell_SecondaryTrayWnd" ||
                   className == "Progman" ||
                   className == "WorkerW" ||
                   className == "NotifyIconOverflowWindow" ||
                   className == "TopLevelWindowForOverflowXamlIsland";
        }

        private static string GetClassName(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string GetTitle(IntPtr hwnd)
        {
            int length = NativeMethods.GetWindowTextLength(hwnd);
            if (length <= 0) return string.Empty;

            StringBuilder sb = new StringBuilder(length + 1);
            NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string GetProcessName(IntPtr hwnd)
        {
            uint pid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return null;

            try
            {
                Process process = Process.GetProcessById((int)pid);
                string name = process.ProcessName;
                if (string.IsNullOrEmpty(name)) return null;

                name = name.ToLowerInvariant();
                if (!name.EndsWith(".exe", StringComparison.Ordinal)) name += ".exe";
                return name;
            }
            catch
            {
                return null;
            }
        }

        private void RaiseStateChanged()
        {
            EventHandler handler = StateChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void ReportError(string message)
        {
            Action<string> handler = ErrorOccurred;
            if (handler != null) handler(message);
        }
    }
}
