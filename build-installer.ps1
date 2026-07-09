param(
    [string]$IsccPath = ""
)

$ErrorActionPreference = "Stop"

function Find-IsccPath {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($c in $candidates) {
        if (Test-Path $c) {
            return $c
        }
    }

    $regKeys = @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1"
    )

    foreach ($key in $regKeys) {
        try {
            $installLocation = (Get-ItemProperty -Path $key -ErrorAction Stop).InstallLocation
            if (-not [string]::IsNullOrWhiteSpace($installLocation)) {
                $candidate = Join-Path $installLocation "ISCC.exe"
                if (Test-Path $candidate) {
                    return $candidate
                }
            }
        }
        catch {
        }
    }

    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd -and (Test-Path $cmd.Source)) {
        return $cmd.Source
    }

    return ""
}

Write-Host "Publishing app first..."
powershell -ExecutionPolicy Bypass -File .\\publish.ps1
if ($LASTEXITCODE -ne 0) {
    throw "publish.ps1 failed with exit code $LASTEXITCODE."
}

if ([string]::IsNullOrWhiteSpace($IsccPath)) {
    $IsccPath = Find-IsccPath
}

if ([string]::IsNullOrWhiteSpace($IsccPath) -or -not (Test-Path $IsccPath)) {
    throw "ISCC.exe not found. Install Inno Setup 6 and re-run, or pass -IsccPath."
}

New-Item -ItemType Directory -Force -Path .\\dist\\Installer | Out-Null

& $IsccPath ".\\installer\\WebMonitorSetup.iss"
Write-Host "Output: .\\dist\\Installer\\WebMonitorSetup.exe"
