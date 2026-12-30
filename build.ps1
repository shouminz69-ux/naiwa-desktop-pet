#Requires -Version 5.1

[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string]$AssetsDirectory = (Join-Path $PSScriptRoot 'assets'),

    [ValidateNotNullOrEmpty()]
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),

    [switch]$RunTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Check native exit codes explicitly on both Windows PowerShell and PowerShell 7.
if (Test-Path 'Variable:PSNativeCommandUseErrorActionPreference') {
    $PSNativeCommandUseErrorActionPreference = $false
}

function Resolve-BuildDirectory {
    param(
        [string]$Path,
        [string]$Label,
        [switch]$MustExist
    )

    try {
        $resolvedDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    }
    catch {
        throw "$Label must be a valid filesystem directory."
    }

    if ($MustExist -and -not [System.IO.Directory]::Exists($resolvedDirectory)) {
        throw "$Label does not exist. Use -AssetsDirectory to select your private sprite assets."
    }

    return $resolvedDirectory
}

function Test-SpriteAsset {
    param(
        [string]$Directory,
        [string]$FileName,
        [int]$MinimumWidth,
        [int]$MinimumHeight
    )

    $assetPath = Join-Path $Directory $FileName
    if (-not [System.IO.File]::Exists($assetPath)) {
        throw "Missing '$FileName'. Add your own sprite sheet or use -AssetsDirectory."
    }

    try {
        $image = [System.Drawing.Image]::FromFile($assetPath)
    }
    catch {
        throw "Cannot read '$FileName'. Supply a valid, readable PNG image."
    }

    try {
        if ($image.RawFormat.Guid -ne [System.Drawing.Imaging.ImageFormat]::Png.Guid) {
            throw "'$FileName' must be a PNG image. Renaming another image format is insufficient."
        }

        if ($image.Width -lt $MinimumWidth -or $image.Height -lt $MinimumHeight) {
            throw ("'{0}' must be at least {1}x{2} pixels; received {3}x{4}." -f `
                $FileName, $MinimumWidth, $MinimumHeight, $image.Width, $image.Height)
        }

        $hasAlpha = [System.Drawing.Image]::IsAlphaPixelFormat($image.PixelFormat)
        $hasAlpha = $hasAlpha -or (($image.Flags -band [int][System.Drawing.Imaging.ImageFlags]::HasAlpha) -ne 0)
        if (-not $hasAlpha) {
            Write-Warning "'$FileName' has no alpha channel. A transparent background is recommended."
        }
    }
    finally {
        $image.Dispose()
    }

    return $assetPath
}

function Invoke-BuildCompiler {
    param(
        [string]$Compiler,
        [string[]]$Arguments,
        [string]$Label
    )

    & $Compiler @Arguments
    $compilerExitCode = $LASTEXITCODE
    if ($compilerExitCode -ne 0) {
        throw "$Label compilation failed (exit code $compilerExitCode)."
    }
}

if ([string]::IsNullOrWhiteSpace($env:WINDIR)) {
    throw 'Building requires Windows and the .NET Framework C# compiler.'
}

$compilerPath = $null
foreach ($frameworkDirectory in @('Framework64', 'Framework')) {
    $candidatePath = Join-Path $env:WINDIR ("Microsoft.NET\{0}\v4.0.30319\csc.exe" -f $frameworkDirectory)
    if ([System.IO.File]::Exists($candidatePath)) {
        $compilerPath = $candidatePath
        break
    }
}

if (-not $compilerPath) {
    throw 'The .NET Framework C# compiler was not found. Install or enable .NET Framework 4.8, then retry.'
}

# Resolve supplied relative paths before changing to the project directory.
$assetsPath = Resolve-BuildDirectory -Path $AssetsDirectory -Label 'The assets directory' -MustExist
$outputPath = Resolve-BuildDirectory -Path $OutputDirectory -Label 'The output directory'

$requiredSources = @('src\Frog.cs', 'src\app.manifest')
if ($RunTests) {
    $requiredSources += 'tests\GazeTests.cs'
}
foreach ($sourceName in $requiredSources) {
    if (-not [System.IO.File]::Exists((Join-Path $PSScriptRoot $sourceName))) {
        throw "Missing project file '$sourceName'. Restore it before building."
    }
}

try {
    Add-Type -AssemblyName System.Drawing
}
catch {
    throw 'System.Drawing could not be loaded. Run this build on Windows with .NET Framework installed.'
}

$currentAsset = Test-SpriteAsset -Directory $assetsPath -FileName 'current.png' -MinimumWidth 1536 -MinimumHeight 2288
$previousAsset = Test-SpriteAsset -Directory $assetsPath -FileName 'previous.png' -MinimumWidth 1536 -MinimumHeight 1248

try {
    [void][System.IO.Directory]::CreateDirectory($outputPath)
}
catch {
    throw 'Cannot create the output directory. Select a writable directory with -OutputDirectory.'
}

$commonArguments = @(
    '/nologo'
    '/platform:anycpu'
    '/optimize+'
    '/debug-'
    '/codepage:65001'
    '/reference:System.dll'
    '/reference:System.Drawing.dll'
    '/reference:System.Windows.Forms.dll'
    '/win32manifest:src\app.manifest'
    ("/resource:{0},current.png" -f $currentAsset)
    ("/resource:{0},previous.png" -f $previousAsset)
)

# Use relative source names in diagnostics and omit debug information that could
# retain the local source directory.
Push-Location -LiteralPath $PSScriptRoot
try {
    $applicationFile = Join-Path $outputPath 'Naiwa.exe'
    $applicationArguments = $commonArguments + @(
        '/target:winexe'
        '/main:Frog'
        ("/out:{0}" -f $applicationFile)
        'src\Frog.cs'
    )
    Invoke-BuildCompiler -Compiler $compilerPath -Arguments $applicationArguments -Label 'Application'
    Write-Host 'Built Naiwa.exe.'

    if ($RunTests) {
        $testFile = Join-Path $outputPath 'GazeTests.exe'
        $testArguments = $commonArguments + @(
            '/target:exe'
            '/main:TestGaze'
            ("/out:{0}" -f $testFile)
            'src\Frog.cs'
            'tests\GazeTests.cs'
        )
        Invoke-BuildCompiler -Compiler $compilerPath -Arguments $testArguments -Label 'Test'

        & $testFile
        $testExitCode = $LASTEXITCODE
        if ($testExitCode -ne 0) {
            throw "Tests failed (exit code $testExitCode)."
        }
        Write-Host 'Tests passed.'
    }
}
finally {
    Pop-Location
}
