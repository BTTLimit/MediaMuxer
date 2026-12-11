@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\package.ps1" %*
if errorlevel 1 (
  echo.
  echo Package failed.
  exit /b 1
)
echo.
echo Package OK.