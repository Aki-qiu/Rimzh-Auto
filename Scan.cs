namespace Rimzh;

sealed class Scan(Settings settings,string data,Preferences? custom=null)
{
    public string Message="";
    public string Output="";
    public Preferences Options {get;}=custom??Preferences.Load(data,settings);
    public List<Result> Results {get;}=[];
    public static FileStream Lock(string data){
        Directory.CreateDirectory(data);
        return File.Open(Path.Combine(data,"scan.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    public async Task<List<Result>> Run(bool online,Action<string>? progress=null,string? only=null){
        using var guard=Lock(data);
        Options.Validate();
        if(only==null)Results.Clear();
        var steam=new Workshop(settings);
        var mods=steam.Discover().Where(m=>only==null||m.Id==only).ToList();
        string cache=Path.Combine(data,"steam.json");
        if(Eq(data,Data)){
            foreach(string file in new[]{"steam.json","review.sqlite"}){
                var legacy=Path.GetFullPath(Path.Combine(data,"..",file));
                var next=Path.Combine(data,file);
                if(!File.Exists(next)&&File.Exists(legacy))File.Copy(legacy,next);
            }
        }
        steam.ReadCache(cache);
        if(online){progress?.Invoke("正在查询 Steam 工坊…");await steam.Fetch(mods,cache);}
        using var db=new History(data);
        Output=Path.Combine(data,"reports",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Dictionary<string,string> stamps=new(StringComparer.OrdinalIgnoreCase);
        int cursor=0;
        foreach(string version in Options.Versions)
        foreach(var mod in mods){
            progress?.Invoke($"比对 {++cursor}/{mods.Count*Options.Versions.Length}   ·   {version}   {mod.Name}");
            var r=new Result(mod){Version=version,Targets=Options.For(mod.Id),Output=Path.Combine(Output,version,mod.Id)};
            Results.RemoveAll(x=>x.Id==r.Id&&x.Version==version);
            Results.Add(r);
            r.Time=Label(mod.Sources.Select(x=>steam.Updated(x.Id)).DefaultIfEmpty().Max());
            int ok=0,unsupported=0;
            bool waiting=false,problem=false;
            if(mod.Sources.Count==0)r.Notes.Add("未声明原模组");
            string Stamp(string path)=>stamps.TryGetValue(path,out string? value)?value:stamps[path]=Guard.Stamp(path);
            if(mod.Sources.Any(s=>s.Path!=null))r.Stamps[r.Folder]=Stamp(r.Folder);
            if(!Layout.Supported(mod.Folder,version))r.Notes.Add("汉化包尚未声明 "+version);
            foreach(var source in mod.Sources){
                r.Notes.Add(steam.Detail(source));
                if(source.Path==null)continue;
                if(steam.Waiting(source.Id)){waiting=true;continue;}
                int first=r.Rows.Count;
                string scope=$"{version}/{mod.Id}/{source.Id}";
                try{
                    if(!Layout.Supported(source.Path,version)){
                        unsupported++;
                        r.Notes.Add(source.Package+" 原作未声明 "+version);continue;
                    }
                    r.Stamps[source.Path]=Stamp(source.Path);
                    var extractor=new Extractor(version,r,Options);
                    string? condition=settings.Sources.ContainsKey(mod.Id)?source.Package:null;
                    var roots=extractor.Roots(mod.Folder,condition).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    foreach(string root in roots){
                        foreach(string lang in r.Targets){
                            var names=Dirs(Path.Combine(root,"Languages")).Where(d=>Options.Matches(d,lang)).ToArray();
                            if(names.Length>1){r.Notes.Add(lang+" 有多个语言目录");extractor.Failed=true;}
                        }
                    }
                    var zh=r.Targets.Select(lang=>extractor.ReadLanguage(mod.Folder,lang,condition)).ToArray();
                    var en=extractor.English(source.Path);
                    if(extractor.Failed){r.Notes.Add("解析不完整，暂停该来源");problem=true;}
                    else if(en.Count==0)r.Notes.Add("未找到可静态提取的英文");
                    else {
                        var english=JsonSerializer.Serialize(en,Json);
                        var stamp=Fingerprint(Encoding.UTF8.GetBytes(english));
                        string file=Path.Combine(data,"sources",version,source.Id,stamp+".json");
                        if(!File.Exists(file))Save(file,english);
                        Diff.Compare(scope,en,zh,r,db,mod.Sources.Count==1,source,roots,Options,extractor);
                        r.Total+=en.Count;ok++;
                    }
                }catch(Exception e) when(e is System.Xml.XmlException or InvalidDataException or UnauthorizedAccessException){
                    r.Notes.Add("解析失败 "+e.Message);problem=true;
                }
                foreach(var row in r.Rows.Skip(first))row.Scope=scope;
            }
            bool noneSupported=unsupported>0&&unsupported==mod.Sources.Count;
            r.Partial=ok+unsupported!=mod.Sources.Count||ok==0||problem;
            if(problem)foreach(var row in r.Rows.Concat(r.Full))row.Reason="解析不完整";
            r.Status=noneSupported?"原作未声明此版本":ok==0?(waiting?"等待下载":mod.Sources.Any(x=>x.Path!=null)?"需检查":"缺原模组"):
                r.Partial?"部分可查":r.Changed>0?"原文变更":r.Added>0?"待补译":r.Rows.Count>0?"待核对":"未见差异";
        }
        foreach(var group in Results.SelectMany(r=>r.Full.Concat(r.Rows)).Where(x=>x.Target!="")
            .GroupBy(x=>x.Scope.Split('/')[1]+"|"+x.Target+"|"+x.Key,StringComparer.OrdinalIgnoreCase)){
            if(group.Select(x=>x.Source).Distinct().Count()>1||group.Where(x=>x.Kind!="疑似改键").Select(x=>x.Current).Distinct().Count()>1)
                foreach(var x in group)x.Reason="多个来源或版本竞争同一目标";
        }
        foreach(var r in Results.Where(x=>only==null||x.Id==only))Reports.Export(r);
        Message=steam.Message;
        Save(Path.Combine(Output,"summary.json"),JsonSerializer.Serialize(new{Message,Items=Results.Select(r=>new{r.Name,r.Id,r.Version,r.Status,r.Time,r.Total,r.Added,r.Changed,r.Removed,r.Quality,r.Ready,r.Protected,r.Info})},Json));
        if(only==null)Save(Path.Combine(data,"latest.txt"),Output);
        return Results;
    }
    public void Confirm(IEnumerable<Change> rows){
        using var guard=Lock(data);
        using var db=new History(data);
        foreach(var group in rows.Where(x=>x.Reviewable).GroupBy(x=>x.Scope)){
            var result=Results.Single(r=>r.Id==group.First().Scope.Split('/')[1]&&r.Version==group.First().Scope.Split('/')[0]);
            Guard.Fresh(result);
            var accepted=db.Load(group.Key);
            foreach(var row in group){
                if(row.Reason!=""&&row.Kind!="疑似废弃")throw new IOException("受保护，不能直接确认 "+row.Reason);
                string id=row.Lang+"/"+row.Key;
                if(row.Kind!="待复核"&&accepted.TryGetValue(id,out var old)&&old!=row.Old)throw new IOException("记录已变化，请重新扫描");
                if(row.Kind!="疑似废弃"&&Diff.Missing(row.Chinese))throw new IOException("请先完成翻译 "+row.Key);
                accepted[id]=row.Kind=="疑似废弃"?Diff.Deleted:row.Current;
                accepted.Remove("pending/"+id);
            }
            db.Store(group.Key,accepted);
            Save(Path.Combine(data,"accepted",group.Key+".json"),JsonSerializer.Serialize(accepted,Json));
        }
    }
}

static class Diff
{
    public const string Deleted="\0removed";
    public static bool Missing(string s)=>string.IsNullOrWhiteSpace(s)||Regex.IsMatch(s,@"(?:^|->)\s*TODO\b",RegexOptions.IgnoreCase);
    static string Tokens(string value,string pattern)=>string.Join("|",Regex.Matches(value,pattern).Select(x=>x.Value).Order(StringComparer.Ordinal));
    public static bool Placeholders(string a,string b){
        const string p=@"(?<!\{)\{[^{}\r\n]+\}(?!\})|\[(?:PAWN|TARGET|RECIPIENT|SUBJECT|INITIATOR)_[^\]]+\]";
        return Tokens(a,p)==Tokens(b,p);
    }
    static bool Tags(string a,string b){
        const string p=@"</?(?:b|i|color|size|link|material)(?:=[^>]*)?>";
        var stack=new Stack<string>();
        foreach(Match m in Regex.Matches(b,p)){
            string name=m.Value.Trim('<','>','/').Split('=')[0];
            if(m.Value.StartsWith("</")){
                if(!stack.TryPop(out string? open)||name!=open)return false;
            }else stack.Push(name);
        }
        return stack.Count==0&&Tokens(a,p)==Tokens(b,p);
    }
    public static void Compare(string scope,Dictionary<string,Entry> en,Dictionary<string,Entry>[] zh,Result r,History db,bool single,
        Source origin,string[] roots,Preferences prefs,Extractor extractor)
    {
        var accepted=db.Load(scope);
        for(int i=0;i<zh.Length;i++){
            string lang=Code(r.Targets[i]);
            var local=zh[i];
            var mapped=en.Keys.ToDictionary(k=>k,k=>extractor.LocalKey(k,local));
            var active=mapped.Values.ToHashSet();
            var oldByText=local.Where(kv=>!active.Contains(kv.Key)&&!string.IsNullOrWhiteSpace(kv.Value.Comment))
                .ToLookup(kv=>kv.Value.Comment!,StringComparer.Ordinal);
            foreach(var (sourceKey,source) in en){
                string key=mapped[sourceKey];
                string id=lang+"/"+key;
                if(key!=sourceKey){
                    foreach(string prefix in new[]{"","pending/"})
                        if(accepted.Remove(prefix+lang+"/"+sourceKey,out var prior))accepted.TryAdd(prefix+id,prior);
                }
                local.TryGetValue(key,out var translation);
                string chinese=translation?.Text??"";
                string current=source.Text;
                string old=accepted.GetValueOrDefault(id)??translation?.Comment??current;
                if(old==Deleted)old=current;
                accepted[id]=old;
                var revision=new Change("已翻译",lang,key,old,current,chinese,source.File,translation?.File??""){Scope=scope,Comment=translation?.Comment};
                var reason=Layout.Issue(r,origin,roots,prefs,revision,out string target);
                revision.Target=target;
                revision.Reason=extractor.Ambiguous.Contains(key)?"重复键或条件不明确":reason??"";
                r.Full.Add(revision);
                void Report(string kind)=>r.Rows.Add(revision with{Kind=kind});
                if(current!=old)Report("原文变更");
                if(Missing(chinese))accepted["pending/"+id]=current;
                if(translation==null){
                    var matches=oldByText[current].Where(kv=>kv.Key.Split('/')[0]==key.Split('/')[0]).Take(2).ToArray();
                    if(matches.Length==1){
                        var match=matches[0];
                        r.Rows.Add(new("疑似改键",lang,key,match.Key,current,match.Value.Text,source.File,match.Value.File){Scope=scope,Reason="请人工核对键名"});
                    }
                    Report("缺译");
                }
                else if(Missing(chinese))Report("TODO");
                else{
                    if(old==current&&accepted.ContainsKey("pending/"+id))Report("待复核");
                    if(!key.StartsWith("Strings/")&&!Placeholders(current,chinese))Report("占位符");
                    if(!Tags(current,chinese))Report("标签");
                }
            }
            foreach(var (key,item) in local){
                if(active.Contains(key))continue;
                string id=lang+"/"+key;
                string? previous=accepted.GetValueOrDefault(id);
                if(previous==Deleted)continue;
                if(previous==null&&(!single||!key.StartsWith("Keyed/")))continue;
                r.Rows.Add(new("疑似废弃",lang,key,previous??item.Comment??"","",item.Text,"",item.File){Scope=scope,Reason="只标记，不删除"});
            }
        }
        db.Store(scope,accepted);
    }
}
