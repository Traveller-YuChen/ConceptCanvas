param([ValidateSet('Debug','Release')][string]$Configuration='Debug')
$ErrorActionPreference='Stop'
$source = Join-Path (Split-Path $PSScriptRoot) 'ConceptCanvas'
$stage = Join-Path ([IO.Path]::GetTempPath()) ("CanvasChecks-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    # Copy only application sources. Never include local writing or old builds.
    foreach ($item in 'App.xaml','App.xaml.cs','AssemblyInfo.cs','Markdig.NOTICE.txt','ConceptCanvas.csproj',
        'CanvasEditor','ResourceManagement','ResourceBrowser','ResourceImport','ResourceRecovery',
        'ResourceMaintenance','ImageViewer','Dialogs','Home','Resources','Shell','Tabs','TextEditor','Workspace') {
        Copy-Item -LiteralPath (Join-Path $source $item) -Destination $stage -Recurse
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CanvasChecks.cs') -Destination $stage
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ElementChecks.cs') -Destination $stage
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ResourceChecks.cs') -Destination $stage
    Push-Location $stage
    try {
        dotnet build ConceptCanvas.csproj -c $Configuration -p:StartupObject=CanvasChecks -p:OutputType=Exe -p:NuGetAudit=false -p:UseSharedCompilation=false --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
        dotnet ".\bin\$Configuration\net8.0-windows\ConceptCanvas.dll"
        if ($LASTEXITCODE -ne 0) { throw 'Regression failed' }
    } finally { Pop-Location }
} finally {
    $target = (Resolve-Path -LiteralPath $stage).Path
    if ((Split-Path $target) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path $target -Leaf) -match '^CanvasChecks-[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
