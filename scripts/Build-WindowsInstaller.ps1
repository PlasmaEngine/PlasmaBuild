<#
.SYNOPSIS
Builds the per-user Windows installer.

.DESCRIPTION
Publishes the self-contained win-x64 CLI, builds the Visual Studio extension, builds the Workbench with the
published CLI, and compiles installer/windows/PlasmaBuild.iss with Inno Setup 6. The version comes from
Directory.Build.props unless -Version is passed. Requires the .NET SDK, the PlasmaUI submodule
(git submodule update --init --recursive), the Visual Studio C++ tools and Inno Setup 6.

.OUTPUTS
The path of the installer.

.EXAMPLE
./scripts/Build-WindowsInstaller.ps1
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory = 'artifacts/installer',

    [string] $Version,

    [string] $InnoSetupCompiler
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

function Invoke-Tool {
    param([string] $FilePath, [string[]] $Arguments)
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$FilePath failed with exit code $LASTEXITCODE."
    }
}

$cliProject = Join-Path $repositoryRoot 'src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj'
$vsixProject = Join-Path $repositoryRoot 'src/PlasmaBuild.VisualStudio/PlasmaBuild.VisualStudio.csproj'
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = (& dotnet msbuild $cliProject -getProperty:Version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($Version)) {
        throw 'Could not read the version from Directory.Build.props.'
    }
}

if ([string]::IsNullOrWhiteSpace($InnoSetupCompiler)) {
    $candidates = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )
    $InnoSetupCompiler = $candidates |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) } |
        Select-Object -First 1
    if (-not $InnoSetupCompiler) {
        throw 'Inno Setup 6 (ISCC.exe) was not found. Install it or pass -InnoSetupCompiler.'
    }
}

$publish = Join-Path $repositoryRoot 'artifacts/publish/win-x64'
if (Test-Path -LiteralPath $publish) {
    Remove-Item -LiteralPath $publish -Recurse -Force
}

Invoke-Tool dotnet @('publish', $cliProject, '--configuration', 'Release', '--runtime', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=false', '-p:PublishTrimmed=false', '--output', $publish)

Invoke-Tool dotnet @('build', $vsixProject, '--configuration', 'Release')
$vsix = Join-Path $repositoryRoot 'src/PlasmaBuild.VisualStudio/bin/Release/net472/PlasmaBuild.VisualStudio.vsix'
$ideDirectory = Join-Path $publish 'IDE/VisualStudio'
New-Item -ItemType Directory -Force -Path $ideDirectory | Out-Null
Copy-Item -LiteralPath $vsix -Destination $ideDirectory -Force

& (Join-Path $PSScriptRoot 'Publish-WindowsGui.ps1') -OutputDirectory $publish -CliPath (Join-Path $publish 'plasmabuild.exe')

$output = if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $repositoryRoot $OutputDirectory }
New-Item -ItemType Directory -Force -Path $output | Out-Null
Invoke-Tool $InnoSetupCompiler @(
    (Join-Path $repositoryRoot 'installer/windows/PlasmaBuild.iss'),
    "/DAppVersion=$Version",
    "/DCliPublishDir=$publish",
    "/DVsixPath=$vsix",
    "/DOutputDir=$output")

$installer = Join-Path $output "PlasmaBuild-$Version-Windows-x64-Setup.exe"
if (-not (Test-Path -LiteralPath $installer)) {
    throw "Inno Setup did not produce $installer."
}

$installer
