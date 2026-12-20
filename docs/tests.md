# 测试与实机验收

## 无磁盘写入的单元测试

在仓库根目录运行。测试只在内存和临时目录中执行。

~~~sh
python3 -B tests/test_helper.py -v
bash tests/picker.sh
~~~

Python 用临时目录和磁盘信息替身验证请求、回读、撤销、损坏数据、分区不匹配和校验失败。C 测试从 Bridge.c 提取实际选择逻辑，用主机端文件协议替身模拟删除警告、删除后文件仍存在、多个相同目标、安装器、外接盘和启动返回。需要支持 AddressSanitizer 与 UndefinedBehaviorSanitizer 的 Clang。构建 macOS 应用时额外检查所有菜单动作、打包资源指纹和管理员脚本语法，不实际重启。

## 固件验证方法

在 QEMU 与 OVMF 中使用独立的三个合成 GPT 磁盘镜像。只附加镜像，不直通物理磁盘。第一个镜像装 OpenCore 1.0.9，后两个分别放入如下测试程序。映射文件仅填合成 GPT 分区 GUID。

| 模拟入口 | 识别路径 | 可见结果 |
| --- | --- | --- |
| macOS | System/Library/CoreServices/boot.efi | OpenShell 命令提示符 |
| Windows | EFI/Microsoft/Boot/bootmgfw.efi | KeyTester 收到测试按键 |

检查项目包括交换枚举顺序、两种一次性目标、删除后的磁盘状态、空格展开、恢复项手动模式、方向键改选和错误映射。分别编译普通 OpenCanopy 和带本地动态背景的构建。检查屏幕上的选中图标、计时和最终程序，不能只根据倒计时画面判断系统已经启动。

5 分钟用例要按真实时间完整运行。样例配置中看门狗开启时，测试虚拟机曾在最后几秒退出。让测试配置与实际配置一致，核对 DisableWatchDog 和串口中的 Watchdog status 后重试。普通开机和手动改选的完整计时均需独立验证。

## 实机边界

模拟程序只验证固件交接，不代表已经通过真实 APFS、Windows Boot Manager、登录、远程控制或主板冷启动测试。首次实机试用请在电脑附近操作，记录默认目标、菜单等待时间、启动入口和第二次启动时标记是否已消耗。保留可独立启动的备用 EFI。

## 本次验证记录

- 1920 × 1080 下交换了两个模拟系统的枚举顺序。没有指定目标时，菜单选中 macOS，计时从约 5 分钟走到最后 4 秒，随后出现 OpenShell 提示符。
- 3840 × 2160 下指定 Windows，倒计时后进入 KeyTester 并收到测试键。另一轮中按左键改选 macOS 后，计时回到 5 分钟。展开维护项目会显示 Manual selection，返回系统后重新计时。
- 1280 × 720 下指定 macOS，再用右键改选 Windows。从 05:00 走到 00:03 后自动进入 KeyTester，并收到测试键。虚拟磁盘中未留下一次性标记。
- 原版 OpenCanopy 加扩展与动态背景加扩展均通过编译。长测使用动态背景构建，标准背景另测了指定 Windows 的短计时。
