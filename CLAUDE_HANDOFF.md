# DeskRegions 当前交接记录

日期：2026-08-03

## 已确认

1. 原始“启动后马上消失”原因之一是输出程序依赖系统 .NET 8，但机器全局只有 .NET 7。主程序和恢复助手已改为 `SelfContained=true`，并使用 win-x64 自包含输出。
2. 自包含 EXE 的 `--runtime-check` 已验证退出码为 0。
3. 正常接管模式已在受控环境运行 6 秒，进程保持运行，没有启动崩溃；测试结束后已停止，恢复助手负责恢复桌面图标。
4. 安全模式 `--safe-mode` 已验证进程保持运行，不接管桌面。
5. 7 个单元测试全部通过。

## 用户可能误解

正常模式没有普通窗口，这是设计行为：窗口是透明桌面宿主，`ShowInTaskbar=false`，应用通过右下角托盘运行。启动脚本的命令窗口关闭是正常的。

## 启动文件

- `D:\codex_test\Start-DeskRegions.cmd`
- `D:\codex_test\Start-DeskRegions-SafeMode.cmd`
- `D:\codex_test\src\DeskRegions\bin\x64\Debug\net8.0-windows\win-x64\DeskRegions.exe`

## 最近修改

- `src\DeskRegions\DeskRegions.csproj`：自包含构建。
- `src\DeskRegions.Recovery\DeskRegions.Recovery.csproj`：自包含构建。
- `src\DeskRegions\App.xaml.cs`：异常日志、安全模式、运行时检查、单实例保护。
- `src\DeskRegions\MainWindow.xaml.cs`：启动气泡提示，说明程序正在托盘后台运行。
- `README.md`：补充启动行为和故障排查说明。

## 若用户仍反馈“无反应”

优先让用户检查：

1. 任务栏右下角隐藏托盘图标 `^` 展开区域；
2. 按 `Ctrl+Alt+R` 是否出现创建模式；
3. 运行 `Start-DeskRegions-SafeMode.cmd`；
4. 查看 `%LOCALAPPDATA%\DeskRegions\logs`；
5. 使用 `Get-Process DeskRegions` 检查进程是否实际运行。

## 2026-08-03 紧急安全修复

- 正常接管测试导致用户原生桌面图标保持隐藏；已停止 DeskRegions 并重启 Explorer，Explorer 当前正常运行。
- `DesktopCaptureEnabled` 默认改为 `false`。
- 新增 `DesktopCaptureAcknowledged`，旧数据库没有该键时自动强制关闭接管并保存。
- 设置窗口和托盘重新接管均要求明确确认。
- 桌面宿主附加现在先验证 WorkerW/Progman 宿主，成功后才隐藏原生图标；失败自动显示原生图标并回滚设置。
- 修正 `FindDesktopHost()`：从 `SysListView32 -> SHELLDLL_DefView -> WorkerW/Progman` 获取真正宿主，而不是错误地返回 DefView。
- 恢复助手的窗口查找逻辑已修正。
- 新增 `Restore-Windows-Desktop.cmd` 和 PowerShell 恢复脚本，停止本程序并重启 Explorer。
- 构建 0 错误，7 个测试通过，默认安全启动存活验证通过。
