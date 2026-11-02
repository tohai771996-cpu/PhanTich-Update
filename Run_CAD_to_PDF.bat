@echo off
pushd "%~dp0"
if exist "%LOCALAPPDATA%\Programs\Python\Python314\pythonw.exe" (
    start "" "%LOCALAPPDATA%\Programs\Python\Python314\pythonw.exe" "CAD_Batch_PDF\app_gui.py"
    popd
    exit /b 0
)
if exist "%LOCALAPPDATA%\Programs\Python\Python314\python.exe" (
    start "" "%LOCALAPPDATA%\Programs\Python\Python314\python.exe" "CAD_Batch_PDF\app_gui.py"
    popd
    exit /b 0
)
start "" pythonw "CAD_Batch_PDF\app_gui.py"
popd
