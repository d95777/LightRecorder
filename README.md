# 轻录屏 · 不吃鱼

轻录屏是一款 Windows 录屏工具。它把录制模式、声音开关和计时器放在一条工具栏里，支持录制全屏、指定区域或单个窗口，输出 MP4。

[下载 v0.5.5 免安装版](https://github.com/d95777/LightRecorder/releases/download/v0.5.5/LightRecorder-v0.5.5-win-x64-portable.zip) · [版本说明](https://github.com/d95777/LightRecorder/releases/tag/v0.5.5)

![轻录屏主工具条](docs/images/toolbar.png)

## 安装和启动

1. 下载免安装压缩包，完整解压到任意可写目录。
2. 打开解压后的文件夹，双击 `LightRecorder.exe`。移动软件时请复制整个文件夹。
3. 支持 Windows 10（1903 及以上）和 Windows 11 的 64 位版本。压缩包已附带 .NET 和 Visual C++ 运行库。Windows N/KN 需要系统媒体功能包。

## 开始录制

1. 点击工具栏左侧的模式下拉菜单，选择需要的范围。

   | 模式 | 怎么选 |
   | --- | --- |
   | 全屏录制 | 选择要录制的显示器。 |
   | 区域录制 | 在任意一块屏幕拖出范围，拖动边框或把手可调整。 |
   | 窗口录制 | 在窗口列表中选中目标，确认工具栏显示目标窗口的名称。 |

2. 在工具栏开启或关闭系统声音、麦克风。需要调画质、帧率或保存目录时，点击右上角的设置按钮。
3. 点击「录制」或按 `F6`。按钮默认显示 3、2、1 秒倒计时。倒计时期间再按一次 `F6` 或点击按钮可取消。
4. 录制结束时按 `F6` 或点击「停止」。录像默认保存在程序旁的「录像」文件夹，可通过工具栏的文件夹按钮查找。

![区域录制的选框与操作条](docs/images/region-selection.png)

![录制按钮显示三秒倒计时](docs/images/countdown.png)

| 快捷键 | 用途 |
| --- | --- |
| `F6` | 开始或停止录制，倒计时期间按下可取消。 |
| `Ctrl + Shift + F9` | 开始或停止录制。 |
| `Ctrl + Shift + F10` | 暂停或继续录制。 |

## 从源码编译

在 Windows 上安装 .NET 8 SDK，进入仓库根目录运行：

```powershell
dotnet build LightRecorder.csproj -c Release -r win-x64 --self-contained false
```

源码编译会从 NuGet 还原录制组件。自行运行此命令生成的版本时，系统需具备 .NET 8 桌面和 Visual C++ 运行库。

作者：抖音号701575410(不吃鱼)

录制组件为 ScreenRecorderLib 7.0.1，详见[第三方许可](THIRD-PARTY-ScreenRecorderLib-LICENSE.txt)。
