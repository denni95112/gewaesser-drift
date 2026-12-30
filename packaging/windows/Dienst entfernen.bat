@echo off
net session >nul 2>&1
if errorlevel 1 (
    echo Bitte mit der rechten Maustaste anklicken und "Als Administrator ausfuehren" waehlen.
    pause
    exit /b 1
)
sc stop Drift >nul 2>&1
timeout /t 8 /nobreak >nul
sc delete Drift
netsh advfirewall firewall delete rule name="Gewaesser-Drift" >nul 2>&1
echo Der Dienst ist entfernt. Die Daten im Ordner "daten" bleiben.
pause
