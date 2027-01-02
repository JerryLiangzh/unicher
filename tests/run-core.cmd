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
  /out:"tests\.bin\unicher-core-regression.exe" ^
  /resource:unicher-config.json,unicher-config.json ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Runtime.Serialization.dll ^
  "tests\CoreRegression.cs" ^
  "src\ToolboxConfig.cs" ^
  "src\ToolLauncher.cs" ^
  "src\ToolboxAnalysis.cs" ^
  "src\ToolboxConfigStore.cs" ^
  "src\LnkShortcutReader.cs" ^
  "src\ToolHashVerifier.cs"
if errorlevel 1 goto test_failed

"tests\.bin\unicher-core-regression.exe"
if errorlevel 1 goto test_failed

popd
exit /b 0

:no_compiler
echo .NET Framework C# compiler was not found.
popd
exit /b 1

:test_failed
echo.
echo Core regression failed. Review the compiler or test messages above.
popd
exit /b 1
