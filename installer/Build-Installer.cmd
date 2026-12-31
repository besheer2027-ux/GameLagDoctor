@echo off
setlocal enabledelayedexpansion
rem ---------------------------------------------------------------------------
rem Builds the GameLagDoctor setup program in one step.
rem
rem What it needs:
rem   1. Inno Setup 6, free:  https://jrsoftware.org/isdl.php
rem   2. The app build beside this folder, as "App" (the package lays it out that
rem      way). In the repository, the published folder or build-release.ps1
rem      output works instead.
rem
rem Nothing is downloaded at install time: the payload is the self-contained
rem build, so setup works on a machine with no .NET installed.
rem
rem Double-click this file. It stops and says what is missing instead of
rem producing a broken setup. Arabic steps are in TEST-CHECKLIST.md, step 7.
rem ---------------------------------------------------------------------------

set "HERE=%~dp0"
set "ROOT=%HERE%.."
set "PAYLOAD="

if exist "%ROOT%\App\GameLagDoctor.exe" set "PAYLOAD=%ROOT%\App"
if not defined PAYLOAD if exist "%ROOT%\app-self-contained-win-x64\GameLagDoctor.exe" set "PAYLOAD=%ROOT%\app-self-contained-win-x64"
if not defined PAYLOAD if exist "%ROOT%\artifacts\publish-win-x64\GameLagDoctor.exe" set "PAYLOAD=%ROOT%\artifacts\publish-win-x64"

if not defined PAYLOAD (
  echo.
  echo The app build was not found.
  echo.
  echo Keep the folder "App" next to the "Installer" folder, then run this file again.
  echo.
  echo   expected: %ROOT%\App\GameLagDoctor.exe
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

rem The script expects the licence, the icon and the notices one level above itself, the way the
rem repository lays them out. The package keeps them inside Installer\, so they are staged into a
rem temporary folder with that shape and compiled there; the script itself is never edited.
set "STAGE=%TEMP%\gld-installer-%RANDOM%%RANDOM%"
mkdir "%STAGE%\installer" >nul 2>&1
copy /y "%HERE%GameLagDoctor.iss" "%STAGE%\installer\" >nul
for %%F in (app.ico LICENSE THIRD-PARTY-NOTICES.md README.md) do (
  if exist "%HERE%%%F" copy /y "%HERE%%%F" "%STAGE%\" >nul
  if not exist "%STAGE%\%%F" if exist "%ROOT%\%%F" copy /y "%ROOT%\%%F" "%STAGE%\" >nul
)
if not exist "%STAGE%\app.ico" (
  echo.
  echo app.ico is missing next to this script, so the setup program cannot be built.
  echo.
  pause
  exit /b 5
)

echo Payload: %PAYLOAD%
echo Compiler: %ISCC%
echo.

"%ISCC%" /DPayload="%PAYLOAD%" /O"%HERE%Output" "%STAGE%\installer\GameLagDoctor.iss"
set "RESULT=%ERRORLEVEL%"
rmdir /s /q "%STAGE%" >nul 2>&1

if not "%RESULT%"=="0" (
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
echo it changed is put back. See TEST-CHECKLIST.md, step 7.
echo.
pause
exit /b 0
