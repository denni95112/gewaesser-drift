@echo off
rem Erfundener Wind und erfundene Drohne zum Ueben und Zeigen, mit eigener Datenbank und ohne Verbindung zu UAV-BOS
cd /d "%~dp0"
start "" http://localhost:5091
Drift.exe --demo --urls=http://*:5091
pause
