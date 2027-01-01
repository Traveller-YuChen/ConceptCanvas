$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$env:MSBuildEnableWorkloadResolver='false'
$env:DOTNET_CLI_HOME="$PWD\build-home"
$env:NUGET_PACKAGES="$env:USERPROFILE\.nuget\packages"
$net="C:\Program Files\dotnet"
$cfg="$PWD\offlineCC.config"
'<configuration><packageSources><clear /></packageSources></configuration>' | Set-Content $cfg
& "$net\dotnet.exe" "$net\sdk\9.0.321\MSBuild.dll" packsrc\ConceptCanvas\ConceptCanvas.csproj -restore -t:Build -p:Configuration=Release -p:InstallerBuild=true -p:NuGetAudit=false "-p:RestoreConfigFile=$cfg" -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false -nr:false -v:minimal
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
$ErrorActionPreference="Stop"
$net="C:\Program Files\dotnet"
$dir="$PWD\payload"
$bin="$PWD\packsrc\ConceptCanvas\bin\Release\net8.0-windows"
New-Item -ItemType Directory -Path $dir,"$dir\runtime\host\fxr\9.0.23","$dir\runtime\shared" -Force | Out-Null
foreach($name in 'ConceptCanvas.dll','ConceptCanvas.deps.json','ConceptCanvas.runtimeconfig.json','Samples','Markdig.NOTICE.txt','Markdig.Signed.dll'){Copy-Item "$bin\$name" $dir -Recurse -Force}
foreach($name in 'Microsoft.NETCore.App','Microsoft.WindowsDesktop.App'){
 New-Item -ItemType Directory -Path "$dir\runtime\shared\$name" -Force | Out-Null
 Copy-Item "$net\shared\$name\8.0.34" "$dir\runtime\shared\$name" -Recurse -Force
}
Copy-Item "$net\host\fxr\9.0.23\hostfxr.dll" "$dir\runtime\host\fxr\9.0.23"
Copy-Item "$net\LICENSE.txt","$net\ThirdPartyNotices.txt" "$dir\runtime"
Copy-Item packsrc\LICENSE "$dir\LICENSE.txt"
Add-Type -Path "$net\sdk\9.0.321\Microsoft.NET.HostModel.dll"
$opt=[Microsoft.NET.HostModel.AppHost.HostWriter+DotNetSearchOptions]::new()
$opt.Location='AppRelative';$opt.AppRelativeDotNet='runtime'
[Microsoft.NET.HostModel.AppHost.HostWriter]::CreateAppHost("$net\packs\Microsoft.NETCore.App.Host.win-x64\9.0.23\runtimes\win-x64\native\apphost.exe","$dir\ConceptCanvas.exe","ConceptCanvas.dll",$true,"$dir\ConceptCanvas.dll",$false,$false,$opt)
