// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DualBootBridge
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            BootRuntime.Configure();
            if (args.Length == 2 && args[0] == "--worker") return (int)Storage.Execute(args[1]);
            bool macLink = Workflow.IsMacLink(args);
            if ((!macLink && args.Length > 1) || (args.Length == 1 && args[0] != "--tray" && args[0] != "--check"))
                return (int)Result.BadCommand;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--check")
            {
                try { Profile.Embedded(); }
                catch (Exception) { return (int)Result.Profile; }
                using (var menu = new TrayMenu(_ => { }, () => { }, () => { }))
                {
                    var ops = menu.Items.OfType<ToolStripMenuItem>().Where(m => m.Tag is Choice)
                        .Select(m => (Choice)m.Tag).ToArray();
                    if (!ops.SequenceEqual(Enum.GetValues(typeof(Choice)).Cast<Choice>())) return 2;
                }
                return 0;
            }
            if (Storage.IsAdmin())
            {
                MessageBox.Show("请从开始菜单以普通用户打开双系统切换。访问 EFI 时程序会单独请求授权。", "DualBoot Bridge");
                return 1;
            }
            bool first;
            if (macLink)
            {
                // Show the confirmation in the process that the shell brought to the foreground.
                using (var gate = new Mutex(true, @"Local\DualBootBridge.MacPrompt", out first))
                {
                    if (!first) return (int)Result.Busy;
                    try { TrayApp.ShowMacPrompt(); }
                    finally { gate.ReleaseMutex(); }
                }
                return 0;
            }
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DualBootBridge.ShowMenu", out first))
            {
                if (!first)
                {
                    if (args.Length == 0) wake.Set();
                    return 0;
                }
                using (var tray = new TrayApp(wake))
                {
                    if (args.Length == 0) wake.Set();
                    Application.Run(tray);
                }
            }
            return 0;
        }
    }

    internal sealed class TrayApp : ApplicationContext
    {
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr window);

        const string AppName = "DualBoot Bridge";
        const string Tip = "双系统切换  ·  点击选择 macOS 或 Windows";
        readonly Control dispatcher;
        readonly TrayMenu menu;
        readonly NotifyIcon icon;
        readonly Icon artwork;
        readonly RegisteredWaitHandle signal;
        bool busy;

        internal TrayApp(EventWaitHandle wake)
        {
            dispatcher = new Control();
            dispatcher.CreateControl();
            menu = new TrayMenu(Select, ToggleLogin, ExitThread);
            menu.Opening += (sender, args) => { if (busy) args.Cancel = true; };
            artwork = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            icon = new NotifyIcon { Icon = artwork, Text = Tip, ContextMenuStrip = menu, Visible = true };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) ShowMenu(); };
            signal = ThreadPool.RegisterWaitForSingleObject(wake, (state, timedOut) =>
            {
                try { dispatcher.BeginInvoke((Action)ShowMenu); }
                catch (InvalidOperationException) { /* Already exiting. */ }
            }, null, Timeout.Infinite, false);
        }

        void ShowMenu()
        {
            if (busy || menu.Visible) return;
            Point p = Cursor.Position;
            Rectangle work = Screen.FromPoint(p).WorkingArea;
            var size = menu.GetPreferredSize(Size.Empty);
            int x = Math.Max(work.Left, Math.Min(p.X, work.Right - size.Width));
            int y = p.Y + size.Height > work.Bottom ? p.Y - size.Height : p.Y;
            menu.Show(new Point(x, Math.Max(work.Top, y)));
            // Match the native notification area's right-click dismissal behaviour.
            SetForegroundWindow(menu.Handle);
            menu.Focus();
        }

        static void ToggleLogin()
        {
            try { Login.Enabled = !Login.Enabled; }
            catch (Exception e) { MessageBox.Show(e.Message, "无法更改登录项"); }
        }

        static Result AskWindows(string command)
        {
            // This process only asks the same EXE to read or write a known marker.
            var info = new ProcessStartInfo(Application.ExecutablePath, "--worker " + command)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var worker = Process.Start(info))
            {
                if (worker == null) return Result.Unexpected;
                worker.WaitForExit();
                return (Result)worker.ExitCode;
            }
        }

        static void RequestRestart()
        {
            // Do not force applications closed. Windows can still block/cancel the restart.
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
            };
            using (var restart = Process.Start(info))
            {
                if (restart == null) throw new InvalidOperationException();
                restart.WaitForExit();
                if (restart.ExitCode != 0) throw new InvalidOperationException();
            }
        }

        static bool Confirm(Choice action)
        {
            string os = action == Choice.RestartMac ? "macOS" : "Windows";
            return MessageBox.Show("请先保存工作。确认并通过管理员验证后，电脑将立即重启。\n\n" +
                "进入 OpenCore 后预选 " + os + "，等待 10 秒。方向键可改选，回车立即进入。\n\n" +
                "若系统重启被取消，已保存的选择会保留至下次启动。",
                "立即重启到 " + os + "？", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal static void ShowMacPrompt()
        {
            // No UI message loop is needed for the standalone, synchronous dialog.
            Perform(Choice.RestartMac, null).GetAwaiter().GetResult();
        }

        async void Select(Choice action)
        {
            if (busy) return;
            busy = true;
            try { await Perform(action, icon); }
            finally { busy = false; icon.Text = Tip; }
        }

        static async Task Perform(Choice action, NotifyIcon tray)
        {
            try
            {
                if (Workflow.Immediate(action) && !Confirm(action)) return;
                if (tray != null) tray.Text = "双系统切换  ·  正在核对启动目标";
                bool requested = false;
                Result? result;
                try
                {
                    Func<Result?> work = () => Workflow.Run(action, () => true, AskWindows, () =>
                    {
                        requested = true;
                        RequestRestart();
                    });
                    result = tray == null ? work() : await Task.Run(work);
                }
                catch (Win32Exception e)
                {
                    if (!requested && e.NativeErrorCode == 1223) return;
                    throw;
                }
                catch (InvalidOperationException)
                {
                    if (!requested) throw;
                    MessageBox.Show("目标已保存，但 Windows 未能重启。可以查看下次启动目标后再手动重启。", AppName);
                    return;
                }
                if (!result.HasValue) return;
                Result value = result.Value;
                if (!Workflow.IsTarget(value))
                {
                    MessageBox.Show(Workflow.Description(value) + "\n\n未请求重启。", "未能确认启动目标",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (Workflow.Immediate(action)) return;
                string title = action == Choice.Status ? "下次启动目标" :
                    action == Choice.Clear ? "已恢复常规启动" : "已保存，只在下次启动时生效";
                MessageBox.Show(Workflow.Description(value) + "\n\n当前电脑不会重启。请从已绑定的 OpenCore 启动。", title,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception e)
            {
                MessageBox.Show("请先查看下次启动目标，再决定是否重试。\n" + e.Message, AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                signal.Unregister(null);
                icon.Visible = false;
                icon.Dispose();
                menu.Dispose();
                artwork.Dispose();
                dispatcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
