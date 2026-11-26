@echo off
REM Downloads the latest mpv-2.dll for Windows (x86_64) and places it here.
REM Requires PowerShell 5+

echo Downloading mpv for Windows...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$url = 'https://sourceforge.net/projects/mpv-player-windows/files/libmpv/'; " ^
  "Write-Host 'Please download mpv-2.dll from https://sourceforge.net/projects/mpv-player-windows/files/libmpv/ '; " ^
  "Write-Host 'Extract mpv-2.dll and place it next to run.bat, then run run.bat'"

echo.
echo Quick install via winget (if available):
winget install mpv.mpv --silent 2>nul
if %ERRORLEVEL%==0 (
  echo mpv installed via winget. Finding DLL...
  for /f "tokens=*" %%i in ('where mpv.exe 2^>nul') do (
    set MPV_DIR=%%~dpi
    echo Found mpv at: %%i
    echo Looking for mpv-2.dll in %%~dpi...
    if exist "%%~dpi\mpv-2.dll" (
      copy "%%~dpi\mpv-2.dll" "%~dp0mpv-2.dll"
      echo Copied mpv-2.dll to %~dp0
    )
  )
) else (
  echo winget not available or mpv not found via winget.
  echo.
  echo MANUAL INSTALL:
  echo   1. Go to https://github.com/shinchiro/mpv-winbuild-cmake/releases
  echo   2. Download the latest mpv-dev-x86_64 zip
  echo   3. Extract mpv-2.dll and place it in: %~dp0
  echo   4. Run run.bat
)

pause
