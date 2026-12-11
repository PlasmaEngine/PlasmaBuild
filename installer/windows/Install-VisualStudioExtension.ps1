[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $VsixPath,

    [switch] $Interactive,

    [switch] $Uninstall,

    [string] $SilentMarkerPath
)

$extensionId = 'PlasmaTechnology.PlasmaBuild.VisualStudio'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) {
    Write-Host 'Visual Studio was not detected; keeping the VSIX for manual installation.'
    exit 0
}

$json = & $vswhere -products * -version '[17.0,)' -format json -utf8
if ($LASTEXITCODE -ne 0) {
    throw 'vswhere failed while locating Visual Studio.'
}

$installations = @($json | ConvertFrom-Json | ForEach-Object {
    [pscustomobject]@{
        DisplayName = $_.displayName
        Version = $_.installationVersion
        Path = $_.installationPath
    }
} | Where-Object {
    Test-Path -LiteralPath (Join-Path $_.Path 'Common7\IDE\VSIXInstaller.exe')
} | Sort-Object { [version]$_.Version } -Descending)

if ($installations.Count -eq 0) {
    Write-Host 'No compatible Visual Studio instances were detected.'
    exit 0
}

$useInteractiveInstaller = $Interactive -and
    ([string]::IsNullOrWhiteSpace($SilentMarkerPath) -or
     -not (Test-Path -LiteralPath $SilentMarkerPath))

if ($useInteractiveInstaller) {
    # One normal invocation is intentional. Microsoft's VSIX Installer discovers
    # all compatible instances and owns selection, consent, and diagnostics.
    $installer = Join-Path $installations[0].Path 'Common7\IDE\VSIXInstaller.exe'
    if ($Uninstall) {
        & $installer "/uninstall:$extensionId"
    }
    else {
        & $installer $VsixPath
    }

    # Cancellation and errors are already presented by the standard installer;
    # do not turn a user cancellation into a failure of the CLI installation.
    exit 0
}

$failures = @()
foreach ($installation in $installations) {
    $installer = Join-Path $installation.Path 'Common7\IDE\VSIXInstaller.exe'
    if ($Uninstall) {
        & $installer /quiet "/uninstall:$extensionId"
    }
    else {
        & $installer /quiet $VsixPath
    }

    if ($LASTEXITCODE -ne 0) {
        $failures += "$($installation.DisplayName) ($($installation.Path)), exit code $LASTEXITCODE"
    }
}

if ($failures.Count -gt 0 -and -not $Uninstall) {
    throw "VSIX installation failed for: $($failures -join '; ')"
}
