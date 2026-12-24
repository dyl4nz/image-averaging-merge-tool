@echo off
rem Builds ImageMerge.exe with the C# compiler that ships with Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:ImageMerge.exe /resource:web\index.html,index.html /resource:web\qrcode.js,qrcode.js src\*.cs
if errorlevel 1 (pause & exit /b 1)
echo Built ImageMerge.exe
