param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$SkipLaunch
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-Dotnet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

$projectRoot = $PSScriptRoot
$tfm = 'net10.0-windows10.0.22621'
$packageFamily = '64360VelerSoftware.WindowSill_j80j2txgjg9dj'
$windowSillRoot = Join-Path $env:LOCALAPPDATA "Packages\$packageFamily"
$pluginsRoot = Join-Path $windowSillRoot 'LocalState\Plugins'
$targetPluginDir = Join-Path $pluginsRoot 'WindowsillNotes'

if (-not (Test-Path $windowSillRoot)) {
    throw "WindowSill package folder not found: $windowSillRoot"
}

Push-Location $projectRoot
try {
    Invoke-Dotnet -Arguments @('restore')
    Invoke-Dotnet -Arguments @('msbuild', '/t:Compile', "/p:Configuration=$Configuration", '/p:Platform=x64')

    $runtimeConfigPath = Join-Path $projectRoot "bin\x64\$Configuration\$tfm\WindowsillNotes.runtimeconfig.json"
    if (-not (Test-Path $runtimeConfigPath)) {
        $runtimeConfig = @'
{
  "runtimeOptions": {
    "tfm": "net10.0",
    "framework": {
      "name": "Microsoft.NETCore.App",
      "version": "10.0.0"
    }
  }
}
'@
        Set-Content -Path $runtimeConfigPath -Value $runtimeConfig -Encoding utf8
    }

    Invoke-Dotnet -Arguments @('pack', '-c', $Configuration, '--no-build', '/p:Platform=x64')

    $package = Get-ChildItem (Join-Path $projectRoot "bin\x64\$Configuration") -Filter 'WindowsillNotes.*.nupkg' |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1

    if ($null -eq $package) {
        throw 'No nupkg was produced.'
    }

    Get-Process WindowSill -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 250

    Remove-Item $targetPluginDir -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $targetPluginDir | Out-Null

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, $targetPluginDir)

    [Environment]::SetEnvironmentVariable('EXTRAPLUGIN', $null, 'User')
    Remove-Item Env:EXTRAPLUGIN -ErrorAction SilentlyContinue

    if (-not $SkipLaunch) {
        Start-Process "shell:AppsFolder\$packageFamily!App"
    }

    Write-Host "Installed package:" $package.FullName
    Write-Host "Plugin folder:" $targetPluginDir
}
finally {
    Pop-Location
}
