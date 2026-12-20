namespace Rimzh;
static class Checks
{
    public static string Audit(Result r){
        var issues=new List<string>();
        try{Guard.Fresh(r);}catch(Exception e){issues.Add(e.Message);}
        foreach(string path in Guard.Files(r.Folder)){
            if(!path.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))continue;
            try{XDocument.Load(path);}
            catch(Exception e){issues.Add(Path.GetRelativePath(r.Folder,path)+"  "+e.Message);}
        }
        var inventory=new List<string>();
        var pending=new Stack<string>();
        pending.Push(r.Folder);
        while(pending.TryPop(out string? directory)){
            foreach(var file in new DirectoryInfo(directory).EnumerateFileSystemInfos()){
                var rel=Path.GetRelativePath(r.Folder,file.FullName);
                if(file.Attributes.HasFlag(FileAttributes.ReparsePoint)){issues.Add("目录含链接，请勿上传 "+rel);continue;}
                if(Regex.IsMatch(file.Name,@"^(\.git.*|\.vscode|\.env.*|rimzh\.index|.*\.tmp)$",RegexOptions.IgnoreCase)){
                    issues.Add("可能上传本机数据，请先移出 "+rel);
                    if(file is DirectoryInfo)continue;
                }
                if(file is DirectoryInfo)pending.Push(file.FullName);
                else{
                    inventory.Add(rel);
                    if(file is FileInfo {Length:>0 and <2048}&&Read(file.FullName).StartsWith("gitdir:",StringComparison.OrdinalIgnoreCase))
                        issues.Add("发现 Git 指针，请先移出 "+rel);
                }
            }
        }
        var s=new StringBuilder();
        s.AppendLine($"{r.NameVersion}    ·    {string.Join(" / ",r.Targets)}");
        s.AppendLine($"已提取 {r.Total} 个键，{r.Ready} 行可提取，{r.Protected} 行受保护");
        if(issues.Count>0||r.Rows.Any(x=>x.Kind=="重复键"))s.AppendLine("存在错误或重复键，请先处理。");
        else if(r.Status=="原作未声明此版本")s.AppendLine("没有原作声明支持此版本，未进行文本比对。");
        else if(r.Partial)s.AppendLine("原模组缺失或部分不可用，结果不完整。");
        else if(r.Rows.Count>0)s.AppendLine("仍有待翻译、待复核或质检提示。");
        else s.AppendLine("已覆盖的静态文本未见差异。");
        s.AppendLine("此项检查不验证游戏内显示、运行时补丁或第三方 DLL。");
        foreach(var note in r.Notes.Distinct())s.AppendLine(note);
        foreach(var error in issues)s.AppendLine("! "+error);
        foreach(var group in r.Rows.GroupBy(x=>(x.Lang,x.Kind))){
            s.AppendLine($"\n{group.Key.Lang}   {group.Key.Kind}   {group.Count()}");
            foreach(var x in group)s.AppendLine($"  {x.Key}   {x.Reason}   {x.Target}");
        }
        s.AppendLine($"\n工坊上传前目录清单  ·  共 {inventory.Count} 个文件（含隐藏文件，不跟随链接）");
        foreach(string file in inventory.Order(StringComparer.OrdinalIgnoreCase))s.AppendLine(file);
        return s.ToString();
    }
}

record Ticket(string Id,string Action,string ModId,string Version,string Batch,string[] Languages,Dictionary<string,string> Inputs,Dictionary<string,string> Outputs);
static class CommandLine
{
    public static async Task Run(string[] args){
        string Arg(string key){
            int i=Array.IndexOf(args,key);
            return i<0||i+1>=args.Length?throw new IOException("请指定 "+key):args[i+1];
        }
        string folder=Path.Combine(Data,"plans");
        var prefs=Preferences.Load(Data,Config);
        Ticket? prior=null;
        if(args.Contains("--apply")){
            var ticket=Arg("--apply");
            if(!Regex.IsMatch(ticket,"^[a-f0-9]{32}$"))throw new IOException("无效计划 ID");
            prior=JsonSerializer.Deserialize<Ticket>(Read(Path.Combine(folder,ticket+".json")))!;
        }
        string id=prior?.ModId??Arg("--mod");
        string version=prior?.Version??(args.Contains("--version")?Arg("--version"):Config.Version);
        prefs.Versions=[version];
        if(prior!=null)prefs.Packs[id]=prior.Languages;
        var r=(await new Scan(Config,Data,prefs).Run(false,null,id)).SingleOrDefault()??throw new IOException("未找到对应的汉化包");
        if(args.Contains("--audit")&&prior==null){Console.WriteLine(Checks.Audit(r));return;}
        var op=new Operations(r,Data);
        string action=prior?.Action??(args.Contains("--undo")?"撤销":args.Contains("--migrate")?"建立版本":"提取");
        string batch=prior?.Batch??(action=="撤销"?Arg("--undo"):"");
        var plan=action switch{
            "撤销"=>op.Undo(op.History().Single(x=>x.Id==batch)),
            "建立版本"=>op.Migration(),
            "提取"=>op.Build(r.Rows.Where(x=>x.Eligible)),
            _=>throw new IOException("未知操作")
        };
        var outputs=plan.Files.ToDictionary(f=>f.Relative,f=>f.Hash+"/"+f.ResultHash);
        if(prior!=null){
            if(prior.Inputs.Count!=r.Stamps.Count||prior.Inputs.Except(r.Stamps).Any()||
                outputs.Count!=prior.Outputs.Count||outputs.Except(prior.Outputs).Any())throw new IOException("预览失效，需重新生成");
            op.Apply(plan);
            Console.WriteLine("应用完成  "+plan.Id);return;
        }
        Console.WriteLine($"{r.NameVersion}  {action}  {outputs.Count} 个文件");
        foreach(var f in plan.Files)Console.WriteLine(f.Relative);
        if(plan.Files.Count==0)return;
        var key=Guid.NewGuid().ToString("N");
        Save(Path.Combine(folder,key+".json"),JsonSerializer.Serialize(new Ticket(key,action,id,version,batch,r.Targets,r.Stamps,outputs),Json));
        foreach(var f in plan.Files){
            if(f.Before!=null){var b=Guard.Inside(Path.Combine(folder,key,"before"),f.Relative);Directory.CreateDirectory(Path.GetDirectoryName(b)!);File.WriteAllBytes(b,f.Before);}
            if(f.After!=null){var a=Guard.Inside(Path.Combine(folder,key,"after"),f.Relative);Directory.CreateDirectory(Path.GetDirectoryName(a)!);File.WriteAllBytes(a,f.After);}
        }
        Console.WriteLine("只读预览目录  "+Path.Combine(folder,key));
        Console.WriteLine("计划 ID  "+key);
    }
}
