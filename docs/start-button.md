# 可选的开始菜单按钮

按 Win 键，在「设置」和「电源」之间悬停双箭头，可以看到「重启到 macOS」。点击后，Windows 可能先询问是否允许「开始」切换到 DualBoot Bridge。核对应用名，再确认重启并通过管理员验证。选「否」会关闭确认框。

![底栏中的双箭头](windows-start.png)

Windows 的[开始菜单文件夹设置](https://learn.microsoft.com/windows/apps/develop/settings/settings-common#personalization---start---folders)列出了九个固定入口。此按钮由第三方 [Windhawk](https://windhawk.net/) 的 [Windows 11 Start Menu Styler](https://windhawk.net/mods/windows-11-start-menu-styler) 添加到现有列表的末尾。原来的「重启」命令和系统文件夹开关保持不变。

## 适用范围

在 Windows 11 的新版开始菜单上试用，使用 Windhawk 1.7.3 便携版和 Windows 11 Start Menu Styler 1.8。开始菜单中已开启「设置、文件资源管理器、下载」。其他布局、未开启任何文件夹、切换主题或系统更新可能影响按钮。先确认可以从托盘查询目标 EFI。托盘不依赖此组件。

Windhawk 会将主题组件加载到开始菜单进程。只在接受这一点的电脑上启用。请保留已有主题配置的副本，避免覆盖其他样式。

## 启用

1. 完成[托盘安装](windows.md)。在仓库根目录使用普通 PowerShell 执行下方命令，为当前用户登记链接。

~~~powershell
.\Windows\start-button.ps1 -Enable
~~~

2. 从[官方发布页](https://github.com/ramensoftware/windhawk/releases)获取 Windhawk。使用独立便携版时，将全局进程排除列表设为 `*`，仅在包含列表中填入本机 `StartMenuExperienceHost.exe` 的完整路径。以下命令可读取该路径。如果使用已有的共享版本，保留原有全局设置。

~~~powershell
(Get-Process -Name StartMenuExperienceHost).Path
~~~

3. 安装 Windows 11 Start Menu Styler。在该模块的高级选项中，仅使用自定义包含列表，填入 `StartMenuExperienceHost.exe`。不需要为搜索窗口安装样式。
4. 按[样式文件](../Windows/start-menu-style.json)添加一条自定义规则。目标为 `StartDocked.AppListView#NavigationPanePlacesListView`，样式为 JSON 中解码后的 `Footer:=` 整行。若之前已有自定义规则，请用新序号追加。如果原有主题已占用同一列表的 Footer，请先处理冲突。
5. 保存后重新打开开始菜单，确认原有按钮仍能使用。先点击双箭头，在 DualBoot Bridge 确认框选「否」，再择时测试真正的重启。

以下命令只打印可直接粘贴到样式输入框的内容。

~~~powershell
$style = Get-Content -LiteralPath .\Windows\start-menu-style.json -Encoding UTF8 -Raw | ConvertFrom-Json
$style.'controlStyles[0].target'
$style.'controlStyles[0].styles[0]'
~~~

## 登录时加载

便携组件与托盘的登录项相互独立。若使用本项目专用的便携版本，可选安装在 `%LOCALAPPDATA%\Programs\DualBoot Bridge\StartButton\Windhawk`。确认该实例只包含上述主题，且全局范围仅为开始菜单。以下命令校验便携模式、签名和范围后，在当前用户的启动文件夹里添加 `DualBoot Bridge - Start.lnk`，以 `-tray-only` 启动。

~~~powershell
.\Windows\start-button.ps1 -Enable -StartPortableAtLogin
~~~

## 链接与回退

此链接使用 `dualbootbridge://restart/macos`。其他应用或网页也可能请求打开它。程序只接受这个固定地址，始终先显示重启确认框，默认选择「否」。收到链接时不直接写入 EFI、不直接重启，也不接受 URL 传入的文件路径或其他启动目标。如果不是本人刚刚发起的操作，选择「否」。

如需移除，使用共享 Windhawk 实例的用户先删除对应的 Footer 规则，保留其他样式。然后在仓库根目录执行下方命令。

~~~powershell
.\Windows\start-button.ps1 -Disable
~~~

命令会撤销匹配的本用户协议注册。若有专用的登录快捷方式，还会退出对应的便携组件并移除该快捷方式。托盘、EFI 和 Windows 自带的文件夹设置保持原样。未注册登录快捷方式的独立便携实例可从 Windhawk 菜单手动退出。
