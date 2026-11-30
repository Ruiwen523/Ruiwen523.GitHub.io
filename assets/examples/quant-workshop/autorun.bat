@echo off
setlocal
cd /d "%~dp0"
if "%~1"=="" (
    echo Usage: autorun.bat "C:\path\to\book-examples"
    echo The folder must contain Data.py and module_*.py.
    pause
    exit /b 2
)
if exist ".venv\Scripts\python.exe" (
    ".venv\Scripts\python.exe" main.py --book-dir "%~1" --serve
) else (
    python main.py --book-dir "%~1" --serve
)
endlocal
