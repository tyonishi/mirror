@echo off
setlocal
set "APP=%~dp0artifacts\normal\Mirror.Desktop.exe"
if not exist "%APP%" goto missing
start "" "%APP%"
exit /b 0
:missing
echo Mirror has not been built.
pause
exit /b 1