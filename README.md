# DeskRegions

DeskRegions 是面向 Windows 10/11 的轻量桌面区域管理器原型，使用 **C# / .NET 8 WPF + Win32 + SQLite** 实现。它保留真实桌面文件位置，默认只保存入口引用，并在桌面上渲染可折叠、可编辑的区域。

## 已实现模块

- **桌面接管与恢复**：隐藏/恢复原生 `SysListView32`，底层/顶层层级切换，`TaskbarCreated` 消息触发 Explorer 重启后重新接管。
- **独立恢复助手**：`DeskRegions.Recovery.exe` 等待主进程退出后恢复原生桌面图标；主程序正常退出也会主动恢复。
- **区域管理**：UUID 区域、可空标题、收起/展开/完全展开、网格吸附、碰撞检测、锁定、颜色、透明度和编辑态拖动/缩放。
- **图标入口**：桌面文件、文件夹、`.lnk/.url` 快捷方式、此电脑、回收站、用户文件夹和网络。
- **文件夹规则**：普通区域最多一个文件夹；多个文件夹会按规则转为文件夹区域；文件夹区域拒绝非文件夹。
- **文件操作安全**：引用模式与真实移动模式；拖到文件夹仅在真实移动模式生效；禁止移动 `.exe`；回收站删除和操作日志。
- **文件系统事件刷新**：用户桌面和公共桌面通过 `FileSystemWatcher` + 防抖刷新，不持续轮询。
- **多显示器基础布局**：保存设备标识；离线显示器区域暂存；托盘提供恢复到主显示器的显式操作。
- **托盘与设置**：启动项、桌面接管、系统图标、长按时间、默认网格、主题颜色及快捷键。

## 构建

工作区包含本地 SDK，建议使用：

```powershell
$env:DOTNET_CLI_HOME=(Resolve-Path .tools).Path
$env:NUGET_PACKAGES=(Resolve-Path .tools).Path + '\nuget'
$env:APPDATA=(Resolve-Path .tools).Path + '\AppData'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
.\.tools\dotnet\dotnet.exe build DeskRegions.sln --configuration Debug --no-restore --verbosity minimal
.\.tools\dotnet\dotnet.exe test src\DeskRegions.Tests\DeskRegions.Tests.csproj --configuration Debug -p:Platform=x64 --no-build --verbosity minimal
```

主程序现在采用自包含构建，不要求系统预先安装 .NET 8。输出在：

`D:\codex_test\src\DeskRegions\bin\x64\Debug\net8.0-windows\win-x64\DeskRegions.exe`

构建时会自动把恢复助手复制到同一输出目录。自包含运行需要同目录中的运行时 DLL，请不要只把 `DeskRegions.exe` 单独复制出去。

也可以直接双击工作区根目录的：

- `Start-DeskRegions.cmd`：正常启动；
- `Start-DeskRegions-SafeMode.cmd`：安全模式启动，本次运行不接管/隐藏 Windows 原生桌面图标。

如果按下 `Ctrl+Alt+R` 后拖动仍然只是框选 Windows 图标，请先在确认框中允许桌面接管；否则 WPF 创建层不会接收到鼠标释放事件。\n\n如果程序发生未处理异常，会自动恢复原生桌面，并把诊断日志写入：

`%LOCALAPPDATA%\DeskRegions\logs`

## 启动行为说明

DeskRegions 是桌面宿主程序，正常启动后不会显示普通的应用窗口，也不会出现在任务栏中；它会在任务栏右下角显示托盘图标，并在桌面上显示区域。双击启动脚本后命令窗口立即关闭是正常的，不代表主程序已经退出。

首次启动后请检查任务栏右下角的 `DeskRegions` 图标，或者直接按 `Ctrl+Alt+R` 创建区域。如果再次双击而已有实例在运行，程序会提示“DeskRegions 已经在运行”。
## 桌面接管安全策略

- 新安装和旧版本升级后，默认不会接管或隐藏 Windows 原生桌面图标。
- 必须从设置或托盘“重新接管桌面”中明确确认，才会启用实验性接管。
- 接管附加失败时会自动恢复原生图标并关闭接管设置。
- 如果任何时候桌面图标或任务栏没有恢复，请运行工作区根目录的 `Restore-Windows-Desktop.cmd`。脚本显示“请按任意键继续”表示恢复流程已经完成，按键后窗口关闭是正常行为；详细日志会写入 `%LOCALAPPDATA%\\DeskRegions\\logs`。
## 使用说明

1. 启动后软件会隐藏原生桌面图标，并在自己的窗口中渲染桌面项目。
2. 按 `Ctrl+Alt+R`（或托盘“创建区域”）进入拖框创建模式。
3. 区域右上角 `⚪`：单击循环状态；右键长按约 600ms 打开编辑器。
4. 编辑器中的“桌面移动/缩放”会显示网格，随后可以拖动区域标题/空白处移动，右下角手柄调整大小。
5. 顶层模式下区域空白会返回 `HTTRANSPARENT`，允许点击穿透；鼠标移到图标时图标恢复清晰。
6. 文件被外部移动或删除后，入口会显示为失效状态，可右键“重新定位”。

## 安全说明

- 不要在验证时直接启动主程序，首次接管会隐藏 Windows 原生桌面图标层；如需退出，使用托盘“退出并恢复 Windows 桌面”。
- 回收站操作不会永久删除，但仍会改变 Windows 回收站内容。
- 真实移动模式只移动用户明确拖拽的文件或快捷方式，不移动应用安装目录和可执行文件。

## 当前边界

这是一个可运行的 MVP/原型，不是 Explorer 的完整替代品。当前多显示器“无法匹配”后的恢复使用托盘显式恢复到主屏；快捷键录入支持常用 `Ctrl/Alt/Shift/Win + Key` 格式；区域业务已通过服务接口与 Win32 桌面宿主解耦，后续可继续替换为更完整的 Shell 图标提取和虚拟桌面入口层。




