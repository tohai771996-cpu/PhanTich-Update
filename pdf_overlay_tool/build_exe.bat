@echo off
chcp 65001 >nul
title Đóng gói Ứng dụng thành file EXE (PyInstaller)
cd /d "%~dp0"
echo Đang kiểm tra PyInstaller...
py -m pip install pyinstaller

echo.
echo Đang đóng gói PDF Overlay Tool thành file EXE độc lập...
py -m PyInstaller --noconsole --onefile --name="PDF_Overlay_Tool" --collect-all customtkinter --collect-all cv2 --collect-all fitz run_app.py

echo.
echo ========================================================
echo ĐÃ HOÀN TẤT ĐÓNG GÓI!
echo File EXE nằm trong thư mục: dist\PDF_Overlay_Tool.exe
echo ========================================================
pause
