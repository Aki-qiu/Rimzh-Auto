using System.Net.Http;
namespace Rimzh;

class Workshop(Settings cfg)
{
    readonly List<Source> installed=[];
    readonly Dictionary<string,long> disk=[],latest=[],online=[];
    readonly HashSet<string> pending=[];
    readonly HashSet<string> cachedIds=[];
    public string Message="离线 · Steam 本地清单";
    public List<Mod> Discover()
    {
        if(!Directory.Exists(cfg.Mods)||!Directory.Exists(cfg.Workshop))throw new IOException("请检查 settings.json 中的 SteamApps 路径");
        foreach(string path in Dirs(cfg.Workshop))
        {
            string file=Path.Combine(path,"About","About.xml");
            if(!File.Exists(file))continue;
            try{
                string? package=(string?)XElement.Load(file).Element("packageId");
                if(!string.IsNullOrWhiteSpace(package))installed.Add(new(package.Trim(),Path.GetFileName(path),path));
            } catch(System.Xml.XmlException){ /* Unreadable sources remain unresolved. */ }
        }
        var list=new List<Mod>();
        // Folder exclusions take precedence over IDs, even for an unreadable or duplicate copy.
        foreach(string path in cfg.ProjectFolders())
        {
            string id=cfg.ProjectId(path);
            if(id==""||cfg.Exclude.Contains(id)||cfg.Managed!=null&&!cfg.Managed.Contains(id))continue;
            var registration=cfg.Registration(path);
            var xml=XElement.Load(Path.Combine(path,"About","About.xml"));
            if(registration!=null&&!Eq(registration.Package,xml.Element("packageId")?.Value.Trim()))
                throw new IOException("本地项目的 packageId 已变化，请核对目录 "+path);
            var targets=cfg.Sources.GetValueOrDefault(id) ?? xml.Element("modDependencies")?.Elements("li").Select(e=>
                ((string?)e.Element("packageId"))?.Trim()+"@"+Regex.Match((string?)e.Element("steamWorkshopUrl")??"", @"\d{6,}").Value).ToArray()??[];
            var sources=new List<Source>();
            foreach(string target in targets){
                var parts=target.Split('@',2);
                var pid=parts[0];var sid=parts.ElementAtOrDefault(1)??"";
                if(registration?.SourceFolder is {} origin&&sid==""){
                    if(Path.GetFileName(origin)!=origin)throw new IOException("无效原作目录");
                    var dir=Guard.Inside(cfg.LocalSourcesRoot??cfg.Mods,origin);
                    var about=Path.Combine(dir,"About","About.xml");
                    bool available=!cfg.ExcludesFolder(dir)&&File.Exists(about)&&Eq(XElement.Load(about).Element("packageId")?.Value.Trim(),pid);
                    sources.Add(new(pid,"local-source",available?dir:null));
                    continue;
                }
                var matches=installed.Where(x=>Eq(x.Package,pid)&&(sid==""||x.Id==sid)).ToArray();
                if(matches.Length==0&&cfg.OfflineSteamApps is {Length:>0} cache&&Regex.IsMatch(sid,@"^[0-9]+$")){
                    var cached=Path.GetFullPath(Path.Combine(cache,"workshop","content","294100",sid));
                    var about=Path.Combine(cached,"About","About.xml");
                    if(File.Exists(about)&&!File.Exists(Path.Combine(cfg.Workshop,sid,"About","About.xml"))){
                        try{
                            if(Eq(((string?)XElement.Load(about).Element("packageId"))?.Trim()??"",pid)){
                                matches=[new Source(pid,sid,cached)];
                                cachedIds.Add(sid);
                            }
                        }catch(System.Xml.XmlException){}
                    }
                }
                sources.Add(matches.Length==1?matches[0]:new(pid,sid,null));
            }
            list.Add(new(id,Path.GetFileName(path),path,sources){LocalPackage=registration?.Package});
        }
        if(list.GroupBy(x=>x.Id).FirstOrDefault(g=>g.Count()>1) is {} duplicate)
            throw new IOException("工坊 ID "+duplicate.Key+" 重复。请在「排除文件夹」中排除多余副本："+string.Join("、",duplicate.Select(m=>m.Name)));
        ParseAcf(Read(cfg.Acf));
        if(cachedIds.Count>0){
            var other=new Workshop(cfg);
            other.ParseAcf(Read(Path.Combine(cfg.OfflineSteamApps!,"workshop","appworkshop_294100.acf")));
            foreach(string id in cachedIds){
                if(other.disk.TryGetValue(id,out var time))disk[id]=time;
                if(other.Waiting(id))pending.Add(id);
            }
        }
        return list;
    }

    internal void ParseAcf(string acf)
    {
        var sections=acf.Split("\"WorkshopItemDetails\"",2);
        foreach(var part in sections.Select((s,i)=>(s,i)))
        foreach(Match m in Regex.Matches(part.s,"\"(\\d+)\"\\s*\\{([^{}]+)\\}")){
            string id=m.Groups[1].Value, body=m.Groups[2].Value;
            string Field(string key)=>Regex.Match(body,"\""+key+"\"\\s*\"(\\d+)\"").Groups[1].Value;
            long Num(string key)=>long.TryParse(Field(key),out long n)?n:0;
            if(part.i==0)disk[id]=Num("timeupdated");
            else{
                latest[id]=Num("latest_timeupdated");
                if(Num("BytesToDownload")>Num("BytesDownloaded")||
                    (Field("latest_manifest") is not ("" or "0")&&Field("manifest")!=""&&Field("manifest")!=Field("latest_manifest")))
                    pending.Add(id);
            }
        }
    }
    public bool Waiting(string id)=>pending.Contains(id)||(disk.TryGetValue(id,out var time)&&Updated(id)>time);
    public long Updated(string id)=>Math.Max(online.GetValueOrDefault(id),Math.Max(latest.GetValueOrDefault(id),disk.GetValueOrDefault(id)));
    public string Detail(Source s){
        string state=s.Path==null?"未安装或 ID 不符":Waiting(s.Id)?"等待下载":cachedIds.Contains(s.Id)?"离线副本":disk.ContainsKey(s.Id)?"本地已安装":"未核对安装时间";
        return $"{s.Package}  {s.Id}  {Label(Updated(s.Id))}  {state}";
    }
    public void ReadCache(string path){
        if(!File.Exists(path))return;
        foreach(var (id,time) in JsonSerializer.Deserialize<Dictionary<string,long>>(Read(path))!)
            latest[id]=Math.Max(time,latest.GetValueOrDefault(id));
        Message+=" + 上次联网记录 "+File.GetLastWriteTime(path).ToString("MM-dd HH:mm");
    }
    public async Task Fetch(IEnumerable<Mod> mods,string cache){
        var ids=mods.SelectMany(m=>m.Sources).Select(s=>s.Id).Where(id=>Regex.IsMatch(id,@"^\d+$")).Distinct().ToArray();
        try{
            using var http=new HttpClient {Timeout=TimeSpan.FromSeconds(14)};
            foreach(var batch in ids.Chunk(80)){
                var form=batch.Select((id,i)=>new KeyValuePair<string,string>($"publishedfileids[{i}]",id)).ToList();
                form.Add(new("itemcount",batch.Length.ToString()));
                using var reply=await http.PostAsync("https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/",new FormUrlEncodedContent(form));
                reply.EnsureSuccessStatusCode();
                using var json=JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
                foreach(var node in json.RootElement.GetProperty("response").GetProperty("publishedfiledetails").EnumerateArray()){
                    if(node.GetProperty("result").GetInt32()!=1||node.GetProperty("consumer_app_id").GetInt32()!=294100)continue;
                    online[node.GetProperty("publishedfileid").ToString()]=node.GetProperty("time_updated").GetInt64();
                }
            }
            if(online.Count>0){
                var cached=File.Exists(cache)?JsonSerializer.Deserialize<Dictionary<string,long>>(Read(cache))!:new Dictionary<string,long>();
                foreach(var (id,time) in online)cached[id]=time;
                Save(cache,JsonSerializer.Serialize(cached,Json));
            }
            Message=$"Steam 在线核对 {online.Count}/{ids.Length} 个工坊 ID，未返回的按本地清单处理";
        }catch(Exception ex){Message="Steam 查询失败，按本地清单处理 · "+ex.GetBaseException().Message;}
    }
}
