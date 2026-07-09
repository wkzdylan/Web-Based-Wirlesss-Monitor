param(
    [ValidateSet("win-x64")]
    [string]$Rid = "win-x64"
)

$ErrorActionPreference = "Stop"
$outputDir = ".\dist\WebMonitor\"
$cleanPaths = @(
    ".\src\WebMonitor.Server\bin",
    ".\src\WebMonitor.Server\obj",
    ".\src\WebMonitor.Gui\bin",
    ".\src\WebMonitor.Gui\obj",
    ".\src\WebMonitor.DesktopClient\bin",
    ".\src\WebMonitor.DesktopClient\obj"
)

function Remove-PathIfExists {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if (-not (Test-Path $Path)) {
        return
    }

    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            Write-Host "Cleaning $Path..."
            Remove-Item $Path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ($attempt -eq 3) {
                Write-Warning "Could not fully clean $Path. Continuing with publish. $($_.Exception.Message)"
                return
            }

            Start-Sleep -Milliseconds 500
        }
    }
}

foreach ($path in $cleanPaths) {
    Remove-PathIfExists -Path $path
}

Remove-PathIfExists -Path $outputDir

Write-Host "Publishing WebMonitor.Server ($Rid)..."
dotnet publish .\src\WebMonitor.Server\WebMonitor.Server.csproj -c Release -r $Rid /p:PublishProfile=win-x64-singlefile -o $outputDir

Write-Host "Publishing WebMonitor.Gui ($Rid)..."
dotnet publish .\src\WebMonitor.Gui\WebMonitor.Gui.csproj -c Release -r $Rid /p:PublishProfile=win-x64-singlefile -o $outputDir

Write-Host "Publishing WebMonitor.DesktopClient ($Rid)..."
dotnet publish .\src\WebMonitor.DesktopClient\WebMonitor.DesktopClient.csproj `
    -c Release `
    -r $Rid `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:PublishTrimmed=false `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $outputDir

Write-Host ""
Write-Host "Output: $outputDir"
