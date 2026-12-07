@echo off
rem PhoneBox fork: installs the phone's monitor (monitor-setup.ps1 next to this file) with admin rights.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor-setup.ps1"
