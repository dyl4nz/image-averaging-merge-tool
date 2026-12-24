@echo off
rem Installs FFmpeg, needed only for video.
winget install -e --id Gyan.FFmpeg
echo.
echo Close and reopen Image Merge to pick it up.
pause
