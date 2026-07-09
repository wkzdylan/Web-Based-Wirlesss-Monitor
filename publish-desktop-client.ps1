param(
    [ValidateSet("win-x64", "linux-x64")]
    [string[]]$Rid = @("win-x64", "linux-x64")
)

$ErrorActionPreference = "Stop"
$project = ".\src\WebMonitor.DesktopClient\WebMonitor.DesktopClient.csproj"
$baseOutputDir = ".\dist\DesktopClient"
$cleanPaths = @(
    ".\src\WebMonitor.DesktopClient\bin",
    ".\src\WebMonitor.DesktopClient\obj"
)

foreach ($path in $cleanPaths) {
    if (Test-Path $path) {
        Write-Host "Cleaning $path..."
        Remove-Item $path -Recurse -Force
    }
}

foreach ($runtime in $Rid) {
    $outputDir = Join-Path $baseOutputDir $runtime
    if (Test-Path $outputDir) {
        Write-Host "Cleaning $outputDir..."
        Remove-Item $outputDir -Recurse -Force
    }

    Write-Host "Publishing WebMonitor.DesktopClient ($runtime)..."
    dotnet publish $project `
        -c Release `
        -r $runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:PublishReadyToRun=true `
        -p:PublishTrimmed=false `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $outputDir
}

Write-Host ""
Write-Host "Desktop client output folders:"
foreach ($runtime in $Rid) {
    Write-Host " - $(Join-Path $baseOutputDir $runtime)"
}
