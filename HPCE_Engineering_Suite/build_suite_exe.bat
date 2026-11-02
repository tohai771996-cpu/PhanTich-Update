@echo off
chcp 65001 >nul
title Đóng gói HPCE Engineering Suite thành file EXE
cd /d "%~dp0"
echo Đang đóng gói HPCE Engineering Suite thành 1 file EXE độc lập...
py -m PyInstaller --clean --noconfirm HPCE_Engineering_Suite.spec

echo.
echo ========================================================
echo HOÀN TẤT ĐÓNG GÓI!
echo File EXE nằm trong thư mục: dist\HPCE_Engineering_Suite.exe
echo ========================================================
pause
