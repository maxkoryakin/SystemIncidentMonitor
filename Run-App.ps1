[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Debug",

    [switch] $SkipRestore,

    [switch] $BuildOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Invoke-DotNet {
    param(
        [Parameter(Mandatory)]
        [string] $Description,

        [Parameter(Mandatory)]
        [string[]] $Arguments
    )

    Write-Host ""
    Write-Host $Description -ForegroundColor Cyan
    & dotnet @Arguments

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet exited with code $LASTEXITCODE while running: dotnet $($Arguments -join ' ')"
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine(
        "The .NET SDK was not found. Install the .NET 10 SDK and try again.")
    exit 1
}

Push-Location $PSScriptRoot

try {
    if (-not $SkipRestore) {
        Invoke-DotNet `
            -Description "Restoring dependencies..." `
            -Arguments @(
                "restore",
                ".\SystemIncidentMonitor.slnx"
            )
    }

    Invoke-DotNet `
        -Description "Building System Incident Monitor ($Configuration)..." `
        -Arguments @(
            "build",
            ".\SystemIncidentMonitor.slnx",
            "--configuration",
            $Configuration,
            "--no-restore"
        )

    if ($BuildOnly) {
        Write-Host ""
        Write-Host "Build completed successfully." -ForegroundColor Green
        exit 0
    }

    Invoke-DotNet `
        -Description "Starting System Incident Monitor..." `
        -Arguments @(
            "run",
            "--project",
            ".\src\SystemIncidentMonitor.App\SystemIncidentMonitor.App.csproj",
            "--configuration",
            $Configuration,
            "--no-build"
        )
}
catch {
    [Console]::Error.WriteLine("")
    [Console]::Error.WriteLine("Unable to launch System Incident Monitor.")
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
finally {
    Pop-Location
}

