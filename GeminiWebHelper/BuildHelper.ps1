param([string]$PackagePath = '')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new()

$helperRoot = $PSScriptRoot
$projectRoot = Split-Path -Parent $helperRoot
$releaseDir = Join-Path $projectRoot 'Release'
$pkgDir = Join-Path $helperRoot 'packages\webview2'
$extractDir = Join-Path $pkgDir 'extracted'

New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null
New-Item -ItemType Directory -Path $pkgDir -Force | Out-Null

$coreDllSrc = Join-Path $extractDir 'lib\net462\Microsoft.Web.WebView2.Core.dll'
$formsDllSrc = Join-Path $extractDir 'lib\net462\Microsoft.Web.WebView2.WinForms.dll'
$loaderDllSrc = Join-Path $extractDir 'runtimes\win-x64\native\WebView2Loader.dll'

if (-not (Test-Path -LiteralPath $coreDllSrc)) {
    if ([string]::IsNullOrWhiteSpace($PackagePath)) {
        $found = @(Get-ChildItem -Path $pkgDir -Filter '*.nupkg' -ErrorAction SilentlyContinue)
        if ($found.Count -eq 0) {
            $found = @(Get-ChildItem -Path $pkgDir -Filter '*.zip' -ErrorAction SilentlyContinue)
        }
        if ($found.Count -eq 0) {
            throw "WebView2 package not found. Place Microsoft.Web.WebView2 .nupkg/.zip in $pkgDir or pass -PackagePath."
        }
        $PackagePath = $found[0].FullName
    }
    if (-not (Test-Path -LiteralPath $PackagePath)) {
        throw "Package file not found: $PackagePath"
    }
    $zipPath = Join-Path $pkgDir 'webview2.zip'
    Copy-Item -LiteralPath $PackagePath -Destination $zipPath -Force
    if (Test-Path -LiteralPath $extractDir) { Remove-Item -LiteralPath $extractDir -Recurse -Force }
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir -Force
}

if (-not (Test-Path -LiteralPath $coreDllSrc)) {
    $coreDllSrc = Join-Path $extractDir 'lib\net45\Microsoft.Web.WebView2.Core.dll'
    $formsDllSrc = Join-Path $extractDir 'lib\net45\Microsoft.Web.WebView2.WinForms.dll'
}
if (-not (Test-Path -LiteralPath $coreDllSrc)) { throw 'WebView2 Core DLL not found in extracted package.' }
if (-not (Test-Path -LiteralPath $formsDllSrc)) { throw 'WebView2 WinForms DLL not found in extracted package.' }
if (-not (Test-Path -LiteralPath $loaderDllSrc)) { throw 'WebView2Loader.dll (win-x64) not found in extracted package.' }

Copy-Item -LiteralPath $coreDllSrc -Destination (Join-Path $releaseDir 'Microsoft.Web.WebView2.Core.dll') -Force
Copy-Item -LiteralPath $formsDllSrc -Destination (Join-Path $releaseDir 'Microsoft.Web.WebView2.WinForms.dll') -Force
Copy-Item -LiteralPath $loaderDllSrc -Destination (Join-Path $releaseDir 'WebView2Loader.dll') -Force

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework C# compiler (csc.exe) was not found.' }

$outExe = Join-Path $releaseDir 'GeminiWebHelper.exe'
$argsList = @(
    '/nologo',
    '/codepage:65001',
    '/langversion:5',
    '/platform:x64',
    '/target:winexe',
    '/optimize+',
    "/out:$outExe",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll',
    "/r:$(Join-Path $releaseDir 'Microsoft.Web.WebView2.Core.dll')",
    "/r:$(Join-Path $releaseDir 'Microsoft.Web.WebView2.WinForms.dll')",
    (Join-Path $helperRoot 'Program.cs')
)

& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw 'GeminiWebHelper compilation failed.' }

Write-Output "Built: $outExe"
