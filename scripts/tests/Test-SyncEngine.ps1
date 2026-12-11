<#
.SYNOPSIS
Tests scripts/Sync-Engine.ps1 against a temporary upstream repository and temporary engine layouts.

.DESCRIPTION
Never touches a real engine: every scenario creates its own engine folder (Utilities/PlasmaBuild with an
UPSTREAM.json, engine-owned files and build outputs) under the temp directory and deletes it afterwards.
Exits with 1 when a check fails. Runs on Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
./scripts/tests/Test-SyncEngine.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$syncScript = Join-Path (Split-Path -Parent $PSScriptRoot) 'Sync-Engine.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ("PlasmaBuild-SyncTests-" + [Guid]::NewGuid().ToString('N'))
$upstream = Join-Path $work 'upstream'
$script:Failures = New-Object System.Collections.Generic.List[string]
$script:Checks = 0
$isWindowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT

function Assert-That {
    param([bool] $Condition, [string] $Message)
    $script:Checks++
    if (-not $Condition) {
        $script:Failures.Add("$($script:Scenario): $Message")
        Write-Host "    FAIL $Message" -ForegroundColor Red
    }
}

function Invoke-TestGit {
    param([string[]] $Arguments)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & git -C $upstream @Arguments 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $output" }
        return @($output | ForEach-Object { "$_" })
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

function Write-TestFile {
    param([string] $Root, [string] $RelativePath, [string] $Content)
    $path = Join-Path $Root $RelativePath
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $path))
    [IO.File]::WriteAllText($path, $Content)
}

function Read-TestFile {
    param([string] $Root, [string] $RelativePath)
    return [IO.File]::ReadAllText((Join-Path $Root $RelativePath))
}

function Test-TestFile {
    param([string] $Root, [string] $RelativePath)
    return Test-Path -LiteralPath (Join-Path $Root $RelativePath)
}

function Get-TreeFingerprint {
    param([string] $Root)
    $lines = Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        "$($_.FullName.Substring($Root.Length))=$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)"
    }
    return ($lines -join "`n")
}

function Set-UpstreamFiles {
    param([hashtable] $Files)
    foreach ($entry in $Files.GetEnumerator()) {
        if ($null -eq $entry.Value) {
            Remove-Item -LiteralPath (Join-Path $upstream $entry.Key) -Force
        }
        else {
            Write-TestFile $upstream $entry.Key $entry.Value
        }
    }
    Invoke-TestGit @('add', '-A') | Out-Null
    Invoke-TestGit @('commit', '-q', '-m', 'Update') | Out-Null
    return @(Invoke-TestGit @('rev-parse', 'HEAD'))[0].Trim()
}

$firstFiles = @{
    'Directory.Build.props' = "<Project><PropertyGroup><VersionPrefix>1.0.0</VersionPrefix></PropertyGroup></Project>`n"
    'Directory.Packages.props' = "<Project />`n"
    'README.md' = "# PlasmaBuild`n"
    'assets/branding/plasmabuild.ico' = "icon`n"
    'assets/branding/plasmabuild-icon.png' = "png`n"
    'src/PlasmaBuild.CLI/Program.cs' = "class Program { }`n"
    'src/PlasmaBuild.Core/A.cs' = "class A { int Value => 1; }`n"
    'src/PlasmaBuild.Core/Old.cs' = "class Old { }`n"
    'src/PlasmaBuild.Core/Sub/Deep.cs' = "class Deep { }`n"
    'src/PlasmaBuild.Executors/NotIncluded.cs' = "class NotIncluded { }`n"
    'tests/Ignored.cs' = "class Ignored { }`n"
    'scripts/Build-WindowsInstaller.ps1' = "param([string] `$OutputDirectory)`n[IO.File]::WriteAllText((Join-Path `$OutputDirectory 'PlasmaBuild-9.9.9-Windows-x64-Setup.exe'), 'installer')`n"
    'scripts/package-linux.sh' = "#!/usr/bin/env bash`nset -euo pipefail`noutput=''`nwhile [ `$# -gt 0 ]; do case `"`$1`" in --output) output=`"`$2`"; shift 2 ;; *) shift ;; esac; done`nmkdir -p `"`$output`"`nprintf archive > `"`$output/PlasmaBuild-9.9.9-Linux-x64.tar.gz`"`n"
}

$secondChanges = @{
    'Directory.Build.props' = "<Project><PropertyGroup><VersionPrefix>1.1.0</VersionPrefix></PropertyGroup></Project>`n"
    'PlasmaBuild.globalconfig' = "is_global = true`n"
    'src/PlasmaBuild.Core/A.cs' = "class A { int Value => 2; }`n"
    'src/PlasmaBuild.Core/New.cs' = "class New { }`n"
    'src/PlasmaBuild.Core/Old.cs' = $null
    'src/PlasmaBuild.Core/Sub/Deep.cs' = $null
}

$engineOwned = @{
    'global.json' = "{ `"sdk`": { `"version`": `"10.0.303`" } }`n"
    'NuGet.Config' = "<configuration />`n"
    'linux-sdk.json' = "{ }`n"
    '.gitignore' = "bin/`nobj/`n"
    'Directory.Build.local.props' = "<Project><PropertyGroup><RuntimeIdentifiers>linux-x64</RuntimeIdentifiers></PropertyGroup></Project>`n"
    'ENGINE-NOTES.md' = "Not managed by the sync.`n"
    'src/PlasmaBuild.Core/packages.lock.json' = "{ `"version`": 1 }`n"
    'src/PlasmaBuild.Core/bin/Release/PlasmaBuild.Core.dll' = "binary"
    'src/PlasmaBuild.Core/obj/project.assets.json' = "{ }"
}

function New-Engine {
    param([string] $Name, [string] $Commit, [string] $ExtraUpstreamJson = '')
    $engine = Join-Path $work $Name
    $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
    foreach ($entry in $firstFiles.GetEnumerator()) {
        if ($entry.Key.StartsWith('src/PlasmaBuild.Executors') -or $entry.Key.StartsWith('tests/') -or $entry.Key.StartsWith('scripts/')) { continue }
        Write-TestFile $snapshot $entry.Key $entry.Value
    }
    foreach ($entry in $engineOwned.GetEnumerator()) {
        Write-TestFile $snapshot $entry.Key $entry.Value
    }
    Write-TestFile $snapshot 'UPSTREAM.json' (@(
        '{',
        '  "repository": "https://example.invalid/Plasma.Build.git",',
        "  `"commit`": `"$Commit`",",
        '  "includedProjects": [ "PlasmaBuild.CLI", "PlasmaBuild.Core" ],',
        "$ExtraUpstreamJson  `"localAdditions`": [ `"global.json pins the SDK`" ]",
        '}') -join "`n")
    return $engine
}

function Invoke-Sync {
    param([hashtable] $Parameters)
    return & $syncScript -UpstreamPath $upstream @Parameters 6>$null
}

function Invoke-Scenario {
    param([string] $Name, [scriptblock] $Body)
    $script:Scenario = $Name
    Write-Host "  $Name"
    try {
        & $Body
    }
    catch {
        Assert-That $false "unexpected error: $($_.Exception.Message)`n$($_.ScriptStackTrace)"
    }
}

try {
    [void][IO.Directory]::CreateDirectory($upstream)
    Invoke-TestGit @('init', '-q') | Out-Null
    Invoke-TestGit @('config', 'user.email', 'tests@example.invalid') | Out-Null
    Invoke-TestGit @('config', 'user.name', 'Sync Tests') | Out-Null
    Invoke-TestGit @('config', 'core.autocrlf', 'false') | Out-Null
    $first = Set-UpstreamFiles $firstFiles
    $second = Set-UpstreamFiles $secondChanges

    Write-Host 'Sync-Engine.ps1'

    Invoke-Scenario 'Sync copies upstream changes and keeps engine files' {
        $engine = New-Engine 'clean' $first
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        $upstreamJson = Read-TestFile $snapshot 'UPSTREAM.json'

        $result = Invoke-Sync @{ EnginePath = $engine }

        Assert-That ((Read-TestFile $snapshot 'src/PlasmaBuild.Core/A.cs') -eq $secondChanges['src/PlasmaBuild.Core/A.cs']) 'A.cs is updated'
        Assert-That (Test-TestFile $snapshot 'src/PlasmaBuild.Core/New.cs') 'New.cs is added'
        Assert-That (-not (Test-TestFile $snapshot 'src/PlasmaBuild.Core/Old.cs')) 'Old.cs is deleted'
        Assert-That (-not (Test-TestFile $snapshot 'src/PlasmaBuild.Core/Sub')) 'the emptied Sub folder is removed'
        Assert-That ((Read-TestFile $snapshot 'Directory.Build.props') -eq $secondChanges['Directory.Build.props']) 'root files are updated'
        Assert-That ((Test-TestFile $snapshot 'PlasmaBuild.globalconfig') -and (Read-TestFile $snapshot 'PlasmaBuild.globalconfig') -eq $secondChanges['PlasmaBuild.globalconfig']) 'the analyzer settings Directory.Build.props references are copied'
        Assert-That (-not (Test-TestFile $snapshot 'src/PlasmaBuild.Executors')) 'projects that are not included are not copied'
        Assert-That (-not (Test-TestFile $snapshot 'tests')) 'folders outside the snapshot are not copied'
        foreach ($owned in $engineOwned.Keys) {
            Assert-That ((Test-TestFile $snapshot $owned) -and (Read-TestFile $snapshot $owned) -eq $engineOwned[$owned]) "$owned is kept"
        }
        Assert-That ((Read-TestFile $snapshot 'UPSTREAM.json') -eq $upstreamJson.Replace($first, $second)) 'UPSTREAM.json changes only the commit'
        Assert-That ($result.Commit -eq $second) 'the result names the synced commit'
        Assert-That (@($result.LocalChanges).Count -eq 0) 'no local changes are reported'

        $again = Invoke-Sync @{ EnginePath = $engine }
        Assert-That (@($again.Copied).Count -eq 0 -and @($again.Deleted).Count -eq 0) 'a second sync changes nothing'
    }

    Invoke-Scenario 'Run with -File, the script syncs from the repository that contains it' {
        # Windows PowerShell leaves $PSScriptRoot empty in parameter defaults when it runs a script with -File.
        $engine = New-Engine 'file' $first
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        $copy = Join-Path $upstream 'scripts/Sync-Engine.ps1'
        Copy-Item -LiteralPath $syncScript -Destination $copy
        $previous = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $shell = (Get-Process -Id $PID).Path
            $output = & $shell -NoProfile -ExecutionPolicy Bypass -File $copy -EnginePath $engine 2>&1
            $exitCode = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $previous
            Remove-Item -LiteralPath $copy -Force
        }

        Assert-That ($exitCode -eq 0) "the script succeeds (exit code ${exitCode}: $($output -join ' '))"
        Assert-That ((Read-TestFile $snapshot 'src/PlasmaBuild.Core/A.cs') -eq $secondChanges['src/PlasmaBuild.Core/A.cs']) 'the snapshot is synced'
    }

    Invoke-Scenario '-WhatIf reports without writing' {
        $engine = New-Engine 'whatif' $first
        $before = Get-TreeFingerprint $engine

        $result = Invoke-Sync @{ EnginePath = $engine; WhatIf = $true }

        Assert-That ((Get-TreeFingerprint $engine) -eq $before) 'the engine is unchanged'
        Assert-That (@($result.Copied) -contains 'src/PlasmaBuild.Core/A.cs') 'the planned copies are reported'
        Assert-That (@($result.Deleted) -contains 'src/PlasmaBuild.Core/Old.cs') 'the planned deletions are reported'
    }

    Invoke-Scenario 'Local changes stop the sync unless -Force' {
        $engine = New-Engine 'conflict' $first
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        Write-TestFile $snapshot 'src/PlasmaBuild.Core/A.cs' "class A { int Value => 42; }`n"
        Write-TestFile $snapshot 'src/PlasmaBuild.Core/EngineOnly.cs' "class EngineOnly { }`n"
        $before = Get-TreeFingerprint $engine

        $message = $null
        try { Invoke-Sync @{ EnginePath = $engine } | Out-Null } catch { $message = $_.Exception.Message }

        Assert-That ($null -ne $message -and $message -like '*2 engine change(s) would be overwritten*') "the sync stops and explains why (got: $message)"
        Assert-That ((Get-TreeFingerprint $engine) -eq $before) 'nothing is written'

        $result = Invoke-Sync @{ EnginePath = $engine; Force = $true } 3>$null
        Assert-That ((Read-TestFile $snapshot 'src/PlasmaBuild.Core/A.cs') -eq $secondChanges['src/PlasmaBuild.Core/A.cs']) '-Force overwrites the change'
        Assert-That (-not (Test-TestFile $snapshot 'src/PlasmaBuild.Core/EngineOnly.cs')) '-Force removes files upstream does not have'
        Assert-That (@($result.LocalChanges | Where-Object { $_.Path -eq 'src/PlasmaBuild.Core/A.cs' -and $_.Change -eq 'modified' }).Count -eq 1) 'the overwritten change is reported'
    }

    Invoke-Scenario 'Local changes that match upstream do not stop the sync' {
        $engine = New-Engine 'upstreamed' $first
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        Write-TestFile $snapshot 'src/PlasmaBuild.Core/New.cs' $secondChanges['src/PlasmaBuild.Core/New.cs']
        Write-TestFile $snapshot 'src/PlasmaBuild.Core/A.cs' $secondChanges['src/PlasmaBuild.Core/A.cs']
        Remove-Item -LiteralPath (Join-Path $snapshot 'src/PlasmaBuild.Core/Old.cs')

        $result = Invoke-Sync @{ EnginePath = $engine }

        Assert-That (@($result.LocalChanges).Count -eq 3) 'the three changes are reported'
        Assert-That (@($result.LocalChanges | Where-Object { -not $_.AlreadyUpstream }).Count -eq 0) 'all of them match upstream'
        Assert-That ((Read-TestFile $snapshot 'UPSTREAM.json') -like "*$second*") 'the commit is recorded'
    }

    Invoke-Scenario 'Line-ending differences are not local changes' {
        $engine = New-Engine 'crlf' $first
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        Write-TestFile $snapshot 'src/PlasmaBuild.CLI/Program.cs' $firstFiles['src/PlasmaBuild.CLI/Program.cs'].Replace("`n", "`r`n")

        $result = Invoke-Sync @{ EnginePath = $engine }

        Assert-That (@($result.LocalChanges).Count -eq 0) 'CRLF copies match the LF originals'
        Assert-That (-not (@($result.Copied) -contains 'src/PlasmaBuild.CLI/Program.cs')) 'unchanged files are not rewritten'
    }

    Invoke-Scenario 'preservedFiles in UPSTREAM.json are kept' {
        $engine = New-Engine 'preserved' $first '  "preservedFiles": [ "src/PlasmaBuild.Core/EngineOnly.cs" ],
'
        $snapshot = Join-Path $engine 'Utilities/PlasmaBuild'
        Write-TestFile $snapshot 'src/PlasmaBuild.Core/EngineOnly.cs' "class EngineOnly { }`n"

        $result = Invoke-Sync @{ EnginePath = $engine }

        Assert-That (Test-TestFile $snapshot 'src/PlasmaBuild.Core/EngineOnly.cs') 'the preserved file is kept'
        Assert-That (@($result.LocalChanges).Count -eq 0) 'the preserved file is not a local change'
    }

    Invoke-Scenario 'An unknown recorded commit fails with a hint' {
        $engine = New-Engine 'unknown' '0123456789abcdef0123456789abcdef01234567'

        $message = $null
        try { Invoke-Sync @{ EnginePath = $engine } | Out-Null } catch { $message = $_.Exception.Message }

        Assert-That ($null -ne $message -and $message -like '*Fetch*') "the error suggests fetching (got: $message)"
    }

    Invoke-Scenario 'A folder without a snapshot fails' {
        $message = $null
        try { Invoke-Sync @{ EnginePath = (Join-Path $work 'missing') } | Out-Null } catch { $message = $_.Exception.Message }

        Assert-That ($null -ne $message -and $message -like '*UPSTREAM.json*') "the error names UPSTREAM.json (got: $message)"
    }

    Invoke-Scenario '-RefreshPrebuilt copies the packages under the engine names' {
        $engine = New-Engine 'prebuilt' $first

        $result = Invoke-Sync @{ EnginePath = $engine; RefreshPrebuilt = $true } 3>$null

        $precompiled = Join-Path $engine 'Data/Tools/Precompiled'
        Assert-That ((Test-TestFile $precompiled 'PlasmaBuild-Linux-x64.tar.gz') -and (Read-TestFile $precompiled 'PlasmaBuild-Linux-x64.tar.gz') -eq 'archive') 'the Linux archive is copied'
        if ($isWindowsHost) {
            Assert-That ((Read-TestFile $precompiled 'PlasmaBuild-Windows-x64-Setup.exe') -eq 'installer') 'the Windows installer is copied'
        }
        Assert-That (@($result.Prebuilt) -contains 'PlasmaBuild-Linux-x64.tar.gz') 'the refreshed packages are reported'
    }

    Invoke-Scenario '-RefreshPrebuilt refuses a dirty working tree' {
        $engine = New-Engine 'dirty' $first
        $readme = Join-Path $upstream 'README.md'
        $original = [IO.File]::ReadAllText($readme)
        [IO.File]::WriteAllText($readme, "# Changed`n")
        try {
            $message = $null
            try { Invoke-Sync @{ EnginePath = $engine; RefreshPrebuilt = $true } | Out-Null } catch { $message = $_.Exception.Message }

            Assert-That ($null -ne $message -and $message -like '*must be clean*') "the error explains the working tree requirement (got: $message)"
            Assert-That (-not (Test-TestFile $engine 'Data/Tools/Precompiled')) 'no packages are copied'
        }
        finally {
            [IO.File]::WriteAllText($readme, $original)
        }
    }
}
finally {
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}

Write-Host ''
if ($script:Failures.Count -gt 0) {
    Write-Host "$($script:Failures.Count) of $($script:Checks) checks failed:" -ForegroundColor Red
    foreach ($failure in $script:Failures) { Write-Host "  $failure" -ForegroundColor Red }
    exit 1
}
Write-Host "All $($script:Checks) checks passed."
