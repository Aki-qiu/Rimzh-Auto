namespace Rimzh;

sealed class Extractor(string version,Result result,Preferences? prefs=null)
{
    public bool Failed;
    public HashSet<string> Ambiguous=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> fields=new(StringComparer.Ordinal){
        "label","labelPlural","labelShort","description","descriptionShort","reportString","jobString",
        "labelMale","labelFemale","labelMalePlural","labelFemalePlural","descriptionMale","descriptionFemale",
        "letterLabel","letterText","letterTitle","message","deathMessage","destroyedLabel","verb",
        "gerund","noun","pawnsPlural","pawnSingular","pawnsPluralDefinite","fixedName","title","titleShort",
        "baseDesc","baseLabel","tooltip","formatString","text","customLabel","descriptionHyperlinkText",
        "skillLabel","adjective","labelNoun","labelSocial","inspectString","discoverLetterLabel","discoverLetterText",
        "commandLabel","commandDesc","beginLetter","endMessage","extraTooltip","stuffAdjective","ingestCommandString",
        "ingestReportString","useLabel","successfullyRemovedHediffMessage","labelTendedWell","labelTendedWellInner",
        "labelTended","labelUntended","caseText","pastLabel","outcomeText","rulePackDescription"
    };
    readonly HashSet<string> learned=[];
    readonly HashSet<string> existing=[];
    readonly Dictionary<string,string> groupNames=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,HashSet<string>> aliases=[];
    readonly HashSet<string> prefixes=[];
    readonly Dictionary<string,string> namedPaths=[];
    public string LocalKey(string key,Dictionary<string,Entry> local){
        if(local.ContainsKey(key))return key;
        for(int i=key.LastIndexOf('.');i>0;i=key.LastIndexOf('.',i-1)){
            if(namedPaths.TryGetValue(key[..i],out var prefix)){
                string candidate=prefix+key[i..];
                if(local.ContainsKey(candidate))return candidate;
            }
        }
        return key;
    }
    static string[] Names(XElement item,string list){
        if(list=="parts"){
            var name=item.Element("customLabel")?.Value;
            return [name==null?item.Element("def")?.Value.Trim()??"":Slug(name)];
        }
        if(list=="lifeStages"&&item.Element("label") is XElement label)return [Slug(label.Value)];
        if(list!="comps")return [];
        string type=((string?)item.Attribute("Class")??"").Split('.').Last();
        string suffix=type.StartsWith("CompProperties_")?type["CompProperties_".Length..]:"";
        string explicitType=(item.Element("compClass")?.Value.Trim()??"").Split('.').Last();
        if(explicitType!="")return [explicitType];
        if(type.StartsWith("HediffCompProperties_"))return [type.Replace("HediffCompProperties_","HediffComp_")];
        return suffix==""?[]:["Comp"+suffix,"Comp_"+suffix,suffix.StartsWith("Comp")?suffix:""];
    }
    static string Norm(string s)=>s.ReplaceLineEndings("\n").Replace(@"\n","\n").Trim();
    static string? Comment(XElement x){
        if(x.PreviousNode is not XComment c)return null;
        var m=Regex.Match(c.Value,@"^\s*EN\s*:\s*(.*)$",RegexOptions.Singleline|RegexOptions.IgnoreCase);
        if(!m.Success)return null;
        if(XmlFile.Rules(x.Name.LocalName)){
            var rows=Regex.Matches(m.Groups[1].Value,@"(?m)^\s*<li>(.*?)</li>\s*$").Select(r=>r.Groups[1].Value.TrimEnd('\r')).ToArray();
            return rows.Length>0?string.Join("\n",rows):null;
        }
        return Norm(m.Groups[1].Value);
    }
    public IEnumerable<string> Roots(string folder,string? source=null)
    {
        var config=Path.Combine(folder,"LoadFolders.xml");
        var ver=Version.Parse(version);
        Version? Parse(string name)=>Version.TryParse(name.TrimStart('v'),out var v)&&v<=ver?v:null;
        if(!File.Exists(config)){
            yield return folder;
            var vdir=Dirs(folder).Where(d=>Parse(Path.GetFileName(d))!=null).MaxBy(d=>Parse(Path.GetFileName(d)));
            if(vdir!=null)yield return vdir;
            if(Directory.Exists(Path.Combine(folder,"Common")))yield return Path.Combine(folder,"Common");
            yield break;
        }
        var chosen=XElement.Load(config).Elements().Where(x=>Parse(x.Name.LocalName)!=null).MaxBy(x=>Parse(x.Name.LocalName));
        if(chosen==null){ Failed=true;result.Notes.Add("无匹配版本目录 "+Path.GetFileName(folder));yield break; }
        if(chosen.Name.LocalName!="v"+version)result.Notes.Add($"{Path.GetFileName(folder)} 沿用 {chosen.Name.LocalName}");
        int skipped=0;
        foreach(var li in chosen.Elements("li")){
            string? condition=(string?)li.Attribute("IfModActive");
            if(condition!=null||li.Attribute("IfModNotActive")!=null){
                if(source==null||!Eq(condition,source)){skipped++;continue;}
            }
            string path=Path.GetFullPath(Path.Combine(folder,li.Value.Trim().Trim('/','\\')));
            if(!Eq(path,folder)&&!path.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("加载路径越界");
            if(Directory.Exists(path))yield return path;
            else result.Notes.Add("目录不存在 "+li.Value);
        }
        if(skipped>0&&source==null)result.Notes.Add($"{Path.GetFileName(folder)} 跳过 {skipped} 个条件目录");
    }
    static IEnumerable<string> Files(string path,string pattern)=>!Directory.Exists(path)?[]:
        Directory.EnumerateFiles(path,pattern,new EnumerationOptions{
            RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false
        }).Order(StringComparer.OrdinalIgnoreCase);
    XElement? Xml(string file){
        try{return XElement.Load(file);}
        catch(System.Xml.XmlException ex){
            Failed=true;result.Notes.Add($"XML 异常 {Path.GetFileName(file)} L{ex.LineNumber}");return null;
        }
    }
    void Add(Dictionary<string,Entry> dest,string key,Entry item,string lang){
        if(dest.TryGetValue(key,out var prev)){
            Ambiguous.Add(key);
            result.Rows.Add(new("重复键",lang,key,prev.Text,item.Text,"",prev.File,item.File));
        }
        dest[key]=item;
    }
    public Dictionary<string,Entry> ReadLanguage(string folder,string lang,string? condition=null)
    {
        Dictionary<string,Entry> entries=new();
        foreach(string root in Roots(folder,condition).Distinct(StringComparer.OrdinalIgnoreCase))
        foreach(string dir in Dirs(Path.Combine(root,"Languages")).Where(d=>prefs?.Matches(d,lang)??Eq(Preferences.BaseName(Path.GetFileName(d)),lang))){
            foreach(string area in new[]{"Keyed","DefInjected"})
            foreach(string file in Files(Path.Combine(dir,area),"*.xml")){
                var doc=Xml(file);if(doc==null)continue;
                string group=area=="Keyed"?"Keyed/":"DefInjected/"+Path.GetRelativePath(Path.Combine(dir,area),file).Split(Path.DirectorySeparatorChar)[0]+"/";
                foreach(var node in doc.Elements()){
                    if(node.Attribute("IfModActive") is XAttribute active&&!Eq(active.Value,condition))continue;
                    if(node.Attribute("IfModNotActive")!=null||node.Attribute("MayRequire")!=null)Ambiguous.Add(group+node.Name.LocalName);
                    if(area=="DefInjected")group=groupNames.TryGetValue(group,out var named)?named:groupNames[group]=group;
                    string key=group+node.Name.LocalName;
                    bool rules=XmlFile.Rules(key);
                    if(rules&&node.Elements().Any(x=>x.Name!="li"||x.HasElements||x.HasAttributes))Ambiguous.Add(key);
                    var entry=new Entry(rules?XmlFile.RuleText(node):Norm(node.Value),Comment(node),Path.GetRelativePath(folder,file));
                    Add(entries,key,entry,lang=="English"?"原文":Code(lang));
                    if(area=="DefInjected"&&lang!="English"){
                        existing.Add(key);
                        learned.Add(group+key.Split('.').Last());
                        for(int n=key.LastIndexOf('.');n>0;n=key.LastIndexOf('.',n-1))prefixes.Add(key[..n]);
                        if(entry.Comment is {Length:>0} && key.EndsWith(".label")){
                            int sep=key.LastIndexOf('.',key.Length-7);
                            if(sep<0)continue;
                            string alias=key[..(sep+1)]+Slug(entry.Comment);
                            if(!aliases.TryGetValue(alias,out var names))aliases[alias]=names=[];
                            names.Add(key[..^6]);
                        }
                    }
                }
            }
            foreach(var file in Files(Path.Combine(dir,"Strings"),"*.txt")){
                var rel=Path.GetRelativePath(dir,file).Replace('\\','/');
                Add(entries,rel,new(Norm(File.ReadAllText(file)),null,Path.GetRelativePath(folder,file)),lang=="English"?"原文":Code(lang));
            }
        }
        return entries;
    }
    static string Slug(string label)=>Regex.Replace(label.ToLowerInvariant(),@"[^\p{L}\d]+","_").Trim('_');
    public Dictionary<string,Entry> English(string folder)
    {
        var entries=new Dictionary<string,Entry>();
        int patches=0, inherited=0;
        foreach(var root in Roots(folder).Distinct(StringComparer.OrdinalIgnoreCase)){
            patches+=Files(Path.Combine(root,"Patches"),"*.xml").Count();
            foreach(string file in Files(Path.Combine(root,"Defs"),"*.xml")){
                var doc=Xml(file);if(doc==null)continue;
                foreach(var def in doc.Elements()){
                    if(Eq((string?)def.Attribute("Abstract"),"true")||def.Attribute("MayRequire")!=null)continue;
                    if(def.Attribute("ParentName")!=null)inherited++;
                    var name=def.Element("defName")?.Value.Trim();
                    if(string.IsNullOrEmpty(name))continue;
                    string group="DefInjected/"+def.Name.LocalName+"/";
                    group=groupNames.GetValueOrDefault(group)??group;
                    void Walk(XElement node,string key,string named){
                        int i=0;
                        Dictionary<string,int> occurrence=[];
                        foreach(var child in node.Elements()){
                            string field=child.Name.LocalName;
                            string path=key+"."+field;
                            string alt=named+"."+field;
                            if(field=="li"){
                                path=key+"."+i++;
                                var choices=Names(child,node.Name.LocalName).Where(x=>x.Length>0)
                                    .Select(x=>named+"."+x).Where(prefixes.Contains).Distinct().ToArray();
                                alt=choices.Length==1?choices[0]:named+"."+(i-1);
                                if(choices.Length==1&&node.Elements("li").Count(s=>Names(s,node.Name.LocalName)
                                    .Any(x=>named+"."+x==alt))>1)alt=named+"."+(i-1);
                                if(node.Name.LocalName is "stages" or "tools"&&child.Element("label") is XElement label){
                                    string candidate=named+"."+Slug(label.Value);
                                    int index=occurrence.GetValueOrDefault(candidate);
                                    occurrence[candidate]=index+1;
                                    if(aliases.TryGetValue(candidate,out var names)){
                                        var ranked=names.Order(StringComparer.Ordinal).ToArray();
                                        if(index<ranked.Length)path=ranked[index];
                                    }
                                    else if(index==0&&existing.Contains(candidate+".label"))path=candidate;
                                    alt=path;
                                }
                                if(alt!=path)namedPaths[path]=alt;
                            }
                            if(child.Attribute("MayRequire")!=null)continue;
                            if(child.HasElements&&XmlFile.Rules(path)&&child.Elements().All(x=>x.Name=="li"&&!x.HasElements&&!x.HasAttributes&&x.Value.Contains("->"))){
                                Add(entries,path,new(XmlFile.RuleText(child),null,Path.GetRelativePath(folder,file)),"原文");
                                continue;
                            }
                            if(child.HasElements){Walk(child,path,alt);continue;}
                            if(!fields.Contains(field)&&!existing.Contains(path)&&!learned.Contains(group+field))continue;
                            string value=Norm(child.Value);
                            if(value.Length==0||field=="defName"||field=="li"&&!existing.Contains(path))continue;
                            Add(entries,path,new(value,null,Path.GetRelativePath(folder,file)),"原文");
                        }
                    }
                    Walk(def,group+name,group+name);
                }
            }
        }
        if(patches>0)result.Notes.Add($"{patches} 个补丁文件未执行");
        if(inherited>0)result.Notes.Add("仅提取显式 Def 字段");
        // Explicit English injections override the source values in Defs.
        foreach(var (key,value) in ReadLanguage(folder,"English"))entries[key]=value;
        return entries;
    }
}
