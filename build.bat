@echo off
rem SnowHere! derleme betigi - Windows ile gelen .NET Framework 4 derleyicisini kullanir.
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" -nologo -target:winexe -codepage:65001 -optimize -r:System.Device.dll -out:SnowHere.exe SnowHere.cs
if errorlevel 1 (
  echo Derleme basarisiz.
  exit /b 1
)
echo SnowHere.exe hazir.
