[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Executable
)

$executablePath = (Resolve-Path $Executable).Path
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$fixtureSource = Join-Path $repositoryRoot 'examples\ExampleGame'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("PlasmaBuild-PackagedGenerator-{0}" -f [Guid]::NewGuid().ToString('N'))

try {
    New-Item -ItemType Directory -Path $fixture | Out-Null
    Copy-Item (Join-Path $fixtureSource 'ExampleGame.target.cs') $fixture
    Copy-Item (Join-Path $fixtureSource 'ExampleGame.workspace.cs') $fixture
    Copy-Item (Join-Path $fixtureSource 'Source') $fixture -Recurse

    Push-Location $fixture
    try {
        & $executablePath generate project --ide vs2026
        if ($LASTEXITCODE -ne 0) {
            throw "Packaged project generation failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    $solutionPath = Join-Path $fixture 'ExampleGame.slnx'
    $solution = Get-Content $solutionPath -Raw
    @(
        '<Folder Name="/Project/">',
        '<Folder Name="/Launcher/" />',
        '<Folder Name="/Launcher/Windows/">',
        'ExampleGameEditor_Windows-x64_Build.vcxproj',
        'ExampleGamePlayer_Android-ARM64_Build.vcxproj'
    ) | ForEach-Object {
        if (-not $solution.Contains($_)) {
            throw "Generated solution is missing expected content: $_"
        }
    }

    if ($solution.Contains('_Deploy.vcxproj')) {
        throw 'Generated solution unexpectedly contains a legacy deploy project.'
    }

    $launchers = Get-ChildItem (Join-Path $fixture 'Intermediate\ProjectFiles') -Filter '*_Build.vcxproj' -Recurse
    if ($launchers.Count -lt 2) {
        throw 'Generated solution does not contain the expected launcher projects.'
    }

    foreach ($launcher in $launchers) {
        $project = Get-Content $launcher.FullName -Raw
        if (-not $project.Contains('<PlasmaBuildProjectRole>Launcher</PlasmaBuildProjectRole>')) {
            throw "Launcher metadata is missing from '$($launcher.Name)'."
        }
    }

    Write-Host "Packaged generator smoke test passed with $($launchers.Count) launchers."
}
finally {
    if (Test-Path $fixture) {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
