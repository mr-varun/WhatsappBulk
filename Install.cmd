@echo off
title WhatsappBulk Connector - Install
cd /d "%~dp0"
echo.
echo  Installing the WhatsappBulk Connector for this Windows user...
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-startup.ps1" >nul
if errorlevel 1 ( echo  [!] Could not add it to Windows start-up. & pause & exit /b 1 )
echo  [OK] Starts automatically when you log in to Windows.
wscript.exe "%~dp0start-hidden.vbs" --open
echo  [OK] Started. Its page opens at http://127.0.0.1:47800
echo.
echo  Next: on the website open Staff Tools - WhatsApp - Connect my WhatsApp,
echo        type the 6-digit code into the connector page, then scan the QR code.
echo.
pause
