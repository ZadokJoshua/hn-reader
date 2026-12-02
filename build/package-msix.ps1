<#
.SYNOPSIS
  Packs a published HN Reader folder into an unsigned .msix for Microsoft Store submission.

.DESCRIPTION
  The Store signs the package itself, so no certificate is needed. Publish first with
  single-file turned off (a packaged app runs from its install folder, so there is
  nothing to gain from bundling):

    dotnet publish src/HNReader.Avalonia -c Release -r win-x64 -p:PublishSingleFile=false -o publish-msix
    ./build/package-msix.ps1 -PublishDir publish-msix -Version 1.0.1 -Output HNReader.msix

  The identity values must match the ones Partner Center shows on the app's
  Product identity page; the defaults are placeholders for local test builds.
#>
param(
    [Parameter(Mandatory)] [string] $PublishDir,
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Output,
    [string] $IdentityName = 'ZadokJoshua.HNReader',
    [string] $Publisher = 'CN=ZadokJoshua',
    [string] $PublisherDisplayName = 'Zadok Joshua',
    [string] $DisplayName = 'HN Reader'
)

$ErrorActionPreference = 'Stop'

# The Store requires a four-part version whose last part is 0; strip any -prerelease.
$core = ($Version -split '-')[0]
$parts = @($core -split '\.')
while ($parts.Count -lt 3) { $parts += '0' }
$msixVersion = "$($parts[0]).$($parts[1]).$($parts[2]).0"

function Find-SdkTool([string] $name) {
    $root = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $tool = Get-ChildItem $root -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$name" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
    if (-not $tool) { throw "$name not found; install the Windows 10/11 SDK." }
    $tool
}

$makeappx = Find-SdkTool 'makeappx.exe'
$makepri = Find-SdkTool 'makepri.exe'

if (-not (Test-Path (Join-Path $PublishDir 'HNReader.Avalonia.exe'))) {
    throw "HNReader.Avalonia.exe not found in $PublishDir"
}

$here = $PSScriptRoot
$layout = Join-Path ([IO.Path]::GetTempPath()) ("hnreader-msix-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $layout | Out-Null

try {
    Copy-Item (Join-Path $PublishDir '*') $layout -Recurse
    # Debug symbols don't belong in the Store package.
    Get-ChildItem $layout -Filter *.pdb -Recurse | Remove-Item

    Copy-Item (Join-Path $here 'msix\Assets') (Join-Path $layout 'Assets') -Recurse

    $manifest = Get-Content (Join-Path $here 'msix\Package.appxmanifest') -Raw
    $values = @{
        IdentityName         = $IdentityName
        Publisher            = $Publisher
        PublisherDisplayName = $PublisherDisplayName
        DisplayName          = $DisplayName
        Version              = $msixVersion
    }
    foreach ($key in $values.Keys) {
        $manifest = $manifest.Replace("`$$key`$", [Security.SecurityElement]::Escape($values[$key]))
    }
    Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding utf8

    # resources.pri lets Windows pick the right scale / target-size variant of each logo.
    $priConfig = Join-Path $layout 'priconfig.xml'
    & $makepri createconfig /cf $priConfig /dq en-US /o | Out-Null
    if ($LASTEXITCODE) { throw "makepri createconfig failed ($LASTEXITCODE)" }
    & $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
    if ($LASTEXITCODE) { throw "makepri new failed ($LASTEXITCODE)" }
    Remove-Item $priConfig

    & $makeappx pack /d $layout /p $Output /o | Out-Null
    if ($LASTEXITCODE) { throw "makeappx pack failed ($LASTEXITCODE)" }

    Write-Host "Packed $Output (version $msixVersion, identity $IdentityName)"
}
finally {
    Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
}
