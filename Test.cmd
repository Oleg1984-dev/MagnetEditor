@echo off
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /define:STUDIO_TEST /out:"%TEMP%\A6StudioTests.exe" Assets\Studio.cs Helper\Test.cs && "%TEMP%\A6StudioTests.exe"
if errorlevel 1 exit /b 1
set fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319
"%fx%\csc.exe" /nologo /main:CollageEditorTest /out:"%TEMP%\CollagePhotoTests.exe" /r:System.Web.Extensions.dll /r:"%fx%\WPF\System.Printing.dll" /r:"%fx%\WPF\WindowsBase.dll" Helper\CollageModel.cs Helper\CollagePrinting.cs Helper\CollageEditor.cs Helper\PhotoActions.cs Helper\PhoneUpload.cs Helper\CollageEditorTest.cs
if errorlevel 1 exit /b 1
"%TEMP%\CollagePhotoTests.exe" "%~dp0Windows" "%TEMP%"

