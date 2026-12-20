using System.Security.Cryptography;
namespace Rimzh;

static class Guard
{
    public static string Inside(string root,string rel){
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if(Path.IsPathRooted(rel)||rel.Split('\\','/').Any(x=>x is "." or ".." or ""||x.IndexOfAny(Path.GetInvalidFileNameChars())>=0||x.TrimEnd(' ','.')!=x))
            throw new IOException("路径不安全 "+rel);
        var full=Path.GetFullPath(Path.Combine(root,rel));
        if(!full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("路径越界");
        for(string? d=full;d!=null;d=Path.GetDirectoryName(d)){
            try{if(File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint))throw new IOException("跳过链接 "+d);}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return full;
    }
    public static void Verify(Mod mod){
        bool valid=mod.LocalPackage is {Length:>0} package
            ?LocalPack.Valid(mod.Id)&&Eq(XElement.Load(Inside(mod.Folder,@"About\About.xml")).Element("packageId")?.Value.Trim(),package)
            :Regex.IsMatch(mod.Id,@"^\d+$")&&Read(Inside(mod.Folder,@"About\PublishedFileId.txt"))==mod.Id;
        if(!valid||!Eq(Path.GetFileName(Path.GetDirectoryName(mod.Folder)),"Mods"))throw new IOException("请核对本地汉化目录及 ID");
        if(Path.Exists(Path.Combine(mod.Folder,".git"))||Path.Exists(Path.Combine(mod.Folder,"..",".git")))
            throw new IOException("已有 Git 仓库，只读打开");
    }
    public static IEnumerable<string> Files(string root,bool strict=false){
        foreach(var entry in new DirectoryInfo(root).EnumerateFileSystemInfos().OrderBy(f=>f.Name,StringComparer.Ordinal)){
            string path=entry.FullName;
            var name=entry.Name;
            if(Eq(name,".git")||Eq(name,".vs")||Eq(name,".vscode")||Eq(name,"obj")||Eq(name,"bin")){
                if(strict&&Eq(name,".git"))throw new IOException("嵌套 Git 仓库 "+path);
                continue;
            }
            var attr=entry.Attributes;
            if(attr.HasFlag(FileAttributes.ReparsePoint))throw new IOException("目录包含链接 "+path);
            if(attr.HasFlag(FileAttributes.Directory)){
                foreach(var child in Files(path,strict))yield return child;
            }
            else if(!name.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase)&&!name.StartsWith(".env",StringComparison.OrdinalIgnoreCase))yield return path;
        }
    }
    public static string Stamp(string root){
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var file in Files(root)){
            if(Path.GetExtension(file).ToLowerInvariant() is not (".xml" or ".txt" or ".dll" or ".tar"))continue;
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root,file)+"\0"));
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static void Fresh(Result r,bool writing=false){
        if(writing)Verify(r.Mod);
        foreach(var (dir,stamp) in r.Stamps)
            if(Stamp(dir)!=stamp)throw new IOException("文件已变化，请重新扫描 "+Path.GetFileName(dir));
    }
}

// The working tree is the real Mod. All refs, index files and configuration stay outside it.
sealed class Repository
{
    readonly Mod mod;
    public string Root {get;}
    public Repository(Mod mod,string data){
        Guard.Verify(mod);
        this.mod=mod;
        Root=Path.GetFullPath(Path.Combine(data,"repositories",mod.Id+".git"));
    }
    public bool Ready=>File.Exists(Path.Combine(Root,"HEAD"));
    string Git(params string[] args)=>RunIndex("rimzh.index",args);
    internal string RunIndex(string index,params string[] args){
        var proc=new ProcessStartInfo("git"){
            WorkingDirectory=mod.Folder,UseShellExecute=false,CreateNoWindow=true,
            StandardOutputEncoding=Encoding.UTF8,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(string name in proc.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())proc.Environment.Remove(name);
        proc.Environment["GIT_CONFIG_GLOBAL"]="NUL";
        proc.Environment["GIT_CONFIG_NOSYSTEM"]="1";
        proc.Environment["GIT_LITERAL_PATHSPECS"]="1";
        proc.Environment["GIT_INDEX_FILE"]=Path.Combine(Root,index);
        foreach(string arg in new[]{"-c","user.name=Rimzh Auto","-c","user.email=rimzh@localhost","-c","core.autocrlf=false",
            "-c","core.hooksPath="+Path.Combine(Root,"disabled-hooks"),"-c","core.quotePath=false","-c","core.longpaths=true"})proc.ArgumentList.Add(arg);
        if(args[0]!="init"){
            proc.ArgumentList.Add("--git-dir="+Root);
            proc.ArgumentList.Add("--work-tree="+mod.Folder);
        }
        foreach(string arg in args)proc.ArgumentList.Add(arg);
        using var child=Process.Start(proc)!;
        var err=child.StandardError.ReadToEndAsync();
        var result=child.StandardOutput.ReadToEnd();
        child.WaitForExit();
        if(child.ExitCode!=0)throw new IOException("Git "+err.Result.Trim());
        return result.TrimEnd('\r','\n');
    }
    public void Initialize(){
        if(Ready&&Git("rev-parse","--verify","HEAD").Length>0)return;
        Directory.CreateDirectory(Root);
        if(!Ready)Git("init","--bare","-q","--initial-branch=main","--object-format=sha1",Root);
        Save(Path.Combine(Root,"info","attributes"),"* -text -filter -ident -working-tree-encoding\n");
        var tree=Capture();
        var commit=Git("commit-tree",tree,"-m","接管原始汉化包 "+mod.Name);
        Git("update-ref","refs/heads/main",commit);
    }
    string Links=>Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Root)!)!,"links",mod.Id);
    public bool Connected=>File.Exists(Path.Combine(Links,"worktree.txt"))&&Eq(File.ReadAllText(Path.Combine(Links,"worktree.txt")),mod.Folder);
    public void Connect(){
        Initialize();
        if(Directory.GetFiles(Root,"*.lock").Length>0)throw new IOException("Git 正忙 "+mod.Name);
        string gitfile=Path.Combine(Links,".git");
        string pointer="gitdir: ../../repositories/"+mod.Id+".git";
        if(File.Exists(gitfile)&&Read(gitfile)!=pointer)throw new IOException("未知的外置指针 "+gitfile);
        if(File.Exists(Path.Combine(Links,"worktree.txt"))&&!Connected&&Directory.Exists(Read(Path.Combine(Links,"worktree.txt"))))
            throw new IOException("相同工坊 ID 已绑定其他目录 "+mod.Id);
        Git("config","--local","core.worktree",mod.Folder.Replace('\\','/'));
        Git("config","--local","core.bare","false");
        Git("config","--local","core.longpaths","true");
        // Native staging starts at HEAD, never at the last extraction tree.
        if(!File.Exists(Path.Combine(Root,"index")))RunIndex("index","read-tree","HEAD");
        foreach(var line in Git("for-each-ref","--format=%(objectname) %(refname)","refs/rimzh").Split('\n',StringSplitOptions.RemoveEmptyEntries)){
            var parts=line.Trim().Split(' ');
            MirrorTag(parts[1],parts[0]);
        }
        Save(gitfile,pointer+"\n");
        Save(Path.Combine(Links,"worktree.txt"),mod.Folder);
    }
    void MirrorTag(string reference,string commit){
        string tag="refs/tags/"+reference["refs/".Length..];
        string prev=Git("for-each-ref","--format=%(objectname)",tag);
        if(prev=="")Git("update-ref",tag,commit,new string('0',40));
        else if(prev!=commit)throw new IOException("同名快照标签已经存在 "+tag);
    }
    public string Head()=>Git("rev-parse","HEAD");
    public string Capture(){
        var files=Guard.Files(mod.Folder,true).Select(f=>Path.GetRelativePath(mod.Folder,f).Replace('\\','/')).ToArray();
        if(files.Length==0)throw new IOException("汉化目录为空");
        Git("read-tree","--empty");
        string names=Path.Combine(Root,"pack.files");
        File.WriteAllBytes(names,Encoding.UTF8.GetBytes(string.Join('\0',files)+"\0"));
        Git("add","-f","--pathspec-from-file="+names,"--pathspec-file-nul");
        var index=Git("ls-files","-s","-z").Split('\0',StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(x=>x[(x.IndexOf('\t')+1)..],x=>x.Split(' ')[1],StringComparer.Ordinal);
        if(index.Count!=files.Length)throw new IOException("Git 文件数不匹配");
        foreach(var path in files){
            var bytes=File.ReadAllBytes(Path.Combine(mod.Folder,path));
            using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            sha.AppendData(Encoding.ASCII.GetBytes($"blob {bytes.Length}\0"));sha.AppendData(bytes);
            if(!index.TryGetValue(path,out var oid)||!Eq(oid,Convert.ToHexString(sha.GetHashAndReset())))throw new IOException("快照未保留字节 "+path);
        }
        return Git("write-tree");
    }
    public string Point(string batch,string phase,string parent){
        string tree=Capture();
        var commit=tree==Git("rev-parse",parent+"^{tree}")?parent:Git("commit-tree",tree,"-p",parent,"-m",phase+" "+batch);
        var reference="refs/rimzh/"+batch+"/"+phase;
        Git("update-ref",reference,commit);
        if(Connected)MirrorTag(reference,commit);
        return commit;
    }
    public string Diff(string from,string to)=>Git("diff","--no-color","--no-ext-diff","-U2",from,to);
    public string Log()=>Git("log","--max-count=20","--format=%h  %ad   %s","--date=short","HEAD");
    public string[] Changed(string from,string tree)=>Git("diff","--name-only","--no-renames","-z",from,tree).Split('\0',StringSplitOptions.RemoveEmptyEntries);
    public string Commit(string expectedTree,string[] paths,string message){
        string head=Head();
        if(paths.Length==0||string.IsNullOrWhiteSpace(message))throw new IOException("请选择文件并填写提交说明");
        if(expectedTree!=Capture())throw new IOException("预览后文件有变动，请刷新");
        string[] touched=Changed(head,expectedTree);
        if(paths.Except(touched).Any())throw new IOException("提交清单变化");
        Git("read-tree",head);
        foreach(var chunk in paths.Chunk(60))Git(["add","-f","-A","--",..chunk]);
        string tree=Git("write-tree");
        if(Changed(expectedTree,tree).Intersect(paths).Any())throw new IOException("提交内容已变化");
        var revision=Git("commit-tree",tree,"-p",head,"-m",message);
        if(Git("symbolic-ref","HEAD")!="refs/heads/main")throw new IOException("请在 VS Code 中提交当前分支，工作台仅向 main 提交");
        string native=Path.Combine(Root,"index");
        if(File.Exists(native)){
            string next=native+".lock";
            using(File.Open(next,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            try{
                File.Copy(native,next,true);
                var staged=RunIndex(next,"diff","--cached","--name-only","--no-renames","-z",head).Split('\0');
                if(staged.Intersect(paths,StringComparer.OrdinalIgnoreCase).Any())throw new IOException("所选文件已在 VS Code 中暂存，请在那里提交或取消暂存");
                RunIndex(next,"read-tree","-i","-m",head,revision);
                Git("update-ref","refs/heads/main",revision,head);
                try{File.Move(next,native,true);}
                catch{Git("update-ref","refs/heads/main",head,revision);throw;}
            }finally{if(File.Exists(next))File.Delete(next);}
        }else Git("update-ref","refs/heads/main",revision,head);
        return revision;
    }
}
