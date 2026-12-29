@echo off
REM Video Duplicate Finder - v2.0 Installer/Launcher
REM This script starts the application from the publish folder

setlocal enabledelayedexpansion

REM Get the directory where this script is located
set SCRIPT_DIR=%~dp0

REM Check if VideoDuplicateFinder.exe exists
if exist "%SCRIPT_DIR%publish\VideoDuplicateFinder.exe" (
	echo.
	echo ========================================
	echo Video Duplicate Finder v2.0
	echo ========================================
	echo.
	echo Starting application...
	echo.

	REM Launch the application
	start "" "%SCRIPT_DIR%publish\VideoDuplicateFinder.exe"

	echo Application started!
	echo.
	timeout /t 2 /nobreak
	exit /b 0
) else (
	echo.
	echo ========================================
	echo ERROR - Application not found!
	echo ========================================
	echo.
	echo VideoDuplicateFinder.exe was not found in:
	echo "%SCRIPT_DIR%publish\"
	echo.
	echo Please make sure you:
	echo 1. Extracted the ZIP file completely
	echo 2. Have the publish folder in the same directory as this script
	echo.
	echo.
	pause
	exit /b 1
)
