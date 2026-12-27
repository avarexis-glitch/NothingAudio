@echo off
setlocal
cd /d "%~dp0"
set "fx=%SystemRoot%\Microsoft.NET\FrameworkArm64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "mode=/target:winexe /out:NothingAudio.exe /win32icon:Source\Audio.ico"
if /i "%~1"=="test" set "mode=/target:exe /define:TEST /out:AudioTests.exe"
"%fx%\csc.exe" /nologo /codepage:65001 /optimize+ /platform:anycpu %mode% /r:"%fx%\WPF\PresentationFramework.dll" /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\WindowsBase.dll" /r:"%fx%\System.Xaml.dll" /resource:Source\Window.xaml,Window.xaml Source\*.cs
if errorlevel 1 exit /b 1
if /i "%~1"=="test" AudioTests.exe --test
exit /b %errorlevel%
