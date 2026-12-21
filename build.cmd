@echo off
cd /d "%~dp0"
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
%FW%\csc.exe /nologo /nowarn:28 /codepage:65001 /target:winexe /out:K2.exe /win32icon:src\k2.ico /resource:src\ui.xaml,ui.xaml /r:%FW%\WPF\PresentationFramework.dll /r:%FW%\WPF\PresentationCore.dll /r:%FW%\WPF\WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs || exit /b 1
start /wait "" K2.exe --selftest
if errorlevel 1 exit /b 1
echo OK
