@echo off
cd /d "%~dp0"
set fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319
"%fx%\csc.exe" /nologo /target:winexe /out:Assets\StreamingAssets\Collage.exe /r:"%fx%\WPF\System.Printing.dll" /r:"%fx%\WPF\WindowsBase.dll" Assets\Studio.cs Helper\Windows.cs
if errorlevel 1 exit /b 1
if not exist Windows mkdir Windows

"%fx%\csc.exe" /nologo /target:winexe /out:Windows\Collage.exe /r:System.Web.Extensions.dll /r:"%fx%\WPF\System.Printing.dll" /r:"%fx%\WPF\WindowsBase.dll" Helper\CollageModel.cs Helper\CollagePrinting.cs Helper\CollageEditor.cs Helper\PhotoActions.cs Helper\PhoneUpload.cs
if errorlevel 1 exit /b 1
