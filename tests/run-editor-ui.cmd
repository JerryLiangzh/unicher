@echo off
setlocal
pushd "%~dp0\.."

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto no_compiler

if not exist "tests\.bin" mkdir "tests\.bin"

"%CSC%" ^
  /nologo ^
  /target:exe ^
  /platform:anycpu ^
  /optimize+ ^
  /codepage:65001 ^
  /win32manifest:app.manifest ^
  /out:"tests\.bin\unicher-editor-ui-regression.exe" ^
  /resource:unicher-config.json,unicher-config.json ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Runtime.Serialization.dll ^
  "tests\EditorUiRegression.cs" ^
  "src\ToolboxConfig.cs" ^
  "src\ToolLauncher.cs" ^
  "src\ToolboxAnalysis.cs" ^
  "src\ToolboxConfigStore.cs" ^
  "src\LnkShortcutReader.cs" ^
  "src\ConfigEditorForm.cs"
if errorlevel 1 goto test_failed

"tests\.bin\unicher-editor-ui-regression.exe"
if errorlevel 1 goto test_failed

popd
exit /b 0

:no_compiler
echo .NET Framework C# compiler was not found.
echo Install or enable .NET Framework 4.8 to run this script.
popd
exit /b 1

:test_failed
echo.
echo Editor UI regression failed. Review the compiler or test messages above.
popd
exit /b 1
