@echo off
rem LiveCallTranslate v1.2.2 build (.NET Framework 4.8 csc, single exe)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:exe /out:LiveCallTranslate.exe ^
  /win32manifest:app.manifest /win32icon:app.ico ^
  /resource:logo.png,LiveCallTranslate.logo.png ^
  /reference:System.dll /reference:System.Core.dll ^
  /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
  /reference:System.Security.dll /reference:System.Web.Extensions.dll /reference:Microsoft.VisualBasic.dll /reference:System.IO.Compression.dll ^
  /reference:System.IO.Compression.FileSystem.dll ^
  Program.cs Ui.cs UiTest.cs Repair.cs Audio.cs GeminiLive.cs Settings.cs Assistant.cs Updater.cs
echo exit=%ERRORLEVEL%
