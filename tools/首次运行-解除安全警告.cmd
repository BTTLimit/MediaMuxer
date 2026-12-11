@echo off
chcp 936 >nul
setlocal
pushd "%~dp0"

set "APP="
for /f "delims=" %%F in ('dir /b /a-d "音视频合成器*.exe" 2^>nul') do set "APP=%%F"

echo.
echo  音视频合成器 - 首次运行
echo  ----------------------------------------
if not defined APP (
  echo  找不到 音视频合成器*.exe，请把本文件放在 exe 同一目录。
  echo.
  pause
  popd
  exit /b 1
)

echo  找到程序：%APP%
echo  正在解除 Windows 对下载文件的锁定...
echo.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath . -Filter '音视频合成器*.exe' | Unblock-File; Get-ChildItem -LiteralPath . -Filter '使用说明.txt' | Unblock-File"
if errorlevel 1 goto failed

echo  已解除锁定，正在启动程序...
echo.
echo  提示：要让所有电脑都不再提示“未知发布者”，需要给 exe 做代码签名；
echo        本脚本只是解除当前文件的网络锁定（Mark-of-the-Web）。
echo.
start "" "%~dp0%APP%"
popd
exit /b 0

:failed
echo.
echo  自动解除失败。
echo  请右键 音视频合成器*.exe - 属性 - 勾选“解除锁定” - 确定，然后再双击运行。
echo.
pause
popd
exit /b 1