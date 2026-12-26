param(
    [string]$ExePath = (Join-Path $PSScriptRoot "..\dist\unicher.exe"),
    [switch]$InspectOnly
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class UnicherUiTestNative
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maximumCount);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr deviceContext, uint flags);

    public static IntPtr FindDescendantByClass(IntPtr parent, string expectedClass, bool partial)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
        {
            StringBuilder className = new StringBuilder(256);
            GetClassName(hWnd, className, className.Capacity);
            string actual = className.ToString();
            bool matches = partial
                ? actual.IndexOf(expectedClass, StringComparison.Ordinal) >= 0
                : string.Equals(actual, expectedClass, StringComparison.Ordinal);
            if (matches)
            {
                found = hWnd;
                return false;
            }
            return true;
        };
        EnumChildWindows(parent, callback, IntPtr.Zero);
        return found;
    }

    public static string GetLongestStaticText(IntPtr parent)
    {
        string longest = string.Empty;
        EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
        {
            StringBuilder className = new StringBuilder(256);
            GetClassName(hWnd, className, className.Capacity);
            if (string.Equals(className.ToString(), "Static", StringComparison.Ordinal))
            {
                StringBuilder text = new StringBuilder(8192);
                GetWindowText(hWnd, text, text.Capacity);
                if (text.Length > longest.Length)
                {
                    longest = text.ToString();
                }
            }
            return true;
        };
        EnumChildWindows(parent, callback, IntPtr.Zero);
        return longest;
    }

    public static string GetLongestTextByClassPart(IntPtr parent, string expectedClassPart)
    {
        string longest = string.Empty;
        EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
        {
            StringBuilder className = new StringBuilder(256);
            GetClassName(hWnd, className, className.Capacity);
            if (className.ToString().IndexOf(expectedClassPart, StringComparison.Ordinal) >= 0)
            {
                StringBuilder text = new StringBuilder(32768);
                GetWindowText(hWnd, text, text.Capacity);
                if (text.Length > longest.Length)
                {
                    longest = text.ToString();
                }
            }
            return true;
        };
        EnumChildWindows(parent, callback, IntPtr.Zero);
        return longest;
    }
}
"@

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

function Wait-Dialog {
    param(
        [int]$ProcessId,
        [string]$Title,
        [int]$Attempts = 200
    )

    for ($attempt = 0; $attempt -lt $Attempts; $attempt++) {
        $dialog = [UnicherUiTestNative]::FindWindow("#32770", $Title)
        if ($dialog -ne [IntPtr]::Zero) {
            $ownerPid = 0
            [void][UnicherUiTestNative]::GetWindowThreadProcessId($dialog, [ref]$ownerPid)
            if ($ownerPid -ne $ProcessId) {
                throw "对话框属于其他进程，已停止以避免干扰：$Title"
            }
            return $dialog
        }
        Start-Sleep -Milliseconds 50
    }
    throw "等待对话框超时：$Title"
}

function Close-Dialog {
    param([IntPtr]$Dialog)

    $button = [UnicherUiTestNative]::FindDescendantByClass($Dialog, "Button", $false)
    if ($button -eq [IntPtr]::Zero) {
        throw "找不到对话框确定按钮。"
    }
    [void][UnicherUiTestNative]::SendMessage($button, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if (-not [UnicherUiTestNative]::IsWindow($Dialog)) {
            return
        }
        Start-Sleep -Milliseconds 50
    }
    throw "对话框未能关闭。"
}

function Wait-MainWindow {
    param([System.Diagnostics.Process]$Process)

    for ($attempt = 0; $attempt -lt 200; $attempt++) {
        $Process.Refresh()
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) {
            return $Process.MainWindowHandle
        }
        $mainWindow = [UnicherUiTestNative]::FindWindow([NullString]::Value, "Unicher")
        if ($mainWindow -ne [IntPtr]::Zero) {
            $ownerPid = 0
            [void][UnicherUiTestNative]::GetWindowThreadProcessId($mainWindow, [ref]$ownerPid)
            if ($ownerPid -eq $Process.Id) {
                return $mainWindow
            }
        }
        if ($Process.HasExited) {
            throw "测试进程在主窗口出现前退出，退出码：$($Process.ExitCode)。"
        }
        Start-Sleep -Milliseconds 50
    }
    throw "等待主窗口超时。"
}

function Wait-OwnedWindow {
    param(
        [int]$ProcessId,
        [string]$Title,
        [int]$Attempts = 200
    )

    for ($attempt = 0; $attempt -lt $Attempts; $attempt++) {
        $window = [UnicherUiTestNative]::FindWindow([NullString]::Value, $Title)
        if ($window -ne [IntPtr]::Zero) {
            $ownerPid = 0
            [void][UnicherUiTestNative]::GetWindowThreadProcessId($window, [ref]$ownerPid)
            if ($ownerPid -eq $ProcessId) {
                return $window
            }
        }
        Start-Sleep -Milliseconds 50
    }
    throw "等待进程窗口超时：$Title"
}

function Open-AnalysisWindow {
    param(
        [System.Diagnostics.Process]$Process,
        [IntPtr]$MainWindow
    )

    Send-Key $MainWindow 0x75
    return Wait-OwnedWindow $Process.Id "只读配置分析"
}

function Close-OwnedWindow {
    param([IntPtr]$Window)

    [void][UnicherUiTestNative]::PostMessage($Window, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if (-not [UnicherUiTestNative]::IsWindow($Window)) {
            return
        }
        Start-Sleep -Milliseconds 50
    }
    throw "窗口未能关闭。"
}

function Assert-Contains {
    param(
        [string]$Actual,
        [string]$Expected,
        [string]$Label
    )

    if (-not $Actual.Contains($Expected)) {
        throw "$Label 缺少内容：$Expected`n实际内容：$Actual"
    }
}

function Write-Config {
    param(
        [string]$Path,
        [string]$Json
    )
    Set-Content -LiteralPath $Path -Value $Json -Encoding UTF8
}

function Send-Key {
    param(
        [IntPtr]$Window,
        [int]$Key,
        [switch]$WaitForCompletion
    )

    if ($WaitForCompletion) {
        [void][UnicherUiTestNative]::SendMessage($Window, 0x0100, [IntPtr]$Key, [IntPtr]::Zero)
        [void][UnicherUiTestNative]::SendMessage($Window, 0x0101, [IntPtr]$Key, [IntPtr]::Zero)
    }
    else {
        [void][UnicherUiTestNative]::PostMessage($Window, 0x0100, [IntPtr]$Key, [IntPtr]::Zero)
        [void][UnicherUiTestNative]::PostMessage($Window, 0x0101, [IntPtr]$Key, [IntPtr]::Zero)
    }
}

function Save-MainWindowScreenshot {
    param(
        [IntPtr]$MainWindow,
        [string]$Path
    )

    [void][UnicherUiTestNative]::ShowWindow($MainWindow, 9)
    [void][UnicherUiTestNative]::SetForegroundWindow($MainWindow)
    Start-Sleep -Milliseconds 500
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($MainWindow)
    $bounds = $root.Current.BoundingRectangle
    $bitmap = New-Object System.Drawing.Bitmap([int]$bounds.Width, [int]$bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $deviceContext = $graphics.GetHdc()
        try {
            if (-not [UnicherUiTestNative]::PrintWindow($MainWindow, $deviceContext, 2)) {
                throw "PrintWindow 无法读取主窗口。"
            }
        }
        finally {
            $graphics.ReleaseHdc($deviceContext)
        }
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

$resolvedExe = (Resolve-Path $ExePath).Path
$caseDirectory = Join-Path $PSScriptRoot (".bin\ui-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $caseDirectory -Force | Out-Null
$candidateExe = Join-Path $caseDirectory "unicher.exe"
$configPath = Join-Path $caseDirectory "toolbox.json"
$screenshotPath = Join-Path $PSScriptRoot ".bin\ui-inspection.png"
$analysisScreenshotPath = Join-Path $PSScriptRoot ".bin\analysis-inspection.png"
$editorScreenshotPath = Join-Path $PSScriptRoot ".bin\editor-inspection.png"
Copy-Item -LiteralPath $resolvedExe -Destination $candidateExe
$process = $null
$passed = 0
$missingVariable = "UNICHER_UI_ANALYSIS_" + [Guid]::NewGuid().ToString("N")

$warningConfig = @'
{"categories":[{"name":"一","tools":[
{"name":"同名","type":"folder","path":".","admin":true},
{"name":"同名","type":"folder","path":".","arguments":"/x"}
]}]}
'@
$analysisConfig = @"
{"categories":[{"name":"分析","tools":[
{"name":"缺失文件","type":"file","path":"missing-analysis.exe"},
{"name":"变量目标","type":"folder","path":"%$missingVariable%/tools"},
{"name":"设置","type":"uri","path":"ms-settings:display"}
]}]}
"@
$missingConfig = @'
{"categories":[{"name":"系统","tools":[
{"name":"缺失工具","type":"file","path":"missing.exe"}
]}]}
'@
$invalidConfig = @'
{"categories":[{"name":"一","tools":[]},{"name":"二","tools":[
{"name":"甲","path":"a.exe"},
{"name":"乙","type":"bad","path":"b.exe"}
]}]}
'@
$recoveryConfig = @'
{"categories":[{"name":"恢复","tools":[
{"name":"恢复缺失","type":"file","path":"recovered-missing.exe"}
]}]}
'@

try {
    Write-Config $configPath $warningConfig
    $process = Start-Process -FilePath $candidateExe -WorkingDirectory $caseDirectory -PassThru

    $warningDialog = Wait-Dialog $process.Id "配置警告（4 条）"
    $warningText = [UnicherUiTestNative]::GetLongestStaticText($warningDialog)
    foreach ($expected in @("分类 1", "工具 1", "工具 2", "字段 admin", "字段 arguments", "字段 name", "字段 path")) {
        Assert-Contains $warningText $expected "启动警告"
    }
    $passed++
    Write-Output "PASS UI01 启动警告汇总及位置"
    Close-Dialog $warningDialog

    $mainWindow = Wait-MainWindow $process
    Save-MainWindowScreenshot $mainWindow $screenshotPath
    Write-Output "VISUAL UI02 非阻断列表及状态栏截图：$screenshotPath"
    if ($InspectOnly) {
        return
    }

    $analysisWindow = Open-AnalysisWindow $process $mainWindow
    $analysisSummary = [UnicherUiTestNative]::GetLongestTextByClassPart($analysisWindow, ".STATIC.")
    foreach ($expected in @("目标：2", "本地缺失：0", "环境变量问题：0", "配置诊断：4")) {
        Assert-Contains $analysisSummary $expected "分析汇总"
    }
    $passed++
    Write-Output "PASS UI07 F6 打开分析窗口并核对统计"
    Close-OwnedWindow $analysisWindow

    Write-Config $configPath $analysisConfig
    $analysisWindow = Open-AnalysisWindow $process $mainWindow
    $analysisSummary = [UnicherUiTestNative]::GetLongestTextByClassPart($analysisWindow, ".STATIC.")
    Assert-Contains $analysisSummary "目标：2" "未重载时保持配置快照"
    Assert-Contains $analysisSummary "配置诊断：4" "未重载时保持诊断快照"
    $passed++
    Write-Output "PASS UI08 外部修改后未按 F5 仍分析旧快照"
    Close-OwnedWindow $analysisWindow

    Send-Key $mainWindow 0x74 -WaitForCompletion
    $analysisWindow = Open-AnalysisWindow $process $mainWindow
    $analysisSummary = [UnicherUiTestNative]::GetLongestTextByClassPart($analysisWindow, ".STATIC.")
    foreach ($expected in @("目标：3", "本地缺失：1", "环境变量问题：1", "配置诊断：0")) {
        Assert-Contains $analysisSummary $expected "重载后分析汇总"
    }
    Save-MainWindowScreenshot $analysisWindow $analysisScreenshotPath
    $passed++
    Write-Output "PASS UI09 F5 后分析缺失、环境变量和 URI 目标"
    Write-Output "VISUAL UI09 只读分析窗口截图：$analysisScreenshotPath"
    Close-OwnedWindow $analysisWindow

    Write-Config $configPath $missingConfig
    Send-Key $mainWindow 0x74 -WaitForCompletion
    $search = [UnicherUiTestNative]::FindDescendantByClass($mainWindow, ".EDIT.", $true)
    if ($search -eq [IntPtr]::Zero) {
        throw "找不到搜索框。"
    }
    Send-Key $search 0x0D
    $launchDialog = Wait-Dialog $process.Id "无法打开 缺失工具"
    $launchText = [UnicherUiTestNative]::GetLongestStaticText($launchDialog)
    foreach ($expected in @("分类 1", "工具 1", "字段 path", "找不到目标文件")) {
        Assert-Contains $launchText $expected "启动错误"
    }
    $passed++
    Write-Output "PASS UI03 F5 后启动错误位置与缺失文件分类"
    Close-Dialog $launchDialog

    Write-Config $configPath $invalidConfig
    Send-Key $mainWindow 0x74
    $configDialog = Wait-Dialog $process.Id "配置加载失败"
    $configText = [UnicherUiTestNative]::GetLongestStaticText($configDialog)
    foreach ($expected in @("分类 2", "工具 2", "字段 type")) {
        Assert-Contains $configText $expected "配置错误"
    }
    $passed++
    Write-Output "PASS UI04 配置错误字段位置"
    Close-Dialog $configDialog

    Write-Config $configPath $recoveryConfig
    Send-Key $mainWindow 0x74 -WaitForCompletion
    Send-Key $search 0x0D
    $recoveryDialog = Wait-Dialog $process.Id "无法打开 恢复缺失"
    $recoveryText = [UnicherUiTestNative]::GetLongestStaticText($recoveryDialog)
    Assert-Contains $recoveryText "分类 1" "恢复后启动错误"
    Assert-Contains $recoveryText "找不到目标文件" "恢复后启动错误"
    $passed++
    Write-Output "PASS UI05 配置错误后 F5 恢复并打开目标"
    Close-Dialog $recoveryDialog

    Send-Key $mainWindow 0x76
    $editorWindow = Wait-OwnedWindow $process.Id "编辑配置"
    Save-MainWindowScreenshot $editorWindow $editorScreenshotPath
    $passed++
    Write-Output "PASS UI10 F7 打开配置编辑器"
    Write-Output "VISUAL UI10 配置编辑器截图：$editorScreenshotPath"
    Close-OwnedWindow $editorWindow

    [void][UnicherUiTestNative]::PostMessage($mainWindow, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
    if (-not $process.WaitForExit(5000)) {
        throw "测试窗口未能正常关闭。"
    }
    $files = @(Get-ChildItem -LiteralPath $caseDirectory -File)
    if ($files.Count -ne 2 -or
        @($files | Where-Object { $_.Name -notin @("unicher.exe", "toolbox.json") }).Count -ne 0) {
        throw "启动器生成了额外文件。"
    }
    $passed++
    Write-Output "PASS UI06 未生成日志或缓存文件"

    Write-Output "UI diagnostics: $passed passed, 0 failed; UI02, UI09 and UI10 require visual review."
}
finally {
    if ($process -ne $null -and -not $process.HasExited) {
        try {
            [void][UnicherUiTestNative]::PostMessage($process.MainWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
            [void]$process.WaitForExit(1000)
        }
        catch {
        }
        if (-not $process.HasExited) {
            Stop-Process -Id $process.Id -Force
        }
    }
    if (Test-Path -LiteralPath $caseDirectory) {
        Remove-Item -LiteralPath $caseDirectory -Recurse -Force
    }
}
