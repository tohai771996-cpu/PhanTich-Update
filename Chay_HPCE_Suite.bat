@echo off
chcp 65001 >nul
title Khởi chạy HPCE Engineering Suite
cd /d "%~dp0HPCE_Engineering_Suite"
echo Đang mở HPCE Engineering Suite...
py main.py
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [LỖI] Không thể khởi chạy Suite.
    pause
)
