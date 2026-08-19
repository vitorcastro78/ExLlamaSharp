@echo off
setlocal
set LOG=%TEMP%\ExLlamaSharp-Reinstall-Clean.log
echo started %DATE% %TIME% > "%LOG%"

echo Killing leftover ExLlamaSharp python/server processes >> "%LOG%"
wmic process where "ExecutablePath like '%%ExLlamaSharp%%'" delete >> "%LOG%" 2>&1
taskkill /F /IM ExLlamaSharp.Server.exe >> "%LOG%" 2>&1
taskkill /F /IM ExLlamaSharp.Tray.exe >> "%LOG%" 2>&1
sc stop ExLlamaSharp >> "%LOG%" 2>&1
timeout /t 3 /nobreak >nul

powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Users\vitor\source\repos\ExLlamaSharp\packaging\Uninstall.ps1" -RemoveData >> "%LOG%" 2>&1

timeout /t 2 /nobreak >nul

if exist "C:\Program Files\ExLlamaSharp" rmdir /s /q "C:\Program Files\ExLlamaSharp" >> "%LOG%" 2>&1
if exist "C:\ProgramData\ExLlamaSharp" rmdir /s /q "C:\ProgramData\ExLlamaSharp" >> "%LOG%" 2>&1

echo PF exists? >> "%LOG%"
if exist "C:\Program Files\ExLlamaSharp" (echo YES>>"%LOG%") else (echo NO>>"%LOG%")
echo PD exists? >> "%LOG%"
if exist "C:\ProgramData\ExLlamaSharp" (echo YES>>"%LOG%") else (echo NO>>"%LOG%")

echo launching Setup.exe >> "%LOG%"
"C:\Users\vitor\source\repos\ExLlamaSharp\publish\ExLlamaSharp-Setup-win-x64.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-
echo Setup exit %ERRORLEVEL% >> "%LOG%"
echo finished %DATE% %TIME% >> "%LOG%"
