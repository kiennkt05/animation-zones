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
$destination = Split-Path -Parent $output
$null = New-Item -ItemType Directory -Path $destination -Force
$sdkVersion = '1.0.4022.49'
$packages = Join-Path $PSScriptRoot 'build\packages'
$null = New-Item -ItemType Directory -Path $packages -Force
$nupkgName = "microsoft.web.webview2.$sdkVersion.nupkg"
$nupkg = Join-Path $packages $nupkgName
if (!(Test-Path -LiteralPath $nupkg -PathType Leaf)) {
    $uri = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$sdkVersion/$nupkgName"
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $nupkg
}
if ((Get-FileHash -LiteralPath $nupkg -Algorithm SHA256).Hash -ne
    'EE9DE67E5BB9EF3A96C5689B2EFC8188E2DF160A0E79234C0404243782FDE5FB') {
    throw 'The Microsoft WebView2 SDK package checksum did not match.'
}
$parts = [ordered]@{
    'lib/net462/Microsoft.Web.WebView2.Core.dll' = 'Microsoft.Web.WebView2.Core.dll'
    'lib/net462/Microsoft.Web.WebView2.WinForms.dll' = 'Microsoft.Web.WebView2.WinForms.dll'
    'runtimes/win-x64/native/WebView2Loader.dll' = 'WebView2Loader.dll'
    'LICENSE.txt' = 'WebView2 SDK License.txt'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($nupkg)
try {
    foreach ($part in $parts.GetEnumerator()) {
        $entry = $archive.GetEntry($part.Key)
        if ($null -eq $entry) { throw "Missing SDK file $($part.Key)." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $destination $part.Value), $true)
    }
} finally {
    $archive.Dispose()
}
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
    (Join-Path $destination 'Microsoft.Web.WebView2.Core.dll')
    (Join-Path $destination 'Microsoft.Web.WebView2.WinForms.dll')
)
$arguments = @('/nologo', '/target:winexe', '/warnaserror+', '/optimize+', '/platform:x64',
    "/out:$output", ('/win32manifest:' + (Join-Path $sourceRoot 'Aurora.manifest')),
    "/win32icon:$icon", "/resource:$icon,AnimationZones.ico",
    ('/resource:' + (Join-Path $sourceRoot 'YouTubePlayer.html') + ',YouTubePlayer.html'))
$arguments += $references | ForEach-Object { "/reference:$_" }
$arguments += Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -File | ForEach-Object FullName
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Get-Item -LiteralPath $output
