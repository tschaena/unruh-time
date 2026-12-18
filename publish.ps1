<#
.SYNOPSIS
    Builds the release: two self-contained single-file executables for 64-bit Windows,
    UnruhTime.exe (desktop app) and unruh.exe (command line). No .NET installation needed.
.PARAMETER Compress
    Compresses the executables (about 75 + 40 MB instead of 170 + 80 MB). The app then needs
    noticeably more memory while running (it unpacks itself in memory), so it is off by default.
.EXAMPLE
    .\publish.ps1                 # -> .\publish\UnruhTime.exe, .\publish\unruh.exe
    .\publish.ps1 -Output D:\Apps\UnruhTime
#>
param(
    [string] $Output = (Join-Path $PSScriptRoot 'publish'),
    [string] $Runtime = 'win-x64',
    [switch] $Compress
)

$ErrorActionPreference = 'Stop'

$common = @(
    '-c', 'Release',
    '-r', $Runtime,
    '--self-contained',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    "-p:EnableCompressionInSingleFile=$($Compress.IsPresent.ToString().ToLowerInvariant())",
    '-p:DebugType=none',
    '-o', $Output
)

foreach ($project in 'src/UnruhTime.App', 'src/UnruhTime.Cli') {
    Write-Host "Publishing $project ..." -ForegroundColor Cyan
    dotnet publish (Join-Path $PSScriptRoot $project) @common
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project" }
}

Get-ChildItem $Output -Filter *.exe | ForEach-Object {
    '{0,-16} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB)
}
