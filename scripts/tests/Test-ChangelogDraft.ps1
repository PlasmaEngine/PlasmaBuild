<#
.SYNOPSIS
Tests scripts/New-ChangelogDraft.ps1 against temporary git repositories.

.DESCRIPTION
Every scenario creates its own repository and changelog under the temp directory and deletes it afterwards.
Exits with 1 when a check fails. Runs on Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
./scripts/tests/Test-ChangelogDraft.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$draftScript = Join-Path (Split-Path -Parent $PSScriptRoot) 'New-ChangelogDraft.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ("PlasmaBuild-ChangelogTests-" + [Guid]::NewGuid().ToString('N'))
$script:Failures = New-Object System.Collections.Generic.List[string]
$script:Checks = 0
$script:Scenario = ''
$script:Repository = ''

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
        $output = & git -C $script:Repository @Arguments 2>&1
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $output" }
        return @($output | ForEach-Object { "$_" })
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

function New-TestRepository {
    param([string] $Name, [string] $Changelog)
    $script:Scenario = $Name
    Write-Host $Name
    $script:Repository = Join-Path $work ($Name -replace '[^A-Za-z0-9]', '-')
    [void][IO.Directory]::CreateDirectory($script:Repository)
    Invoke-TestGit @('init', '-q', '-b', 'main') | Out-Null
    Invoke-TestGit @('config', 'user.name', 'Changelog Tests') | Out-Null
    Invoke-TestGit @('config', 'user.email', 'changelog-tests@example.invalid') | Out-Null
    Invoke-TestGit @('config', 'commit.gpgsign', 'false') | Out-Null
    [IO.File]::WriteAllText((Join-Path $script:Repository 'CHANGELOG.md'), $Changelog)
    Invoke-TestGit @('add', '-A') | Out-Null
    Invoke-TestGit @('commit', '-q', '-m', '!N Start the changelog') | Out-Null
}

function Add-TestCommit {
    param([string] $Subject)
    Invoke-TestGit @('commit', '-q', '--allow-empty', '-m', $Subject) | Out-Null
    return @(Invoke-TestGit @('rev-parse', 'HEAD'))[0]
}

function Invoke-Draft {
    param([hashtable] $Arguments = @{})
    $path = Join-Path $script:Repository 'CHANGELOG.md'
    $output = & $draftScript -Path $path @Arguments 6>$null
    return @($output | ForEach-Object { "$_" })
}

function Read-Changelog {
    return [IO.File]::ReadAllText((Join-Path $script:Repository 'CHANGELOG.md'))
}

$emptyChangelog = "# Changelog`n`n## [Unreleased]`n"

try {
    New-TestRepository 'Prefixes choose the section' $emptyChangelog
    Add-TestCommit '!F Add the widget command' | Out-Null
    Add-TestCommit '!B Fix the widget crash (#12)' | Out-Null
    Add-TestCommit '!R Simplify the scheduler' | Out-Null
    Add-TestCommit '!N Tidy the build scripts' | Out-Null
    Add-TestCommit 'update readme' | Out-Null
    $draft = Invoke-Draft
    $text = $draft -join "`n"
    Assert-That ($text -eq "### Added`n`n- Add the widget command.`n`n### Changed`n`n- Simplify the scheduler.`n`n### Fixed`n`n- Fix the widget crash.`n`n### Other`n`n- Update readme.") "unexpected draft:`n$text"
    Assert-That ($text -notmatch 'Tidy') '!N commits are omitted'
    Assert-That ($text -notmatch 'Start the changelog') 'the !N commit that started the history is omitted'

    New-TestRepository 'Merge commits' $emptyChangelog
    Invoke-TestGit @('checkout', '-q', '-b', 'feature') | Out-Null
    Add-TestCommit '!F Add the first part' | Out-Null
    Add-TestCommit '!B Fix the first part' | Out-Null
    Invoke-TestGit @('checkout', '-q', 'main') | Out-Null
    Invoke-TestGit @('merge', '-q', '--no-ff', '-m', 'Merge pull request #3 from someone/feature', 'feature') | Out-Null
    Invoke-TestGit @('checkout', '-q', '-b', 'titled') | Out-Null
    Add-TestCommit 'wip' | Out-Null
    Add-TestCommit 'more wip' | Out-Null
    Invoke-TestGit @('checkout', '-q', 'main') | Out-Null
    Invoke-TestGit @('merge', '-q', '--no-ff', '-m', '!F Add the titled feature (#4)', 'titled') | Out-Null
    $text = (Invoke-Draft) -join "`n"
    Assert-That ($text -match '- Add the first part\.') 'a merge without a prefix lists the commits it merged'
    Assert-That ($text -match '- Fix the first part\.') 'merged fixes are listed under Fixed'
    Assert-That ($text -notmatch 'Merge pull request') 'the merge subject itself is not listed'
    Assert-That ($text -match '- Add the titled feature\.') 'a merge with a prefix is one entry'
    Assert-That ($text -notmatch 'wip') 'the commits of a merge with a prefix are not listed'

    New-TestRepository 'Starts after the newest release tag' $emptyChangelog
    Add-TestCommit '!F Released feature' | Out-Null
    Invoke-TestGit @('tag', 'v1.0.0') | Out-Null
    Add-TestCommit '!F New feature' | Out-Null
    $text = (Invoke-Draft) -join "`n"
    Assert-That ($text -eq "### Added`n`n- New feature.") "only commits after v1.0.0 are listed:`n$text"
    $text = (Invoke-Draft @{ Since = 'v1.0.0~1' }) -join "`n"
    Assert-That ($text -match 'Released feature') '-Since overrides the tag'

    New-TestRepository 'Starts after the compare link without a tag' $emptyChangelog
    $base = Add-TestCommit '!F Old feature'
    Add-TestCommit '!F Newer feature' | Out-Null
    $path = Join-Path $script:Repository 'CHANGELOG.md'
    [IO.File]::WriteAllText($path, "# Changelog`n`n## [Unreleased]`n`n[Unreleased]: https://example.invalid/repo/compare/$base...main`n")
    $text = (Invoke-Draft) -join "`n"
    Assert-That ($text -eq "### Added`n`n- Newer feature.") "the compare link's base is the starting point:`n$text"

    New-TestRepository 'Update merges into the Unreleased section' ("# Changelog`n`n## [Unreleased]`n`n### Added`n`n- A hand-written entry.`n`n### Fixed`n`n- A hand-written fix.`n`n## [1.0.0] - 2026-01-01`n`n### Added`n`n- Old.`n")
    Add-TestCommit '!F Generated feature' | Out-Null
    Add-TestCommit '!R Generated change' | Out-Null
    $head = Add-TestCommit 'no prefix here' | Select-Object -Last 1
    Invoke-Draft @{ Update = $true } | Out-Null
    $text = Read-Changelog
    $expected = "# Changelog`n`n## [Unreleased]`n`n<!-- changelog-draft: $head -->`n`n### Added`n`n- A hand-written entry.`n- Generated feature.`n`n### Changed`n`n- Generated change.`n`n### Fixed`n`n- A hand-written fix.`n`n### Other`n`n- No prefix here.`n`n## [1.0.0] - 2026-01-01`n`n### Added`n`n- Old.`n"
    Assert-That ($text -eq $expected) "unexpected changelog:`n$text"
    Invoke-Draft @{ Update = $true } | Out-Null
    Assert-That ((Read-Changelog) -eq $expected) 'a second update with no new commits changes nothing'
    $newer = Add-TestCommit '!B Generated fix'
    $text = (Invoke-Draft) -join "`n"
    Assert-That ($text -eq "### Fixed`n`n- Generated fix.") "the draft starts after the marker:`n$text"
    Invoke-Draft @{ Update = $true } | Out-Null
    $text = Read-Changelog
    Assert-That ($text -match '- A hand-written fix\.\n- Generated fix\.') "the next update only adds newer commits:`n$text"
    Assert-That ($text -match "changelog-draft: $newer") 'the marker moves to the newest commit'
    Assert-That (([regex]::Matches($text, 'Generated feature')).Count -eq 1) 'entries are not added twice'
    Assert-That ($text -match '## \[1\.0\.0\] - 2026-01-01\n\n### Added\n\n- Old\.') 'released sections are unchanged'

    New-TestRepository 'A marker outside the history is ignored' $emptyChangelog
    Invoke-TestGit @('checkout', '-q', '-b', 'squashed') | Out-Null
    $orphan = Add-TestCommit '!F Branch work'
    Invoke-TestGit @('checkout', '-q', 'main') | Out-Null
    Add-TestCommit '!F Squashed branch work' | Out-Null
    $path = Join-Path $script:Repository 'CHANGELOG.md'
    [IO.File]::WriteAllText($path, "# Changelog`n`n## [Unreleased]`n`n<!-- changelog-draft: $orphan -->`n")
    $text = (Invoke-Draft) -join "`n"
    Assert-That ($text -eq "### Added`n`n- Squashed branch work.") "the draft falls back to the next starting point:`n$text"

    New-TestRepository 'Update skips entries already written by hand' ("# Changelog`n`n## [Unreleased]`n`n### Fixed`n`n- Fix the parser.`n")
    Add-TestCommit '!B Fix the parser' | Out-Null
    Add-TestCommit '!B Fix the lexer' | Out-Null
    Invoke-Draft @{ Update = $true } | Out-Null
    $text = Read-Changelog
    Assert-That (([regex]::Matches($text, 'Fix the parser')).Count -eq 1) "an entry already in the section is not added again:`n$text"
    Assert-That ($text -match '- Fix the parser\.\n- Fix the lexer\.') "new entries follow it:`n$text"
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
