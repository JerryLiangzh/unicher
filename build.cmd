@echo off
setlocal
pushd "%~dp0"

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto no_compiler

if not exist "dist" mkdir "dist"

"%CSC%" ^
  /nologo ^
  /target:winexe ^
  /platform:anycpu ^
  /optimize+ ^
  /codepage:65001 ^
  /win32manifest:app.manifest ^
  /win32icon:assets\unicher.ico ^
  /out:"dist\unicher.exe" ^
  /resource:unicher-config.json,unicher-config.json ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Runtime.Serialization.dll ^
  "src\AssemblyInfo.cs" ^
  "src\Program.cs" ^
  "src\ToolboxConfig.cs" ^
  "src\ToolLauncher.cs" ^
  "src\ToolboxAnalysis.cs" ^
  "src\ToolboxConfigStore.cs" ^
  "src\LnkShortcutReader.cs" ^
  "src\ToolHashVerifier.cs" ^
  "src\ConfigAnalysisForm.cs" ^
  "src\ConfigEditorForm.cs" ^
  "src\MainForm.cs"
if errorlevel 1 goto build_failed

echo.
echo Build succeeded: dist\unicher.exe
echo Default template is embedded; press F7 in the app to edit and save unicher-config.json.
popd
pause
exit /b 0

:no_compiler
echo .NET Framework C# compiler was not found.
echo Install or enable .NET Framework 4.8, then run this script again.
popd
pause
exit /b 1

:build_failed
echo.
echo Build failed. Review the compiler messages above.
popd
pause
exit /b 1
