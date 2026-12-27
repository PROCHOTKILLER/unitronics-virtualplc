# Builds the example projects from their definitions (<example>/project.ps1) with the vlgen CLI (x86).
#   .\Build-Examples.ps1 -Vlgen C:\Tools\vlgen\vlgen.exe [-Example from-a-to-b,palletizer]
# The project file stores the full path it was built at, so the work directory must not contain a user name.
param(
    [Parameter(Mandatory = $true)][string]$Vlgen,
    [string[]]$Example,
    [string]$WorkDirectory = (Join-Path $env:PUBLIC 'Documents\factory-io-examples'),
    [int]$Parallel = 3
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$Vlgen = (Resolve-Path -LiteralPath $Vlgen).Path
$Example = @($Example | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
[void](New-Item -ItemType Directory -Force -Path $WorkDirectory)
$WorkDirectory = (Resolve-Path -LiteralPath $WorkDirectory).Path
if ("$WorkDirectory\".StartsWith("$env:USERPROFILE\", [StringComparison]::OrdinalIgnoreCase)) { throw "Choose a work directory outside $env:USERPROFILE; its path is stored in the project files." }

$build = {
    param($Library, $Directory, $Vlgen, $WorkDirectory)
    try {
        . $Library
        . (Join-Path $Directory 'project.ps1')
        Save-SceneProject $Directory $Vlgen $WorkDirectory
    }
    catch { "FAILED $(Split-Path $Directory -Leaf): $($_.Exception.Message)" }
}
$directories = @(Get-ChildItem -LiteralPath $root -Directory | Where-Object {
        (Test-Path -LiteralPath (Join-Path $_.FullName 'project.ps1')) -and (-not $Example -or $_.Name -in $Example) })
$jobs = @()
foreach ($directory in $directories) {
    while (@($jobs | Where-Object { $_.State -eq 'Running' }).Count -ge $Parallel) { Start-Sleep -Milliseconds 200 }
    $jobs += Start-Job -ScriptBlock $build -ArgumentList (Join-Path $PSScriptRoot 'FactoryIoProject.ps1'), $directory.FullName, $Vlgen, $WorkDirectory
}
$output = @($jobs | Wait-Job | Receive-Job)
$jobs | Remove-Job
$output
exit @($output | Where-Object { $_ -match '^FAILED' }).Count
