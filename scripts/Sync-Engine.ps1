<#
.SYNOPSIS
Updates an engine's PlasmaBuild source snapshot (Utilities/PlasmaBuild) from this repository.

.DESCRIPTION
The snapshot is described by Utilities/PlasmaBuild/UPSTREAM.json: "commit" is the Plasma.Build commit it was taken
from, "includedProjects" the src/ projects it contains, and "localAdditions"/"localFixes" describe engine changes.

The script:
  1. Compares the snapshot with the recorded commit (git show <commit>:<path>, through git archive) and reports
     files the engine changed, added or deleted since then. It stops when there are any, unless -Force. Local
     changes whose content already matches the new upstream version are reported but do not stop the sync.
  2. Copies the included src/ projects and the root files from -Ref (default HEAD), deletes snapshot files that
     no longer exist upstream, and leaves bin/ and obj/ alone.
  3. Keeps the engine's own files: global.json, NuGet.Config, packages.lock.json, *-sdk.json, .gitignore,
     Directory.Build.local.props, UPSTREAM.json and any "preservedFiles" patterns in UPSTREAM.json.
  4. Sets UPSTREAM.json's "commit" to the synced commit; other fields are left as they are.
  5. With -RefreshPrebuilt, builds the Windows installer (scripts/Build-WindowsInstaller.ps1, Windows only) and
     the Linux archive (scripts/package-linux.sh) from this repository and copies them to the engine's
     Data/Tools/Precompiled as PlasmaBuild-Windows-x64-Setup.exe and PlasmaBuild-Linux-x64.tar.gz.

UPSTREAM.json may also list "includedFiles" to replace the default root files (Directory.Build.props,
Directory.Packages.props, the PlasmaBuild.globalconfig analyzer settings that Directory.Build.props references,
README.md and the branding icons the CLI project embeds).

.PARAMETER EnginePath
Root of the engine repository (the folder that contains Utilities/PlasmaBuild).

.PARAMETER Ref
Plasma.Build commit, branch or tag to sync. Defaults to HEAD.

.PARAMETER Force
Overwrite engine changes made since the recorded commit, and build prebuilt packages from a working tree that has
uncommitted changes or is not at -Ref.

.PARAMETER RefreshPrebuilt
Also rebuild the prebuilt packages in Data/Tools/Precompiled.

.PARAMETER UpstreamPath
The Plasma.Build repository to sync from. Defaults to the repository that contains this script.

.EXAMPLE
./scripts/Sync-Engine.ps1 -EnginePath ../PlasmaEngine -WhatIf

.EXAMPLE
./scripts/Sync-Engine.ps1 -EnginePath ../PlasmaEngine -RefreshPrebuilt
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Low')]
param(
    [Parameter(Mandatory = $true)]
    [string] $EnginePath,

    [string] $Ref = 'HEAD',

    [switch] $Force,

    [switch] $RefreshPrebuilt,

    [string] $UpstreamPath
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Windows PowerShell leaves $PSScriptRoot empty in parameter defaults when it runs a script with -File, so the
# default is applied here.
if ([string]::IsNullOrEmpty($UpstreamPath)) { $UpstreamPath = Split-Path -Parent $PSScriptRoot }

$DefaultRootFiles = @(
    'Directory.Build.props',
    'Directory.Packages.props',
    'PlasmaBuild.globalconfig',
    'README.md',
    'assets/branding/plasmabuild.ico',
    'assets/branding/plasmabuild-icon.png'
)

# File-name patterns (or path patterns, when they contain '/') the engine owns.
$DefaultPreservedFiles = @(
    'global.json',
    'NuGet.Config',
    'packages.lock.json',
    '*-sdk.json',
    '.gitignore',
    'Directory.Build.local.props',
    'UPSTREAM.json'
)

$PrebuiltPackages = @{
    Windows = 'PlasmaBuild-Windows-x64-Setup.exe'
    Linux = 'PlasmaBuild-Linux-x64.tar.gz'
}

function Invoke-Git {
    param([string[]] $Arguments, [switch] $AllowFailure)

    # Windows PowerShell turns redirected native stderr into errors, which 'Stop' would throw on.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & git -C $script:UpstreamRoot @Arguments 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }

    $standardOutput = @($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
    $standardError = @($output | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
    if ($exitCode -ne 0 -and -not $AllowFailure) {
        throw "git $($Arguments -join ' ') failed with exit code ${exitCode}: $($standardError -join ' ')"
    }

    [pscustomobject]@{ ExitCode = $exitCode; Output = $standardOutput; Error = $standardError }
}

function Get-RelativePath {
    param([string] $Root, [string] $Path)
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $fullPath = [IO.Path]::GetFullPath($Path)
    return $fullPath.Substring($rootPath.Length + 1).Replace('\', '/')
}

function Test-BuildOutput {
    param([string] $RelativePath)
    foreach ($segment in $RelativePath.Split('/')) {
        if ($segment -eq 'bin' -or $segment -eq 'obj') { return $true }
    }
    return $false
}

function Test-Preserved {
    param([string] $RelativePath)
    $name = $RelativePath.Split('/')[-1]
    foreach ($pattern in $script:PreservedFiles) {
        if ($pattern.Contains('/')) {
            if ($RelativePath -like $pattern) { return $true }
        }
        elseif ($name -like $pattern) {
            return $true
        }
    }
    return $false
}

# Lists the managed files under a snapshot-shaped folder: the included projects and root files, without build
# outputs or engine-owned files. Returns a dictionary of relative path -> full path.
function Get-ManagedFiles {
    param([string] $Root)
    $files = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($managed in $script:ManagedRoots) {
        $path = Join-Path $Root $managed
        if (Test-Path -LiteralPath $path -PathType Container) {
            foreach ($file in Get-ChildItem -LiteralPath $path -Recurse -File -Force) {
                $relative = Get-RelativePath $Root $file.FullName
                if (-not (Test-BuildOutput $relative) -and -not (Test-Preserved $relative)) {
                    $files[$relative] = $file.FullName
                }
            }
        }
        elseif ((Test-Path -LiteralPath $path -PathType Leaf) -and -not (Test-Preserved $managed)) {
            $files[$managed] = $path
        }
    }
    return $files
}

# Extracts the managed paths of a commit into a folder with git archive (applying the checkout's line endings).
function Export-Commit {
    param([string] $Commit, [string] $Destination)
    [void][IO.Directory]::CreateDirectory($Destination)
    $present = @($script:ManagedRoots | Where-Object { (Invoke-Git @('cat-file', '-e', "${Commit}:$_") -AllowFailure).ExitCode -eq 0 })
    if ($present.Count -eq 0) { return }

    $archive = "$Destination.zip"
    Invoke-Git (@('archive', '--format=zip', "--output=$archive", $Commit, '--') + $present) | Out-Null
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $Destination)
    [IO.File]::Delete($archive)
}

# Compares two files, ignoring CRLF/LF differences in text files.
function Test-SameContent {
    param([string] $Left, [string] $Right)
    $leftBytes = [IO.File]::ReadAllBytes($Left)
    $rightBytes = [IO.File]::ReadAllBytes($Right)
    if ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($leftBytes, $rightBytes)) {
        return $true
    }
    if ([Array]::IndexOf($leftBytes, [byte]0) -ge 0 -or [Array]::IndexOf($rightBytes, [byte]0) -ge 0) {
        return $false
    }
    $encoding = New-Object System.Text.UTF8Encoding($false)
    return $encoding.GetString($leftBytes).Replace("`r`n", "`n") -ceq $encoding.GetString($rightBytes).Replace("`r`n", "`n")
}

function Get-JsonProperty {
    param($Object, [string] $Name)
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function ConvertTo-BashPath {
    param([string] $Path)
    $full = [IO.Path]::GetFullPath($Path)
    if ($full -match '^([A-Za-z]):[\\/](.*)$') {
        return '/' + $Matches[1].ToLowerInvariant() + '/' + $Matches[2].Replace('\', '/')
    }
    return $full
}

function Find-Bash {
    $isWindowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
    if (-not $isWindowsHost) {
        $bash = Get-Command bash -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($bash) { return $bash.Source }
        return $null
    }

    # Git for Windows' bash; System32\bash.exe would start WSL instead. git.exe is in cmd\ or bin\ of the Git
    # installation, or in mingw64\bin\ when the PATH comes from Git Bash.
    $git = Get-Command git -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($git) {
        $folder = Split-Path -Parent $git.Source
        for ($level = 0; $level -lt 2 -and $folder; $level++) {
            $folder = Split-Path -Parent $folder
            foreach ($candidate in @((Join-Path $folder 'bin\bash.exe'), (Join-Path $folder 'usr\bin\bash.exe'))) {
                if (Test-Path -LiteralPath $candidate) { return $candidate }
            }
        }
    }
    return $null
}

# --- Resolve inputs -------------------------------------------------------------------------------------------------

$script:UpstreamRoot = [IO.Path]::GetFullPath($UpstreamPath)
$engineRoot = [IO.Path]::GetFullPath($EnginePath)
$snapshot = Join-Path $engineRoot 'Utilities/PlasmaBuild'
$upstreamFile = Join-Path $snapshot 'UPSTREAM.json'
if (-not (Test-Path -LiteralPath $upstreamFile)) {
    throw "No PlasmaBuild snapshot was found: '$upstreamFile' does not exist. Pass the engine repository root as -EnginePath."
}

$upstreamText = [IO.File]::ReadAllText($upstreamFile)
$upstream = $upstreamText | ConvertFrom-Json
$recordedCommit = Get-JsonProperty $upstream 'commit'
$includedProjects = @(Get-JsonProperty $upstream 'includedProjects')
if ([string]::IsNullOrWhiteSpace($recordedCommit)) { throw "$upstreamFile has no ""commit""." }
if ($includedProjects.Count -eq 0 -or $null -eq $includedProjects[0]) { throw "$upstreamFile has no ""includedProjects""." }

$rootFiles = @(Get-JsonProperty $upstream 'includedFiles')
if ($rootFiles.Count -eq 0 -or $null -eq $rootFiles[0]) { $rootFiles = $DefaultRootFiles }
$script:PreservedFiles = @($DefaultPreservedFiles)
$extraPreserved = @(Get-JsonProperty $upstream 'preservedFiles')
if ($extraPreserved.Count -gt 0 -and $null -ne $extraPreserved[0]) { $script:PreservedFiles += $extraPreserved }
$script:ManagedRoots = @($includedProjects | ForEach-Object { "src/$_" }) + $rootFiles

if ((Invoke-Git @('cat-file', '-e', "$recordedCommit^{commit}") -AllowFailure).ExitCode -ne 0) {
    throw "The recorded commit $recordedCommit is not in $script:UpstreamRoot. Fetch it first (git fetch origin)."
}
$targetCommit = (Invoke-Git @('rev-parse', '--verify', "$Ref^{commit}")).Output[0].Trim()
$recordedCommit = (Invoke-Git @('rev-parse', '--verify', "$recordedCommit^{commit}")).Output[0].Trim()

# Check the prebuilt prerequisites before anything is written.
$bash = $null
if ($RefreshPrebuilt) {
    $status = Invoke-Git @('status', '--porcelain', '--untracked-files=no')
    $head = (Invoke-Git @('rev-parse', 'HEAD')).Output[0].Trim()
    if (-not $Force -and ($status.Output.Count -gt 0 -or $head -ne $targetCommit)) {
        throw "The prebuilt packages are built from the working tree of $script:UpstreamRoot, which must be clean and at $targetCommit. Commit or check out $Ref, or pass -Force."
    }

    $bash = Find-Bash
    if (-not $bash) { throw 'bash was not found; the Linux archive needs bash (Git for Windows provides it).' }
}

Write-Host "Engine snapshot: $snapshot"
Write-Host "Recorded commit: $recordedCommit"
Write-Host "Syncing to:      $targetCommit ($Ref)"

$work = Join-Path ([IO.Path]::GetTempPath()) ("PlasmaBuild-Sync-" + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
try {
    $baseRoot = Join-Path $work 'recorded'
    $targetRoot = Join-Path $work 'target'
    Export-Commit $recordedCommit $baseRoot
    Export-Commit $targetCommit $targetRoot

    $engineFiles = Get-ManagedFiles $snapshot
    $baseFiles = Get-ManagedFiles $baseRoot
    $targetFiles = Get-ManagedFiles $targetRoot

    # --- Local changes since the recorded commit ------------------------------------------------------------------

    $localChanges = New-Object System.Collections.Generic.List[object]
    foreach ($relative in (@($engineFiles.Keys) + @($baseFiles.Keys) | Sort-Object -Unique)) {
        $inEngine = $engineFiles.ContainsKey($relative)
        $inBase = $baseFiles.ContainsKey($relative)
        $inTarget = $targetFiles.ContainsKey($relative)
        $change = $null
        $upstreamHasIt = $false
        if ($inEngine -and $inBase) {
            if (-not (Test-SameContent $engineFiles[$relative] $baseFiles[$relative])) {
                $change = 'modified'
                $upstreamHasIt = $inTarget -and (Test-SameContent $engineFiles[$relative] $targetFiles[$relative])
            }
        }
        elseif ($inEngine) {
            $change = 'added'
            $upstreamHasIt = $inTarget -and (Test-SameContent $engineFiles[$relative] $targetFiles[$relative])
        }
        else {
            $change = 'deleted'
            $upstreamHasIt = -not $inTarget
        }

        if ($change) {
            $localChanges.Add([pscustomobject]@{ Path = $relative; Change = $change; AlreadyUpstream = $upstreamHasIt })
        }
    }

    $conflicts = @($localChanges | Where-Object { -not $_.AlreadyUpstream })
    if ($localChanges.Count -gt 0) {
        Write-Host ''
        Write-Host "The engine changed $($localChanges.Count) file(s) since $($recordedCommit.Substring(0, 12)):"
        foreach ($change in $localChanges) {
            $note = if ($change.AlreadyUpstream) { ' (matches upstream)' } else { '' }
            Write-Host ("  {0,-8} {1}{2}" -f $change.Change, $change.Path, $note)
        }
    }

    if ($conflicts.Count -gt 0) {
        $notes = @(@(Get-JsonProperty $upstream 'localAdditions') + @(Get-JsonProperty $upstream 'localFixes') |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($notes.Count -gt 0) {
            Write-Host ''
            Write-Host 'UPSTREAM.json records these engine changes:'
            foreach ($note in $notes) { Write-Host "  - $note" }
        }

        if (-not $Force) {
            throw "$($conflicts.Count) engine change(s) would be overwritten. Port them to Plasma.Build first, or run again with -Force to overwrite them."
        }
        Write-Warning "-Force: overwriting $($conflicts.Count) engine change(s)."
    }

    # --- Copy the snapshot -----------------------------------------------------------------------------------------

    $copied = New-Object System.Collections.Generic.List[string]
    $deleted = New-Object System.Collections.Generic.List[string]
    foreach ($relative in (@($targetFiles.Keys) | Sort-Object)) {
        $destination = Join-Path $snapshot $relative
        if ($engineFiles.ContainsKey($relative) -and (Test-SameContent $targetFiles[$relative] $engineFiles[$relative])) {
            continue
        }
        if ($PSCmdlet.ShouldProcess($destination, 'Copy from Plasma.Build')) {
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
            [IO.File]::Copy($targetFiles[$relative], $destination, $true)
        }
        $copied.Add($relative)
    }

    foreach ($relative in (@($engineFiles.Keys) | Where-Object { -not $targetFiles.ContainsKey($_) } | Sort-Object)) {
        if ($PSCmdlet.ShouldProcess($engineFiles[$relative], 'Delete (no longer in Plasma.Build)')) {
            [IO.File]::Delete($engineFiles[$relative])
        }
        $deleted.Add($relative)
    }

    # Remove folders that the deletions emptied, deepest first; build output folders stay.
    if (-not $WhatIfPreference) {
        foreach ($project in $includedProjects) {
            $projectRoot = Join-Path $snapshot "src/$project"
            if (-not (Test-Path -LiteralPath $projectRoot)) { continue }
            Get-ChildItem -LiteralPath $projectRoot -Recurse -Directory -Force |
                Where-Object { -not (Test-BuildOutput (Get-RelativePath $snapshot $_.FullName)) } |
                Sort-Object { $_.FullName.Length } -Descending |
                Where-Object { @(Get-ChildItem -LiteralPath $_.FullName -Force).Count -eq 0 } |
                ForEach-Object { [IO.Directory]::Delete($_.FullName) }
        }
    }

    # --- Record the commit -----------------------------------------------------------------------------------------

    $commitPattern = '("commit"\s*:\s*")[^"]*(")'
    if ($upstreamText -notmatch $commitPattern) { throw "$upstreamFile has no ""commit"" string to update." }
    if ($recordedCommit -ne $targetCommit -and $PSCmdlet.ShouldProcess($upstreamFile, "Set commit to $targetCommit")) {
        $bytes = [IO.File]::ReadAllBytes($upstreamFile)
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
        $updated = [regex]::Replace($upstreamText, $commitPattern, ('${1}' + $targetCommit + '${2}'))
        [IO.File]::WriteAllText($upstreamFile, $updated, (New-Object System.Text.UTF8Encoding($hasBom)))
    }

    # --- Prebuilt packages -----------------------------------------------------------------------------------------

    $prebuilt = New-Object System.Collections.Generic.List[string]
    if ($RefreshPrebuilt) {
        $precompiled = Join-Path $engineRoot 'Data/Tools/Precompiled'
        if ($PSCmdlet.ShouldProcess($precompiled, 'Build and copy the prebuilt PlasmaBuild packages')) {
            $output = Join-Path $work 'prebuilt'
            [void][IO.Directory]::CreateDirectory($output)
            [void][IO.Directory]::CreateDirectory($precompiled)

            if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
                & (Join-Path $script:UpstreamRoot 'scripts/Build-WindowsInstaller.ps1') -OutputDirectory $output | Out-Host
                $installer = Get-ChildItem -LiteralPath $output -Filter '*-Windows-x64-Setup.exe' | Select-Object -First 1
                if (-not $installer) { throw 'scripts/Build-WindowsInstaller.ps1 did not produce an installer.' }
                [IO.File]::Copy($installer.FullName, (Join-Path $precompiled $PrebuiltPackages.Windows), $true)
                $prebuilt.Add($PrebuiltPackages.Windows)
            }
            else {
                Write-Warning "The Windows installer needs a Windows host; $($PrebuiltPackages.Windows) was not refreshed."
            }

            & $bash (ConvertTo-BashPath (Join-Path $script:UpstreamRoot 'scripts/package-linux.sh')) --rid linux-x64 --output (ConvertTo-BashPath $output) | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "scripts/package-linux.sh failed with exit code $LASTEXITCODE." }
            $archive = Get-ChildItem -LiteralPath $output -Filter '*-Linux-x64.tar.gz' | Select-Object -First 1
            if (-not $archive) { throw 'scripts/package-linux.sh did not produce a Linux archive.' }
            [IO.File]::Copy($archive.FullName, (Join-Path $precompiled $PrebuiltPackages.Linux), $true)
            $prebuilt.Add($PrebuiltPackages.Linux)
        }
    }

    Write-Host ''
    $verb = if ($WhatIfPreference) { 'Would update' } else { 'Updated' }
    Write-Host "$verb the snapshot: $($copied.Count) file(s) copied, $($deleted.Count) deleted."
    foreach ($package in $prebuilt) { Write-Host "Refreshed Data/Tools/Precompiled/$package" }

    [pscustomobject]@{
        Commit = $targetCommit
        PreviousCommit = $recordedCommit
        Copied = $copied.ToArray()
        Deleted = $deleted.ToArray()
        LocalChanges = $localChanges.ToArray()
        Prebuilt = $prebuilt.ToArray()
    }
}
finally {
    if (Test-Path -LiteralPath $work) {
        Remove-Item -LiteralPath $work -Recurse -Force -WhatIf:$false -Confirm:$false
    }
}
