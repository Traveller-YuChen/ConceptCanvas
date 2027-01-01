param(
    [ValidateSet('Debug','Release')][string]$Configuration='Debug',
    [ValidateSet('All','Resources','Elements','Workspace')][string]$Suite='All'
)
# Handle native exit codes here so one failed suite cannot stop the rest.
$PSNativeCommandUseErrorActionPreference = $false
$suites = @('Resources','Elements','Workspace') | Where-Object { $Suite -eq 'All' -or $_ -eq $Suite }
$failures = @()
$ErrorActionPreference='Stop'
$source = Join-Path (Split-Path $PSScriptRoot) 'ConceptCanvas'
$stage = Join-Path ([IO.Path]::GetTempPath()) ("CanvasChecks-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $build = Join-Path $stage 'build'
    New-Item -ItemType Directory -Path $build | Out-Null
    # Copy only application sources. Never include local writing or old builds.
    foreach ($item in 'App.xaml','App.xaml.cs','AssemblyInfo.cs','Markdig.NOTICE.txt','ConceptCanvas.csproj',
        'CanvasEditor','ResourceManagement','ResourceBrowser','ResourceImport','ResourceRecovery',
        'ResourceMaintenance','ImageViewer','Dialogs','Home','Resources','Shell','Tabs','TextEditor','Workspace') {
        Copy-Item -LiteralPath (Join-Path $source $item) -Destination $build -Recurse
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CanvasChecks.cs') -Destination $build
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ElementChecks.cs') -Destination $build
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ResourceChecks.cs') -Destination $build
    Push-Location $build
    try {
        dotnet build ConceptCanvas.csproj -c $Configuration -p:StartupObject=CanvasChecks -p:OutputType=Exe -p:NuGetAudit=false -p:UseSharedCompilation=false --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    } finally { Pop-Location }

    # Separate processes and output roots isolate WPF, session files and resource stores.
    $output = Join-Path $build "bin\$Configuration\net8.0-windows"
    foreach ($group in $suites) {
        Write-Host "=== RUN $group ==="
        $run = Join-Path $stage $group
        Copy-Item -LiteralPath $output -Destination $run -Recurse
        Push-Location $run
        try {
            dotnet .\ConceptCanvas.dll $group
            $code = $LASTEXITCODE
        } finally { Pop-Location }
        if ($code -eq 0) {
            Write-Host "=== PASS $group ==="
        } else {
            $failures += "$group (exit $code)"
            Write-Host "=== FAIL $group (exit $code) ==="
        }
    }
    $total = @($suites).Count
    Write-Host "Suites: $($total - $failures.Count)/$total passed"
    if ($failures.Count) { throw "Regression failed: $($failures -join ', ')" }
} finally {
    $target = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path $target) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path $target -Leaf) -match '^CanvasChecks-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
