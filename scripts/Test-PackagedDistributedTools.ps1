[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Executable
)

$ErrorActionPreference = 'Stop'

$resolvedExecutable = (Resolve-Path $Executable).Path
$listener = [System.Net.Sockets.TcpListener]::new(
    [System.Net.IPAddress]::Loopback,
    0)
$listener.Start()
$port = ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
$listener.Stop()

$casPath = Join-Path ([System.IO.Path]::GetTempPath()) (
    'plasmabuild-distributed-smoke-' + [System.Guid]::NewGuid().ToString('N'))
$coordinator = $null

try {
    $coordinatorHelp = & $resolvedExecutable coordinator --help 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $coordinatorHelp -notmatch '\bstart\b') {
        throw 'The packaged coordinator command is unavailable.'
    }

    $agentHelp = & $resolvedExecutable agent --help 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $agentHelp -notmatch '\bstart\b') {
        throw 'The packaged agent command is unavailable.'
    }

    $coordinator = Start-Process -FilePath $resolvedExecutable -ArgumentList @(
        'coordinator',
        'start',
        '--quiet',
        '--port',
        $port,
        '--cas-path',
        $casPath
    ) -WindowStyle Hidden -PassThru

    $status = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($coordinator.HasExited) {
            throw "The packaged coordinator stopped unexpectedly with exit code $($coordinator.ExitCode)."
        }

        Start-Sleep -Milliseconds 250
        $statusJson = & $resolvedExecutable coordinator status `
            --address "127.0.0.1:$port" --json 2>$null | Out-String
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($statusJson)) {
            continue
        }

        try {
            $status = $statusJson | ConvertFrom-Json
        }
        catch {
            $status = $null
        }

        if ($status.online -and $status.activeAgents -ge 1 -and $status.agents.Count -ge 1) {
            break
        }
    }

    if (-not $status -or -not $status.online) {
        throw 'The packaged coordinator did not become available.'
    }
    if ($status.activeAgents -lt 1 -or $status.agents.Count -lt 1) {
        throw 'The packaged coordinator started without its embedded local build agent.'
    }

    Write-Host "Packaged coordinator and local agent are healthy on port $port."
}
finally {
    if ($coordinator -and -not $coordinator.HasExited) {
        Stop-Process -Id $coordinator.Id -Force
        $coordinator.WaitForExit()
    }
    if (Test-Path -LiteralPath $casPath) {
        Remove-Item -LiteralPath $casPath -Recurse -Force
    }
}
