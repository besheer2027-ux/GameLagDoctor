@echo off
setlocal enabledelayedexpansion
rem ---------------------------------------------------------------------------
rem Builds the GameLagDoctor setup program in one step.
rem
rem What it needs:
rem   1. Inno Setup 6, free:  https://jrsoftware.org/isdl.php
rem   2. The self-contained app build beside this folder, as
rem      "app-self-contained-win-x64". It is the big zip in the delivery package:
rem      extract it and keep the folder name.
rem
rem Nothing is downloaded at install time: the payload is that self-contained
rem build, so setup works on a machine with no .NET installed.
rem
rem Double-click this file. It stops and says what is missing instead of
rem producing a broken setup. Arabic steps are in TEST-CHECKLIST.md, step 9.
rem ---------------------------------------------------------------------------

set "HERE=%~dp0"
set "ROOT=%HERE%.."
set "PAYLOAD="

if exist "%ROOT%\app-self-contained-win-x64\GameLagDoctor.exe" set "PAYLOAD=%ROOT%\app-self-contained-win-x64"
if not defined PAYLOAD if exist "%ROOT%\artifacts\publish-win-x64\GameLagDoctor.exe" set "PAYLOAD=%ROOT%\artifacts\publish-win-x64"

if not defined PAYLOAD (
  echo.
  echo The app build was not found.
  echo.
  echo Extract the self-contained zip so that the folder "app-self-contained-win-x64"
  echo sits next to the "installer" folder, then run this file again.
  echo.
  echo   expected: %ROOT%\app-self-contained-win-x64\GameLagDoctor.exe
  echo.
  echo The .NET SDK route also works: run build-release.ps1, which fills
  echo artifacts\publish-win-x64.
  echo.
  pause
  exit /b 2
)

if not exist "%PAYLOAD%\PresentMon.exe" (
  echo.
  echo Warning: PresentMon.exe is not in the app folder.
  echo The setup will build, but frame capture will not work on the installed copy.
  echo.
)

set "ISCC="
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do if not defined ISCC set "ISCC=%%I"

if not defined ISCC (
  echo.
  echo Inno Setup 6 is not installed.
  echo.
  echo Install it first from:  https://jrsoftware.org/isdl.php
  echo It is free. Take the default options, then run this file again.
  echo.
  pause
  exit /b 3
)

echo Payload: %PAYLOAD%
echo Compiler: %ISCC%
echo.

"%ISCC%" /DPayload="%PAYLOAD%" "%HERE%GameLagDoctor.iss"
if errorlevel 1 (
  echo.
  echo The compiler reported an error above. Nothing was produced.
  pause
  exit /b 4
)

echo.
echo Done. The setup program is in:
echo   %HERE%Output
echo.
echo Install it, run the app once, then uninstall it to check that everything
echo it changed is put back. See TEST-CHECKLIST.md, step 9.
echo.
pause
exit /b 0
