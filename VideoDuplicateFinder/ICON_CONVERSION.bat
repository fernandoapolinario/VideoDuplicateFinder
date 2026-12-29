@echo off
REM Script to convert SVG to ICO using ImageMagick or similar tools
REM This is a documentation file for the icon conversion process

REM Option 1: Using ImageMagick (if installed)
REM magick convert icon.svg -define icon:auto-resize -colors 256 icon.ico

REM Option 2: Using Inkscape
REM inkscape icon.svg --export-type=png --export-filename=icon-256.png
REM magick convert icon-256.png icon.ico

REM Option 3: Online converter
REM 1. Go to: https://icoconvert.com/
REM 2. Upload icon.svg
REM 3. Convert to ICO
REM 4. Download icon.ico

REM Option 4: Using .NET (PowerShell)
REM See icon-converter.ps1

echo Icon conversion options documented. See comments above.
