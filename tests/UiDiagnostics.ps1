param(
    [string]$ExePath = (Join-Path $PSScriptRoot "..\dist\unicher.exe"),
    [switch]$InspectOnly
)

$ErrorActionPreference = "Stop"

$accessibilityPath = Join-Path ([System.Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) "Accessibility.dll"
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;
using Accessibility;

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

    [DllImport("user32.dll")]
    public static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    public static bool ForceForegroundWindow(IntPtr hWnd)
    {
        IntPtr previous = GetForegroundWindow();
        uint previousPid;
        uint previousThread = GetWindowThreadProcessId(previous, out previousPid);
        uint targetPid;
        uint targetThread = GetWindowThreadProcessId(hWnd, out targetPid);
        uint currentThread = GetCurrentThreadId();
        bool attachedPrevious = AttachThreadInput(currentThread, previousThread, true);
        bool attachedTarget = AttachThreadInput(currentThread, targetThread, true);
        try
        {
            ShowWindow(hWnd, 9);
            bool result = SetForegroundWindow(hWnd);
            BringWindowToTop(hWnd);
            return result;
        }
        finally
        {
            if (attachedTarget)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }
            if (attachedPrevious)
            {
                AttachThreadInput(currentThread, previousThread, false);
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint PrivateExtractIcons(string fileName, int iconIndex, int cxIcon, int cyIcon, out IntPtr hIcon, out uint iconId, uint icons, uint flags);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    public static int GetScreenDpi()
    {
        IntPtr hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            return 96;
        }
        try
        {
            return GetDeviceCaps(hdc, 88);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObject);

    private static IAccessible GetAccessible(IntPtr hwnd)
    {
        Guid iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        object obj;
        if (AccessibleObjectFromWindow(hwnd, 0xFFFFFFFC, ref iid, out obj) != 0)
        {
            return null;
        }
        return obj as IAccessible;
    }

    public static string[] GetAccessibleChildren(IntPtr hwnd)
    {
        List<string> lines = new List<string>();
        IAccessible acc = GetAccessible(hwnd);
        if (acc == null)
        {
            return lines.ToArray();
        }
        int count = 0;
        try
        {
            count = acc.accChildCount;
        }
        catch
        {
        }
        for (int i = 1; i <= count; i++)
        {
            string name = string.Empty;
            try
            {
                name = acc.get_accName(i) ?? string.Empty;
            }
            catch
            {
            }
            int x = 0;
            int y = 0;
            int width = 0;
            int height = 0;
            try
            {
                acc.accLocation(out x, out y, out width, out height, i);
            }
            catch
            {
            }
            lines.Add(x + "\t" + y + "\t" + width + "\t" + height + "\t" + name);
        }
        return lines.ToArray();
    }

    public static bool InvokeAccessibleChild(IntPtr hwnd, int childId)
    {
        IAccessible acc = GetAccessible(hwnd);
        if (acc == null)
        {
            return false;
        }
        try
        {
            acc.accDoDefaultAction(childId);
            return true;
        }
        catch
        {
            return false;
        }
    }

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
"@ -ReferencedAssemblies $accessibilityPath

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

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

function Get-UiDescendants {
    param([IntPtr]$Window)

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($Window)
    return $root.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
}

function Find-UiElement {
    param(
        $Elements,
        [string]$Name,
        [string]$ClassPart
    )

    foreach ($element in $Elements) {
        $current = $element.Current
        if ($current.Name -eq $Name -and $current.ClassName -like "*$ClassPart*") {
            return $element
        }
    }
    return $null
}

function Get-AccessibleItemInfo {
    param(
        $Children,
        [string]$NamePattern
    )

    for ($index = 0; $index -lt $Children.Count; $index++) {
        $parts = $Children[$index] -split "`t"
        if ($parts.Length -ge 5 -and $parts[4] -like $NamePattern) {
            return [pscustomobject]@{
                ChildId = $index + 1
                X = [int]$parts[0]
                Y = [int]$parts[1]
                Width = [int]$parts[2]
                Height = [int]$parts[3]
                Name = $parts[4]
            }
        }
    }
    return $null
}

function Find-MenuStripWindow {
    param([IntPtr]$MainWindow)

    $elements = Get-UiDescendants $MainWindow
    foreach ($element in $elements) {
        $current = $element.Current
        if ($current.ClassName -notlike "*WindowsForms10.Window*") {
            continue
        }
        $handle = [IntPtr]$current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) {
            continue
        }
        $children = [UnicherUiTestNative]::GetAccessibleChildren($handle)
        if ($children.Count -eq 0) {
            continue
        }
        foreach ($line in $children) {
            $parts = $line -split "`t"
            if ($parts.Length -ge 5 -and $parts[4] -like "配置*") {
                return [pscustomobject]@{
                    Element = $element
                    Handle = $handle
                    Children = $children
                }
            }
        }
    }
    return $null
}

function Find-StatusStripWindow {
    param([IntPtr]$MainWindow)

    $elements = Get-UiDescendants $MainWindow
    foreach ($element in $elements) {
        $current = $element.Current
        if ($current.ClassName -notlike "*WindowsForms10.Window*") {
            continue
        }
        $handle = [IntPtr]$current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) {
            continue
        }
        $children = [UnicherUiTestNative]::GetAccessibleChildren($handle)
        if ($children.Count -eq 0) {
            continue
        }
        $item = Get-AccessibleItemInfo $children "*个目标*"
        if ($item -ne $null) {
            return [pscustomobject]@{
                Element = $element
                Handle = $handle
                Children = $children
                Item = $item
            }
        }
    }
    return $null
}

function Measure-UiText {
    param(
        [string]$Text,
        [double]$TargetDpi
    )

    $measureDpi = [double][UnicherUiTestNative]::GetScreenDpi()
    if ($measureDpi -le 0) {
        $measureDpi = 96.0
    }
    $font = New-Object System.Drawing.Font -ArgumentList @(
        "Microsoft YaHei UI",
        [float](9.0 * $TargetDpi / $measureDpi),
        [System.Drawing.FontStyle]::Regular,
        [System.Drawing.GraphicsUnit]::Point)
    try {
        return [System.Windows.Forms.TextRenderer]::MeasureText(
            $Text,
            $font,
            [System.Drawing.Size]::Empty,
            [System.Windows.Forms.TextFormatFlags]::NoPadding)
    }
    finally {
        $font.Dispose()
    }
}

function Assert-RectCoversText {
    param(
        $Rect,
        $Required,
        [int]$Tolerance,
        [string]$Label
    )

    $width = [int][math]::Round($Rect.Width)
    $height = [int][math]::Round($Rect.Height)
    if ($width + $Tolerance -lt [int]$Required.Width -or
        $height + $Tolerance -lt [int]$Required.Height) {
        throw "$Label 显示边界不足：实际 ${width}x${height}，文本所需 $($Required.Width)x$($Required.Height)。"
    }
}

function Test-MainWindowLayout {
    param([IntPtr]$MainWindow)

    $dpi = [int][UnicherUiTestNative]::GetDpiForWindow($MainWindow)
    if ($dpi -le 0) {
        throw "无法读取主窗口 DPI。"
    }
    $elements = Get-UiDescendants $MainWindow

    $searchLabel = Find-UiElement $elements "搜索：" "STATIC"
    if ($searchLabel -eq $null) {
        throw "找不到搜索标签控件。"
    }
    $labelRect = $searchLabel.Current.BoundingRectangle
    $labelNeed = Measure-UiText "搜索：" $dpi
    Assert-RectCoversText $labelRect $labelNeed 2 "搜索标签"

    $reloadButton = Find-UiElement $elements "重新加载" "BUTTON"
    if ($reloadButton -eq $null) {
        throw "找不到重新加载按钮。"
    }
    $buttonRect = $reloadButton.Current.BoundingRectangle
    $buttonNeed = Measure-UiText "重新加载" $dpi
    Assert-RectCoversText $buttonRect $buttonNeed 2 "重新加载按钮"

    $status = Find-StatusStripWindow $MainWindow
    if ($status -eq $null) {
        throw "找不到状态栏控件。"
    }
    $statusRect = $status.Element.Current.BoundingRectangle
    $statusNeed = Measure-UiText "目标 F5 Ctrl+F 搜索" $dpi
    if ($status.Item.Height + 2 -lt [int]$statusNeed.Height) {
        throw "状态栏文本高度不足：实际 $($status.Item.Height)，文本所需 $($statusNeed.Height)。"
    }
    if ([int][math]::Round($statusRect.Height) -lt [int]$statusNeed.Height) {
        throw "状态栏高度不足：实际 $([int][math]::Round($statusRect.Height))，文本所需 $($statusNeed.Height)。"
    }
    foreach ($expected in @(
        "显示 2 / 2 个目标",
        "发现 4 条配置警告",
        "灰色表示本地目标不存在",
        "F5 重新加载",
        "Ctrl+F 搜索")) {
        Assert-Contains $status.Item.Name $expected "状态栏文本"
    }

    Write-Output ("INFO UI11 dpi=$dpi 搜索标签={0}x{1} 重新加载={2}x{3} 状态栏={4}x{5} 状态文本={6}x{7}" -f `
        [int][math]::Round($labelRect.Width),
        [int][math]::Round($labelRect.Height),
        [int][math]::Round($buttonRect.Width),
        [int][math]::Round($buttonRect.Height),
        [int][math]::Round($statusRect.Width),
        [int][math]::Round($statusRect.Height),
        $status.Item.Width,
        $status.Item.Height)
}

function Assert-UiControlInsideParent {
    param(
        $Element,
        [string]$Label
    )

    $parent = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($Element)
    if ($parent -eq $null) {
        return
    }
    $parentRect = $parent.Current.BoundingRectangle
    $rect = $Element.Current.BoundingRectangle
    if ($parentRect.Width -le 0 -or $parentRect.Height -le 0) {
        return
    }
    if ($rect.Bottom -gt $parentRect.Bottom + 1 -or
        $rect.Right -gt $parentRect.Right + 1) {
        throw ("$Label 被父容器裁切：控件 {0}x{1}，父容器 {2}x{3}。" -f `
            [int][math]::Round($rect.Width),
            [int][math]::Round($rect.Height),
            [int][math]::Round($parentRect.Width),
            [int][math]::Round($parentRect.Height))
    }
}

function Test-AnalysisWindowLayout {
    param([IntPtr]$Window)

    $dpi = [int][UnicherUiTestNative]::GetDpiForWindow($Window)
    if ($dpi -le 0) {
        throw "无法读取只读分析窗口 DPI。"
    }
    $lineNeed = Measure-UiText "目标" $dpi
    $elements = Get-UiDescendants $Window
    $summary = $null
    $pathLabel = $null
    $copyStatus = $null
    $copyButtonElement = $null
    $closeButtonElement = $null
    $listElement = $null
    $editElements = @()
    foreach ($element in $elements) {
        $current = $element.Current
        $rect = $current.BoundingRectangle
        if ($rect.Width -le 0 -or $rect.Height -le 0) {
            continue
        }
        if ($current.Name -like "*目标：*" -and
            $current.Name -like "*本地缺失：*" -and
            $summary -eq $null) {
            $summary = $element
            continue
        }
        if ($current.Name -eq "配置文件：" -and $current.ClassName -like "*STATIC*") {
            $pathLabel = $element
            continue
        }
        if ($current.Name -like "选择目标后可复制*" -and $current.ClassName -like "*STATIC*") {
            $copyStatus = $element
            continue
        }
        if ($current.Name -eq "复制所选目标 JSON") {
            $copyButtonElement = $element
            continue
        }
        if ($current.Name -eq "关闭" -and $current.ClassName -like "*.BUTTON.*") {
            $closeButtonElement = $element
            continue
        }
        if ($current.ClassName -like "*SysListView32*") {
            $listElement = $element
            continue
        }
        if ($current.ClassName -like "*.EDIT.*" -and -not $current.IsOffscreen) {
            $editElements += $element
        }
    }
    if ($summary -eq $null -or $pathLabel -eq $null -or $copyStatus -eq $null -or
        $copyButtonElement -eq $null -or $closeButtonElement -eq $null -or
        $listElement -eq $null -or $editElements.Count -eq 0) {
        throw "只读分析窗口缺少用于布局检查的控件。"
    }

    $summaryRect = $summary.Current.BoundingRectangle
    $lineCount = @($summary.Current.Name -split "\r?\n").Count
    if ($lineCount -lt 2) {
        $lineCount = 2
    }
    $summaryRequired = [int]($lineCount * $lineNeed.Height)
    if ([int][math]::Round($summaryRect.Height) + 2 -lt $summaryRequired) {
        throw ("分析摘要高度不足：实际 {0}，所需 {1}。" -f `
            [int][math]::Round($summaryRect.Height), $summaryRequired)
    }

    $pathBoxElement = $editElements |
        Sort-Object { $_.Current.BoundingRectangle.Y } |
        Select-Object -First 1
    if ($pathBoxElement -eq $null) {
        throw "找不到配置文件路径文本框。"
    }
    $pathBoxRect = $pathBoxElement.Current.BoundingRectangle
    $pathLabelRect = $pathLabel.Current.BoundingRectangle
    if ($pathBoxRect.Bottom -gt $summaryRect.Top + 1 -or
        $pathLabelRect.Bottom -gt $summaryRect.Top + 1) {
        throw "路径行与摘要行重叠或越界。"
    }

    $statusRect = $copyStatus.Current.BoundingRectangle
    if ([int][math]::Round($statusRect.Height) + 1 -lt [int]$lineNeed.Height) {
        throw ("复制状态文本高度不足：实际 {0}，所需 {1}。" -f `
            [int][math]::Round($statusRect.Height), [int]$lineNeed.Height)
    }
    Assert-UiControlInsideParent $copyButtonElement "复制按钮"
    Assert-UiControlInsideParent $closeButtonElement "关闭按钮"

    $listHandle = [IntPtr]$listElement.Current.NativeWindowHandle
    if ($listHandle -eq [IntPtr]::Zero) {
        throw "找不到分析目标列表窗口句柄。"
    }
    $scale = [double]$dpi / 96.0
    $logicalWidths = @(120, 75, 160, 100, 220, 360)
    $realWidths = @()
    for ($index = 0; $index -lt $logicalWidths.Count; $index++) {
        $rawWidth = [UnicherUiTestNative]::SendMessage(
            $listHandle, 0x101D, [IntPtr]$index, [IntPtr]::Zero)
        $width = [int]$rawWidth.ToInt64()
        $expected = [int][math]::Round($logicalWidths[$index] * $scale)
        if ($width -ne $expected) {
            throw "分析列表列宽不正确：第 $($index + 1) 列实际 $width，预期 $expected。"
        }
        $realWidths += $width
    }
    Write-Output ("INFO UI13 dpi=$dpi 摘要高={0} 路径文本框底={1} 摘要顶={2} 复制状态高={3} 列宽=[{4}]" -f `
        [int][math]::Round($summaryRect.Height),
        [int][math]::Round($pathBoxRect.Bottom),
        [int][math]::Round($summaryRect.Top),
        [int][math]::Round($statusRect.Height),
        ($realWidths -join ","))
}

function Test-EditorWindowLayout {
    param([IntPtr]$Window)

    $dpi = [int][UnicherUiTestNative]::GetDpiForWindow($Window)
    if ($dpi -le 0) {
        throw "无法读取编辑器窗口 DPI。"
    }
    $lineNeed = Measure-UiText "目标" $dpi
    $elements = Get-UiDescendants $Window
    $sourceLabel = $null
    $categoryLabel = $null
    $buttonElements = @()
    $editElements = @()
    $saveElement = $null
    $cancelElement = $null
    foreach ($element in $elements) {
        $current = $element.Current
        $rect = $current.BoundingRectangle
        if ($rect.Width -le 0 -or $rect.Height -le 0) {
            continue
        }
        if ($current.Name -like "配置来源：*" -and $current.ClassName -like "*STATIC*") {
            $sourceLabel = $element
            continue
        }
        if ($current.Name -eq "分类" -and $current.ClassName -like "*STATIC*" -and
            $categoryLabel -eq $null) {
            $categoryLabel = $element
            continue
        }
        if ($current.ClassName -like "*.BUTTON.*") {
            if ($current.Name -eq "保存") {
                $saveElement = $element
            }
            elseif ($current.Name -eq "取消") {
                $cancelElement = $element
            }
            else {
                $buttonElements += $element
            }
        }
        if ($current.ClassName -like "*.EDIT.*" -and -not $current.IsOffscreen) {
            $editElements += $element
        }
    }
    if ($sourceLabel -eq $null -or $categoryLabel -eq $null -or
        $saveElement -eq $null -or $cancelElement -eq $null -or
        $editElements.Count -eq 0) {
        throw "编辑器缺少用于布局检查的控件。"
    }

    $sourceRect = $sourceLabel.Current.BoundingRectangle
    if ([int][math]::Round($sourceRect.Height) + 1 -lt [int]$lineNeed.Height) {
        throw ("配置来源行高度不足：实际 {0}，所需 {1}。" -f `
            [int][math]::Round($sourceRect.Height), [int]$lineNeed.Height)
    }
    $categoryRect = $categoryLabel.Current.BoundingRectangle
    if ([int][math]::Round($categoryRect.Height) + 1 -lt [int]$lineNeed.Height) {
        throw ("分类标题高度不足：实际 {0}，所需 {1}。" -f `
            [int][math]::Round($categoryRect.Height), [int]$lineNeed.Height)
    }

    $categoryButtonNames = @("应用改名", "新增", "删除", "上移", "下移")
    $categoryButtonElements = @()
    foreach ($name in $categoryButtonNames) {
        $matches = @($buttonElements | Where-Object { $_.Current.Name -eq $name })
        if ($matches.Count -eq 0) {
            throw "找不到分类按钮：$name。"
        }
        $leftmost = $matches |
            Sort-Object { $_.Current.BoundingRectangle.X } |
            Select-Object -First 1
        $categoryButtonElements += $leftmost
    }

    $buttonSummary = @()
    $minButtonTop = [double]::MaxValue
    foreach ($button in $categoryButtonElements) {
        $name = $button.Current.Name
        $rect = $button.Current.BoundingRectangle
        $need = Measure-UiText $name $dpi
        if ([int][math]::Round($rect.Width) + 2 -lt [int]$need.Width -or
            [int][math]::Round($rect.Height) -lt [int]$need.Height) {
            throw ("分类按钮 {0} 显示边界不足：实际 {1}x{2}，文本所需 {3}x{4}。" -f `
                $name,
                [int][math]::Round($rect.Width),
                [int][math]::Round($rect.Height),
                $need.Width,
                $need.Height)
        }
        Assert-UiControlInsideParent $button "分类按钮 $name"
        if ($rect.Top -lt $minButtonTop) {
            $minButtonTop = $rect.Top
        }
        $buttonSummary += ("$name=" + [int][math]::Round($rect.Width) + "x" +
            [int][math]::Round($rect.Height))
    }

    $leftEdit = $editElements |
        Sort-Object { $_.Current.BoundingRectangle.X } |
        Select-Object -First 1
    if ($leftEdit -eq $null) {
        throw "找不到分类名输入框。"
    }
    $leftEditRect = $leftEdit.Current.BoundingRectangle
    if ($leftEditRect.Bottom -gt $minButtonTop + 1) {
        throw ("分类名输入框与分类按钮区重叠：输入框底部 {0}，按钮顶部 {1}。" -f `
            [int][math]::Round($leftEditRect.Bottom),
            [int][math]::Round($minButtonTop))
    }

    $saveRect = $saveElement.Current.BoundingRectangle
    $cancelRect = $cancelElement.Current.BoundingRectangle
    $requiredButtonHeight = [int][math]::Round($lineNeed.Height) + 6
    if ([int][math]::Round($saveRect.Height) -lt $requiredButtonHeight -or
        [int][math]::Round($cancelRect.Height) -lt $requiredButtonHeight) {
        throw ("底部保存/取消按钮高度不足：保存 {0}、取消 {1}，所需至少 {2}。" -f `
            [int][math]::Round($saveRect.Height),
            [int][math]::Round($cancelRect.Height),
            $requiredButtonHeight)
    }

    Write-Output ("INFO UI14 dpi=$dpi 来源高={0} 分类标题高={1} 分类按钮=[{2}] 分类名底={3} 按钮顶={4} 保存高={5} 取消高={6}" -f `
        [int][math]::Round($sourceRect.Height),
        [int][math]::Round($categoryRect.Height),
        ($buttonSummary -join ","),
        [int][math]::Round($leftEditRect.Bottom),
        [int][math]::Round($minButtonTop),
        [int][math]::Round($saveRect.Height),
        [int][math]::Round($cancelRect.Height))
}

function Assert-AboutMenuItem {
    param([IntPtr]$MainWindow)

    $menu = Find-MenuStripWindow $MainWindow
    if ($menu -eq $null) {
        throw "找不到主菜单。"
    }
    $configItem = Get-AccessibleItemInfo $menu.Children "配置*"
    if ($configItem -eq $null) {
        throw "主菜单缺少配置项。"
    }
    $aboutItem = Get-AccessibleItemInfo $menu.Children "关于"
    if ($aboutItem -eq $null) {
        throw "主菜单缺少顶级关于项。"
    }
    if ($aboutItem.ChildId -ne ($configItem.ChildId + 1) -or $aboutItem.X -le $configItem.X) {
        throw "关于菜单未紧邻配置右侧。"
    }

    $elements = Get-UiDescendants $MainWindow
    $buttonCount = 0
    foreach ($element in $elements) {
        $current = $element.Current
        if ($current.ClassName -notlike "*.BUTTON.*") {
            continue
        }
        $buttonCount++
        if ($current.Name -like "*关于*") {
            throw "搜索行出现关于按钮。"
        }
        if ($current.Name -ne "重新加载") {
            throw "搜索行出现未预期按钮：$($current.Name)。"
        }
    }
    if ($buttonCount -ne 1) {
        throw "搜索行按钮数量异常：$buttonCount。"
    }
    return $menu
}

function Open-AboutDialog {
    param(
        [System.Diagnostics.Process]$Process,
        $MenuInfo
    )

    $aboutItem = Get-AccessibleItemInfo $MenuInfo.Children "关于"
    if ($aboutItem -eq $null) {
        throw "无法在菜单中找到关于项。"
    }
    if (-not [UnicherUiTestNative]::InvokeAccessibleChild($MenuInfo.Handle, $aboutItem.ChildId)) {
        throw "无法通过原生菜单项打开关于窗口。"
    }
    return Wait-Dialog $Process.Id "关于 Unicher"
}

function Ensure-MainWindowForeground {
    param([IntPtr]$MainWindow)

    [void][UnicherUiTestNative]::ForceForegroundWindow($MainWindow)
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        if ([UnicherUiTestNative]::GetForegroundWindow() -eq $MainWindow) {
            return
        }
        Start-Sleep -Milliseconds 50
    }
    throw "无法将主窗口切换到前台以验证关于窗口焦点恢复。"
}

function Assert-AboutDialogModal {
    param([IntPtr]$MainWindow)

    if ([UnicherUiTestNative]::IsWindowEnabled($MainWindow)) {
        throw "关于消息框打开期间主窗口仍可用。"
    }
    $mainElement = [System.Windows.Automation.AutomationElement]::FromHandle($MainWindow)
    if ($mainElement.Current.IsEnabled) {
        throw "关于消息框打开期间主窗口 UIA 仍为可用状态。"
    }
}

function Assert-MainWindowRestored {
    param(
        [IntPtr]$MainWindow,
        [string]$Label
    )

    if (-not [UnicherUiTestNative]::IsWindowEnabled($MainWindow)) {
        throw "$Label 后主窗口仍处于禁用状态。"
    }
    $foreground = [IntPtr]::Zero
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        $foreground = [UnicherUiTestNative]::GetForegroundWindow()
        if ($foreground -eq $MainWindow) {
            break
        }
        Start-Sleep -Milliseconds 50
    }
    if ($foreground -ne $MainWindow) {
        throw "$Label 后主窗口未恢复焦点（当前前景窗口：$foreground）。"
    }
}

function Close-DialogWithEnter {
    param([IntPtr]$Dialog)

    [void][UnicherUiTestNative]::PostMessage($Dialog, 0x0100, [IntPtr]0x0D, [IntPtr]::Zero)
    [void][UnicherUiTestNative]::PostMessage($Dialog, 0x0101, [IntPtr]0x0D, [IntPtr]::Zero)
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if (-not [UnicherUiTestNative]::IsWindow($Dialog)) {
            return
        }
        Start-Sleep -Milliseconds 50
    }
    throw "对话框未能通过 Enter 关闭。"
}

function Get-DirectorySnapshot {
    param([string]$Directory)

    $snapshot = @{}
    $root = (Resolve-Path -LiteralPath $Directory).Path.TrimEnd('\')
    $files = Get-ChildItem -LiteralPath $root -Recurse -Force |
        Where-Object { -not $_.PSIsContainer } |
        Sort-Object FullName
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($root.Length).TrimStart('\')
        $snapshot[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    return $snapshot
}

function Assert-DirectorySnapshotEqual {
    param(
        $Before,
        $After,
        [string]$Label
    )

    $beforeKeys = @($Before.Keys | Sort-Object)
    $afterKeys = @($After.Keys | Sort-Object)
    if ($beforeKeys.Count -ne $afterKeys.Count) {
        throw "$Label 文件数量发生变化：$($beforeKeys.Count) -> $($afterKeys.Count)。"
    }
    for ($index = 0; $index -lt $beforeKeys.Count; $index++) {
        if ($beforeKeys[$index] -ne $afterKeys[$index]) {
            throw "$Label 文件列表发生变化：$($beforeKeys[$index]) -> $($afterKeys[$index])。"
        }
        if ($Before[$beforeKeys[$index]] -ne $After[$afterKeys[$index]]) {
            throw "$Label 文件字节发生变化：$($beforeKeys[$index])。"
        }
    }
}

function Get-IconColorStats {
    param([System.Drawing.Bitmap]$Bitmap)

    $nonTransparent = 0
    $blue = 0
    $white = 0
    for ($y = 0; $y -lt $Bitmap.Height; $y++) {
        for ($x = 0; $x -lt $Bitmap.Width; $x++) {
            $color = $Bitmap.GetPixel($x, $y)
            if ($color.A -gt 0) {
                $nonTransparent++
                if ($color.B -gt ($color.R + 40) -and $color.B -gt 120) {
                    $blue++
                }
                if ($color.R -gt 220 -and $color.G -gt 220 -and $color.B -gt 220) {
                    $white++
                }
            }
        }
    }
    return [pscustomobject]@{
        NonTransparent = $nonTransparent
        Blue = $blue
        White = $white
    }
}

function Load-IcoFrameBitmap {
    param(
        [string]$IcoPath,
        [int]$Width,
        [int]$Height
    )

    $handle = [UnicherUiTestNative]::LoadImage(
        [IntPtr]::Zero,
        $IcoPath,
        1,
        $Width,
        $Height,
        0x10)
    if ($handle -eq [IntPtr]::Zero) {
        throw "无法从 assets/unicher.ico 加载 ${Width}x${Height} 帧。"
    }
    try {
        $icon = [System.Drawing.Icon]::FromHandle($handle)
        try {
            return $icon.ToBitmap()
        }
        finally {
            $icon.Dispose()
        }
    }
    finally {
        [void][UnicherUiTestNative]::DestroyIcon($handle)
    }
}

function Test-IsolatedExecutable {
    param(
        [string]$ExecutablePath,
        [string]$IcoPath
    )

    $isolatedDirectory = Join-Path $PSScriptRoot (".bin\isolated-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $isolatedDirectory -Force | Out-Null
    $isolatedExe = Join-Path $isolatedDirectory "unicher.exe"
    Copy-Item -LiteralPath $ExecutablePath -Destination $isolatedExe
    $isolatedProcess = $null
    $isolatedWindow = [IntPtr]::Zero
    try {
        $isolatedProcess = Start-Process -FilePath $isolatedExe -WorkingDirectory $isolatedDirectory -PassThru
        $isolatedWindow = Wait-MainWindow $isolatedProcess
        Start-Sleep -Milliseconds 300

        $files = @(Get-ChildItem -LiteralPath $isolatedDirectory -Force)
        if ($files.Count -ne 1 -or $files[0].Name -ne "unicher.exe") {
            throw "隔离目录启动后文件列表异常：$(($files | ForEach-Object { $_.Name }) -join ', ')。"
        }
        $status = Find-StatusStripWindow $isolatedWindow
        if ($status -eq $null) {
            throw "隔离运行的窗口找不到状态栏。"
        }
        foreach ($expected in @(
            "显示 5 / 5 个目标",
            "当前为内置默认模板",
            "灰色表示本地目标不存在",
            "F5 重新加载",
            "Ctrl+F 搜索")) {
            Assert-Contains $status.Item.Name $expected "隔离运行状态栏"
        }
        Write-Output "PASS UI12 单独 EXE 隔离目录启动（内嵌模板、无外部文件依赖）"

        $exeIconHandle = [IntPtr]::Zero
        $icoIconHandle = [IntPtr]::Zero
        $exeIconId = [uint32]0
        $icoIconId = [uint32]0
        try {
            $exeCount = [UnicherUiTestNative]::PrivateExtractIcons(
                $isolatedExe, 0, 32, 32, [ref]$exeIconHandle, [ref]$exeIconId, 1, 0)
            $icoCount = [UnicherUiTestNative]::PrivateExtractIcons(
                $IcoPath, 0, 32, 32, [ref]$icoIconHandle, [ref]$icoIconId, 1, 0)
            if ($exeCount -lt 1 -or $exeIconHandle -eq [IntPtr]::Zero) {
                throw "无法从 EXE 提取嵌入图标。"
            }
            if ($icoCount -lt 1 -or $icoIconHandle -eq [IntPtr]::Zero) {
                throw "无法从 assets/unicher.ico 提取对应图标帧。"
            }
            $exeIcon = [System.Drawing.Icon]::FromHandle($exeIconHandle)
            $icoIcon = [System.Drawing.Icon]::FromHandle($icoIconHandle)
            try {
                $exeBitmap = $exeIcon.ToBitmap()
                $icoBitmap = $icoIcon.ToBitmap()
                try {
                    if ($exeBitmap.Width -ne $icoBitmap.Width -or
                        $exeBitmap.Height -ne $icoBitmap.Height) {
                        throw "EXE 嵌入图标与 ICO 帧尺寸不一致。"
                    }
                    $difference = 0
                    for ($y = 0; $y -lt $exeBitmap.Height; $y++) {
                        for ($x = 0; $x -lt $exeBitmap.Width; $x++) {
                            if ($exeBitmap.GetPixel($x, $y).ToArgb() -ne
                                $icoBitmap.GetPixel($x, $y).ToArgb()) {
                                $difference++
                            }
                        }
                    }
                    if ($difference -ne 0) {
                        throw "EXE 嵌入图标与 assets/unicher.ico 对应帧不一致（差异像素 $difference）。"
                    }
                }
                finally {
                    $exeBitmap.Dispose()
                    $icoBitmap.Dispose()
                }
            }
            finally {
                $exeIcon.Dispose()
                $icoIcon.Dispose()
            }
        }
        finally {
            if ($exeIconHandle -ne [IntPtr]::Zero) {
                [void][UnicherUiTestNative]::DestroyIcon($exeIconHandle)
            }
            if ($icoIconHandle -ne [IntPtr]::Zero) {
                [void][UnicherUiTestNative]::DestroyIcon($icoIconHandle)
            }
        }

        $windowIconHandle = [UnicherUiTestNative]::SendMessage(
            $isolatedWindow,
            0x007F,
            [IntPtr]0,
            [IntPtr]::Zero)
        if ($windowIconHandle -eq [IntPtr]::Zero) {
            throw "主窗体未提供窗口小图标。"
        }
        $windowIcon = [System.Drawing.Icon]::FromHandle($windowIconHandle)
        try {
            $windowBitmap = $windowIcon.ToBitmap()
            $logoBitmap = Load-IcoFrameBitmap $IcoPath 32 32
            try {
                $windowStats = Get-IconColorStats $windowBitmap
                $logoStats = Get-IconColorStats $logoBitmap
                if ($windowStats.NonTransparent -lt 100 -or $logoStats.NonTransparent -lt 100) {
                    throw "图标像素统计异常。"
                }
                $windowBlue = [double]$windowStats.Blue / [double]$windowStats.NonTransparent
                $logoBlue = [double]$logoStats.Blue / [double]$logoStats.NonTransparent
                $windowWhite = [double]$windowStats.White / [double]$windowStats.NonTransparent
                $logoWhite = [double]$logoStats.White / [double]$logoStats.NonTransparent
                if ([math]::Abs($windowBlue - $logoBlue) -gt 0.15 -or
                    [math]::Abs($windowWhite - $logoWhite) -gt 0.15) {
                    throw ("主窗体窗口图标与 LOGO 不匹配：蓝色比例 {0:N3} 对比 {1:N3}，白色比例 {2:N3} 对比 {3:N3}。" -f `
                        $windowBlue, $logoBlue, $windowWhite, $logoWhite)
                }
            }
            finally {
                $logoBitmap.Dispose()
                $windowBitmap.Dispose()
            }
        }
        finally {
            $windowIcon.Dispose()
        }
        Write-Output "PASS IC01 应用图标：EXE 嵌入图标匹配 ICO 帧，主窗体窗口图标匹配 LOGO"

        [void][UnicherUiTestNative]::PostMessage($isolatedWindow, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
        if (-not $isolatedProcess.WaitForExit(5000)) {
            throw "隔离运行的测试窗口未能正常关闭。"
        }
        $filesAfterClose = @(Get-ChildItem -LiteralPath $isolatedDirectory -Force)
        if ($filesAfterClose.Count -ne 1 -or $filesAfterClose[0].Name -ne "unicher.exe") {
            throw "隔离运行关闭后生成了额外文件。"
        }
    }
    finally {
        if ($isolatedProcess -ne $null -and -not $isolatedProcess.HasExited) {
            try {
                [void][UnicherUiTestNative]::PostMessage($isolatedWindow, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
                [void]$isolatedProcess.WaitForExit(1000)
            }
            catch {
            }
            if (-not $isolatedProcess.HasExited) {
                Stop-Process -Id $isolatedProcess.Id -Force
            }
        }
        if (Test-Path -LiteralPath $isolatedDirectory) {
            Remove-Item -LiteralPath $isolatedDirectory -Recurse -Force
        }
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
$aboutScreenshotPath = Join-Path $PSScriptRoot ".bin\about-inspection.png"
$icoPath = Join-Path (Split-Path -Parent $PSScriptRoot) "assets\unicher.ico"
Copy-Item -LiteralPath $resolvedExe -Destination $candidateExe
$exitCode = 0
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
    $mainWindowDpi = [int][UnicherUiTestNative]::GetDpiForWindow($mainWindow)
    Save-MainWindowScreenshot $mainWindow $screenshotPath
    Write-Output "VISUAL UI02 非阻断列表及状态栏截图：$screenshotPath"
    if ($InspectOnly) {
        throw "UNICHER_INSPECT_ONLY_COMPLETE"
    }

    Test-MainWindowLayout $mainWindow
    $passed++
    Write-Output "PASS UI11 搜索标签、重新加载按钮和状态栏显示边界完整"

    Ensure-MainWindowForeground $mainWindow
    $aboutSnapshotBefore = Get-DirectorySnapshot $caseDirectory
    $menuInfo = Assert-AboutMenuItem $mainWindow
    $aboutDialog = Open-AboutDialog $process $menuInfo
    Assert-AboutDialogModal $mainWindow
    $aboutText = [UnicherUiTestNative]::GetLongestStaticText($aboutDialog)
    Save-MainWindowScreenshot $aboutDialog $aboutScreenshotPath
    $normalizedAbout = ($aboutText -replace "`r`n", "`n").TrimEnd([char]"`n")
    $aboutLines = @($normalizedAbout -split "`n")
    if ($aboutLines.Count -ne 5) {
        throw "关于消息框文本行数不正确：$($aboutLines.Count)。实际：$normalizedAbout"
    }
    if ($aboutLines[0] -ne "Unicher") {
        throw "关于消息框名称不正确：$($aboutLines[0])"
    }
    if (-not $aboutLines[1].StartsWith("版本：", [System.StringComparison]::Ordinal)) {
        throw "关于消息框缺少版本行：$($aboutLines[1])"
    }
    if ($aboutLines[2] -ne "作者：JerryLiangzh") {
        throw "关于消息框作者不正确：$($aboutLines[2])"
    }
    if ($aboutLines[3] -ne "项目地址：JerryLiangzh/unicher@GitHub") {
        throw "关于消息框项目地址不正确：$($aboutLines[3])"
    }
    if ($aboutLines[4] -ne "轻量、便携、由本地 JSON 驱动的 Windows 通用启动器") {
        throw "关于消息框简介不正确：$($aboutLines[4])"
    }
    if ($normalizedAbout.Contains("{") -or $normalizedAbout.Contains("待确认")) {
        throw "关于消息框包含占位文本。"
    }
    $passed++
    Write-Output "PASS AB01 关于菜单位置、搜索行无新增按钮及关于消息框文案"

    $candidateVersionInfo = (Get-Item -LiteralPath $candidateExe).VersionInfo
    $productVersion = [string]$candidateVersionInfo.ProductVersion
    $fileVersion = [string]$candidateVersionInfo.FileVersion
    $assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($candidateExe).Version.ToString()
    if ([string]::IsNullOrWhiteSpace($productVersion) -or $productVersion -eq "0.0.0.0") {
        throw "EXE 产品版本无效：$productVersion"
    }
    if ($productVersion -ne $fileVersion -or $productVersion -ne $assemblyVersion) {
        throw "EXE 三个版本字段不一致：Product=$productVersion，File=$fileVersion，Assembly=$assemblyVersion"
    }
    if ($aboutLines[1] -ne ("版本：" + $productVersion)) {
        throw "关于消息框版本与 EXE 产品版本不一致：显示 [$($aboutLines[1])]，预期 [版本：$productVersion]。"
    }
    $passed++
    Write-Output "PASS AB02 关于消息框版本与 EXE 产品版本一致（$productVersion）"

    Close-Dialog $aboutDialog
    Assert-MainWindowRestored $mainWindow "AB03 使用确定关闭关于消息框"
    $secondAboutDialog = Open-AboutDialog $process $menuInfo
    Assert-AboutDialogModal $mainWindow
    Close-DialogWithEnter $secondAboutDialog
    Assert-MainWindowRestored $mainWindow "AB03 使用 Enter 关闭关于消息框"
    $passed++
    Write-Output "PASS AB03 关于消息框模态及确定/Enter 关闭后焦点恢复"

    $aboutSnapshotAfter = Get-DirectorySnapshot $caseDirectory
    Assert-DirectorySnapshotEqual $aboutSnapshotBefore $aboutSnapshotAfter "AB04"
    $passed++
    Write-Output "PASS AB04 打开并关闭关于窗口前后目录文件字节不变"
    Write-Output "VISUAL AB05 关于消息框截图：$aboutScreenshotPath"

    $analysisWindow = Open-AnalysisWindow $process $mainWindow
    $analysisSummary = [UnicherUiTestNative]::GetLongestTextByClassPart($analysisWindow, ".STATIC.")
    foreach ($expected in @("目标：2", "本地缺失：0", "环境变量问题：0", "配置诊断：4")) {
        Assert-Contains $analysisSummary $expected "分析汇总"
    }
    $passed++
    Write-Output "PASS UI07 F6 打开分析窗口并核对统计"
    Test-AnalysisWindowLayout $analysisWindow
    $passed++
    Write-Output "PASS UI13 只读分析窗口布局边界与 DPI 列宽"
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
    Test-EditorWindowLayout $editorWindow
    $passed++
    Write-Output "PASS UI14 配置编辑器窗口布局边界"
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

    Test-IsolatedExecutable $resolvedExe $icoPath
    $passed += 2

    $observedScaleText = switch ($mainWindowDpi) {
        96 { "100%" }
        144 { "150%" }
        192 { "200%" }
        default { "$mainWindowDpi DPI" }
    }
    $untestedScales = @()
    foreach ($zoom in @(
        @{ Name = "100%"; Dpi = 96 },
        @{ Name = "150%"; Dpi = 144 },
        @{ Name = "200%"; Dpi = 192 })) {
        if ([int]$zoom.Dpi -ne [int]$mainWindowDpi) {
            $untestedScales += $zoom.Name
        }
    }
    $untestedScales += "多显示器跨屏"
    Write-Output ("INFO AB05 实际窗口 DPI=$mainWindowDpi（$observedScaleText）；人工视觉复核待执行；未测缩放/环境：" + ($untestedScales -join "、"))
    Write-Output "UI diagnostics: $passed passed, 0 failed; UI02, UI09, UI10 and AB05 require visual review."
}
catch {
    if ($_.Exception.Message -eq "UNICHER_INSPECT_ONLY_COMPLETE") {
        $exitCode = 0
    }
    else {
        $exitCode = 1
        [Console]::Error.WriteLine(($_ | Out-String))
    }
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
[Environment]::Exit($exitCode)
