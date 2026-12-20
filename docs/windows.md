# Windows 托盘

## 安装条件

- Windows 11 x64、.NET Framework 4.8 或更新版本、Windows PowerShell 5.1 或 PowerShell 7。构建使用系统自带的 C# 编译器。
- 已按[固件与本机绑定说明](build.md)部署并验证独立测试 EFI，图形菜单能分别手动启动两个系统。两端使用同一份私有 `profile.json`。
- 此实现只接受内部 NVMe 或 SATA 盘上的独立 GPT EFI 系统分区，要求 FAT32、没有额外的盘符或挂载目录。Windows 认定为启动盘或系统盘的磁盘会被排除。

## 构建与安装

把本机配置安全复制到当前用户的私有目录。以下示例假设文件位于 `%LOCALAPPDATA%\DualBootBridge\profile.json`。在仓库根目录用普通用户 PowerShell 运行。安装程序不访问 EFI。

~~~powershell
$binding = Join-Path $env:LOCALAPPDATA 'DualBootBridge\profile.json'
.\Windows\install.ps1 -ProfilePath $binding -StartAtLogin
~~~

这条命令先运行沙盒测试，检查内嵌配置和菜单，再安装并启动托盘。首次安装可省略 `-StartAtLogin`，之后可以在菜单里调整「登录时启动」。安装位置如下。

| 项目 | 位置 |
| --- | --- |
| 应用 | `%LOCALAPPDATA%\Programs\DualBoot Bridge\DualBootBridge.exe` |
| 开始菜单 | 当前用户的程序列表下的 `DualBoot Bridge` |
| 登录项 | 当前用户 `Software\Microsoft\Windows\CurrentVersion\Run` 下的 `DualBoot Bridge` |
| 私有构建、回退副本 | `%LOCALAPPDATA%\DualBootBridge\build` 和 `backups` |

只需编译时，使用 `.\Windows\build.ps1 -ProfilePath $binding`。只跑沙盒测试时使用 `.\Windows\build.ps1 -TestsOnly`。应用会嵌入本机配置，构建结果和备份都只应保存在本机。

## 第一次使用

1. 从开始菜单打开 DualBoot Bridge，或点击任务栏通知区域的蓝色双箭头。选择「查看下次启动目标…」，核对授权窗口中的程序路径。取消授权不会请求重启。
2. 如果已有待处理的请求，先确认是否仍需要它。没有请求时会显示常规启动 macOS，等待 5 分钟。
3. 在方便重启时，先保存工作，再选「重启到 macOS…」或「重启到 Windows…」。只有确认、授权并回读正确目标后，才会请求 Windows 正常重启。要稍后再重启，使用「下次启动」。
4. 确保固件实际经过已绑定的图形菜单，指定的系统应在 10 秒后进入。方向键可改选，回车立即进入。图形菜单读取并清除标记后，再次启动恢复常规规则。

如需在开始菜单底栏再放一个直接打开重启确认框的入口，见[可选的开始菜单按钮](start-button.md)。该功能依赖 Windhawk，默认安装托盘不会启用它。

## 核对目标 EFI

托盘常驻进程使用普通权限。每次查询、设置或取消目标时，会通过 UAC 临时启动同一个程序处理请求。该进程只接受固定操作，不能接收文件路径、执行任意程序或请求重启。托盘端只在回读结果与立即重启的目标一致时调用 Windows 的正常重启命令，不强制关闭应用。

客户端用 `DiskUUID` 匹配 GPT 分区 GUID，并交叉核对父盘型号、容量、分区类型、偏移、长度和卷标。它重新查询 Windows 卷 GUID 路径，核对该卷只有一个物理区段，且对应同一块盘的同一段空间。macOS 配置中的 `VolumeUUID` 与这个 Windows 路径无关。

写入前还需核对 `config.plist`、`Drivers/OpenCanopy.efi`、`DBMAP.BIN` 的 SHA-256 和映射结构。操作仅涉及[一次性标记](protocol.md)及其同目录临时文件，不改变其他引导文件、分区布局、BootOrder 或 BootNext。

| 现象 | 处理 |
| --- | --- |
| 找不到唯一目标或卷验证失败 | 检查本机配置、磁盘型号、挂载情况和 Windows 存储服务。不要借用系统默认 ESP。 |
| 文件校验失败 | 先核对引导配置和驱动是否有意更新。重新生成同一份绑定配置，再分别构建两个客户端。 |
| 无法识别已有标记 | 保留原文件，检查来源和完整字节。客户端不会覆盖或删除未知内容。 |
| 重启被取消，或固件直接进入了另一个启动项 | 从托盘查询并按需要取消指定。只有绑定的图形菜单能够消费该标记。 |

## 更新与移除

更新前从托盘选择「退出双系统切换」，重新执行安装命令。覆盖现有版本前会备份并验证旧程序，保留已有的登录项。回退时先退出托盘，再用安装程序显示的私有备份替换应用，核对备份对应的 EFI 版本。

如需移除，先查看是否有需要取消的目标，再退出托盘，运行以下命令。

~~~powershell
.\Windows\install.ps1 -Uninstall
~~~

此操作移除匹配的当前用户应用、快捷方式和登录项，并清理本程序已登记的可选链接。保留私有备份、本机配置、第三方组件文件及 EFI。若已在共享 Windhawk 实例中使用按钮，请先[移除对应样式](start-button.md)。若要回退固件，参阅[固件回退说明](build.md)。
