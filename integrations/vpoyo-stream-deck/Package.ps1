$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'VpoyoStreamDeck.csproj'
dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$name = 'com.poseframe.vpoyo-hotkeys'
$bin = Join-Path $PSScriptRoot 'bin/Release'
$payload = Join-Path $bin "$name.sdPlugin"
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$name.sdPlugin") -Destination $bin -Recurse -Force
Copy-Item -LiteralPath (Join-Path $bin 'net472/VpoyoStreamDeck.exe') -Destination $payload -Force

$cli = Get-Command streamdeck -ErrorAction SilentlyContinue
if ($cli) {
    & $cli.Source pack $payload --output $bin --no-update-check --force
    exit $LASTEXITCODE
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$package = Join-Path $bin "$name.streamDeckPlugin"
$temp = Join-Path $bin ([Guid]::NewGuid().ToString('N') + '.zip')
[System.IO.Compression.ZipFile]::CreateFromDirectory($payload, $temp, [IO.Compression.CompressionLevel]::Optimal, $true)
Move-Item -LiteralPath $temp -Destination $package -Force
Write-Output $package
