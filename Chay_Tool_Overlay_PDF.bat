@echo off
chcp 65001 >nul
title Khởi chạy Tool So Sánh Bản Vẽ PDF (Bluebeam Overlay)
cd /d "%~dp0pdf_overlay_tool"
echo Đang mở ứng dụng PDF Overlay Tool...
py run_app.py
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [LỖI] Không thể khởi chạy ứng dụng.
    pause
)
