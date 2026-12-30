@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
if not exist "记忆之桥.exe" goto incomplete
if not exist "runtime\MemoryBridge.Cabinet.exe" goto incomplete
start "" "记忆之桥.exe"
exit /b
:incomplete
echo 请先完整解压记忆之桥，再双击「记忆之桥.exe」。
pause
exit /b 1
