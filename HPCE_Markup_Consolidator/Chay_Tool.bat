@echo off
chcp 65001 > nul
title HPCE - Review Markups Consolidator
echo ============================================================
echo   HPCE PTY LTD - BỘ CÔNG CỤ TỔNG HỢP REVIEW MARKUP
echo ============================================================
echo Dang khoi dong giao dien ung dung...
py "%~dp0main.py"
if %errorlevel% neq 0 (
    echo.
    echo [Loi] Khong the khoi dong qua launcher py, thu lai bang python...
    python "%~dp0main.py"
)
pause
