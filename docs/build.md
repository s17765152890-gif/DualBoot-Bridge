# 构建与回退

适用环境为 Intel Mac、Xcode 或相应开发工具、系统 Python 3、macOS 13 以上和 OpenCore 1.0.9 X64。菜单程序采用本地临时签名，依赖本机生成的配置。请勿共享构建出的应用包、私有配置和备份。

## 1. 准备可恢复的测试环境

1. 先确认备用引导能启动。备份整个测试 EFI 目录，记录每个文件的 SHA-256。保持其他系统 ESP 及固件启动顺序不变，先用一次性启动菜单试运行。
2. 确认 OpenCore 原本就能列出并手动启动两个系统。此实现针对未启用 Vault 的独立测试 ESP。需要保留 Vault 的环境不适用。
3. 仅在测试配置的副本中准备以下设置，使用同版 ocvalidate 验证。超时按菜单出现后的秒数计算。固件可能在菜单前已经开始计时，启用 5 分钟超时时要特别核对固件看门狗。

| 路径 | 取值 |
| --- | --- |
| Misc / Boot / ShowPicker | true |
| Misc / Boot / PickerMode | External |
| Misc / Boot / Timeout | 300 |
| Misc / Boot / HideAuxiliary | true |
| Misc / Debug / DisableWatchDog | true |
| UEFI / Drivers | 启用 OpenCanopy.efi 并配齐资源 |

图形菜单内的 300 秒和 10 秒定义在 Firmware/Bridge.c。修改常规时间时也要同步配置的 Timeout 和客户端提示。内置文本选择器不具备此扩展的一次性指令处理能力。

## 2. 编译固件模块

准备干净的 OpenCorePkg 源码工作副本，使用提交 aefb7a23c0a5a7f55b2bd895e328d09d77961feb。按上游构建说明准备匹配的 Acidanthera UDK、子模块、BaseTools、NASM 和 mtoc。在本项目根目录运行集成脚本。OC_PKG 指向包含 Platform/OpenCanopy 的工作副本，脚本会修改该副本。

~~~sh
python3 Firmware/integrate.py "$OC_PKG"
~~~

在上游已经初始化好的 UDK 工作区中编译。示例使用 XCODE5 工具链。

~~~sh
build -a X64 -b RELEASE -t XCODE5 -p OpenCorePkg/OpenCorePkg.dsc \
  -m OpenCorePkg/Platform/OpenCanopy/OpenCanopy.inf
~~~

集成脚本同时支持原版和已加入本地动态背景的 OpenCanopy 源码。脚本遇到不匹配的源码会停止。源码里的背景资源和固件倒计时互相独立。

## 3. 绑定本机分区

用 diskutil list 和 diskutil info 分别确认三个物理分区的 Disk / Partition UUID，参阅[映射说明](protocol.md)。单独准备私有暂存目录，包含已验证的 OC/config.plist 和 OC/Drivers/OpenCanopy.efi。使用绝对路径，保持目标 ESP 未挂载。在本项目根目录执行。

~~~sh
python3 macOS/profile.py "$TEST_ESP" "$MAC_CONTAINER_GPT" "$WINDOWS_ESP" "$PRIVATE/OC"
bash macOS/build.sh "$PRIVATE/profile.json" "$PRIVATE/DualBoot Bridge.app"
~~~

profile.py 会在暂存目录新增 OC/DBMAP.BIN 和同级上层的 profile.json。构建脚本会验证菜单动作和权限脚本，拒绝覆盖已有应用。确认程序和映射无误后，备份并校验原 EFI，再只向对应测试 ESP 部署 DBMAP.BIN、config.plist 和最后的 Drivers/OpenCanopy.efi。重新挂载后逐文件比对，确认其他内容没有变化。把应用复制到个人 Applications 目录再启动。更换驱动或调整配置后需要重新生成本机配置和应用。

## 4. 验证和回退

第一次使用「下次启动 Windows」和「查看下次启动目标」核对标记，再试取消。一切正常后测试完整倒计时、手动改选、进入两个系统以及下一次回到常规默认。若有任何异常，先通过备用引导进入系统。

恢复前退出菜单应用并关闭它的登录项。还原已备份的原驱动和 config.plist，删除本次新加的 DBMAP.BIN 和已确认属于本项目的 DBNEXT.TXT。核对整份备份清单，避免覆盖之后的其他独立修改。
