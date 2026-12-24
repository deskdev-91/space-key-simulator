@echo off
chcp 65001 >nul
title 发布到 GitHub - 空格键模拟器
cd /d "%~dp0"
set "GIT=C:\Program Files\Git\cmd\git.exe"
if not exist "%GIT%" set "GIT=git"
echo 正在推送到 https://github.com/deskdev-91/space-key-simulator
echo 首次运行会弹出 GitHub 登录（设备码已复制到剪贴板，浏览器里 Ctrl+V 粘贴并授权）
echo.
"%GIT%" push -f origin main
echo.
if %errorlevel%==0 (
  echo 上传完成：https://github.com/deskdev-91/space-key-simulator
) else (
  echo 上传失败，把上面的报错发我。
)
pause