@echo off
setlocal
set "ADDIN_ROOT=%APPDATA%\Autodesk\Revit\Addins\2024"
set "PLUGIN_DIR=%ADDIN_ROOT%\HT.PrecastModel"

if not exist "%PLUGIN_DIR%" mkdir "%PLUGIN_DIR%"
copy /Y "%~dp0HT.PrecastModel.dll" "%PLUGIN_DIR%\HT.PrecastModel.dll" >nul
if errorlevel 1 (
    echo [ERROR] Khong the ghi de HT.PrecastModel.dll - Hay dong Revit 2024 truoc khi cai!
    pause
    exit /b 1
)
copy /Y "%~dp0HT.PrecastModel.addin" "%ADDIN_ROOT%\HT.PrecastModel.addin" >nul

echo.
echo [OK] Da cai dat thanh cong HT.PrecastModel cho Revit 2024!
echo     DLL   : %PLUGIN_DIR%\HT.PrecastModel.dll
echo     Addin : %ADDIN_ROOT%\HT.PrecastModel.addin
echo.
echo Hay mo Revit 2024 -> tab "HT Tool C#" -> nut "Precast Model".
pause