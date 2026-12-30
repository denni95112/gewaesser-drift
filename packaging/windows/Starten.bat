@echo off
rem Startet das Programm in diesem Fenster. Zum Beenden das Fenster schliessen.
cd /d "%~dp0"
start "" http://localhost:5090
Drift.exe
pause
