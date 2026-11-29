@echo off
title WhatsappBulk Connector - Uninstall
cd /d "%~dp0"
del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\WhatsappBulk Connector.lnk" 2>nul
powershell -NoProfile -Command "Get-CimInstance Win32_Process -Filter \"Name='node.exe'\" | Where-Object { $_.CommandLine -like '*connector\src\index.js*' } | ForEach-Object { Stop-Process -Id $_.ProcessId }"
echo.
echo  Stopped and removed from Windows start-up.
echo  Your connections are still saved in the data folder - run Install.cmd to use them again,
echo  or delete this folder to remove everything (also press Disconnect on the website).
echo.
pause
