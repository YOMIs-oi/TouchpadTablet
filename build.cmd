@echo off
rem ---------------------------------------------------------------------------
rem  Build TouchpadTablet.exe with the C# compiler that ships with Windows
rem  (no Visual Studio, no .NET SDK required - only the .NET Framework 4.x
rem   runtime that every Windows 10/11 machine already has).
rem ---------------------------------------------------------------------------
setlocal
cd /d "%~dp0"

if not exist "tools\mkicon\mkicon.exe" (
    echo [1/3] building icon generator...
    "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /out:tools\mkicon\mkicon.exe /r:System.Drawing.dll tools\mkicon\Program.cs
)

echo [2/3] rendering app.ico...
tools\mkicon\mkicon.exe src\app.ico

echo [3/3] compiling TouchpadTablet.exe...
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ ^
    /out:TouchpadTablet.exe ^
    /win32icon:src\app.ico ^
    /win32manifest:src\app.manifest ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    src\*.cs

if errorlevel 1 (
    echo.
    echo BUILD FAILED
    exit /b 1
)

echo.
echo OK -^> TouchpadTablet.exe
