param(
    [ValidateSet('Check', 'Run', 'Publish')][string]$Task = 'Run',
    [string]$DataDirectory = '',
    [switch]$Slideshow,
    [switch]$Windowed,
    [ValidateSet('win-x64', 'win-arm64')][string]$Runtime = 'win-x64'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_HOME = Join-Path $root 'artifacts/dotnet-home-windows'
function Assert-Exit { if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE" } }
switch ($Task) {
    'Check' {
        dotnet restore MozzCatSlideshow.sln
        Assert-Exit
        dotnet test MozzCatSlideshow.sln --no-restore -m:1 -p:UseSharedCompilation=false
        Assert-Exit
    }
    'Run' {
        $appArguments = @()
        if ($DataDirectory) { $appArguments += @('--data-dir', $DataDirectory) }
        if ($Slideshow) { $appArguments += '--slideshow' }
        if ($Windowed) { $appArguments += '--windowed' }
        dotnet run --project src/Slideshow.Desktop -- @appArguments
        Assert-Exit
    }
    'Publish' {
        $output = Join-Path $root "artifacts/portable/$Runtime"
        dotnet publish src/Slideshow.Desktop -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -p:UseSharedCompilation=false -o $output
        Assert-Exit
        Get-ChildItem $output -Filter '*.pdb' -File | Remove-Item -Force
        # Keep the original apphost basename inside the bundle. Both entry points share the engine.
        Copy-Item (Join-Path $output 'MozzCatSlideshow.exe') (Join-Path $output 'MozzCatSlideshow.scr') -Force
        Copy-Item (Join-Path $root 'README.md') $output -Force
        Copy-Item (Join-Path $root 'THIRD_PARTY_NOTICES.md') $output -Force
        $licenses = Join-Path $output 'licenses'
        if (Test-Path $licenses) { Remove-Item $licenses -Recurse -Force }
        New-Item -ItemType Directory -Path $licenses -Force | Out-Null
        Copy-Item (Join-Path $root 'docs/licenses/*') $licenses -Recurse -Force
        $documentation = Join-Path $output 'docs'
        New-Item -ItemType Directory -Path $documentation -Force | Out-Null
        Copy-Item (Join-Path $root 'docs/Windows_Photo_Slideshow_Spec.md') $documentation -Force
        Copy-Item (Join-Path $root 'docs/Implementation_Status.md') $documentation -Force
        # Include the notices from the exact runtime pack selected by publish.
        $assets = Get-Content (Join-Path $root 'artifacts/Windows_NT/obj/Slideshow.Desktop/project.assets.json') -Raw | ConvertFrom-Json
        $runtimePack = $assets.project.frameworks.'net10.0'.downloadDependencies | Where-Object { $_.name -eq "Microsoft.NETCore.App.Runtime.$Runtime" } | Select-Object -First 1
        if (!$runtimePack) { throw 'Cannot determine published .NET runtime license provenance.' }
        $runtimeVersion = ($runtimePack.version -replace '[\[\]]', '').Split(',')[0].Trim()
        $runtimeDirectory = Join-Path $root ("artifacts/packages/microsoft.netcore.app.runtime.$Runtime/$runtimeVersion")
        $runtimeNotices = Join-Path $output 'licenses/dotnet-runtime'
        New-Item -ItemType Directory -Path $runtimeNotices -Force | Out-Null
        Copy-Item (Join-Path $runtimeDirectory 'LICENSE.TXT') $runtimeNotices -Force
        Copy-Item (Join-Path $runtimeDirectory 'THIRD-PARTY-NOTICES.TXT') $runtimeNotices -Force
        $archive = Join-Path $root "artifacts/MozzCatSlideshow-$Runtime.zip"
        Compress-Archive -Path (Join-Path $output '*') -DestinationPath $archive -Force
        Write-Host "Portable prototype: $archive"
        Write-Host 'No screensaver registration or Windows settings changes were made.'
    }
}
