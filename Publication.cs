namespace Rimzh;

record Listing(bool Enabled,string Title,string Description);
sealed class WorkshopDraft
{
    public Dictionary<string,Listing> Pages {get;set;}=[];
    public int Visibility {get;set;}=-1;
    public string Note {get;set;}="";
    public static WorkshopDraft Load(string file)=>File.Exists(file)?
        JsonSerializer.Deserialize<WorkshopDraft>(Read(file))??throw new IOException("工坊草稿损坏"):new();
    public void Store(string file)=>Save(file,JsonSerializer.Serialize(this,Json));
}

record Requirements(Dictionary<ulong,string> Items,string[] Unknown)
{
    public static ulong Id(string value)=>ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n!=ulong.MaxValue?n:0;
    static ulong ParseUrl(string url){
        var match=Regex.Match(url,@"^steam://url/CommunityFilePage/(\d+)/?$",RegexOptions.IgnoreCase);
        if(match.Success)return Id(match.Groups[1].Value);
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme is not ("http" or "https")||
            u.Host is not ("steamcommunity.com" or "www.steamcommunity.com")||
            u.AbsolutePath.Trim('/').ToLowerInvariant() is not ("sharedfiles/filedetails" or "workshop/filedetails"))return 0;
        var ids=u.Query.TrimStart('?').Split('&').Where(x=>x.StartsWith("id=",StringComparison.OrdinalIgnoreCase)).ToArray();
        return ids.Length==1?Id(ids[0][3..]):0;
    }
    public static Requirements From(XElement about,ulong self,Settings cfg){
        Dictionary<ulong,string> found=[];
        List<string> missing=[];
        var catalog=new Lazy<Original[]>(()=>Original.Catalog(cfg).Where(o=>!o.Local).ToArray());
        var groups=about.Elements("modDependencies").Concat(about.Elements("modDependenciesByVersion").Elements());
        foreach(var dep in groups.Elements("li")){
            string pkg=dep.Element("packageId")?.Value.Trim()??"";
            if(Eq(pkg,"ludeon.rimworld")||pkg.StartsWith("ludeon.rimworld.",StringComparison.OrdinalIgnoreCase))continue;
            var url=dep.Element("steamWorkshopUrl")?.Value.Trim()??"";
            ulong id=ParseUrl(url);
            if(url==""&&pkg!=""){
                var ids=catalog.Value.Where(x=>Eq(x.Package,pkg)).Select(x=>Id(x.WorkshopId)).Distinct().ToArray();
                if(ids.Length==1)id=ids[0];
            }
            if(id==0){missing.Add((pkg==""?"缺少 packageId":pkg)+(url==""?"（无唯一匹配）":"（工坊链接无效）"));continue;}
            if(id==self||Eq(pkg,about.Element("packageId")?.Value.Trim()))throw new IOException("不能依赖自身 "+pkg);
            found.TryAdd(id,pkg);
        }
        return new(found,missing.Distinct().ToArray());
    }
}

sealed class Publication
{
    public static readonly Dictionary<string,string> Hints=new(){
        ["packName"]="About 名称",["packId"]="汉化包 packageId",["author"]="作者",["aboutDescription"]="About 描述",
        ["language"]="Steam 语言代码",["languages"]="包内语言",["versions"]="支持的游戏版本",["modVersion"]="汉化包版本",
        ["dependencies"]="依赖链接",["date"]="今天的日期"
    };
    public static readonly string[] Languages=[
        "english","schinese","tchinese","japanese","koreana","french","german","italian","spanish","latam",
        "portuguese","brazilian","russian","ukrainian","polish","turkish","dutch","danish","swedish","norwegian",
        "finnish","czech","hungarian","romanian","bulgarian","greek","thai","vietnamese","indonesian","malay","arabic"
    ];
    public static string Language(string key)=>key switch{"schinese"=>"简体中文","tchinese"=>"繁體中文","english"=>"English",_=>key};
    public static readonly string[] Visibility=["公开","仅好友","私人","不公开列出（凭链接访问）"];
    public readonly Mod Mod;
    public readonly XElement About;
    public readonly string DirectoryPath,IdFile;
    public string DraftFile=>Path.Combine(DirectoryPath,"draft.json");
    public string Receipt=>Path.Combine(DirectoryPath,"created.txt");
    public readonly ulong Id;
    public readonly Requirements Dependencies;
    public readonly string[] Targets;
    public string Name=>About.Element("name")?.Value.Trim()??Mod.Name;
    public string Description=>About.Element("description")?.Value.Trim()??"";
    public static string Url(ulong id)=>"https://steamcommunity.com/sharedfiles/filedetails/?id="+id;
    public static int Audit(Settings cfg,string? id){
        int errors=0;
        var matches=new Workshop(cfg).Discover().Where(m=>id==null||id==m.Id).ToList();
        if(matches.Count==0)throw new IOException("未找到对应项目");
        foreach(var mod in matches){
            try{
                var p=new Publication(new Result(mod),cfg,Data);
                using var stage=new UploadStage();
                stage.Build(p,true,"");
                if(stage.Digest!=UploadStage.Hash(stage.Content,stage.Image))throw new IOException("上传清单不一致");
                Console.WriteLine($"{mod.Id} {mod.Name}   files={stage.Included.Count}   skipped={stage.Skipped.Count}   dependencies={string.Join(",",p.Dependencies.Items.Keys)}   unresolved={string.Join(",",p.Dependencies.Unknown)}");
                if(id!=null)foreach(var file in stage.Included)Console.WriteLine("+ "+file);
                foreach(var file in stage.Skipped)Console.WriteLine("- "+file);
            }catch(Exception ex){errors++;Console.WriteLine(mod.Name+" ERROR "+ex.Message);}
        }
        return errors==0?0:1;
    }
    public Publication(Result r,Settings cfg,string data){
        Mod=r.Mod;
        Guard.Verify(Mod);
        if(cfg.ExcludesFolder(Mod.Folder)||!Eq(Path.GetDirectoryName(Mod.Folder),cfg.Mods))throw new IOException("项目目录已变化或已排除");
        Targets=r.Targets;
        DirectoryPath=Guard.Inside(data,@"publishing\"+Mod.Id);
        About=XElement.Load(Guard.Inside(Mod.Folder,@"About\About.xml"));
        IdFile=Guard.Inside(Mod.Folder,@"About\PublishedFileId.txt");
        Id=Requirements.Id(Read(IdFile));
        if(Id==0&&File.Exists(IdFile))throw new IOException("PublishedFileId.txt 无效，已阻止重复发布");
        if(File.Exists(Receipt)&&Read(Receipt)!=Id.ToString())
            throw new IOException("存在未核对的创建记录 "+Read(Receipt)+"。请先核对 Steam 个人工坊和 PublishedFileId.txt。\n"+Receipt);
        Dependencies=Requirements.From(About,Id,cfg);
    }
    public string Expand(string pattern,string language){
        var fields=new Dictionary<string,string>{
            ["packName"]=Name,["packId"]=About.Element("packageId")?.Value??"",["author"]=About.Element("author")?.Value??"",
            ["aboutDescription"]=Description,["language"]=language,["languages"]=string.Join(", ",Targets),
            ["versions"]=string.Join(", ",About.Element("supportedVersions")?.Elements("li").Select(x=>x.Value)??[]),
            ["modVersion"]=About.Element("modVersion")?.Value??"",["date"]=DateTime.Today.ToString("yyyy.M.d",CultureInfo.InvariantCulture),
            ["dependencies"]=string.Join("\n",Dependencies.Items.Keys.Select(Url))
        };
        return Regex.Replace(pattern,@"\{([A-Za-z]+)\}",m=>fields.GetValueOrDefault(m.Groups[1].Value,m.Value));
    }
    public UploadRequest Prepare(WorkshopDraft draft,UploadStage stage,bool replace,bool skip){
        if(Dependencies.Unknown.Length!=0&&(!skip||replace))throw new IOException("有未识别的依赖。请修复 About 或明确跳过，并保留工坊上的额外依赖。");
        if(draft.Visibility is <-1 or >3)throw new IOException("无效的可见性");
        var pages=draft.Pages.Where(p=>p.Value.Enabled).ToDictionary();
        static void Limit(string value,int max,string label){
            if(value.Contains('\0')||Encoding.UTF8.GetByteCount(value)>=max)throw new IOException(label+" 含空字符或超过 "+(max-1)+" 个 UTF-8 字节");
            if(UploadStage.PrivatePath(value))throw new IOException(label+" 疑似包含本机路径，请核对");
        }
        Limit(draft.Note,8000,"更新说明");
        foreach(var (lang,page) in pages){
            if(!Languages.Contains(lang)||string.IsNullOrWhiteSpace(page.Description))throw new IOException("请填写 "+lang+" 描述或取消勾选");
            Limit(page.Title,129,lang+" 标题");Limit(page.Description,8000,lang+" 描述");
        }
        if(Id==0&&(!pages.TryGetValue("english",out var main)||string.IsNullOrWhiteSpace(main.Title)||stage.Image==""))
            throw new IOException("首次发布请设置默认页（English）的标题、描述及预览图。可直接沿用 About 内容。");
        if(Id==0&&stage.Content=="")throw new IOException("首次发布必须包含文件");
        return new(Mod.Folder,Id,Receipt,Fingerprint(File.ReadAllBytes(Guard.Inside(Mod.Folder,@"About\About.xml"))),stage.Content,stage.Image,stage.Digest,pages,draft.Note,
            draft.Visibility<0&&Id==0?2:draft.Visibility,Dependencies.Items.Keys.ToArray(),replace);
    }
}

// Steam only receives the isolated content directory. No recursive copy of a user's Mod tree.
sealed class UploadStage : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"Rimzh-"+Guid.NewGuid().ToString("N"));
    public string Content {get;private set;}="";
    public string Image {get;private set;}="";
    public List<string> Included {get;}=[];
    public List<string> Skipped {get;}=[];
    public string Digest {get;private set;}="";
    public static bool PrivatePath(string text)=>Regex.IsMatch(text,@"(?im)gitdir\s*:|(?<![a-z])[a-z]:\\|(?<![a-z])[a-z]:/(?!/)|file:///|\\\\[^\\\s]+\\");
    static bool Allowed(string rel){
        string name=rel.Replace('\\','/').ToLowerInvariant();
        if(name is "about/about.xml" or "loadfolders.xml" or "license.txt" or "license.md" or "about/modicon.png")return true;
        if(Regex.IsMatch(name,@"^about/preview\d*\.(png|jpg|jpeg)$"))return true;
        if(Regex.IsMatch(name,@"(^|/)(backup[s]?|temp|tmp|source|obj|bin|private|drafts|logs)(/|$)"))return false;
        return Regex.IsMatch(name,@"(^|/)(languages/[^/]+/.+\.(txt|xml)|(?:modcompat|compat)/.+/(?:definjected|keyed|strings)/.+\.(?:xml|txt)|(?:patches|defs)/.+\.xml|textures/.+\.png)$");
    }
    public void Build(Publication p,bool files,string preview){
        Directory.CreateDirectory(root);
        var rows=new List<string>();
        if(files){
            Content=Guard.Inside(root,"content");
            void Copy(string dir){
                if(File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))throw new IOException("不允许上传链接 "+dir);
                foreach(var file in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(x=>x.Name)){
                    string rel=Path.GetRelativePath(p.Mod.Folder,file.FullName);
                    if(file.Name.StartsWith('.')||(file.Attributes&(FileAttributes.Hidden|FileAttributes.System))!=0){Skipped.Add(rel);continue;}
                    if(file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("不允许上传链接 "+rel);
                    if(file is DirectoryInfo){Copy(file.FullName);continue;}
                    if(!Allowed(rel)){Skipped.Add(rel);continue;}
                    var bytes=File.ReadAllBytes(file.FullName);
                    if(file.Extension.ToLowerInvariant() is ".xml" or ".txt" or ".md"){
                        using var reader=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);
                        string value=reader.ReadToEnd();
                        if(value.Contains('\0')||PrivatePath(value))
                            throw new IOException("文件含疑似本机路径，请核对 "+rel);
                        if(Eq(file.Extension,".xml")){
                            using var stream=new MemoryStream(bytes);
                            var xml=XElement.Load(stream);
                            if(Eq(rel,@"About\About.xml")&&!XNode.DeepEquals(xml,p.About))throw new IOException("About 已变化，请重新打开上传窗口");
                        }
                    }
                    string dest=Path.Combine(Content,rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
                    output.Write(bytes);Included.Add(rel);
                    rows.Add(rel+"|"+Fingerprint(bytes));
                }
            }
            Copy(p.Mod.Folder);
            if(!File.Exists(Path.Combine(Content,@"About\About.xml"))||!Included.Any(x=>x.Split('\\').Any(s=>Eq(s,"Languages"))))
                throw new IOException("缺少 About.xml 或语言文件，禁止覆盖工坊内容");
        }
        if(preview!=""){
            var file=new FileInfo(preview);
            if(file.Extension.ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")||file.Length is <=0 or >=1048576)
                throw new IOException("请选择小于 1 MiB 的 JPG 或 PNG 预览图");
            Image=Guard.Inside(root,"preview"+file.Extension);
            File.Copy(Guard.Inside(file.DirectoryName!,file.Name),Image);
            var bytes=File.ReadAllBytes(Image);
            rows.Add(Fingerprint(bytes));
            if(!(Eq(file.Extension,".png")?bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}):bytes.AsSpan().StartsWith(new byte[]{255,216,255})))
                throw new IOException("预览图格式与扩展名不一致");
        }
        Digest=Manifest(rows);
    }
    static string Manifest(List<string> rows)=>Fingerprint(Encoding.UTF8.GetBytes(string.Join("\n",rows.Order(StringComparer.Ordinal))));
    public static string Hash(string content,string image){
        var rows=new List<string>();
        void Walk(string dir){
            if(File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))throw new IOException("暂存目录包含链接");
            foreach(string f in Directory.EnumerateFileSystemEntries(dir).Order(StringComparer.Ordinal)){
                string rel=Path.GetRelativePath(content,f);
                var attributes=File.GetAttributes(f);
                if(attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("暂存文件包含链接");
                if(attributes.HasFlag(FileAttributes.Directory))Walk(f);
                else{
                    if(!Allowed(rel)||rel.Split('\\').Any(s=>s.StartsWith('.')))throw new IOException("上传清单异常 "+rel);
                    rows.Add(rel+"|"+Fingerprint(File.ReadAllBytes(f)));
                }
            }
        }
        if(content!="")Walk(content);
        if(image!="")rows.Add(Fingerprint(File.ReadAllBytes(Guard.Inside(Path.GetDirectoryName(image)!,Path.GetFileName(image)))));
        return Manifest(rows);
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
