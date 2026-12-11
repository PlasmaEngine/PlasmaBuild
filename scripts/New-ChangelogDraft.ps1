<#
.SYNOPSIS
Drafts CHANGELOG.md entries from the prefixes of commit subjects.

.DESCRIPTION
Reads the commits on the first-parent history of -Until that are newer than the starting point, and sorts their
subjects into changelog sections by prefix. A merge commit with a prefix (a pull request merged under its own title)
counts once; a merge commit without one ("Merge pull request #5 from ...") is replaced by the commits it merged.

  !F  Added
  !B  Fixed
  !R  Changed
  !N  omitted
  any other subject goes under "Other", to be reworded or removed by hand

  !F  Added
  !B  Fixed
  !R  Changed
  !N  omitted
  any other subject goes under "Other", to be reworded or removed by hand

The draft is a starting point: edit it by hand before tagging a release.

Without -Since, the draft starts after, in order:
  1. the commit in the "<!-- changelog-draft: SHA -->" marker of the [Unreleased] section, left by an earlier -Update;
  2. the newest v* tag reachable from -Until;
  3. the base of the [Unreleased] compare link at the end of the changelog;
  4. otherwise the first commit (the whole history).

By default the draft is written to the output. -Update merges it into the [Unreleased] section of the changelog
instead, below any entries already there, and records the newest commit in the marker so the next -Update only adds
newer commits.

.EXAMPLE
./scripts/New-ChangelogDraft.ps1
Prints the entries for the commits since the last release.

.EXAMPLE
./scripts/New-ChangelogDraft.ps1 -Since v0.1.0-preview.31 -Update
Adds the entries for the commits after v0.1.0-preview.31 to the [Unreleased] section of CHANGELOG.md.
#>
[CmdletBinding()]
param(
    # The commit, tag or branch the draft starts after.
    [string] $Since,

    # The commit, tag or branch the draft ends at.
    [string] $Until = 'HEAD',

    # The changelog to read the starting point from and to update.
    [string] $Path,

    # Merge the draft into the [Unreleased] section of the changelog instead of writing it to the output.
    [switch] $Update
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
if (-not $Path) { $Path = Join-Path $repositoryRoot 'CHANGELOG.md' }
$gitDirectory = if (Test-Path -LiteralPath $Path) { Split-Path -Parent (Resolve-Path -LiteralPath $Path).Path } else { $repositoryRoot }

$sectionOrder = @('Added', 'Changed', 'Fixed', 'Other')
$markerPattern = '<!--\s*changelog-draft:\s*([0-9a-fA-F]{7,40})\s*-->'

function Invoke-Git {
    param([string[]] $Arguments, [switch] $AllowFailure)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & git -C $gitDirectory @Arguments 2>$null
        if ($LASTEXITCODE -ne 0) {
            if ($AllowFailure) { return $null }
            throw "git $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
        }
        return @($output | ForEach-Object { "$_" })
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

# Returns the changelog section for a commit subject and the entry text, or $null for a subject that gets no entry.
function ConvertTo-ChangelogEntry {
    param([string] $Subject)

    $text = $Subject.Trim()
    $section = 'Other'
    if ($text -match '^!([FBRN])\s*(.*)$') {
        $text = $Matches[2].Trim()
        switch ($Matches[1]) {
            'F' { $section = 'Added' }
            'B' { $section = 'Fixed' }
            'R' { $section = 'Changed' }
            'N' { return $null }
        }
    }

    # Pull request merges end with "(#123)"; the number does not belong in the changelog.
    $text = ($text -replace '\s*\(#\d+\)$', '').Trim()
    if ($text.Length -eq 0) { return $null }
    $text = $text.Substring(0, 1).ToUpperInvariant() + $text.Substring(1)
    if ($text -notmatch '[.!?]$') { $text += '.' }

    return [pscustomobject]@{ Section = $section; Text = $text }
}

function Get-UnreleasedRange {
    param([string[]] $Lines)
    $start = -1
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        if ($Lines[$i] -match '^##\s+\[Unreleased\]') { $start = $i; continue }
        if ($start -ge 0 -and $Lines[$i] -match '^##\s') { return @($start, $i) }
    }
    if ($start -ge 0) { return @($start, $Lines.Count) }
    return $null
}

function Resolve-StartingPoint {
    param([string[]] $Lines)

    $range = if ($Lines) { Get-UnreleasedRange $Lines } else { $null }
    if ($range) {
        foreach ($line in $Lines[$range[0]..($range[1] - 1)]) {
            # A marker commit that is not in -Until's history (a squash-merged branch) is ignored.
            if ($line -match $markerPattern) {
                $marker = $Matches[1]
                & git -C $gitDirectory merge-base --is-ancestor $marker $Until 2>$null
                if ($LASTEXITCODE -eq 0) { return $marker }
            }
        }
    }

    $tag = Invoke-Git @('describe', '--tags', '--abbrev=0', '--match', 'v*', $Until) -AllowFailure
    if ($tag) { return @($tag)[0] }

    if ($Lines) {
        foreach ($line in $Lines) {
            if ($line -match '^\[Unreleased\]:\s*\S*/compare/([^.\s]+)\.\.\.') { return $Matches[1] }
        }
    }

    return $null
}

$changelogLines = @(if (Test-Path -LiteralPath $Path) { [IO.File]::ReadAllLines($Path) })
if ($Update -and -not (Test-Path -LiteralPath $Path)) { throw "$Path does not exist." }

if (-not $Since) { $Since = Resolve-StartingPoint $changelogLines }
$untilCommit = @(Invoke-Git @('rev-parse', '--verify', "$Until^{commit}"))[0]
$range = if ($Since) {
    [void](Invoke-Git @('rev-parse', '--verify', "$Since^{commit}"))
    "$Since..$untilCommit"
}
else {
    $untilCommit
}

# Oldest first, so entries read in the order the changes were made. A squash-merged or prefixed merge commit is one
# entry; a merge without a prefix ("Merge pull request #5 from ...") stands for the commits it brought in.
$subjects = New-Object System.Collections.Generic.List[string]
foreach ($line in (Invoke-Git @('log', '--first-parent', '--reverse', '--format=%H %P%x09%s', $range))) {
    $hashes, $subject = $line -split "`t", 2
    $parents = @($hashes -split ' ' | Where-Object { $_ })
    if ($parents.Count -gt 2 -and $subject -notmatch '^!') {
        $subjects.AddRange([string[]]@(Invoke-Git @('log', '--no-merges', '--reverse', '--format=%s', "$($parents[1])..$($parents[2])")))
    }
    else {
        $subjects.Add($subject)
    }
}

$entries = [ordered]@{}
foreach ($section in $sectionOrder) { $entries[$section] = New-Object System.Collections.Generic.List[string] }
foreach ($subject in $subjects) {
    if (-not $subject) { continue }
    $entry = ConvertTo-ChangelogEntry $subject
    if ($entry -and -not $entries[$entry.Section].Contains($entry.Text)) { $entries[$entry.Section].Add($entry.Text) }
}

if (-not $Update) {
    $draft = New-Object System.Collections.Generic.List[string]
    foreach ($section in $sectionOrder) {
        if ($entries[$section].Count -eq 0) { continue }
        if ($draft.Count -gt 0) { $draft.Add('') }
        $draft.Add("### $section")
        $draft.Add('')
        foreach ($text in $entries[$section]) { $draft.Add("- $text") }
    }
    if ($draft.Count -eq 0) { Write-Verbose "No commits with changelog entries in $range." }
    return $draft
}

# Merge into [Unreleased]: keep what is there, add the new entries at the end of their sections, and create the
# sections that are missing in the usual order.
$unreleased = Get-UnreleasedRange $changelogLines
if (-not $unreleased) { throw "$Path has no '## [Unreleased]' section." }

$before = @($changelogLines[0..$unreleased[0]])
$body = @(if ($unreleased[1] - 1 -ge $unreleased[0] + 1) { $changelogLines[($unreleased[0] + 1)..($unreleased[1] - 1)] })
$after = @(if ($unreleased[1] -lt $changelogLines.Count) { $changelogLines[$unreleased[1]..($changelogLines.Count - 1)] })

$preamble = New-Object System.Collections.Generic.List[string]
$sections = [ordered]@{}
$current = $null
foreach ($line in $body) {
    if ($line -match $markerPattern) { continue }
    if ($line -match '^###\s+(.+?)\s*$') {
        $current = $Matches[1]
        if (-not $sections.Contains($current)) { $sections[$current] = New-Object System.Collections.Generic.List[string] }
        continue
    }
    if ($null -eq $current) { $preamble.Add($line) } else { $sections[$current].Add($line) }
}

# An entry already in the section, word for word (for example one added by hand), is not added again.
$existing = New-Object 'System.Collections.Generic.HashSet[string]'
foreach ($line in $body) { [void]$existing.Add($line.Trim()) }

$added = 0
foreach ($section in $sectionOrder) {
    $newEntries = @($entries[$section] | Where-Object { -not $existing.Contains("- $_") })
    if ($newEntries.Count -eq 0) { continue }
    if (-not $sections.Contains($section)) { $sections[$section] = New-Object System.Collections.Generic.List[string] }
    $lines = $sections[$section]
    while ($lines.Count -gt 0 -and [string]::IsNullOrWhiteSpace($lines[$lines.Count - 1])) { $lines.RemoveAt($lines.Count - 1) }
    if ($lines.Count -eq 0) { $lines.Add('') }
    foreach ($text in $newEntries) { $lines.Add("- $text") }
    $added += $newEntries.Count
}

$orderedNames = @($sectionOrder | Where-Object { $sections.Contains($_) }) + @($sections.Keys | Where-Object { $sectionOrder -notcontains $_ })

$output = New-Object System.Collections.Generic.List[string]
$output.AddRange([string[]]$before)
$output.Add('')
$output.Add("<!-- changelog-draft: $untilCommit -->")
foreach ($line in $preamble) { if (-not [string]::IsNullOrWhiteSpace($line)) { $output.Add($line) } }
foreach ($name in $orderedNames) {
    $lines = $sections[$name]
    while ($lines.Count -gt 0 -and [string]::IsNullOrWhiteSpace($lines[$lines.Count - 1])) { $lines.RemoveAt($lines.Count - 1) }
    while ($lines.Count -gt 0 -and [string]::IsNullOrWhiteSpace($lines[0])) { $lines.RemoveAt(0) }
    $output.Add('')
    $output.Add("### $name")
    $output.Add('')
    $output.AddRange([string[]]$lines)
}
if ($after.Count -gt 0) {
    $output.Add('')
    $output.AddRange([string[]]$after)
}

$newline = if ((Test-Path -LiteralPath $Path) -and [IO.File]::ReadAllText($Path).Contains("`r`n")) { "`r`n" } else { "`n" }
[IO.File]::WriteAllText($Path, ($output -join $newline) + $newline, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Added $added entries for $range to the [Unreleased] section of $Path."
