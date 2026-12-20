using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

// VS Code launches git with the workspace as cwd. Never put a gitfile in an uploadable folder.
// Keep the native binary's pipes intact (including binary diffs, credentials and stdin).
var data=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\data\v2"));
var binary=Path.Combine(data,"native-git.txt");
var native=File.Exists(binary)?File.ReadAllText(binary).Trim():"";
if(!Path.IsPathFullyQualified(native)||!File.Exists(native)||native.Equals(Environment.ProcessPath,StringComparison.OrdinalIgnoreCase)){
    Console.Error.WriteLine("Rimzh: reconnect VS Code to locate git.exe.");
    return 128;
}
var info=new ProcessStartInfo(native){UseShellExecute=false};
try {
    int start=0;
    var cwd=Environment.CurrentDirectory;
    while(start+1<args.Length&&args[start]=="-C"){
        if(args[start+1]!="")cwd=Path.GetFullPath(args[start+1],cwd);
        start+=2;
    }
    var forwarded=0;
    if(!info.Environment.ContainsKey("GIT_DIR")&&!info.Environment.ContainsKey("GIT_WORK_TREE")
       &&!args.Skip(start).TakeWhile(x=>x!="rev-parse").Any(x=>x is "--git-dir" or "--work-tree"||x.StartsWith("--git-dir=")||x.StartsWith("--work-tree="))){
        for(var folder=new DirectoryInfo(cwd);folder?.Parent!=null;folder=folder.Parent){
            if(!folder.Parent.Name.Equals("Mods",StringComparison.OrdinalIgnoreCase))continue;
            string? id=null;
            string? localPackage=null;
            // Leave an excluded working tree to native Git. Keep the external history for restoration.
            var config=Path.GetFullPath(Path.Combine(data,@"..\..\settings.json"));
            if(File.Exists(config)){
                using var json=JsonDocument.Parse(File.ReadAllText(config));
                if(json.RootElement.TryGetProperty("ExcludedFolders",out var excluded)&&
                    excluded.EnumerateArray().Any(x=>string.Equals(x.GetString(),folder.Name,StringComparison.OrdinalIgnoreCase)))break;
                if(json.RootElement.TryGetProperty("LocalPacks",out var packs)){
                    foreach(var p in packs.EnumerateObject()){
                        if(!string.Equals(p.Name,folder.Name,StringComparison.OrdinalIgnoreCase))continue;
                        id=p.Value.GetProperty("Id").GetString();
                        localPackage=p.Value.GetProperty("Package").GetString();
                        if(id==null||!Regex.IsMatch(id,@"^local-[a-f0-9]{32}$"))return 128;
                        break;
                    }
                }
            }
            if(id==null){
                var published=Path.Combine(folder.FullName,@"About\PublishedFileId.txt");
                if(!File.Exists(published))break;
                id=File.ReadAllText(published).Trim();
                if(!Regex.IsMatch(id,@"^\d{1,20}$"))break;
            }
            var link=Path.Combine(data,"links",id);
            var marker=Path.Combine(link,"worktree.txt");
            if(!File.Exists(marker)||!string.Equals(File.ReadAllText(marker),folder.FullName,StringComparison.OrdinalIgnoreCase))break;
            if(localPackage!=null){
                var about=Path.Combine(folder.FullName,"About","About.xml");
                if(!File.Exists(about)||!string.Equals(System.Xml.Linq.XElement.Load(about).Element("packageId")?.Value.Trim(),
                    localPackage,StringComparison.OrdinalIgnoreCase))break;
            }
            var gitfile=Path.Combine(link,".git");
            var meta=Path.Combine(data,"repositories",id+".git");
            if(!File.Exists(Path.Combine(meta,"HEAD"))||!File.Exists(Path.Combine(meta,"index"))||
                File.ReadAllText(gitfile).TrimEnd()!="gitdir: ../../repositories/"+id+".git")
                throw new IOException("Rimzh Git 入口不完整，请在工作台重新连接。");
            for(var d=new DirectoryInfo(cwd);d!=null;d=d.Parent){
                if(Path.Exists(Path.Combine(d.FullName,".git")))throw new IOException("Mod 内发现 .git，请在上传前检查。");
                if(d.FullName.Equals(folder.FullName,StringComparison.OrdinalIgnoreCase))break;
            }
            info.WorkingDirectory=cwd;
            info.Environment["GIT_DIR"]=gitfile.Replace('\\','/');
            info.Environment["GIT_WORK_TREE"]=folder.FullName;
            forwarded=start;
            break;
        }
    }
    foreach(var arg in args.Skip(forwarded))info.ArgumentList.Add(arg);
    using var git=Process.Start(info)!;
    git.WaitForExit();
    return git.ExitCode;
}catch(Exception e){Console.Error.WriteLine(e.Message);return 128;}
