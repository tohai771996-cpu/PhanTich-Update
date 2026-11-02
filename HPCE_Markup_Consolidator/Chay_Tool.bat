@echo off
chcp 65001 > nul
title HPCE - Review Markups Consolidator
echo ============================================================
echo   HPCE PTY LTD - BỘ CÔNG CỤ TỔNG HỢP REVIEW MARKUP
echo ============================================================
echo Đang khởi động giao diện ứng dụng...
py "%~dp0main.py"
if %errorlevel% neq 0 (
    echo.
    echo [Lỗi] Không thể khởi động qua launcher py, thử lại bằng python...
    python "%~dp0main.py"
)
