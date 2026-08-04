$ErrorActionPreference = 'Stop'
$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$logDirectory = Join-Path $env:LOCALAPPDATA 'DeskRegions\logs'
$logPath = Join-Path $logDirectory "restore-$timestamp.log"

try {
    New-Item -ItemType Directory -Path $logDirectory -Force -ErrorAction Stop | Out-Null
}
catch {
    # Logging must never prevent desktop recovery. Use TEMP if LOCALAPPDATA is unavailable.
    $logDirectory = Join-Path $env:TEMP 'DeskRegions\logs'
    $logPath = Join-Path $logDirectory "restore-$timestamp.log"
    try { New-Item -ItemType Directory -Path $logDirectory -Force -ErrorAction Stop | Out-Null } catch { $logPath = $null }
}

function Write-Status {
    param(
        [Parameter(Mandatory = $true)][string]$Message,
        [ConsoleColor]$Color = [ConsoleColor]::Gray
    )
    Write-Host $Message -ForegroundColor $Color
    if ($null -ne $logPath) {
        try { Add-Content -LiteralPath $logPath -Value $Message -Encoding UTF8 -ErrorAction Stop } catch { }
    }
}

try {
    Write-Status "开始恢复 Windows 桌面。日志：$logPath" Cyan

    $main = @(Get-Process -Name 'DeskRegions' -ErrorAction SilentlyContinue)
    if ($main.Count -gt 0) {
        Write-Status "正在停止 DeskRegions..." Yellow
        $main | Stop-Process -Force -ErrorAction Stop
    }

    $recovery = @(Get-Process -Name 'DeskRegions.Recovery' -ErrorAction SilentlyContinue)
    if ($recovery.Count -gt 0) {
        Write-Status "正在停止 DeskRegions.Recovery..." Yellow
        $recovery | Stop-Process -Force -ErrorAction Stop
    }

    Start-Sleep -Milliseconds 800

    # Explicitly request visible desktop icons as an additional recovery guard.
    $advancedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    New-Item -Path $advancedKey -Force -ErrorAction SilentlyContinue | Out-Null
    New-ItemProperty -Path $advancedKey -Name 'HideIcons' -PropertyType DWord -Value 0 -Force -ErrorAction SilentlyContinue | Out-Null

    # Restarting Explorer recreates the native desktop icon window and taskbar.
    $explorer = @(Get-Process -Name 'explorer' -ErrorAction SilentlyContinue)
    if ($explorer.Count -gt 0) {
        Write-Status "正在重启 Windows Explorer..." Yellow
        $explorer | Stop-Process -Force -ErrorAction Stop
    }

    Start-Sleep -Seconds 2
    Start-Process -FilePath "$env:WINDIR\explorer.exe" -ErrorAction Stop | Out-Null

    # ie4uinit is optional; Explorer restart remains the primary recovery path.
    $ie4uinit = Join-Path $env:WINDIR 'System32\ie4uinit.exe'
    if (Test-Path -LiteralPath $ie4uinit) {
        try {
            Start-Process -FilePath $ie4uinit -ArgumentList @('-show') -WindowStyle Hidden -ErrorAction Stop | Out-Null
        }
        catch {
            Write-Status "ie4uinit 未执行，继续使用 Explorer 恢复：$($_.Exception.Message)" Yellow
        }
    }

    $deadline = (Get-Date).AddSeconds(10)
    do {
        Start-Sleep -Milliseconds 300
        $running = @(Get-Process -Name 'explorer' -ErrorAction SilentlyContinue)
    } while ($running.Count -eq 0 -and (Get-Date) -lt $deadline)

    if ($running.Count -eq 0) {
        throw 'Explorer 未能启动。请打开任务管理器，选择“运行新任务”，输入 explorer.exe。'
    }

    # Explorer may create the desktop list view slightly after the process starts.
    # Ask the bundled recovery helper to show that list explicitly as a second safety step.
    $recoveryExeCandidates = @(
        (Join-Path $PSScriptRoot 'src\DeskRegions.Recovery\bin\x64\Debug\net8.0-windows\win-x64\DeskRegions.Recovery.exe'),
        (Join-Path $PSScriptRoot 'src\DeskRegions\bin\x64\Debug\net8.0-windows\win-x64\DeskRegions.Recovery.exe')
    )
    $recoveryExe = $recoveryExeCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($null -ne $recoveryExe) {
        Write-Status '正在确认桌面图标窗口可见...' Yellow
        $helper = Start-Process -FilePath $recoveryExe -ArgumentList @('--restore-now') -Wait -PassThru -WindowStyle Hidden -ErrorAction Stop
        if ($helper.ExitCode -ne 0) { Write-Status '恢复助手未能完成图标显示检查，但 Explorer 已启动。' Yellow }
    }

    Write-Status 'Windows 桌面和任务栏已恢复。' Green
    Write-Status '如果图标仍不可见，请按 F5 刷新桌面，或重新运行本脚本。' Gray
    exit 0
}
catch {
    $message = "恢复失败：$($_.Exception.Message)"
    Write-Status $message Red
    if ($_.InvocationInfo -and $_.InvocationInfo.PositionMessage) { Write-Status $_.InvocationInfo.PositionMessage Red }
    if ($_.ScriptStackTrace) { Write-Status $_.ScriptStackTrace Red }
    Write-Status "请保留此窗口中的错误信息，并检查日志：$logPath" Yellow
    exit 1
}
