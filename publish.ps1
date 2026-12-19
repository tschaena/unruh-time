<#
.SYNOPSIS
    Builds the release for 64-bit Windows: UnruhTime.exe (desktop app) and unruh.exe (command line).
.DESCRIPTION
    Default: framework-dependent and precompiled (ReadyToRun), as a folder of about 4 MB. Needs the
    .NET 10 Desktop Runtime on the machine (Windows asks to download it if it is missing). Starts
    fastest, especially the first start after a build or a reboot: there is little to read and to
    scan for the virus scanner.

    -SelfContained: the previous build, two single files of about 170 + 80 MB that run without any
    .NET installation. The first start is noticeably slower.
.PARAMETER SelfContained
    Builds self-contained single-file executables (no .NET installation needed).
.PARAMETER Compress
    Only with -SelfContained: compresses the executables (about 75 + 40 MB instead of 170 + 80 MB).
    The app then needs noticeably more memory while running (it unpacks itself in memory).
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\publish.ps1       # -> .\publish\UnruhTime.exe, .\publish\unruh.exe (+ DLLs)
    powershell -ExecutionPolicy Bypass -File .\publish.ps1 -Output D:\Apps\UnruhTime
    powershell -ExecutionPolicy Bypass -File .\publish.ps1 -SelfContained
    (Without -ExecutionPolicy Bypass, Windows refuses to run the unsigned script.)
.NOTES
    Exit Unruh Time before publishing into the folder it runs from. When switching between the two
    kinds of build, use an empty output folder, so no files of the other kind are left behind.
#>
param(
    [string] $Output = (Join-Path $PSScriptRoot 'publish'),
    [string] $Runtime = 'win-x64',
    [switch] $SelfContained,
    [switch] $Compress
)

$ErrorActionPreference = 'Stop'

if ($Compress -and -not $SelfContained) {
    throw '-Compress only works together with -SelfContained.'
}

$common = @(
    '-c', 'Release',
    '-r', $Runtime,
    '-p:DebugType=none',
    '-o', $Output
)

if ($SelfContained) {
    $common += @(
        '--self-contained',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        "-p:EnableCompressionInSingleFile=$($Compress.IsPresent.ToString().ToLowerInvariant())"
    )
}
else {
    $common += @(
        '--no-self-contained',
        '-p:PublishSingleFile=false',
        '-p:PublishReadyToRun=true'
    )
}

foreach ($project in 'src/UnruhTime.App', 'src/UnruhTime.Cli') {
    Write-Host "Publishing $project ..." -ForegroundColor Cyan
    dotnet publish (Join-Path $PSScriptRoot $project) @common
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project" }
}

Get-ChildItem $Output -Filter *.exe | ForEach-Object {
    '{0,-16} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB)
}
$total = (Get-ChildItem $Output -File | Measure-Object Length -Sum).Sum
'{0,-16} {1,6:N1} MB' -f 'folder total', ($total / 1MB)
