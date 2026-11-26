@echo off
REM Windows TV Client launcher
REM Place mpv-2.dll in this folder (download from https://mpv.io/installation/)

cd /d "%~dp0"
python -m tvclient %*
