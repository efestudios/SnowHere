@echo off
rem SnowHere! derleme betigi - Windows ile gelen .NET Framework 4 derleyicisini kullanir.
rem Fizik: Rengine : Snow (Apache-2.0, EFE STUDIOS) kaynaklari ayni exe'ye derlenir.
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "Rengine\src\Rengine\World.cs" (
  echo Rengine klasoru bulunamadi. SnowHere.cs ile ayni yerde Rengine\ olmali.
  exit /b 1
)
"%CSC%" -nologo -target:winexe -codepage:65001 -optimize -nowarn:1591 -r:System.Device.dll -out:SnowHere.exe SnowHere.cs Rengine\src\Rengine\*.cs Rengine\src\Rengine.Snow\*.cs
if errorlevel 1 (
  echo Derleme basarisiz.
  exit /b 1
)
echo SnowHere.exe hazir.
