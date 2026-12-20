# Build a clean, portable layout. Never copy settings, translations, logs or repository state.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$stage=Join-Path $root ("tmp\package-"+[guid]::NewGuid().ToString("N"))
$release=Join-Path $stage 'release'
foreach($spec in @(@('Rimzh.csproj','Rimzh','.'),@('bridge\GitBridge.csproj','git','GitBridge'))){
    $dest=[IO.Path]::GetFullPath((Join-Path $release $spec[2]))
    dotnet publish (Join-Path $root $spec[0]) -c Distribution -o $dest --no-restore -p:Optimize=true -p:DebugType=None -p:DebugSymbols=false
    if($LASTEXITCODE){throw 'Build failed'}
    $expected=@('.exe','.dll','.deps.json','.runtimeconfig.json')|ForEach-Object {$spec[1]+$_}
    $actual=Get-ChildItem -LiteralPath $dest -File|Select-Object -ExpandProperty Name
    if(Compare-Object $expected $actual){throw "Unexpected payload in $dest"}
}
Copy-Item -LiteralPath "$root\docs\QuickStart.md" -Destination "$stage\使用说明.md"
$files=Get-ChildItem -Recurse -Force -File -LiteralPath $stage
if($files.Count -ne 9){throw 'Unexpected files in distribution'}
foreach($f in $files){
    $bytes=[IO.File]::ReadAllBytes($f.FullName)
    foreach($codec in [Text.Encoding]::UTF8,[Text.Encoding]::Unicode){
        $content=$codec.GetString($bytes)
        if($content.Contains($root,[StringComparison]::OrdinalIgnoreCase) -or $content.Contains($env:USERPROFILE,[StringComparison]::OrdinalIgnoreCase)){throw "Personal path: $f"}
    }
}
$version=([xml](Get-Content -Raw "$root\Directory.Build.props")).Project.PropertyGroup.InformationalVersion
foreach($binary in @("Rimzh.dll","GitBridge\git.dll")){
    if((Get-Item -LiteralPath (Join-Path $release $binary)).VersionInfo.ProductVersion -cne $version){throw "Version mismatch: $binary"}
}
$dist=New-Item -Force -ItemType Directory "$root\dist"
$zip="$dist\Rimzh-Auto-$version-win-x64.zip"
$temp="$stage.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$temp)
[IO.File]::Move($temp,$zip,$true)
Get-FileHash -LiteralPath $zip|Format-List Path,Hash
$stage
