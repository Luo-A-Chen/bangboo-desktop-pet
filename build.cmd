@echo off
cd /d "%~dp0"

echo [1/4] Converting assets/atlas/spritesheet.webp...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup.ps1" -Force
if errorlevel 1 goto :failed

echo [2/4] Composing extra animation frames...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\compose-extra-rows.ps1"
if errorlevel 1 goto :failed

echo [3/4] Validating the sprite atlas...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\validate-pet.ps1"
if errorlevel 1 goto :failed

echo [4/4] Building the configured EXE...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-exe.ps1" -StopRunningPet -SkipValidation
if errorlevel 1 goto :failed

echo.
echo Done. The EXE was saved in the project root.
pause
exit /b 0

:failed
echo.
echo Build failed. Review the message above.
pause
exit /b 1
