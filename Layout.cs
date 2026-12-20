using System.Formats.Tar;
namespace Rimzh;

record Language(string Id,string Native)
{
    public override string ToString()=>Id==Native?Id:$"{Native}   ·   {Id}";
}
sealed class Preferences
{
    public string[] Versions { get;set; }=[];
    public string[] Enabled {get;set;}=Languages;
    public Dictionary<string,string[]> Packs {get;set;}=[];
    public Dictionary<string,string> Custom {get;set;}=[];
    public Dictionary<string,string> Aliases {get;set;}=[];
    public bool Monitor {get;set;}
    public int Minutes {get;set;}=60;
    public string[] For(string id)=>Packs.GetValueOrDefault(id)??Enabled;
    public static string PathAt(string data)=>Path.Combine(data,"preferences.json");
    public static Preferences Load(string data,Settings cfg){
        var file=PathAt(data);
        var p=File.Exists(file)?JsonSerializer.Deserialize<Preferences>(Read(file))!:new Preferences{Versions=[cfg.Version]};
        p.Validate(); return p;
    }
    public void Store(string data){
        Validate();Save(PathAt(data),JsonSerializer.Serialize(this,Json));
    }
    public static void CheckId(string id){
        if(!Regex.IsMatch(id,@"^[\p{L}_][\p{L}\d_-]{0,62}$")||Regex.IsMatch(id,@"^(CON|PRN|AUX|NUL|COM\d|LPT\d|English|简中|繁中|原文)$",RegexOptions.IgnoreCase))
            throw new IOException("无效的目标语言 ID "+id);
    }
    public void Validate(){
        if(Versions.Length==0||Versions.Any(v=>!Regex.IsMatch(v,@"^1\.\d{1,2}$"))||Versions.Distinct().Count()!=Versions.Length)
            throw new IOException("请选择游戏版本，例如 1.7");
        foreach(var list in Packs.Values.Append(Enabled)){
            if(list.Length==0||list.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Length)throw new IOException("请选择至少一种语言，且不能重复");
            foreach(string id in list)CheckId(id);
        }
        foreach(var c in Custom.Keys)CheckId(c);
        foreach(var (alias,id) in Aliases){
            CheckId(id);
            if(!Regex.IsMatch(alias,@"^[\p{L}_][\p{L}\d_ ()-]{0,95}$")||alias!=alias.Trim()||Eq(alias,"English"))throw new IOException("无效的语言目录别名");
        }
        if(Minutes<5||Minutes>1440)throw new IOException("定时检查间隔范围为 5 至 1440 分钟");
    }
    public static string BaseName(string name)=>Regex.Replace(name,@"\s*\(.*$","").Trim();
    public bool Matches(string dir,string id){
        var name=Path.GetFileName(dir);
        return Eq(BaseName(name),id)||Aliases.Any(x=>Eq(x.Key,name)&&Eq(x.Value,id));
    }
    public List<Language> List(Settings cfg){
        string root=Path.Combine(cfg.SteamApps,@"common\RimWorld\Data\Core\Languages");
        var found=new Dictionary<string,Language>(StringComparer.OrdinalIgnoreCase);
        void Put(string folder,Stream stream){
            string id=BaseName(folder);
            string native=(string?)XElement.Load(stream).Element("friendlyNameNative")??id;
            found[id]=new(id,native);
        }
        if(Directory.Exists(root)){
            foreach(string f in Directory.EnumerateFiles(root,"*.tar")){
                try{
                    using var reader=new TarReader(File.OpenRead(f));
                    while(reader.GetNextEntry() is TarEntry e){
                        if(Path.GetFileName(e.Name)=="LanguageInfo.xml"&&e.DataStream!=null){Put(Path.GetFileNameWithoutExtension(f),e.DataStream);break;}
                    }
                }catch(Exception e) when(e is IOException or InvalidDataException or System.Xml.XmlException){Trace.WriteLine(e);}
            }
            foreach(string d in Dirs(root)){
                string info=Path.Combine(d,"LanguageInfo.xml");
                if(!File.Exists(info))continue;
                using var stream=File.OpenRead(info);Put(Path.GetFileName(d),stream);
            }
        }
        foreach(string id in Languages)found.TryAdd(id,new(id,Code(id)));
        foreach(var (id,name) in Custom)if(!found.TryAdd(id,new(id,name)))throw new IOException("自定义语言 ID 与游戏语言重复 "+id);
        foreach(var alias in Aliases.Keys)if(found.ContainsKey(BaseName(alias))&&!Eq(BaseName(alias),Aliases[alias]))throw new IOException("别名与已有语言冲突 "+alias);
        foreach(string id in Enabled.Concat(Packs.Values.SelectMany(x=>x)))found.TryAdd(id,new(id,id));
        return found.Values.OrderByDescending(l=>Languages.Contains(l.Id)).ThenBy(l=>l.Id).ToList();
    }
}

static class Layout
{
    public static string? VersionPart(string name)=>name.Replace('\\','/').Split('/').FirstOrDefault(x=>Regex.IsMatch(x,@"^1\.\d+$"));
    public static string[] Versions(Settings cfg){
        var versions=new HashSet<string>{cfg.Version};
        foreach(string d in Dirs(cfg.Mods).Concat(Dirs(cfg.Workshop))){
            foreach(string sub in Dirs(d))if(VersionPart(Path.GetFileName(sub)) is string v)versions.Add(v);
        }
        var game=Read(Path.Combine(cfg.SteamApps,@"common\RimWorld\Version.txt"));
        if(Regex.Match(game,@"^1\.\d+").Value is {Length:>0} active)versions.Add(active);
        return versions.OrderByDescending(Version.Parse).ToArray();
    }
    public static bool Supported(string path,string version){
        var about=Path.Combine(path,"About","About.xml");
        if(!File.Exists(about))return true;
        var versions=XElement.Load(about).Element("supportedVersions")?.Elements("li").Select(x=>x.Value.Trim()).ToArray()??[];
        return versions.Length==0||versions.Contains(version)||Directory.Exists(Path.Combine(path,version));
    }
    public static string? Issue(Result r,Source source,string[] roots,Preferences prefs,Change row,out string target){
        target=row.TranslationFile;
        if(row.Area=="Strings")return "Strings 仅对照";
        try{System.Xml.XmlConvert.VerifyNCName(row.Name);}catch(System.Xml.XmlException){return "键名不是有效 XML 元素名";}
        if(row.Area is not ("Keyed" or "DefInjected"))return "未知区域";
        if(row.Kind=="疑似改键"||row.Kind=="疑似废弃")return "仅供人工确认";
        if(r.Id=="3282916380" && r.Mod.Sources.Count>1)return "互斥原作，需核对版本";
        string? sv=VersionPart(row.SourceFile);
        if(sv!=null&&sv!=r.Version)return "原文回退至 "+sv;
        if(VersionPart(row.TranslationFile) is string tv&&tv!=r.Version)return "汉化借用 "+tv+"，请先建立 "+r.Version;
        string? prefix;
        if(row.TranslationFile!=""){
            if(sv!=null&&VersionPart(row.TranslationFile)==null)return "版本原文对应共享译文，需先拆分";
            if(VersionPart(row.TranslationFile)==null&&sv==null&&roots.Length>1)
                r.Notes.Add("共享译文会影响其他版本");
        }else{
            if(r.Id=="3373314354")return "需要单独设置条件属性";
            if(roots.Length==0)return "无加载目录";
            var grouped=roots.GroupBy(x=>VersionPart(Path.GetRelativePath(r.Folder,x))).ToArray();
            var picks=grouped.FirstOrDefault(g=>g.Key==sv)?.ToArray()??[];
            if(sv==null&&picks.Length==0)picks=roots.Where(p=>VersionPart(Path.GetRelativePath(r.Folder,p))==r.Version).ToArray();
            if(roots.Any(p=>VersionPart(Path.GetRelativePath(r.Folder,p)) is string old&&old!=r.Version))
                return "需先建立 "+r.Version+" 以保护旧目录";
            if(picks.Length==0&&sv!=null&&!File.Exists(Path.Combine(r.Folder,"LoadFolders.xml"))&&roots.All(p=>VersionPart(Path.GetRelativePath(r.Folder,p))==null))
                picks=[Path.Combine(r.Folder,r.Version)];
            if(picks.Length!=1)return "没有唯一加载目录，请先建立版本";
            prefix=picks[0];
            string root=Path.Combine(prefix,"Languages");
            var matches=Dirs(root).Where(d=>prefs.Matches(d,row.Language)).ToArray();
            if(matches.Length>1)return "语言别名冲突";
            string lang=matches.SingleOrDefault()??Path.Combine(root,row.Language);
            var folder=Path.Combine(lang,row.Key[..row.Key.LastIndexOf('/')].Replace('/','\\'));
            string file=Path.GetFileName(row.SourceFile);
            if(!Eq(Path.GetExtension(file),".xml"))return "源文件类型不明确";
            target=Path.GetRelativePath(r.Folder,Path.Combine(folder,file));
        }
        if(row.Area=="DefInjected"&&row.TranslationFile==""&&Regex.IsMatch(row.Name,@"\.\d+\."))
            return "列表位置可能变化，需验证";
        return null;
    }
}
