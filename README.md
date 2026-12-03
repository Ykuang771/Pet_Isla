# Pet_Isla

Pet_Isla 是一个独立的 Windows 桌面宠物项目，以艾拉为主题。她可以坐在任务栏或应用窗口上，闲置时躺下，收到鼠标点击或键盘按键后坐起。项目用 C# 和 WPF 构建。

## 功能

- 拖动、坐上窗口边缘、在窗口间跳跃和攀墙。
- 正坐、斜坐、侧坐和侧躺。右键选择「预览坐躺动画」，可快速检查入睡和唤醒。
- 摸头、投喂、舞蹈和待机演出。
- 本地闹钟、待办和专注计时。可选本地语音素材。

## 运行与构建

发布版在 [Releases](https://github.com/Ykuang771/Pet_Isla/releases) 提供时，下载并运行 `IslaDesktop.exe`。升级前先从托盘退出当前版本。

源码构建需要 Windows、PowerShell 和 .NET Framework 4.x。在仓库根目录运行 `powershell -ExecutionPolicy Bypass -File .\build.ps1`，构建完成后双击 `IslaDesktop.exe`。配置保存在 `%LOCALAPPDATA%\IslaDesktop`。

## 版本与反馈

`main` 用于保存已验证的版本。修改记录见 `CHANGELOG.md`。动画反馈请说明坐姿、触发方式、出现问题的具体动作和显示缩放比例。
