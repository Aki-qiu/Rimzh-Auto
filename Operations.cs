namespace Rimzh;

record FileEdit(string Relative,byte[]? Before,byte[]? After)
{
    public string Hash=>Fingerprint(Before);
    public string ResultHash=>Fingerprint(After);
}
record Batch(string Id,string ModId,string Version,string Action,List<FileEdit> Files)
{
    public string Status {get;set;}="准备";
    public string Before {get;set;}="";
    public string After {get;set;}="";
    public string? Parent {get;set;}
    public List<string> CreatedDirs {get;set;}=[];
    public string Created=>Id[..15];
    public string Label=>$"{Created}   {Action}   {Files.Count} 文件   {Status}";
}
sealed class Operations(Result r,string data)
{
    readonly string root=Path.Combine(data,"batches",r.Id);
    string Record(string id)=>Guard.Inside(root,id+".json");
    void Write(Batch batch)=>Save(Record(batch.Id),JsonSerializer.Serialize(batch,Json));
    public List<Batch> History()=>!Directory.Exists(root)?[]:Directory.EnumerateFiles(root,"*.json")
        .OrderDescending().Select(x=>JsonSerializer.Deserialize<Batch>(Read(x))!).ToList();
    static string NewId()=>DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..8];
    public Batch Build(IEnumerable<Change> choices,string? manual=null){
        var batch=new Batch(NewId(),r.Id,r.Version,manual==null?"提取":"编辑",[]);
        var selected=choices.DistinctBy(x=>x.Identity).ToArray();
        if(manual!=null&&(selected.Length!=1||string.IsNullOrWhiteSpace(manual)))throw new IOException("请输入译文");
        foreach(var g in selected.GroupBy(x=>x.Target,StringComparer.OrdinalIgnoreCase)){
            if(g.Any(x=>x.Reason!=""||x.Scope.Split('/')[1]!=r.Id||!Eq(x.Scope.Split('/')[0],r.Version)||x.Area=="Strings"||
                (manual==null&&!x.Eligible)))throw new IOException("选择中包含受保护或无需提取的条目");
            string path=Guard.Inside(r.Folder,g.Key);
            if(!g.Key.Split('\\','/').Contains("Languages",StringComparer.OrdinalIgnoreCase)||!Eq(Path.GetExtension(path),".xml"))throw new IOException("不在翻译目录内");
            var input=Bytes(path);
            var output=new XmlFile(input).Patch(g,manual);
            if(Fingerprint(input)!=Fingerprint(output))batch.Files.Add(new(g.Key,input,output));
        }
        return batch;
    }
    public Batch Migration(){
        var batch=new Batch(NewId(),r.Id,r.Version,"建立版本",[]);
        var config=Guard.Inside(r.Folder,Directory.EnumerateFiles(r.Folder).Select(Path.GetFileName)
            .SingleOrDefault(n=>Eq(n,"LoadFolders.xml"))??"LoadFolders.xml");
        if(r.Total==0)throw new IOException("请先安装并核对该版本的原模组");
        if(Directory.Exists(Path.Combine(r.Folder,r.Version)))throw new IOException("目标版本目录已存在，暂停重复迁移");
        if(r.Full.Any(x=>Layout.VersionPart(x.SourceFile)==r.Version&&Layout.VersionPart(x.TranslationFile)==null&&x.TranslationFile!=""))
            return ForkShared(batch,config);
        string? prior;
        if(File.Exists(config)){
            var old=File.ReadAllBytes(config);
            var xml=new XmlFile(old,false);
            var nodes=xml.Root.Elements().Where(e=>Regex.IsMatch(e.Name.LocalName,@"^v1\.\d+$")).ToArray();
            var chosen=nodes.Where(e=>Version.Parse(e.Name.LocalName[1..])<=Version.Parse(r.Version)).MaxBy(e=>Version.Parse(e.Name.LocalName[1..]))
                ??throw new IOException("没有可继承的加载配置");
            prior=chosen.Name.LocalName[1..];
            if(!chosen.Elements("li").Any(x=>VersionPartOf(x.Value)!=null)&&!Directory.Exists(Path.Combine(r.Folder,prior)))
                return ForkShared(batch,config);
            if(chosen.Elements("li").Any(x=>VersionPartOf(x.Value) is string v&&v!=prior))throw new IOException("自定义跨版本映射需要单独处理");
            if(prior==r.Version&&chosen.Elements("li").Any(x=>x.Value.Trim()==r.Version))throw new IOException("版本配置已存在");
            var next=new XElement(chosen){Name="v"+r.Version};
            foreach(var li in next.Elements("li"))
                if(VersionPartOf(li.Value)==prior)li.Value=li.Value.Replace(prior,r.Version);
            if(!next.Elements("li").Any(x=>x.Value.Trim()==r.Version))next.Add(new XText(xml.NL+"    "),new XElement("li",r.Version),new XText(xml.NL+"  "));
            string text=next.ToString(SaveOptions.DisableFormatting).ReplaceLineEndings(xml.NL);
            int start=xml.Start(chosen);
            string result=prior==r.Version?xml.Text.Insert(start,text).Remove(start+text.Length,
                xml.Text.IndexOf("</"+chosen.Name+">",start,StringComparison.Ordinal)+chosen.Name.LocalName.Length+3-start)
                :xml.Text.Insert(xml.Close,"  "+text+xml.NL);
            var encoded=xml.Encode(result);
            var check=new XmlFile(encoded,false);
            if(check.Root.Elements("v"+r.Version).Count()!=1)throw new IOException("加载配置验证失败");
            batch.Files.Add(new(Path.GetFileName(config),old,encoded));
        }else{
            prior=Dirs(r.Folder).Select(Path.GetFileName).Where(v=>v!=null&&Regex.IsMatch(v,@"^1\.\d+$")&&Version.Parse(v)<Version.Parse(r.Version))
                .MaxBy(v=>Version.Parse(v!));
        }
        if(prior!=null&&prior!=r.Version&&Directory.Exists(Path.Combine(r.Folder,prior))){
            if(Directory.Exists(Path.Combine(r.Folder,r.Version)))throw new IOException("目标版本已存在，请检查该目录");
            foreach(string path in Guard.Files(Path.Combine(r.Folder,prior),true)){
                var suffix=Path.GetRelativePath(Path.Combine(r.Folder,prior),path);
                if(!suffix.Split('\\').Contains("Languages",StringComparer.OrdinalIgnoreCase))throw new IOException("旧版含非语言资源，需手工核对 "+suffix);
                var bytes=File.ReadAllBytes(path);
                if(Eq(Path.GetExtension(path),".xml"))XDocument.Load(path);
                batch.Files.Add(new(Path.Combine(r.Version,suffix),null,bytes));
            }
        }
        if(batch.Files.Count==0)throw new IOException("无可迁移的旧目录。共享内容保持原位，独立的新键将按版本新建。");
        return batch;
        static string? VersionPartOf(string name)=>Layout.VersionPart(name.Trim());
    }
    // Isolate an existing shared language tree by changing only the chosen load profile.
    // Keep original files in place for every other profile.
    Batch ForkShared(Batch batch,string config){
        byte[]? before=Bytes(config);
        var document=new XmlFile(before??Encoding.UTF8.GetBytes("<loadFolders>\r\n</loadFolders>\r\n"),false);
        var nodes=document.Root.Elements().Where(e=>Regex.IsMatch(e.Name.LocalName,@"^v1\.\d+$")).ToList();
        var earlier=nodes.Where(n=>Version.Parse(n.Name.LocalName[1..])<=Version.Parse(r.Version)).MaxBy(n=>Version.Parse(n.Name.LocalName[1..]));
        if(before!=null&&earlier==null)throw new IOException("找不到可复制的加载规则");
        var next=earlier==null?new XElement("v"+r.Version,new XElement("li","/")):new XElement(earlier){Name="v"+r.Version};
        string text=document.Text;
        string extra="";
        if(before==null){
            if(Dirs(r.Folder).Any(p=>Layout.VersionPart(Path.GetFileName(p))!=null))throw new IOException("存在独立版本目录，请先核对加载规则");
            var versions=XElement.Load(Path.Combine(r.Folder,@"About\About.xml")).Element("supportedVersions")?.Elements("li").Select(x=>x.Value.Trim()).Where(x=>Regex.IsMatch(x,@"^1\.\d+$")).Distinct()??[];
            foreach(var v in versions.Where(x=>x!=r.Version))extra+="  <v"+v+"><li>/</li></v"+v+">"+document.NL;
        }
        var copied=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var li in next.Elements("li")){
            var rel=li.Value.Trim().Trim('/','\\');
            if(Layout.VersionPart(rel)!=null)throw new IOException("含跨版本路径，请核对后手动迁移");
            var dir=rel==""?r.Folder:Guard.Inside(r.Folder,rel);
            var languages=Path.Combine(dir,"Languages");
            if(!Directory.Exists(languages))continue;
            if(Dirs(dir).Any(p=>new[]{"Defs","Patches","Assemblies","Textures","Sounds","Bundles","AssetBundles","WorldObjects","Audio"}.Contains(Path.GetFileName(p),StringComparer.OrdinalIgnoreCase)))
                throw new IOException("共享目录包含非语言资源，保留原状 "+dir);
            var to=rel==""?r.Version:r.Version+"/"+rel.Replace('\\','/');
            li.Value=to;
            foreach(var path in Guard.Files(languages,true)){
                string target=Path.Combine(to.Replace('/','\\'),Path.GetRelativePath(dir,path));
                if(!copied.Add(target))continue;
                var content=File.ReadAllBytes(path);
                if(Eq(Path.GetExtension(path),".xml"))XDocument.Load(path);
                batch.Files.Add(new(target,null,content));
            }
        }
        if(batch.Files.Count==0)throw new IOException("没有可复制的共享语言目录");
        string node=next.ToString(SaveOptions.DisableFormatting).ReplaceLineEndings(document.NL);
        if(earlier?.Name==next.Name){
            int start=document.Start(earlier);
            int end=text.IndexOf("</"+next.Name+">",start,StringComparison.Ordinal);
            if(end<start)throw new IOException("加载配置格式无法安全编辑");
            text=text[..start]+node+text[(end+next.Name.LocalName.Length+3)..];
        }else text=text.Insert(document.Close,extra+"  "+node+document.NL);
        var bytes=document.Encode(text);
        var check=new XmlFile(bytes,false);
        if(check.Root.Elements(next.Name).Count()!=1)throw new IOException("重复版本配置");
        batch.Files.Add(new(Path.GetFileName(config),before,bytes));
        return batch;
    }
    public Batch Undo(Batch previous){
        if(previous.ModId!=r.Id||previous.Status is not ("完成" or "写入中" or "待恢复"))throw new IOException("无法撤销此批次");
        var undo=new Batch(NewId(),r.Id,r.Version,"撤销",[]){Parent=previous.Id};
        foreach(var f in previous.Files){
            string current=Fingerprint(Bytes(Guard.Inside(r.Folder,f.Relative)));
            if(current==f.Hash)continue;
            if(current!=f.ResultHash)throw new IOException("存在后续编辑，已保护整个批次。请先手工合并 "+f.Relative);
            undo.Files.Add(new(f.Relative,f.After,f.Before));
        }
        return undo;
    }
    static void Replace(string folder,FileEdit f){
        string path=Guard.Inside(folder,f.Relative);
        // Windows ReplaceFile can change the case of an existing filename.
        if(File.Exists(path))path=Directory.EnumerateFiles(Path.GetDirectoryName(path)!,Path.GetFileName(path)).Single(x=>Eq(x,path));
        if(Fingerprint(Bytes(path))!=f.Hash)throw new IOException("文件已改变 "+f.Relative);
        if(f.After==null){
            if(f.Before==null)return;
            File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(f.After);stream.Flush(true);
            }
            if(Fingerprint(Bytes(path))!=f.Hash)throw new IOException("写入冲突 "+f.Relative);
            if(f.Before==null)File.Move(tmp,path);else File.Replace(tmp,path,null);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public void Apply(Batch batch,Action<int>? afterWrite=null){
        using var guard=Scan.Lock(data);
        if(batch.ModId!=r.Id||batch.Version!=r.Version||batch.Status!="准备")throw new IOException("批次与项目不符");
        Guard.Fresh(r,true);
        if(History().Any(x=>x.Status is "写入中" or "待恢复"&&x.Id!=batch.Parent))throw new IOException("请先在历史中恢复中断批次");
        if(batch.Files.Count==0&&batch.Parent==null)return;
        foreach(var f in batch.Files){
            var path=Guard.Inside(r.Folder,f.Relative);
            if(!Eq(f.Relative,"LoadFolders.xml")&&!f.Relative.Split('\\','/').Contains("Languages",StringComparer.OrdinalIgnoreCase))throw new IOException("非翻译文件");
            if(Fingerprint(Bytes(path))!=f.Hash)throw new IOException("预览失效 "+f.Relative);
            if(f.After!=null&&Eq(Path.GetExtension(path),".xml"))using(var s=new MemoryStream(f.After)){XDocument.Load(s);}
        }
        batch.CreatedDirs=batch.Files.SelectMany(f=>{
            var dirs=new List<string>();
            for(var dir=Path.GetDirectoryName(f.Relative);!string.IsNullOrEmpty(dir);dir=Path.GetDirectoryName(dir)){
                if(!Directory.Exists(Guard.Inside(r.Folder,dir)))dirs.Add(dir);
            }
            return dirs;
        }).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(s=>s.Length).ToList();
        var repo=new Repository(r.Mod,data);
        repo.Initialize();
        batch.Before=repo.Point(batch.Id,"B",repo.Head());
        Guard.Fresh(r,true);
        batch.Status="写入中";Write(batch);
        try{
            int n=0;
            foreach(var f in batch.Files){
                Replace(r.Folder,f);
                afterWrite?.Invoke(++n);
            }
            foreach(var f in batch.Files)
                if(Fingerprint(Bytes(Guard.Inside(r.Folder,f.Relative)))!=f.ResultHash)throw new IOException("落盘验证失败 "+f.Relative);
            batch.After=repo.Point(batch.Id,"E",batch.Before);
            batch.Status="完成";Write(batch);
        }catch{
            bool conflict=false;
            foreach(var f in batch.Files.AsEnumerable().Reverse()){
                try{
                    string current=Fingerprint(Bytes(Guard.Inside(r.Folder,f.Relative)));
                    if(current==f.ResultHash)Replace(r.Folder,new(f.Relative,f.After,f.Before));
                    else if(current!=f.Hash)conflict=true;
                }catch{conflict=true;}
            }
            if(!conflict)RemoveEmpty(batch);
            batch.Status=conflict?"待恢复":"已回滚";Write(batch);throw;
        }
        if(batch.Parent!=null){
            var previous=JsonSerializer.Deserialize<Batch>(Read(Record(batch.Parent)))!;
            RemoveEmpty(previous);
            previous.Status="已撤销";Write(previous);
        }
    }
    void RemoveEmpty(Batch original){
        foreach(string dir in original.CreatedDirs){
            string path=Guard.Inside(r.Folder,dir);
            if(Directory.Exists(path)&&!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path,false);
        }
    }
}
