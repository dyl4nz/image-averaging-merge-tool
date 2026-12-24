@echo off
rem Builds ImageMerge.exe with the C# compiler that ships with Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:ImageMerge.exe ImageMerge.cs
if errorlevel 1 pause
