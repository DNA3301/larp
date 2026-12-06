[CmdletBinding()]
param(
    [string]$OutputPath = (Join-Path $env:LOCALAPPDATA 'CnfLarpLauncher\LarpLauncher.exe')
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework C# compiler was not found.'
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $output))

$xaml = Join-Path $PSScriptRoot 'Launcher.xaml'
$arguments = @(
    '/nologo'
    '/target:winexe'
    '/platform:x64'
    '/optimize+'
    '/codepage:65001'
    "/out:$output"
    "/resource:$xaml,Launcher.xaml"
    (Join-Path $PSScriptRoot 'Launcher.cs')
    (Join-Path $PSScriptRoot 'LauncherWorker.cs')
)
foreach ($reference in 'System.Xaml.dll', 'System.Web.Extensions.dll',
    'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll') {
    $arguments += '/reference:' + (Join-Path $framework $reference)
}

& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Launcher compilation failed with exit code $LASTEXITCODE."
}
Write-Output $output
