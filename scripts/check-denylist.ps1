# Plasma Build System
# Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

<#
.SYNOPSIS
Fails when a tracked file contains a forbidden term.

.DESCRIPTION
The terms are read, one per line, from the PLASMABUILD_DENYLIST environment variable (a CI secret, so the terms
themselves are never committed). Matching is case-insensitive and literal; file paths are checked as well as
contents. Blank lines and lines starting with # are ignored. Without terms the check is skipped with a notice.
Matches are reported by file and line only, never by the term.

.PARAMETER Root
Repository root. Defaults to the root of the current git repository.
#>
param(
    [string]$Root
)

$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = (git rev-parse --show-toplevel)
}

$denylist = $env:PLASMABUILD_DENYLIST
if ($null -eq $denylist) {
    $denylist = ''
}

$terms = @($denylist -split "`r?`n" |
    ForEach-Object { $_.Trim() } |
    Where-Object { $_ -and -not $_.StartsWith('#') })

if ($terms.Count -eq 0) {
    Write-Output '::notice::Denylist check skipped: PLASMABUILD_DENYLIST is empty.'
    exit 0
}

$termsFile = [System.IO.Path]::GetTempFileName()
$exitCode = 0
Push-Location $Root
try {
    # git reads the patterns file as UTF-8; a byte order mark would become part of the first term.
    [System.IO.File]::WriteAllLines($termsFile, [string[]]$terms, (New-Object System.Text.UTF8Encoding $false))
    $matchCount = 0

    foreach ($path in @(git -c core.quotepath=off ls-files)) {
        foreach ($term in $terms) {
            if ($path.IndexOf($term, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                Write-Output "::error file=$path::The path of a tracked file contains a denylisted term."
                $matchCount++
                break
            }
        }
    }

    $hits = @(git -c core.quotepath=off grep -I -n -i -F -f $termsFile -- .)
    if ($LASTEXITCODE -gt 1) {
        throw "git grep failed with exit code $LASTEXITCODE."
    }

    foreach ($hit in $hits) {
        $parts = $hit -split ':', 3
        Write-Output "::error file=$($parts[0]),line=$($parts[1])::Line contains a denylisted term."
        $matchCount++
    }

    if ($matchCount -gt 0) {
        Write-Output "Denylist check failed: $matchCount match(es) for $($terms.Count) term(s)."
        $exitCode = 1
    }
    else {
        Write-Output "Denylist check passed: no tracked file matches any of $($terms.Count) term(s)."
    }
}
finally {
    Pop-Location
    Remove-Item -LiteralPath $termsFile -Force -ErrorAction SilentlyContinue
}

exit $exitCode
