namespace Rimzh;

record Original(string Title,string Package,string WorkshopId,string Folder,bool Local,string[] Versions)
{
    public string Author {get;init;}="";
    public string Description {get;init;}="";
    public override string ToString()=>$"{Title}    ·    {Package}    ·    {(Local?"本地 / "+Path.GetFileName(Folder):WorkshopId)}";
    public string[] Active(Preferences prefs)=>prefs.Versions.Where(v=>Versions.Length==0||Versions.Contains(v)||Directory.Exists(Path.Combine(Folder,v))).ToArray();
    public static IEnumerable<Original> Catalog(Settings cfg){
        var ids=new HashSet<string>();
        var libraries=new List<string>{cfg.Workshop};
        if(cfg.OfflineSteamApps is {Length:>0} offline)libraries.Add(Path.GetFullPath(Path.Combine(offline,@"workshop\content\294100")));
        foreach(var dir in libraries.SelectMany(Dirs).Concat(cfg.ProjectFolders())){
            bool local=Eq(Path.GetDirectoryName(dir),cfg.Mods);
            var id=local?"":Path.GetFileName(dir);
            if(local?cfg.Registration(dir)!=null:!Regex.IsMatch(id,@"^[0-9]{1,20}$"))continue;
            var file=Path.Combine(dir,"About","About.xml");
            if(!File.Exists(file))continue;
            XElement xml;
            try{xml=XElement.Load(file);}
            catch(Exception e) when(e is System.Xml.XmlException or IOException or UnauthorizedAccessException){continue;}
            string pkg=xml.Element("packageId")?.Value.Trim()??"";
            if(pkg==""||pkg.Contains('@')||!local&&!ids.Add(id))continue;
            string title=xml.Element("name")?.Value.Trim()??pkg;
            yield return new(title,pkg,id,dir,local,xml.Element("supportedVersions")?.Elements("li").Select(x=>x.Value.Trim()).ToArray()??[]){
                Author=xml.Element("author")?.Value.Trim()??"",Description=xml.Element("description")?.Value.Trim()??""
            };
        }
    }
}

sealed class PackTemplates
{
    public Dictionary<string,string> Names {get;set;}=[];
    public Dictionary<string,string> Descriptions {get;set;}=[];
    public Dictionary<string,Dictionary<string,string>> Workshop {get;set;}=[];
    static string FileAt(string data)=>Path.Combine(data,"templates.json");
    public static PackTemplates Load(string data)=>File.Exists(FileAt(data))?
        JsonSerializer.Deserialize<PackTemplates>(Read(FileAt(data)))??throw new IOException("模板文件无法读取"):new();
    public void Store(string data)=>Save(FileAt(data),JsonSerializer.Serialize(this,Json));
    public static string Expand(string pattern,Original source,Preferences prefs,string author,string package,string name,DateTime date){
        var fields=new Dictionary<string,string>{
            ["name"]=source.Title,["packageId"]=source.Package,["id"]=source.WorkshopId,
            ["sourceAuthor"]=source.Author,["description"]=source.Description,
            ["url"]=source.Local?"":"https://steamcommunity.com/sharedfiles/filedetails/?id="+source.WorkshopId,
            ["versions"]=string.Join(", ",source.Active(prefs)),["languages"]=string.Join(", ",prefs.Enabled),
            ["date"]=date.ToString("yyyy.M.d",CultureInfo.InvariantCulture),["author"]=author,
            ["packName"]=name,["packId"]=package
        };
        return Regex.Replace(pattern,@"\{([A-Za-z]+)\}",m=>fields.GetValueOrDefault(m.Groups[1].Value,m.Value));
    }
}

record PackInput(Original Source,string Name,string Author,string Package,string Folder,string Description,DateTime Date)
{
    public static string SuggestFolder(string name){
        var s=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.');
        return s;
    }
    public void Validate(Settings cfg,bool checkInstalled=true){
        if(Name.Length==0||Author.Length==0||Name.IndexOfAny(['\r','\n'])>=0)throw new IOException("请填写汉化包名称和作者");
        if(!Regex.IsMatch(Package,@"^[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)+$")||Eq(Package,Source.Package))
            throw new IOException("请填写汉化包独立的 packageId，例如 author.mod.translation");
        if(Folder.Length==0||SuggestFolder(Folder)!=Folder||Folder.StartsWith('.')||
            Regex.IsMatch(Folder,@"^(?:CON|AUX|NUL|PRN|COM\d|LPT\d)(?:\.|$)",RegexOptions.IgnoreCase))
            throw new IOException("请输入有效的单层文件夹名");
        var dest=Guard.Inside(cfg.Mods,Folder);
        if(Path.Exists(dest)||cfg.Registration(dest)!=null)throw new IOException("该文件夹已存在或已登记，请换一个名称");
        if(cfg.ExcludesFolder(dest))throw new IOException("该文件夹已被排除，请换一个名称或先恢复");
        if(cfg.LocalPacks.Values.Any(x=>Eq(x.Package,Package)))throw new IOException("该 packageId 已登记");
        if(!checkInstalled)return;
        foreach(var dir in cfg.ProjectFolders().Concat(Dirs(cfg.Workshop))){
            string about=Path.Combine(dir,"About","About.xml");
            if(!File.Exists(about))continue;
            try{
                if(Eq(XElement.Load(about).Element("packageId")?.Value.Trim(),Package))throw new IOException("packageId 已被占用："+dir);
            }catch(System.Xml.XmlException){}
        }
    }
    public string About(string[] versions){
        var dependency=new XElement("li",new XElement("packageId",Source.Package),new XElement("displayName",Source.Title));
        if(!Source.Local)dependency.Add(new XElement("steamWorkshopUrl","steam://url/CommunityFilePage/"+Source.WorkshopId));
        var desc=new XElement("description");
        if(Description.Contains('<')||Description.Contains('&')||Description.Contains("]]>"))desc.Add(new XCData(Description));
        else desc.Value=Description;
        return new XElement("ModMetaData",new XElement("name",Name),new XElement("author",Author),new XElement("packageId",Package),
            new XElement("supportedVersions",versions.OrderBy(Version.Parse).Select(v=>new XElement("li",v))),
            new XElement("modVersion",Date.ToString("yyyy.M.d",CultureInfo.InvariantCulture)),
            new XElement("modDependencies",dependency),new XElement("loadAfter",new XElement("li",Source.Package)),desc).ToString();
    }
}

// Use the same scanner, eligibility rules and XML writer as the editor in a private preview.
sealed class PackPlan : IDisposable
{
    readonly PackInput input;
    readonly string data,workspace,staged,config,configHash,prefsHash;
    readonly Settings next,original;
    readonly List<(Result Result,Batch Batch)> batches=[];
    readonly Dictionary<string,byte[]> files=new(StringComparer.OrdinalIgnoreCase);
    public string Id {get;}="local-"+Guid.NewGuid().ToString("N");
    public string Destination=>Path.Combine(next.Mods,input.Folder);
    public string Summary {get;private set;}="";
    public IReadOnlyDictionary<string,byte[]> Files=>files;
    public string Version=>batches[0].Result.Version;
    public PackPlan(Settings cfg,string data,string config,PackInput input){
        this.data=data;this.input=input;this.config=config;original=cfg;
        configHash=Fingerprint(Bytes(config));prefsHash=Fingerprint(Bytes(Preferences.PathAt(data)));
        workspace=Path.Combine(data,"previews",Id);
        staged=Path.Combine(workspace,"Mods",input.Folder);
        var local=new LocalPack(Id,input.Package,input.Source.Local?Path.GetFileName(input.Source.Folder):null);
        next=cfg with{LocalPacks=new(cfg.LocalPacks){[input.Folder]=local},PackAuthor=input.Author,
            Managed=cfg.Managed==null?null:[..cfg.Managed,Id]};
    }
    public async Task Prepare(){
        var cfg=original;
        if(JsonSerializer.Serialize(cfg)!=JsonSerializer.Serialize(JsonSerializer.Deserialize<Settings>(Read(config))))
            throw new IOException("设置已变化，请重新选择原作");
        input.Validate(cfg);
        var prefs=Preferences.Load(data,cfg);
        var versions=input.Source.Active(prefs);
        if(versions.Length==0)throw new IOException("原作不支持当前选择的版本。请先在「版本与语言」中选择 "+string.Join("、",input.Source.Versions));
        prefs.Versions=versions;
        var source=input.Source.Folder;
        bool split=Dirs(source).Any(d=>Layout.VersionPart(Path.GetFileName(d))!=null);
        string load=Path.Combine(source,"LoadFolders.xml");
        if(File.Exists(load)){
            var sets=XElement.Load(load).Elements().Select(x=>string.Join("\n",x.Elements("li").Select(li=>li.ToString()))).ToArray();
            split|=sets.Distinct().Count()>1;
        }
        void Seed(string path,string text){
            var bytes=Encoding.UTF8.GetBytes(text);
            files.Add(path,bytes);
            Save(Guard.Inside(staged,path),text);
        }
        Seed(@"About\About.xml",input.About(versions));
        if(split){
            foreach(string v in versions)Directory.CreateDirectory(Path.Combine(staged,v));
            Seed("LoadFolders.xml",new XElement("loadFolders",versions.Select(v=>new XElement("v"+v,new XElement("li",v)))).ToString());
        }
        var temp=next with{TestMods=Path.GetDirectoryName(staged),LocalSourcesRoot=cfg.Mods,Managed=[Id]};
        var cache=Path.Combine(data,"steam.json");
        if(File.Exists(cache))File.Copy(cache,Path.Combine(workspace,"steam.json"));
        var results=await new Scan(temp,workspace,prefs).Run(false);
        var lines=new List<string>{Destination,"目标语言："+string.Join("、",prefs.Enabled)};
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var r in results){
            if(!Eq(r.Mod.Sources.SingleOrDefault()?.Path,source)||r.Partial)
                throw new IOException("原作无法完整读取，请检查来源及下载状态。\n"+r.Info);
            var rows=r.Rows.Where(x=>x.Eligible&&seen.Add(x.Target+"\0"+x.Key)).ToArray();
            var batch=new Operations(r,workspace).Build(rows);
            foreach(var file in batch.Files)files.Add(file.Relative,file.After!);
            batches.Add((r,batch));
            lines.Add($"{r.Version}   原文 {r.Total} 键，新增 {rows.Length} 条，受保护 {r.Protected} 条");
            lines.AddRange(r.Notes.Where(x=>x.Contains("补丁")||x.Contains("显式")||x.Contains("跳过")||x.Contains("目录不存在")));
        }
        if(batches.Count==0||batches.All(x=>x.Batch.Files.Count==0))
            throw new IOException("没有能安全提取的文本，未创建汉化包。\n"+string.Join("\n",lines));
        Summary=string.Join("\n",lines.Distinct());
    }
    public void Create(){
        using var guard=Scan.Lock(data);
        void Check(){
            if(Fingerprint(Bytes(config))!=configHash||Fingerprint(Bytes(Preferences.PathAt(data)))!=prefsHash)
                throw new IOException("设置已改变，请重新预览");
        }
        Check();
        if(Summary.Length==0)throw new IOException("请先预览");
        input.Validate(original);
        Guard.Fresh(batches[0].Result);
        foreach(var (r,batch) in batches){
            if(batch.Files.Count==0)continue;
            r.Stamps[staged]=Guard.Stamp(staged);
            new Operations(r,workspace).Apply(batch);
        }
        var scratch=Guard.Inside(next.Mods,".rimzh-"+Id);
        if(Path.Exists(scratch))throw new IOException("临时目录已存在");
        var moved=new Stack<(string From,string To)>();
        void Move(string from,string to){
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(from,to);moved.Push((from,to));
        }
        try{
            foreach(var (relative,bytes) in files){
                if(!File.ReadAllBytes(Guard.Inside(staged,relative)).SequenceEqual(bytes))throw new IOException("预览文件已变化");
                var path=Guard.Inside(scratch,relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                stream.Write(bytes);
            }
            foreach(var dir in Dirs(staged).Where(d=>Layout.VersionPart(Path.GetFileName(d))!=null))
                Directory.CreateDirectory(Guard.Inside(scratch,Path.GetFileName(dir)));
            Check();
            var source=input.Source.Folder;
            if(Guard.Stamp(source)!=batches[0].Result.Stamps[source])throw new IOException("原作已变化，请重新预览");
            foreach(string rel in new[]{@"repositories\"+Id+".git",@"batches\"+Id})
                Move(Path.Combine(workspace,rel),Path.Combine(data,rel));
            Move(scratch,Destination);
            var json=System.Text.Json.Nodes.JsonNode.Parse(Read(config))!.AsObject();
            json[nameof(Settings.LocalPacks)]=JsonSerializer.SerializeToNode(next.LocalPacks);
            json[nameof(Settings.PackAuthor)]=next.PackAuthor;
            if(next.Managed!=null)json[nameof(Settings.Managed)]=JsonSerializer.SerializeToNode(next.Managed);
            Check();
            Save(config,json.ToJsonString(Json));
        }catch{
            foreach(var (from,to) in moved)Directory.Move(to,from);
            // Remove only files this attempt produced, and never remove later user edits.
            foreach(var (relative,bytes) in files){
                string path=Guard.Inside(scratch,relative);
                if(File.Exists(path)&&File.ReadAllBytes(path).SequenceEqual(bytes))File.Delete(path);
            }
            foreach(string dir in files.Keys.SelectMany(rel=>Parents(Guard.Inside(scratch,rel))).Distinct().OrderByDescending(x=>x.Length))
                if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
            IEnumerable<string> Parents(string file){
                for(var dir=Path.GetDirectoryName(file);dir!=null;dir=Path.GetDirectoryName(dir)){
                    yield return dir;
                    if(Eq(dir,scratch))yield break;
                }
            }
            throw;
        }
    }
    public void Dispose(){
        if(Directory.Exists(workspace))Directory.Delete(workspace,true);
    }
}
