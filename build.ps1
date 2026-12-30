param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'build\Animation Zones.exe')
)

$ErrorActionPreference = 'Stop'
$sourceRoot = Join-Path $PSScriptRoot 'src'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework C# compiler is required.'
}
$output = [IO.Path]::GetFullPath($OutputPath)
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force
$icon = Join-Path $sourceRoot 'Animation Zones.ico'
$references = @(
    'System.Drawing.dll'
    'System.Net.Http.dll'
    'System.Windows.Forms.dll'
    'System.Runtime.Serialization.dll'
    'System.Xaml.dll'
    (Join-Path $wpf 'WindowsBase.dll')
    (Join-Path $wpf 'PresentationCore.dll')
    (Join-Path $wpf 'PresentationFramework.dll')
    (Join-Path $wpf 'WindowsFormsIntegration.dll')
)
$arguments = @('/nologo', '/target:winexe', '/warnaserror+', '/optimize+', '/platform:anycpu',
    "/out:$output", ('/win32manifest:' + (Join-Path $sourceRoot 'Aurora.manifest')),
    "/win32icon:$icon", "/resource:$icon,AnimationZones.ico")
$arguments += $references | ForEach-Object { "/reference:$_" }
$arguments += Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -File | ForEach-Object FullName
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Get-Item -LiteralPath $output
