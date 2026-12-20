# PowerShell 7 / .NET 10. Invoke only the installed game's offline copier, never Steam.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$cfg=Get-Content -Raw -LiteralPath "$root\settings.json"|ConvertFrom-Json
$game=Join-Path $cfg.SteamApps 'common\RimWorld'
$assembly=[Reflection.Assembly]::LoadFrom("$game\Assembly-CSharp.dll")
$workshop=$assembly.GetType('Verse.Steam.Workshop',$true)
$flags=[Reflection.BindingFlags]'Static,Public,NonPublic'
$copy=$workshop.GetMethod('CopyFlattened',$flags)
if(!$copy){throw 'This version does not expose CopyFlattened'}
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$dest=New-Item -ItemType Directory -Path "$root\data\v2\workshop-audit\$stamp"
$staging=New-Item -ItemType Directory -Path "$root\tmp\staging-$stamp"
$counts=@()
function Get-FileList([string]$folder){
    $items=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $pending=[Collections.Generic.Stack[string]]::new()
    $pending.Push($folder)
    while($pending.Count){
        foreach($f in [IO.Directory]::GetFileSystemEntries($pending.Pop())){
            $name=[IO.Path]::GetFileName($f)
            if($name -match '^(\.git.*|\.vscode|\.env.*|rimzh\.index|.*\.tmp)$'){throw "Do not upload $f"}
            $attributes=[IO.File]::GetAttributes($f)
            if($attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw "Link in pack $f"}
            if($attributes.HasFlag([IO.FileAttributes]::Directory)){$pending.Push($f);continue}
            $bytes=[IO.File]::ReadAllBytes($f)
            if([Text.Encoding]::UTF8.GetString($bytes) -match '(?im)^gitdir:\s|[A-Z]:[\\/]Users[\\/]|[A-Z]:[\\/].*Rimzh-Auto[\\/]'){throw "Local path in $f"}
            $items.Add([IO.Path]::GetRelativePath($folder,$f),[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))
        }
    }
    return $items
}
foreach($dir in [IO.DirectoryInfo]::new("$game\Mods").GetDirectories()){
    $idPath=Join-Path $dir.FullName 'About\PublishedFileId.txt'
    if(![IO.File]::Exists($idPath)){continue}
    $id=[IO.File]::ReadAllText($idPath).Trim()
    if($id -notmatch '^\d+$' -or $id -in $cfg.Exclude -or ($null -ne $cfg.Managed -and $id -notin $cfg.Managed)){continue}
    if($dir.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw "Linked root $dir"}
    $source=Get-FileList $dir.FullName
    $record=[ordered]@{Id=$id;Name=$dir.Name;Original=$source.Count}
    $source|ConvertTo-Json|Set-Content -LiteralPath "$dest\$id-root.json"
    foreach($bake in $false,$true){
        $to="$staging\$id-$bake"
        $parents=[Collections.Generic.List[string]]::new()
        $parents.Add($dir.FullName)
        $copy.Invoke($null,@($dir,$to,$bake,$parents))
        $files=Get-FileList $to
        foreach($path in $files.Keys){if($source[$path] -ne $files[$path]){throw "Mismatch $path"}}
        foreach($path in $source.Keys){if($path -match '(^|\\)Languages\\' -and !$files.ContainsKey($path)){throw "Missing translation $path"}}
        $files|ConvertTo-Json|Set-Content -LiteralPath "$dest\$id-copy-$bake.json"
        $record["CopyBake$bake"]=$files.Count
    }
    $counts+=[PSCustomObject]$record
}
if(!$counts.Count){throw 'No projects'}
$counts|Export-Csv -LiteralPath "$dest\summary.csv" -NoTypeInformation
Get-Content "$game\Version.txt"
$counts|Measure-Object -Property Original,CopyBakeFalse,CopyBakeTrue -Sum|Select-Object Count,Property,Sum
$dest.FullName
