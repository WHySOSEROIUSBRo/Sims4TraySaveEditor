param([string]$OutputPath)

$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $csc) 'WPF'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | ForEach-Object FullName)
$atlas = Join-Path $PSScriptRoot 'MapPhotoCatalog.json'
$manifest = Join-Path $PSScriptRoot 'AddedTray.csv'
$assetRoot = Join-Path $PSScriptRoot 'photo-assets'

& node (Join-Path $PSScriptRoot 'BuildPhotoAtlas.cjs')
if ($LASTEXITCODE -ne 0) { throw '지도 등록 데이터 생성에 실패했습니다.' }

$assets = @(Get-ChildItem -LiteralPath $assetRoot -File | Where-Object {
    $_.Extension -in @('.png', '.jpg', '.jpeg', '.webp')
} | Group-Object BaseName | ForEach-Object {
    $asset = $_.Group | Sort-Object @{ Expression = { if ($_.Extension -eq '.png') { 0 } else { 1 } } } | Select-Object -First 1
    '/resource:' + $asset.FullName + ',MapPhotoAsset.' + $asset.BaseName
})
$assets += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'chrome-icons') -File -Filter '*.png' | ForEach-Object {
    '/resource:' + $_.FullName + ',ChromeIcon.' + $_.BaseName
})
$assets += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'fonts') -File | ForEach-Object {
    '/resource:' + $_.FullName + ',EditorFont.' + $_.Name
})

$output = Join-Path $PSScriptRoot 'Sims4TraySaveEditor.exe'
if ($OutputPath) { $output = [System.IO.Path]::GetFullPath($OutputPath) }

$options = @(
    '/nologo', '/utf8output', '/optimize+', '/target:winexe', '/platform:anycpu', "/out:$output", '/main:SimsTrayPlanner.Program',
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'Editor.manifest')),
    '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Web.Extensions.dll',
    '/reference:System.Xaml.dll', "/reference:$wpf\PresentationCore.dll", "/reference:$wpf\WindowsBase.dll",
    "/resource:$manifest,AddedTray.csv", "/resource:$atlas,MapPhotoCatalog.json"
)
& $csc $options $assets $sources
if ($LASTEXITCODE -ne 0) { throw 'C# 빌드에 실패했습니다.' }
Get-Item -LiteralPath $output | Select-Object Name,Length
