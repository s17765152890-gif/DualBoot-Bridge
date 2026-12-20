// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DualBootBridge
{
    internal static class Login
    {
        const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "DualBoot Bridge";
        static string Entry { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        internal static bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                    return key != null && (key.GetValue(ValueName) as string) == Entry;
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    object current = key.GetValue(ValueName);
                    if (current != null && !String.Equals(current as string, Entry, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("已有另一个安装位置的登录项。请先核对原有设置。");
                    if (value) key.SetValue(ValueName, Entry, RegistryValueKind.String);
                    else key.DeleteValue(ValueName, false);
                }
            }
        }
    }

    internal sealed class MenuStyle : ToolStripProfessionalRenderer
    {
        internal readonly Color Background, Fore, Secondary, Highlight, Border, Accent;
        internal MenuStyle()
        {
            bool dark = Convert.ToInt32(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 1)) == 0;
            Background = dark ? Color.FromArgb(33, 35, 40) : Color.FromArgb(250, 251, 253);
            Fore = dark ? Color.FromArgb(246, 247, 250) : Color.FromArgb(24, 31, 46);
            Secondary = dark ? Color.FromArgb(185, 195, 213) : Color.FromArgb(78, 93, 117);
            Highlight = dark ? Color.FromArgb(53, 63, 81) : Color.FromArgb(225, 236, 252);
            Border = dark ? Color.FromArgb(69, 73, 82) : Color.FromArgb(214, 220, 231);
            Accent = dark ? Color.FromArgb(117, 203, 255) : Color.FromArgb(12, 87, 183);
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Background);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Border))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var pen = new Pen(Border))
                e.Graphics.DrawLine(pen, 12, e.Item.Height / 2, e.Item.Width - 12, e.Item.Height / 2);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using (var brush = new SolidBrush(Highlight))
                e.Graphics.FillRectangle(brush, 4, 1, e.Item.Width - 8, e.Item.Height - 2);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Color color = !e.Item.Enabled ? Secondary : e.Item.Selected ? Accent : Fore;
            Rectangle area = new Rectangle(e.TextRectangle.X, 0,
                e.Item.Width - e.TextRectangle.X - 8, e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, area, color, TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Image == null) return;
            var r = e.ImageRectangle;
            r.X += Math.Max(2, r.Width / 6);
            r.Y = (e.Item.Height - r.Height) / 2;
            e.Graphics.DrawImage(e.Image, r);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            r.X += Math.Max(2, r.Width / 6);
            r.Y = (e.Item.Height - r.Height) / 2;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Accent, Math.Max(2f, r.Height / 8f)))
            {
                e.Graphics.DrawLines(pen, new[] {
                    new Point(r.X + r.Width / 7, r.Y + r.Height / 2),
                    new Point(r.X + r.Width * 2 / 5, r.Y + r.Height * 3 / 4),
                    new Point(r.X + r.Width * 6 / 7, r.Y + r.Height / 4) });
            }
        }
    }

    internal sealed class TrayMenu : ContextMenuStrip
    {
        readonly Action<Choice> execute;
        readonly ToolStripMenuItem login;
        readonly Font heading, normal;
        readonly MenuStyle style;
        readonly int pixels;
        readonly Bitmap logo;

        internal TrayMenu(Action<Choice> command, Action toggleLogin, Action quit)
        {
            execute = command;
            style = new MenuStyle();
            if (!SystemInformation.HighContrast) Renderer = style;
            using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
                pixels = Math.Max(16, (int)Math.Round(screen.DpiY * 17.0 / 96));
            normal = new Font("Microsoft YaHei UI", 10f);
            heading = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            Font = normal;
            ImageScalingSize = new Size(pixels, pixels);
            ShowImageMargin = true;
            Padding = new Padding(1, 6, 1, 6);
            logo = Artwork.Draw(pixels);
            Section("双系统切换   ·   常规启动 macOS  5 分钟", logo);
            AddAction("重启到 macOS…", Choice.RestartMac, "\uE72B");
            AddAction("重启到 Windows…", Choice.RestartWindows, "\uE72C");
            Items.Add(new ToolStripSeparator());
            Section("只设置下次   ·   现在不重启", null);
            AddAction("下次启动 macOS", Choice.NextMac, "\uE7F8");
            AddAction("下次启动 Windows", Choice.NextWindows, "window");
            Items.Add(new ToolStripSeparator());
            AddAction("查看下次启动目标…", Choice.Status, "\uE946");
            AddAction("取消一次性指定", Choice.Clear, "\uE711");
            Items.Add(new ToolStripSeparator());
            login = Row("登录时启动", null);
            login.Click += delegate { toggleLogin(); };
            Row("退出双系统切换", Symbol("\uE7E8")).Click += delegate { quit(); };
            Opening += delegate { login.Checked = Login.Enabled; };
        }

        Bitmap Symbol(string glyph)
        {
            if (SystemInformation.HighContrast) return null;
            Bitmap image = new Bitmap(pixels, pixels);
            using (Graphics g = Graphics.FromImage(image))
            using (var font = new Font("Segoe MDL2 Assets", pixels * 0.82f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(style.Secondary))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                if (glyph == "window")
                {
                    int gap = Math.Max(1, pixels / 12);
                    int side = (pixels * 3 / 4 - gap) / 2;
                    int start = (pixels - 2 * side - gap) / 2;
                    for (int j = 0; j < 4; j++)
                        g.FillRectangle(brush, start + j % 2 * (side + gap),
                            start + j / 2 * (side + gap), side, side);
                }
                else
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(glyph, font, brush, new RectangleF(0, 0, pixels, pixels), fmt);
                }
            }
            return image;
        }

        ToolStripMenuItem Row(string text, Image icon)
        {
            var item = new ToolStripMenuItem(text, icon);
            item.Padding = new Padding(4, pixels / 3, pixels, pixels / 3);
            Items.Add(item);
            return item;
        }

        void Section(string text, Image icon)
        {
            var label = Row(text, icon);
            label.Font = heading;
            label.Enabled = false;
        }

        void AddAction(string text, Choice choice, string glyph)
        {
            var command = Row(text, Symbol(glyph));
            command.Tag = choice;
            command.Click += delegate { execute(choice); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                foreach (ToolStripItem item in Items)
                    if (item.Image != null) item.Image.Dispose();
                normal.Dispose();
                heading.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
