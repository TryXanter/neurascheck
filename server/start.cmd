@echo off
cd /d "%~dp0"
python -B verify.py serve
pause
