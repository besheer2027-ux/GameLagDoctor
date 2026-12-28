[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'GameLagDoctor.csproj'
$projectXml = [xml](Get-Content -LiteralPath $project -Raw)
$version = $projectXml.Project.PropertyGroup.Version | Select-Object -First 1
$artifacts = Join-Path $root 'artifacts'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$work = Join-Path $artifacts "GameLagDoctor-$version-$stamp"
$bundle = Join-Path $work 'bundle'

New-Item -ItemType Directory -Force -Path $bundle | Out-Null

foreach ($rid in @('win-x64', 'win-x86')) {
    $publish = Join-Path $work "publish-$rid"
    dotnet publish $project -c Release -r $rid --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $publish
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $rid (exit $LASTEXITCODE)." }

    $architectureFolder = Join-Path $bundle "release\$rid"
    New-Item -ItemType Directory -Force -Path $architectureFolder | Out-Null

    # A single-file publish leaves these behind in the publish folder, and the app then reports
    # the capture tool as missing on a machine that has it. They are copied in explicitly, into
    # the publish folder and the release folder, so both the installer payload and the bundle
    # carry them.
    $sideFiles = @(
        @{ From = 'tools\presentmon\PresentMon.exe'; To = 'PresentMon.exe' },
        @{ From = 'tools\presentmon\LICENSE-PresentMon.txt'; To = 'LICENSE-PresentMon.txt' },
        @{ From = 'LICENSE'; To = 'LICENSE' },
        @{ From = 'THIRD-PARTY-NOTICES.md'; To = 'THIRD-PARTY-NOTICES.md' },
        @{ From = 'README.md'; To = 'README.md' }
    )
    foreach ($file in $sideFiles) {
        $from = Join-Path $root $file.From
        if (-not (Test-Path $from)) { throw "Missing file for the release bundle: $from" }
        Copy-Item -LiteralPath $from -Destination (Join-Path $publish $file.To) -Force
    }

    Copy-Item -Path (Join-Path $publish '*') -Destination $architectureFolder -Recurse -Force
}

Copy-Item -LiteralPath (Join-Path $root 'Install-GameLagDoctor.cmd'), (Join-Path $root 'CreateShortcut.vbs'), (Join-Path $root 'README.md') -Destination $bundle -Force
$archive = Join-Path $work "GameLagDoctor-$version-Windows.zip"
Compress-Archive -Path (Join-Path $bundle '*') -DestinationPath $archive -CompressionLevel Optimal
# The Inno Setup script defaults to artifacts\publish-win-x64, so keep a stable copy there as
# well as the versioned one, and the documented iscc command works without an override.
$stable = Join-Path $artifacts 'publish-win-x64'
if (Test-Path $stable) { Remove-Item -Recurse -Force $stable }
Copy-Item -Path (Join-Path $work 'publish-win-x64') -Destination $stable -Recurse -Force

Write-Host "Release bundle created: $archive"
Write-Host "Installer payload: $stable"
