# Unicher

Unicher 是个人使用的 Windows 通用启动器，名称取自 **Universal Launcher** 的前三个和后四个字母。它通过本地 JSON（或内置默认模板）组织并打开已有目标，不内置或分发第三方工具。

支持的目标：

- EXE、Windows LNK 快捷方式及其他本地文件
- BAT、CMD 和由系统关联程序处理的文档
- 本地文件夹
- HTTP、HTTPS 和系统设置等 URI

## 设计目标

1. **用户可控**：分类、名称、路径、说明和启动参数均来自本地 JSON 或内置编辑器保存的配置。
2. **轻量便携**：不使用浏览器内核、大型 UI 框架或数据库；发布目录可整体移动。
3. **低干扰**：无广告、账号、自动更新或后台驻留。
4. **易于维护**：常用修改可直接在启动器内编辑并保存，也可手工调整配置。
5. **权限克制**：启动器默认普通权限，仅文件目标可按需请求管理员权限。
6. **响应流畅**：优化前先测量启动、搜索和窗口操作表现。

## 构建与使用

前置条件：64 位 Windows 10/11 和 .NET Framework 4.8。构建不需要 Visual Studio、NuGet 或额外 SDK。

1. 在项目根目录运行 `build.cmd`，生成 `dist\unicher.exe`；默认配置模板已作为资源嵌入 EXE，构建不再复制 `toolbox.json`。
2. 运行 `dist\unicher.exe`。没有同目录 `toolbox.json` 时使用内置默认模板，首次运行不生成文件。
3. 按 `F7`（或“配置 → 编辑配置”）修改分类和工具，显式点击“保存”后才在 EXE 同目录创建或更新 `toolbox.json`。
4. 也可手工编辑 `dist\toolbox.json`，修改后按 F5 重新加载。
5. 如需便携工具，可自行放入 `dist\tools\`，并在配置中使用相对路径。

配置可指向可执行文件、脚本和带参数的程序，只使用自己维护或可信来源的 JSON；保存会以紧凑单行格式重排字段，不保留手工排版。

## 验证

- 运行 `tests\run-core.cmd`，执行 82 项核心回归（含配置来源、保存写盘与未知字段扫描）。
- 运行 `tests\run-analysis-ui.cmd`，执行 3 项进程内分析窗口检查；系统剪贴板不可用时会明确输出 `SKIP`，不计为真实复制通过。
- 运行 `tests\run-editor-ui.cmd`，执行 6 项进程内配置编辑器检查。
- 运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\UiDiagnostics.ps1`，执行 9 项真实窗口检查，并生成主窗口、只读分析窗口和配置编辑器截图。

自动检查不能替代 UAC、真实 Shell 关联、完整 DPI、第三方工具和候选观察等人工系统验收；截图和外部编辑器中的剪贴板内容也需人工复核。
