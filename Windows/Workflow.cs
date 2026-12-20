// SPDX-License-Identifier: BSD-3-Clause
using System;

namespace DualBootBridge
{
    internal enum Choice { RestartMac, RestartWindows, NextMac, NextWindows, Status, Clear }

    internal static class Workflow
    {
        // Shell links may also originate outside Start. They can only open this one prompt.
        internal static bool IsMacLink(string[] args)
        {
            return args.Length == 2 && args[0] == "--open" &&
                String.Equals(args[1], "dualbootbridge://restart/macos", StringComparison.Ordinal);
        }

        internal static string Command(Choice action)
        {
            switch (action)
            {
                case Choice.RestartMac:
                case Choice.NextMac: return "mac";
                case Choice.RestartWindows:
                case Choice.NextWindows: return "win";
                case Choice.Clear: return "clear";
                case Choice.Status: return "status";
                default: throw new ArgumentOutOfRangeException("action");
            }
        }

        internal static bool Immediate(Choice action)
        {
            return action == Choice.RestartMac || action == Choice.RestartWindows;
        }

        internal static string Description(Result value)
        {
            switch (value)
            {
                case Result.Normal: return "macOS  ·  常规启动，等待 5 分钟";
                case Result.Mac: return "macOS  ·  一次性指定，等待 10 秒";
                case Result.Windows: return "Windows  ·  一次性指定，等待 10 秒";
                case Result.Profile: return "本机绑定信息无效，请重新生成本机版。";
                case Result.Disk: return "找不到唯一匹配的测试 EFI。请检查分区标识、容量、位置和硬盘型号。";
                case Result.Volume: return "无法确认 FAT32 卷和物理分区的对应关系。请检查卷标，并移除额外的临时挂载点。";
                case Result.Binding: return "引导配置、OpenCanopy 驱动或系统映射文件和绑定版本不一致。请先核对更新。";
                case Result.Marker: return "已有无法识别的启动标记，已保留原文件。请检查 EFI\\OC\\DBNEXT.TXT。";
                case Result.Changed: return "两次检查的结果不同，请重新查看下次启动目标。";
                case Result.NotAdmin:
                case Result.Permission: return "无法访问测试 EFI。请确认 Windows 管理员授权。";
                case Result.Io: return "文件读写或回读失败，请先查看下次启动目标。";
                case Result.Busy: return "其他进程正在处理请求，请稍后再试。";
                case Result.Storage: return "Windows 存储服务未能提供分区信息。";
                default: return "未收到可验证的结果，请查看下次启动目标。";
            }
        }

        internal static bool IsTarget(Result value)
        {
            return value == Result.Normal || value == Result.Mac || value == Result.Windows;
        }

        // Keep the privileged step independent from the normal user session restart.
        internal static Result? Run(Choice action, Func<bool> confirm, Func<string, Result> worker, Action restart)
        {
            string command = Command(action);
            if (Immediate(action) && !confirm()) return null;
            Result result = worker(command);
            if (!IsTarget(result)) return result;
            if (command != "status" && result != Requests.Target(command)) return Result.Changed;
            if (Immediate(action)) restart();
            return result;
        }
    }
}
