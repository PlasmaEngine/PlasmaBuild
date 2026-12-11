<#
.SYNOPSIS
Builds the PlasmaBuild Workbench (PlasmaBuildUI.exe) and copies it, with the libraries it loads, to an output folder.

.DESCRIPTION
The Workbench is a PlasmaUI application in src/PlasmaBuild.Workbench, and PlasmaBuild builds it. The script runs
`plasmabuild build PlasmaBuildUI` with the CLI passed as -CliPath (by default the plasmabuild.exe already in the output
folder, so a release builds its Workbench with the CLI it ships), then copies PlasmaBuildUI.exe, the third-party DLLs
next to it and the Visual C++ runtime. PlasmaUI's libraries are linked statically, so FreeType is the only DLL the
build stages. Requires the PlasmaUI submodule
(git submodule update --init --recursive) and the Visual Studio C++ tools.

.EXAMPLE
./scripts/Publish-WindowsGui.ps1 -OutputDirectory artifacts/publish/win-x64
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $OutputDirectory,

    [string] $CliPath,

    [ValidateSet('Development', 'Release', 'Shipping')]
    [string] $Configuration = 'Shipping'
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$workbenchRoot = Join-Path $repositoryRoot 'src/PlasmaBuild.Workbench'
$resolvedOutputDirectory = if ([IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory
} else {
    Join-Path $repositoryRoot $OutputDirectory
}

$plasmaUiRules = Join-Path $workbenchRoot 'ThirdParty/PlasmaUI/Code'
if (-not (Test-Path -LiteralPath $plasmaUiRules)) {
    throw 'The PlasmaUI submodule is missing. Run: git submodule update --init --recursive'
}

if ([string]::IsNullOrWhiteSpace($CliPath)) {
    $CliPath = Join-Path $resolvedOutputDirectory 'plasmabuild.exe'
}
if (-not (Test-Path -LiteralPath $CliPath)) {
    throw "The PlasmaBuild CLI was not found at '$CliPath'. Publish it first or pass -CliPath."
}

Push-Location $workbenchRoot
try {
    & $CliPath build PlasmaBuildUI --platform Windows --arch X64 --configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "The Workbench build failed with exit code $LASTEXITCODE."
    }
} finally {
    Pop-Location
}

$workbenchExecutable = Get-ChildItem -LiteralPath (Join-Path $workbenchRoot 'Binaries') -Recurse -Filter 'PlasmaBuildUI.exe' |
    Where-Object { $_.Directory.Name -like "Windows*_$Configuration" } |
    Sort-Object LastWriteTimeUtc -Descending |
    Select-Object -First 1
if (-not $workbenchExecutable) {
    throw "The build did not produce PlasmaBuildUI.exe for $Configuration."
}
$binaryDirectory = $workbenchExecutable.Directory.FullName

New-Item -ItemType Directory -Force -Path $resolvedOutputDirectory | Out-Null
Copy-Item -LiteralPath $workbenchExecutable.FullName -Destination $resolvedOutputDirectory -Force

# The third-party DLLs sit next to the executable. PlasmaUI's own libraries are static, so a pl*.dll there is left over
# from a build before PlasmaUI 0.5 (or from a shared PlasmaUI build, which the release does not use) and is not shipped.
$libraries = Get-ChildItem -LiteralPath $binaryDirectory -Filter '*.dll' |
    Where-Object { $_.Name -notlike 'pl*.dll' }
$libraries | Copy-Item -Destination $resolvedOutputDirectory -Force

$compilerRuntimeFiles = @('msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll')
$missingCompilerRuntime = $compilerRuntimeFiles | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $resolvedOutputDirectory $_))
}
if ($missingCompilerRuntime) {
    $visualStudioRoots = @(
        (Join-Path ${env:ProgramFiles} 'Microsoft Visual Studio'),
        (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) }

    $runtimeDirectory = $visualStudioRoots |
        ForEach-Object {
            Get-ChildItem -LiteralPath $_ -Directory -Recurse -ErrorAction SilentlyContinue |
                Where-Object {
                    $_.Name -like 'Microsoft.VC*.CRT' -and
                    $_.FullName -match '\\x64\\' -and
                    $_.FullName -notmatch '\\onecore\\' -and
                    $_.FullName -notmatch '\\debug_nonredist\\'
                }
        } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1

    if ($runtimeDirectory) {
        Get-ChildItem -LiteralPath $runtimeDirectory.FullName -Filter '*.dll' |
            Copy-Item -Destination $resolvedOutputDirectory -Force
    }
}

@(
    'PlasmaBuildUI.exe',
    'freetype.dll',
    'msvcp140.dll',
    'vcruntime140.dll',
    'vcruntime140_1.dll'
) | ForEach-Object {
    if (-not (Test-Path -LiteralPath (Join-Path $resolvedOutputDirectory $_))) {
        throw "Required Workbench file '$_' was not deployed."
    }
}

Write-Host "PlasmaBuild Workbench deployed to $resolvedOutputDirectory"
