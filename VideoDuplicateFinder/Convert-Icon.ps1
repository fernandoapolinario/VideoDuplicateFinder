# PowerShell Script to convert SVG icon to PNG and ICO format
# Requires: ImageMagick or similar tool

param(
	[string]$SvgFile = "icon.svg",
	[string]$OutputDir = ".",
	[int]$Size = 256
)

function Convert-SvgToPng {
	param(
		[string]$SvgPath,
		[string]$OutputPath,
		[int]$Width = 256,
		[int]$Height = 256
	)

	Write-Host "Converting SVG to PNG: $OutputPath"

	# Method 1: Try using ImageMagick if installed
	$imageMagickPath = "magick"
	if (Get-Command $imageMagickPath -ErrorAction SilentlyContinue) {
		& $imageMagickPath convert -density 300 $SvgPath -resize "${Width}x${Height}" $OutputPath
		return $true
	}

	# Method 2: Try Inkscape
	$inkscapePath = "inkscape"
	if (Get-Command $inkscapePath -ErrorAction SilentlyContinue) {
		& $inkscapePath $SvgPath --export-type=png --export-filename=$OutputPath -w $Width -h $Height
		return $true
	}

	Write-Host "ERROR: Neither ImageMagick nor Inkscape found!"
	Write-Host "Please install one of:"
	Write-Host "  - ImageMagick: https://imagemagick.org/script/download.php"
	Write-Host "  - Inkscape: https://inkscape.org/download/"
	return $false
}

function Convert-PngToIco {
	param(
		[string]$PngPath,
		[string]$OutputPath
	)

	Write-Host "Converting PNG to ICO: $OutputPath"

	# Try ImageMagick
	$imageMagickPath = "magick"
	if (Get-Command $imageMagickPath -ErrorAction SilentlyContinue) {
		& $imageMagickPath convert $PngPath -define icon:auto-resize -colors 256 $OutputPath
		return $true
	}

	Write-Host "ERROR: ImageMagick not found!"
	return $false
}

# Main script
Write-Host "================================"
Write-Host "Video Duplicate Finder Icon Converter"
Write-Host "================================"
Write-Host ""

$svgFullPath = Join-Path $OutputDir $SvgFile

if (-not (Test-Path $svgFullPath)) {
	Write-Host "ERROR: SVG file not found: $svgFullPath"
	exit 1
}

# Convert to PNG
$pngFile = Join-Path $OutputDir "icon-$Size.png"
if (Convert-SvgToPng -SvgPath $svgFullPath -OutputPath $pngFile -Width $Size -Height $Size) {
	Write-Host "✓ PNG created: $pngFile"
} else {
	Write-Host "✗ Failed to create PNG"
	exit 1
}

# Convert to ICO
$icoFile = Join-Path $OutputDir "icon.ico"
if (Convert-PngToIco -PngPath $pngFile -OutputPath $icoFile) {
	Write-Host "✓ ICO created: $icoFile"
} else {
	Write-Host "✗ Failed to create ICO"
	Write-Host ""
	Write-Host "Alternative: Use online converter"
	Write-Host "  1. Go to: https://icoconvert.com/"
	Write-Host "  2. Upload: $pngFile"
	Write-Host "  3. Download icon.ico"
	exit 1
}

Write-Host ""
Write-Host "================================"
Write-Host "Conversion complete!"
Write-Host "================================"
Write-Host ""
Write-Host "Generated files:"
Write-Host "  - $pngFile (PNG 256x256)"
Write-Host "  - $icoFile (Windows Icon)"
Write-Host ""
