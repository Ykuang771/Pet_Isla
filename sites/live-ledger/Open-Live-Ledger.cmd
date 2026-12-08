@echo off
setlocal
set "LIVE_LEDGER_PY=%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\pythonw.exe"
if exist "%LIVE_LEDGER_PY%" (
    start "" "%LIVE_LEDGER_PY%" "%~dp0server.py" --open
    exit /b
)
where pythonw.exe >nul 2>nul
if not errorlevel 1 (
    start "" pythonw.exe "%~dp0server.py" --open
    exit /b
)
where py.exe >nul 2>nul
if not errorlevel 1 (
    py.exe -3 "%~dp0server.py" --open
    if not errorlevel 1 exit /b
)
echo Python 3 could not start the local ledger. Restore the Codex runtime or install Python 3.
pause
