@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo .NET Framework C# compiler not found: %CSC%
  exit /b 1
)
"%CSC%" /nologo /target:winexe /out:MouseBatteryEmbedded.exe /win32manifest:MouseBatteryEmbedded.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll MouseBatteryEmbedded.cs BatteryMonitor.cs
exit /b %ERRORLEVEL%
