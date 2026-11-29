@echo off
setlocal EnableDelayedExpansion
title WA Bulk Sender — Build

echo.
echo ============================================================
echo   WA Bulk Sender — Windows EXE Builder
echo ============================================================
echo.

:: ── 1. Locate Python in the virtual environment ───────────────────────────────
set "SCRIPT_DIR=%~dp0"
set "VENV_PYTHON=%SCRIPT_DIR%.venv\Scripts\python.exe"
if not exist "%VENV_PYTHON%" set "VENV_PYTHON=%SCRIPT_DIR%.env\Scripts\python.exe"

if exist "%VENV_PYTHON%" (
    set "PYTHON=%VENV_PYTHON%"
    echo [OK] Using venv Python: %VENV_PYTHON%
) else (
    :: Fall back to system Python
    where python >nul 2>&1
    if errorlevel 1 (
        echo [ERROR] Python not found. Activate your venv or install Python.
        pause & exit /b 1
    )
    set "PYTHON=python"
    echo [OK] Using system Python
)

:: ── 2. Install / upgrade build dependencies ───────────────────────────────────
echo.
echo [1/5] Installing build dependencies...
"%PYTHON%" -m pip install --quiet --upgrade pyinstaller pyinstaller-hooks-contrib tzdata
if errorlevel 1 ( echo [ERROR] pip install failed. & pause & exit /b 1 )
echo [OK] Dependencies ready.

:: ── 3. Clean previous build ───────────────────────────────────────────────────
echo.
echo [2/5] Cleaning previous build...
if exist "%SCRIPT_DIR%dist\WhatsappBulk"  rmdir /s /q "%SCRIPT_DIR%dist\WhatsappBulk"
if exist "%SCRIPT_DIR%build\WhatsappBulk" rmdir /s /q "%SCRIPT_DIR%build\WhatsappBulk"
echo [OK] Clean done.

:: ── 4. Run PyInstaller ────────────────────────────────────────────────────────
echo.
echo [3/5] Running PyInstaller (this takes 1-3 minutes)...
cd /d "%SCRIPT_DIR%"
"%PYTHON%" -m PyInstaller pyinstaller.spec --noconfirm --clean
if errorlevel 1 (
    echo.
    echo [ERROR] PyInstaller failed. Check the output above.
    pause & exit /b 1
)
echo [OK] PyInstaller done.

:: ── 5. Copy whatsapp-service folder into the dist output ──────────────────────
echo.
echo [4/5] Copying whatsapp-service into dist...
set "DIST_DIR=%SCRIPT_DIR%dist\WhatsappBulk"
set "WA_SRC=%SCRIPT_DIR%whatsapp-service"
set "WA_DEST=%DIST_DIR%\whatsapp-service"

if not exist "%WA_SRC%\server.js" (
    echo [WARN] whatsapp-service\server.js not found — skipping copy.
    echo        Place the whatsapp-service folder beside WhatsappBulk.exe manually.
) else (
    if exist "%WA_DEST%" rmdir /s /q "%WA_DEST%"
    mkdir "%WA_DEST%"
    :: Use xcopy instead of robocopy for compatibility
    xcopy "%WA_SRC%\*" "%WA_DEST%" /E /I /Y
    if errorlevel 1 (
        echo [WARN] File copy had issues, but continuing anyway.
    )
    echo [OK] whatsapp-service copied.
)

:: ── 6. Summary ────────────────────────────────────────────────────────────────
echo.
echo [5/5] Build complete!
echo.
echo ============================================================
echo   Output folder:  dist\WhatsappBulk\
echo   Executable:     dist\WhatsappBulk\WhatsappBulk.exe
echo ============================================================
echo.
echo Before distributing:
echo   1. Zip the entire dist\WhatsappBulk\ folder
echo   2. Target machine needs Node.js installed (node.js.org)
echo.
echo To run now:
echo   dist\WhatsappBulk\WhatsappBulk.exe
echo.

pause
endlocal
