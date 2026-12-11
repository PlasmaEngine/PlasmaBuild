[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $InstallDirectory,

    [switch] $Uninstall
)

$installPath = [System.IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\')
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
$entries = @($userPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$entries = @($entries | Where-Object {
    try {
        [System.IO.Path]::GetFullPath($_.Trim().TrimEnd('\')) -ne $installPath
    }
    catch {
        $_.Trim().TrimEnd('\') -ne $installPath
    }
})

if ($Uninstall) {
    $configuredDirectory = [Environment]::GetEnvironmentVariable('PLASMA_BUILD_DIR', 'User')
    if ($configuredDirectory -and $configuredDirectory.TrimEnd('\') -ieq $installPath) {
        [Environment]::SetEnvironmentVariable('PLASMA_BUILD_DIR', $null, 'User')
    }
}
else {
    $entries = @($installPath) + $entries
    [Environment]::SetEnvironmentVariable('PLASMA_BUILD_DIR', $installPath, 'User')
}

[Environment]::SetEnvironmentVariable('Path', ($entries -join ';'), 'User')

if (-not ('PlasmaBuild.NativeEnvironment' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace PlasmaBuild
{
    public static class NativeEnvironment
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint message,
            UIntPtr wParam,
            string lParam,
            uint flags,
            uint timeout,
            out UIntPtr result);
    }
}
'@
}

$result = [UIntPtr]::Zero
[void][PlasmaBuild.NativeEnvironment]::SendMessageTimeout(
    [IntPtr]0xffff,
    0x001A,
    [UIntPtr]::Zero,
    'Environment',
    0x0002,
    5000,
    [ref]$result)
