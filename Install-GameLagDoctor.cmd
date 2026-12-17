@echo off
setlocal
set "ARCH=x86"
if /i "%PROCESSOR_ARCHITECTURE%"=="AMD64" set "ARCH=x64"
if /i "%PROCESSOR_ARCHITEW6432%"=="AMD64" set "ARCH=x64"
set "SOURCE=%~dp0release\win-%ARCH%"
if not exist "%SOURCE%\GameLagDoctor.exe" (
  echo No matching %ARCH% application files were found.
  echo Extract the complete release bundle before running this installer.
  pause
  exit /b 2
)
set "DEST=%LOCALAPPDATA%\Programs\GameLagDoctor"
if not exist "%DEST%" mkdir "%DEST%"
xcopy "%SOURCE%\*" "%DEST%\" /E /I /Y /Q
if errorlevel 1 (
  echo Installation failed while copying application files.
  pause
  exit /b 3
)
cscript.exe //nologo "%~dp0CreateShortcut.vbs" "%DEST%\GameLagDoctor.exe"
if errorlevel 1 echo The app is installed, but the Start Menu shortcut could not be created.
echo Installed the %ARCH% build to %DEST%
echo.
echo Start GameLagDoctor from the Start Menu.
pause
