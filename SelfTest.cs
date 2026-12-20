using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Rimzh;
static class SelfTest
{
    static void Check(bool ok,string message){
        if(!ok)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    public static void Run(){
        string root=Path.GetFullPath(Path.Combine("tmp",Guid.NewGuid().ToString("N")));
        var cfg=new Settings(root,"1.7",[],[]);
        string src=Path.Combine(cfg.Workshop,"123456789"),zh=Path.Combine(cfg.Mods,"Test"),data=Path.Combine(root,"data");
        string en=Path.Combine(src,@"Languages\English\Keyed\Source.xml");
        Save(Path.Combine(src,@"About\About.xml"),"<ModMetaData><packageId>A.Source</packageId></ModMetaData>");
        Save(Path.Combine(zh,@"About\PublishedFileId.txt"),"222222222");
        Save(Path.Combine(zh,@"About\About.xml"),"<ModMetaData><modDependencies><li><packageId>a.source</packageId><steamWorkshopUrl>steam://url/CommunityFilePage/123456789</steamWorkshopUrl></li></modDependencies></ModMetaData>");
        Save(Path.Combine(src,"LoadFolders.xml"),"""<loadFolders><v1.7><li>/</li><li>1.7</li><li IfModActive="other">skip</li></v1.7></loadFolders>""");
        Save(Path.Combine(src,@"1.7\Defs\defs.xml"),"<Defs><ThingDef><defName>Tool</defName><label>hammer</label></ThingDef></Defs>");
        Save(Path.Combine(src,@"skip\Defs\defs.xml"),"<Defs><ThingDef><defName>Ignored</defName><label>ignore</label></ThingDef></Defs>");
        string local=Path.Combine(zh,@"Languages\ChineseSimplified (简体中文)\Keyed\Main.xml");
        string contents="<LanguageData><!-- EN: before --><A>中文</A><B>已有</B><C>TODO</C><!-- EN: renamed --><Removed>旧译文</Removed></LanguageData>";
        Save(local,contents);
        Save(en,"<LanguageData><A>after {0} --</A><B>no note</B><C>todo</C><D>renamed</D></LanguageData>");
        var scan=new Scan(cfg,data);
        string thoughts=Path.Combine(src,@"1.7\Defs\thoughts.xml");
        Save(thoughts,"<Defs><ThoughtDef><defName>T</defName><stages><li><label>EVA</label><description>one</description></li><li><label>EVA</label><description>two</description></li></stages></ThoughtDef></Defs>");
        Save(Path.Combine(zh,@"Languages\ChineseSimplified (简体中文)\DefInjected\ThoughtDef\T.xml"),"<LanguageData><!-- EN: EVA --><T.stages.EVA-0.label>甲</T.stages.EVA-0.label><!-- EN: EVA --><T.stages.EVA-1.label>乙</T.stages.EVA-1.label></LanguageData>");
        var probe=new Extractor("1.7",new Result(new Mod("probe","fixture",zh,[])));
        probe.ReadLanguage(zh,"ChineseSimplified");
        var stages=probe.English(src);
        Check(stages["DefInjected/ThoughtDef/T.stages.EVA-0.description"].Text=="one"&&stages["DefInjected/ThoughtDef/T.stages.EVA-1.description"].Text=="two","duplicate stage labels retain distinct descriptions");
        string aliasFile=Path.Combine(zh,@"Languages\ChineseSimplified (简体中文)\DefInjected\ThingDef\Names.xml");
        Save(aliasFile,"<LanguageData><A.comps.CompSchedule.offMessage>停用</A.comps.CompSchedule.offMessage><A.parts.Neck.parts.left_eye.customLabel>左眼</A.parts.Neck.parts.left_eye.customLabel><A.lifeStages.baby.labelPlural>幼崽</A.lifeStages.baby.labelPlural></LanguageData>");
        Save(thoughts,"<Defs><ThingDef><defName>A</defName><comps><li Class='X.CompProperties_Schedule'><offMessage>new message</offMessage></li></comps><parts><li><def>Neck</def><parts><li><customLabel>left eye</customLabel></li></parts></li></parts><lifeStages><li><label>baby</label><labelPlural>babies</labelPlural></li></lifeStages></ThingDef></Defs>");
        var named=new Extractor("1.7",new Result(new Mod("probe","fixture",zh,[])));
        var language=named.ReadLanguage(zh,"ChineseSimplified");
        var namedSource=named.English(src);
        Check(namedSource.Keys.Where(k=>k.StartsWith("DefInjected/ThingDef/A.")).Select(k=>named.LocalKey(k,language)).Intersect(language.Keys).Count()==3,"named body parts, life stages and components");
        const string numeric="DefInjected/ThingDef/A.comps.0.offMessage";
        Check(named.LocalKey(numeric,new())==numeric&&namedSource[numeric].Text=="new message","aliases do not hide missing languages or changed source");
        Save(aliasFile,"<LanguageData/>");
        Save(thoughts,"<Defs/>");
        Result Run()=>scan.Run(false).GetAwaiter().GetResult().Single();
        var r=Run();
        Check(r.Total==5&&r.Rows.Any(x=>x.Key=="DefInjected/ThingDef/Tool.label"),"version, conditions and DefInjected");
        Check(r.Rows.Any(x=>x.Kind=="原文变更"&&x.Old=="before"&&x.Chinese=="中文"),"EN comment and existing translation");
        Check(r.Rows.Any(x=>x.Kind=="TODO")&&r.Rows.Any(x=>x.Kind=="疑似改键")&&r.Removed==1&&r.Quality==1,"TODO, probable rename, removal and placeholder");
        Check(r.Rows.Count(x=>x.Kind=="缺译"&&x.Lang=="繁中")==5,"independent language coverage");
        foreach(var f in Directory.GetFiles(r.Output,"*.xml",SearchOption.AllDirectories))XElement.Load(f);
        string first=scan.Message;
        Check(Run().Changed==1&&scan.Message==first,"rescan retains unreviewed changes without duplicate commit");
        var op=new Operations(r,data);
        var pack=new Repository(r.Mod,data);
        var batch=op.Build(r.Rows.Where(x=>x.Eligible));
        Check(batch.Files.Count>=3,"multi-file plan");
        bool injected=false;
        try{op.Apply(batch,n=>{if(n==2)throw new IOException("injected");});}catch(IOException e) when(e.Message=="injected"){injected=true;}
        Check(injected&&batch.Status=="已回滚"&&File.ReadAllText(local)==contents,"injected failure restores files");
        r=Run();op=new Operations(r,data);
        batch=op.Build(r.Rows.Where(x=>x.Eligible));
        op.Apply(batch);
        Check(!Path.Exists(Path.Combine(zh,".git"))&&pack.Diff(batch.Before,batch.After).Contains("after {0}"),"external Git B/E diff");
        var pending=Run();
        Check(pending.Changed==1&&pending.Rows.Any(x=>x.Kind=="TODO"&&x.Name=="D"),"auto comments cannot acknowledge a change");
        Check(new Operations(pending,data).Build(pending.Rows.Where(x=>x.Eligible)).Files.Count==0,"repeat extraction is idempotent");
        var undoOp=new Operations(pending,data);undoOp.Apply(undoOp.Undo(batch));
        Check(File.ReadAllText(local)==contents&&pack.Capture()==GitTree(pack),"byte exact undo");
        r=Run();scan.Confirm(r.Rows);
        static string GitTree(Repository git){var tree=git.Capture();Check(git.Changed(git.Head(),tree).Length==0,"undo leaves clean baseline");return tree;}
        Check(Run().Changed==0&&Run().Removed==0,"review is persistent");
        Save(en,"<LanguageData><A>third</A><B>changed</B><C>todo</C><D>renamed</D></LanguageData>");
        r=Run();
        Check(r.Rows.Any(x=>x.Kind=="原文变更"&&x.Old=="after {0} --"&&x.Current=="third"),"confirmed baseline survives stale EN note");
        Check(r.Rows.Any(x=>x.Kind=="原文变更"&&x.Old=="no note"&&x.Current=="changed"),"change without EN annotation");
        Check(pack.Diff(pack.Head(),pack.Capture())=="","baseline after source-only updates");
        Check(File.ReadAllText(local)==contents,"local translations byte intact");
        var row=r.Full.Single(x=>x.Lang=="简中"&&x.Name=="B");
        var editor=new Operations(r,data);
        var draft=editor.Build([row],"新 & <改>");
        Save(local,contents.Replace("已有","外部"));
        bool conflict=false;
        try{editor.Apply(draft);}catch(IOException){conflict=true;}
        Check(conflict&&File.ReadAllText(local).Contains("外部"),"same key conflict");
        Save(local,contents.Replace("中文","另一条"));
        var fresh=Run();var merged=new Operations(fresh,data);
        merged.Apply(merged.Build([row],"新 & <改>"));
        Check(File.ReadAllText(local).Contains("另一条")&&XElement.Load(local).Element("B")!.Value=="新 & <改>","merge different key and XML escape");
        pack.Connect();
        var stagedPath=Path.Combine(zh,"staged.txt");
        Save(stagedPath,"staged");
        pack.RunIndex("index","add","staged.txt");
        Save(stagedPath,"changed after staging");
        string savedIndex=pack.RunIndex("index","show",":staged.txt");
        var live=pack.Capture();
        bool refused=false;
        try{pack.Commit(live,["staged.txt"],"冲突");}catch(IOException ex) when(ex.Message.Contains("暂存")){refused=true;}
        Check(refused&&savedIndex=="staged"&&pack.RunIndex("index","show",":staged.txt")==savedIndex,"protect a partially staged file");
        var other=pack.Changed(pack.Head(),live).Where(p=>p!="staged.txt").ToArray();
        string head=pack.Commit(live,other,"测试");
        Check(pack.RunIndex("index","diff","--cached","--name-only")=="staged.txt"&&pack.RunIndex("index","show",":staged.txt")==savedIndex&&Read(stagedPath)=="changed after staging","native index stays staged on unrelated workbench commit");
        pack.RunIndex("index","read-tree","HEAD");
        head=pack.Commit(live,["staged.txt"],"完成");
        Check(pack.RunIndex("index","diff","--cached","--name-only")==""&&!File.Exists(Path.Combine(zh,".git"))&&pack.RunIndex("index","tag","-l","rimzh/*").Length>0,"native index, external pointers and snapshot tags");
        Check(pack.Head()==head&&pack.Changed(head,pack.Capture()).Length==0,"H commit");
        var codeFile=Path.Combine(root,"settings-test.json");
        string configFixture="{\r\n // keep comments\r\n \"unrelated\": true,\r\n}";
        Save(codeFile,configFixture);
        CodeIntegration.Configure(true,codeFile,"git.exe");
        CodeIntegration.Configure(true,codeFile,"git.exe");
        CodeIntegration.Configure(false,codeFile,"git.exe");
        Check(Read(codeFile)==configFixture,"VS Code jsonc connect twice, disconnect preserves other settings");
        var xmlRow=new Change("缺译","简中","Keyed/Sample","","New","","a.xml","");
        string literal="key-><color=red>甲 & 乙</color> ]]> </Sample>";
        var wrote=new XmlFile(new XmlFile(null).Patch([xmlRow],literal));
        Check(wrote.Text.Contains("<![CDATA[key->")&&wrote.Find("Sample")?.Value==literal,"CDATA splits terminator and preserves literal closing tag");
        var reedit=xmlRow with{TranslationFile="b.xml",Chinese=literal};
        Check(new XmlFile(wrote.Patch([reedit],"A&B")).Find("Sample")?.Value=="A&B","second CDATA edit");
        var escaped=new XmlFile(Encoding.UTF8.GetBytes("<LanguageData><!-- EN: before --><Sample>甲-&gt;乙 &amp; 丙</Sample><Other>x&gt;y</Other></LanguageData>"));
        var refreshed=Encoding.UTF8.GetString(escaped.Patch([reedit with{Kind="原文变更",Chinese="甲->乙 & 丙"}]));
        Check(refreshed.Contains("<![CDATA[甲->乙 & 丙]]>")&&refreshed.Contains("<Other>x&gt;y</Other>"),"readable XML on automatic refresh, unrelated keys intact");
        var ruleRow=xmlRow with{Key="DefInjected/QuestScriptDef/Q.questContentRules.rulesStrings",Current="label->Offer accepted\ntext(count>=2)->A & B\\n[c]\ntext->"};
        var ruleDoc=new XmlFile(new XmlFile(null).Patch([ruleRow]));
        Check(ruleDoc.Text.Contains("<li>label->TODO Offer accepted</li>")&&ruleDoc.Text.Contains("<![CDATA[text(count>=2)->")&&ruleDoc.Root.Descendants("li").Count()==3,"mixed plain and protected rules");
        var ruleEdit=ruleRow with{TranslationFile="q.xml",Chinese=XmlFile.RuleText(ruleDoc.Root.Elements().Single())};
        string translated="label->已获接受\ntext(count>=2)->甲 & 乙\\n[c]\ntext->";
        var report=XmlFile.Translation(ruleRow,translated);
        Check(XmlFile.RuleText(new XmlFile(ruleDoc.Patch([ruleEdit],translated)).Root.Elements().Single())==translated&&report.Contains("<li>label->已获接受</li>")&&XmlFile.RuleText(XElement.Parse(report))==translated,"rule editor and reports preserve syntax");
        foreach(var sample in new[]{"introLetterLabel->赔偿方案已获接受","text(count>=2)->[PAWN_nameDef]","x=>y","x>y","x]]->y","x \"乙\""}){
            Check(Encoding.UTF8.GetString(wrote.Patch([reedit],sample)).Contains("<Sample>"+sample+"</Sample>"),sample);
        }
        foreach(var sample in new[]{"x<y","x<=y","x & y","x<b>y</b>","x]]>y","x&gt;y"}){
            var protectedDoc=new XmlFile(new XmlFile(null).Patch([xmlRow],sample));
            Check(protectedDoc.Text.Contains("<![CDATA[")&&protectedDoc.Find("Sample")?.Value==sample,sample);
        }
        var original=Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("<LanguageData>\r\n  <!-- manual -->\r\n  <!-- EN: old -->\r\n  <A Attr='Hi'><![CDATA[译文]]></A>\r\n</LanguageData>")).ToArray();
        var edited=new XmlFile(original).Patch([row with {Key="Keyed/A",Chinese="译文",Current="new"}]);
        Check(Encoding.UTF8.GetString(edited)==Encoding.UTF8.GetString(original).Replace("EN: old","EN: new").Replace("<![CDATA[译文]]>","译文"),"BOM CRLF and manual comments preserved");
        var prefs=new Preferences{Versions=["1.7"],Enabled=["ChineseSimplified","MyLang"],Custom=new(){["MyLang"]="自定义"}};
        prefs.Store(data);
        var alt=new Scan(cfg,data);
        Check(alt.Run(false).Result.Single().Rows.Any(x=>x.Lang=="MyLang"&&x.Target.Contains("MyLang")),"custom language");
        Save(cfg.Acf,"\"WorkshopItemsInstalled\" { \"123456789\" { \"timeupdated\" \"1\" } } \"WorkshopItemDetails\" { \"123456789\" { \"latest_timeupdated\" \"2\" } }");
        Check(Run().Status=="等待下载","pending Steam version prevents stale extraction");
        var copy=Path.Combine(cfg.Mods,"Test - 副本");
        Save(Path.Combine(copy,@"About\PublishedFileId.txt"),"222222222");
        Save(Path.Combine(copy,@"About\About.xml"),"<malformed>");
        var scoped=cfg with{ExcludedFolders=["TEST - 副本","No ID"],Managed=["222222222"]};
        Check(new Workshop(scoped).Discover().Single().Folder==zh,"ignore malformed same-ID folder before reading metadata");
        Save(Path.Combine(copy,@"About\About.xml"),"<ModMetaData/>");
        Check(new Workshop(scoped with{ExcludedFolders=["test"]}).Discover().Single().Folder==copy,"exact folder, not ID or prefix");
        Check(new Workshop(scoped with{Exclude=["222222222"]}).Discover().Count==0,"legacy ID exclusions retained");
        Check(new Workshop(scoped with{Managed=[]}).Discover().Count==0,"empty managed selection retained");
        bool duplicate=false;
        try{new Workshop(cfg).Discover();}catch(IOException e){duplicate=e.Message.Contains("排除文件夹");}
        Check(duplicate,"restoring duplicate requires an explicit folder choice");
        PublishTest(Path.Combine(root,"workshop-test"));
        NewPackTest(Path.Combine(root,"create")).GetAwaiter().GetResult();
        Console.WriteLine(root);
    }
    sealed class MockSteam(RemoteItem current):IWorkshopApi
    {
        public readonly List<string> Steps=[];
        public bool Agreement,FailDependency;
        public RemoteItem Inspect(UploadRequest request)=>current;
        public (ulong Id,bool Agreement) Create(){Steps.Add("create");return (345678901,Agreement);}
        public bool Submit(ulong id,string language,Listing? page,string content,string image,int visibility,string note){
            Steps.Add($"{language}/{visibility}/{(content!=""?"files":"-")}");return false;
        }
        public void Dependency(ulong id,ulong child,bool add){
            if(FailDependency)throw new IOException("simulated failure");
            Steps.Add((add?"+":"-")+child);
        }
    }
    static void PublishTest(string root){
        var cfg=new Settings(root,"1.7",[],[]);
        var dir=Path.Combine(cfg.Mods,"Demo");
        var data=Path.Combine(root,"data");
        var mod=new Mod("local-"+Guid.NewGuid().ToString("N"),"Demo",dir,[]){LocalPackage="demo.zh"};
        var r=new Result(mod);
        Save(Path.Combine(cfg.Workshop,@"456789012\About\About.xml"),"<ModMetaData><packageId>B.Mod</packageId></ModMetaData>");
        Save(Path.Combine(dir,@"About\About.xml"),"""
            <ModMetaData><packageId>demo.zh</packageId><name>Demo</name><description>Demo page</description>
            <modDependencies>
            <li><packageId>A.Mod</packageId><steamWorkshopUrl>steam://url/CommunityFilePage/123456789</steamWorkshopUrl></li>
            <li><packageId>A.Mod</packageId><steamWorkshopUrl>https://steamcommunity.com/workshop/filedetails/?id=123456789&amp;l=en</steamWorkshopUrl></li>
            <li><packageId>b.mod</packageId></li><li><packageId>Ludeon.RimWorld.Ideology</packageId></li>
            </modDependencies><loadAfter><li>optional.mod</li></loadAfter></ModMetaData>
            """);
        Save(Path.Combine(dir,@"1.7\Languages\French\Keyed\Test.xml"),"<LanguageData><Key>Salut</Key></LanguageData>");
        Save(Path.Combine(dir,@"ModCompat\Sample\French\DefInjected\ThingDef\Test.xml"),"<LanguageData/>");
        Save(Path.Combine(dir,@"About\Steamworkshop.md"),"private");
        Save(Path.Combine(dir,@"1.7\.git"),@"gitdir: C:\private");
        Save(Path.Combine(dir,@"1.7\.vscode\settings.json"),"private");
        Save(Path.Combine(dir,@"private.txt"),"private");
        var preview=Path.Combine(root,"preview.png");
        File.WriteAllBytes(preview,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l5sAAAAASUVORK5CYII="));
        var p=new Publication(r,cfg,data);
        Check(p.Dependencies.Items.Keys.SequenceEqual(new ulong[]{123456789,456789012})&&p.Dependencies.Unknown.Length==0,"About URL deduplication, package fallback, DLC and optional exclusions");
        var unknown=Requirements.From(XElement.Parse("<root><modDependencies><li><packageId>unmatched</packageId><steamWorkshopUrl>https://other.com/?id=123</steamWorkshopUrl></li></modDependencies></root>"),0,cfg);
        Check(unknown.Items.Count==0&&unknown.Unknown.Length==1,"reject non-Steam URL");
        using var stage=new UploadStage();
        stage.Build(p,true,preview);
        Check(stage.Included.Count==3&&stage.Skipped.Count==4&&Directory.GetFiles(stage.Content,"*",SearchOption.AllDirectories).Length==3,"isolated payload includes ModCompat, excludes git, editor, notes, stray files");
        var draft=new WorkshopDraft{Visibility=0,Pages=new(){
            ["schinese"]=new(true,"","简体"),["tchinese"]=new(false,"","繁體"),["english"]=new(true,p.Name,p.Description)
        }};
        draft.Store(p.DraftFile);
        var request=p.Prepare(WorkshopDraft.Load(p.DraftFile),stage,false,false);
        Check(request.Pages.Count==2&&p.Expand("{packName}/{language}/{aboutDescription}","japanese")=="Demo/japanese/Demo page","draft language isolation and template tokens");
        var blank=new RemoteItem(1,"new",2,[]);
        var api=new MockSteam(blank);
        PublishFlow.Execute(api,request,blank,_=>{});
        Check(api.Steps.SequenceEqual(new[]{"create","english/2/files","schinese/-1/-","+123456789","+456789012","/0/-"})&&Read(p.IdFile)==Read(p.Receipt),"private first, upload once, add dependencies, publish last");
        bool Blocked(Action action){try{action();return false;}catch(IOException){return true;}}
        Check(Blocked(()=>PublishFlow.Execute(api,request,blank,_=>{}))&&api.Steps.Count==6,"duplicate create blocked");
        p=new Publication(r,cfg,data);
        using var meta=new UploadStage();
        meta.Build(p,false,"");
        var remote=new RemoteItem(1,"online",2,[456789012,999999999]);
        var existing=p.Prepare(new(),meta,false,false);
        api=new MockSteam(remote);
        PublishFlow.Execute(api,existing,remote,_=>{});
        Check(api.Steps.SequenceEqual(new[]{"+123456789"}),"default preserves visibility, pages, extra dependencies and files in metadata mode");
        api=new MockSteam(remote);
        PublishFlow.Execute(api,existing with{Replace=true},remote,_=>{});
        Check(api.Steps.SequenceEqual(new[]{"+123456789","-999999999"}),"explicit exact sync only");
        api=new MockSteam(remote){FailDependency=true};
        Check(Blocked(()=>PublishFlow.Execute(api,existing with{Visibility=0},remote,_=>{}))&&api.Steps.Count==0,"no public visibility after partial failure");
        Check(Blocked(()=>PublishFlow.Execute(api,existing,remote with{Account=42},_=>{})),"account change blocked");
        Save(Path.Combine(stage.Content,"extra.xml"),"<extra/>");
        Check(Blocked(()=>p.Prepare(draft,stage,false,false).ValidateFiles()),"changed staging manifest rejected");
        var another=Path.Combine(cfg.Mods,"Second");
        Save(Path.Combine(another,@"About\About.xml"),Read(Path.Combine(dir,@"About\About.xml")));
        var second=new Publication(new Result(mod with{Id="local-"+Guid.NewGuid().ToString("N"),Folder=another}),cfg,data);
        api=new MockSteam(blank){Agreement=true};
        Check(Blocked(()=>PublishFlow.Execute(api,request with{Folder=another,Receipt=second.Receipt,Content=meta.Content,Image="",Digest=meta.Digest},blank,_=>{}))
            &&Read(second.IdFile)=="345678901"&&api.Steps.Count==1,"agreement stop retains real ID before retry");
    }
    static async Task NewPackTest(string root){
        var cfg=new Settings(root,"1.7",[],[]){Managed=[]};
        string config=Path.Combine(root,"settings.json"),data=Path.Combine(root,"data","v2");
        Save(config,JsonSerializer.Serialize(cfg,Json));
        var prefs=new Preferences{Versions=["1.7","1.6"],Enabled=["French","MyLang"],Custom=new(){["MyLang"]="Custom"}};
        prefs.Store(data);
        var mod=Path.Combine(cfg.Workshop,"123456789");
        Save(Path.Combine(mod,@"About\About.xml"),"<ModMetaData><name>Sand &amp; Sea</name><packageId>example.sand</packageId></ModMetaData>");
        foreach(string v in prefs.Versions)
            Save(Path.Combine(mod,v,@"Languages\English\Keyed\Keys.xml"),$"<LanguageData><Message>hello {v}</Message></LanguageData>");
        var other=Path.Combine(cfg.Mods,"Local test");
        Save(Path.Combine(other,@"About\About.xml"),"<ModMetaData><name>Sun</name><packageId>example.sun</packageId></ModMetaData>");
        Save(Path.Combine(other,@"Defs\Defs.xml"),"<Defs><ThingDef><defName>Glow</defName><label>light</label></ThingDef></Defs>");
        var source=Original.Catalog(cfg).Single(x=>!x.Local);
        var date=new DateTime(2026,3,1);
        var lib=new PackTemplates();
        lib.Names["short"]="{name} — {languages}";
        lib.Descriptions["notice"]="<b>{packName}</b>\n{url}\n{packageId} · {author} · {date} · {versions}\n{unrelated}";
        lib.Store(data);
        string Fill(string s,string n="")=>PackTemplates.Expand(s,source,prefs,"Jane","jane.sand",n,date);
        var title=Fill(lib.Names["short"]);var desc=Fill(lib.Descriptions["notice"],title)+"\nExtra & ]]>";
        Check(title=="Sand & Sea — French, MyLang"&&desc.Contains("example.sand · Jane · 2026.3.1 · 1.7, 1.6")
            &&desc.Contains("{unrelated}")&&!PackTemplates.Load(data).Descriptions["notice"].Contains("Extra"),"expand and edit independent language-neutral templates");
        var input=new PackInput(source,title,"Jane","jane.sand","Sand localisation",desc,date);
        string stamp=Guard.Stamp(mod);
        using var plan=new PackPlan(cfg,data,config,input);
        await plan.Prepare();
        Check(!Directory.Exists(plan.Destination)&&plan.Files.Count==6&&plan.Files.Keys.Any(x=>x.StartsWith(@"1.7\Languages\French\")),"preview isolates versioned files outside Mods");
        plan.Create();
        var about=XElement.Load(Path.Combine(plan.Destination,@"About\About.xml"));
        Check(about.Element("description")!.Value==desc&&about.Element("modDependencies")!.Elements("li").Single().Element("packageId")!.Value==source.Package
            &&!File.Exists(Path.Combine(plan.Destination,@"About\PublishedFileId.txt"))&&Guard.Stamp(mod)==stamp,"description roundtrip, real dependency, no invented Workshop ID");
        cfg=JsonSerializer.Deserialize<Settings>(Read(config))!;
        var scan=new Scan(cfg,data);
        var result=(await scan.Run(false)).First();
        Check(result.Id==plan.Id&&result.Rows.Count(x=>x.Kind=="TODO")==2,"new unpublished project visible after restart");
        var repo=new Repository(result.Mod,data);
        repo.Connect();
        Check(new Operations(result,data).History().Count==2&&repo.Changed(repo.Head(),repo.Capture()).Length==4,"pre-extraction history and version batches");
        var entry=result.Rows.First(x=>x.Kind=="TODO");
        var op=new Operations(result,data);
        op.Apply(op.Build([entry],"Bienvenue"));
        Save(Path.Combine(plan.Destination,@"About\PublishedFileId.txt"),"111111111");
        Check((await scan.Run(false)).First().Id==plan.Id&&repo.Head().Length>0,"published pack keeps internal identity");
        var local=Original.Catalog(cfg).Single(x=>x.Local);
        using var next=new PackPlan(cfg,data,config,new(local,"Soleil","Jane","jane.sun","Soleil","",date));
        await next.Prepare();
        Check(next.Files.Count==3&&next.Files.ContainsKey(@"Languages\French\DefInjected\ThingDef\Defs.xml"),"local unversioned source uses shared XML");
        Save(Path.Combine(next.Destination,"keep.txt"),"existing");
        bool blocked=false;
        try{next.Create();}catch(IOException){blocked=true;}
        Check(blocked&&Read(Path.Combine(next.Destination,"keep.txt"))=="existing","late folder collision preserves existing files");
    }
    public static void Rehearse(bool online){
        string dir=Path.GetFullPath(Path.Combine("tmp","rehearsal-"+Guid.NewGuid().ToString("N")));
        string data=Path.Combine(dir,"data");
        var cfg=Config with{TestMods=Path.Combine(dir,"Mods")};
        Console.WriteLine(dir);
        foreach(var pack in new Workshop(Config).Discover()){
            foreach(var file in Guard.Files(pack.Folder,true)){
                var path=Path.Combine(cfg.Mods,pack.Name,Path.GetRelativePath(pack.Folder,file));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.Copy(file,path);
            }
        }
        var prefs=new Preferences{Versions=["1.7","1.6"]};
        var scan=new Scan(cfg,data,prefs);
        var all=scan.Run(online).GetAwaiter().GetResult();
        Console.WriteLine(scan.Message);
        Check(prefs.List(cfg).Count>=29,"installed locales and archives");
        Console.WriteLine("Projects / versions "+all.Count);
        Result Get(string name)=>all.Single(x=>x.Name==name&&x.Version=="1.7");
        Result Reload(Result r){
            scan.Run(false,null,r.Id).GetAwaiter().GetResult();return Get(r.Name);
        }
        int ready=0;
        foreach(var r in all){
            var planned=new Operations(r,data).Build(r.Rows.Where(x=>x.Eligible));
            ready+=planned.Files.Count;
        }
        Console.WriteLine("Validated XML plans "+ready);
        foreach(var name in new[]{"NiceInventoryTab","Rimfeast","RimCourt"}){
            var r=Get(name);
            string before=Guard.Stamp(r.Folder);
            var op=new Operations(r,data);
            var choices=r.Rows.Where(x=>x.Eligible&&(name=="NiceInventoryTab"||x.Kind=="原文变更")).ToArray();
            if(name=="NiceInventoryTab")Check(choices.Length==50,"25 new keys per language");
            var batch=op.Build(choices);Check(batch.Files.Count>0,name+" planned");
            op.Apply(batch);
            var changed=Reload(r);
            Check(changed.Changed==r.Changed&&changed.Ready<r.Ready,name+" preserves review state after refresh");
            if(name=="Rimfeast")Check(changed.Rows.Any(x=>x.Name=="RimFeast_LabelBetrothed"&&x.Current=="Betrothed"&&x.Old=="Wed into the house"&&x.Chinese=="嫁入家族"),"real same-key change");
            if(name=="NiceInventoryTab")Check(changed.Rows.Count(x=>x.Kind=="TODO"&&x.Area=="Keyed")==50,"TODO round trip");
            var reverse=new Operations(changed,data);reverse.Apply(reverse.Undo(batch));
            Check(Guard.Stamp(r.Folder)==before,name+" byte recovery");
            Reload(r);
        }
        foreach(var name in new[]{"SOS2","Davai","NiceInventoryTab","Epochs","DarkAges"}){
            var r=Get(name);
            if(name=="SOS2")Check(r.Rows.Where(x=>x.TranslationFile.StartsWith("1.6")).All(x=>!x.Eligible),"no fallback writes");
            var before=Guard.Stamp(r.Folder);
            var op=new Operations(r,data);
            var batch=op.Migration();
            var configName=Directory.EnumerateFiles(r.Folder).Select(Path.GetFileName).SingleOrDefault(n=>Eq(n,"LoadFolders.xml"))??"LoadFolders.xml";
            Check(batch.Files.All(x=>x.Relative==configName||x.Relative.StartsWith("1.7\\")),name+" isolated target");
            op.Apply(batch);
            var migrated=Reload(r);
            Check(migrated.Total==r.Total&&migrated.Changed==r.Changed&&migrated.Added==r.Added,name+" inherited all translations");
            Check(!migrated.Full.Any(x=>x.TranslationFile.StartsWith("1.6\\")),name+" no fallback");
            var reverse=new Operations(migrated,data);reverse.Apply(reverse.Undo(batch));
            Check(Guard.Stamp(r.Folder)==before&&!Directory.Exists(Path.Combine(r.Folder,"1.7")),name+" migration rollback");
            Reload(r);
        }
        Check(Get("CherryPicker").Ready==0,"alternative sources are read-only");
        Console.WriteLine("All rehearsals passed");
    }
    public static void EditorTest(){
        string original=Environment.CurrentDirectory;
        string root=Path.Combine(original,"tmp","editor-"+Guid.NewGuid().ToString("N"));
        var cfg=new Settings(root,"1.7",[],[]);
        string pack=Path.Combine(cfg.Mods,"Sample"),source=Path.Combine(cfg.Workshop,"123456789");
        Save(Path.Combine(root,"settings.json"),JsonSerializer.Serialize(cfg,Json));
        Save(Path.Combine(pack,@"About\PublishedFileId.txt"),"222222222");
        Save(Path.Combine(pack,@"About\About.xml"),"<ModMetaData><packageId>sample.zh</packageId><modDependencies><li><packageId>sample.en</packageId></li></modDependencies></ModMetaData>");
        Save(Path.Combine(source,@"About\About.xml"),"<ModMetaData><packageId>sample.en</packageId></ModMetaData>");
        Save(Path.Combine(source,@"Languages\English\Keyed\Main.xml"),"<LanguageData><Label>New wording</Label><More>Second</More></LanguageData>");
        string target=Path.Combine(pack,@"Languages\ChineseSimplified\Keyed\Main.xml");
        Save(target,"<LanguageData><!-- EN: Previous --><Label>旧译文</Label><More>第二</More></LanguageData>");
        var app=new Application();
        var frame=new System.Windows.Threading.DispatcherFrame();
        Exception? error=null;
        Environment.CurrentDirectory=root;
        try{
            var ui=new Dashboard{TestMode=true};
            app.Dispatcher.InvokeAsync(async ()=>{
                try{
                    if(!Eq(Config.Mods,cfg.Mods)||!Data.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new IOException("fixture isolation");
                    await ui.TestRefresh();
                    Check(!ui.Editor.IsReadOnly&&ui.Editor.Text=="旧译文"&&ui.Old.Text=="Previous","WPF binds existing text");
                    ui.Editor.Text="新版译文";
                    ui.Lang.SelectedItem="繁中";
                    Check(ui.Editor.Text==""&&ui.Rows.Items.Count==2,"independent traditional tab");
                    ui.Lang.SelectedItem="简中";
                    Check(ui.Editor.Text=="新版译文"&&ui.SaveButton.IsEnabled&&ui.DraftButton.IsEnabled,"unsaved UI draft preserved");
                    await ui.TestSave(false);
                    Check(XElement.Load(target).Element("Label")!.Value=="新版译文"&&ui.Old.Text=="Previous"&&!ui.DraftButton.IsEnabled,"save clears draft but does not acknowledge");
                    var rev=File.ReadAllText(target).Replace("第二","外部保存").Replace("新版译文","外部译文");
                    Save(target,rev);
                    for(int i=0;i<200&&(ui.IsWorking||ui.Editor.Text!="外部译文");i++)await Task.Delay(100);
                    Check(ui.Editor.Text=="外部译文","file watcher refreshes external save");
                    ui.Editor.Text="确认译文";
                    await ui.TestSave(true);
                    var doc=XElement.Load(target);
                    Check(doc.Element("Label")!.Value=="确认译文"&&doc.Element("More")!.Value=="外部保存"&&ui.Rows.Items.Count==0,"save, review and merge");
                    Check(!Directory.Exists(Path.Combine(pack,@"Languages\ChineseTraditional")),"inactive language left untouched");
                    Directory.CreateDirectory(Path.Combine(cfg.Mods,"Unpublished"));
                    new System.Windows.Interop.WindowInteropHelper(ui).EnsureHandle();
                    var picker=new FolderExclusions(ui,cfg,true);
                    Check(picker.list.Items.Count==2,"folder picker includes unpublished mods");
                    picker.search.Text="sAMp";
                    Check(picker.list.Items.Count==1,"folder search ignores case");
                    static void Toggle(System.Windows.Controls.CheckBox box){
                        box.IsChecked=box.IsChecked!=true;
                        box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    }
                    Toggle((System.Windows.Controls.CheckBox)picker.list.Items[0]);
                    Check(Config.ExcludedFolders.Length==0,"folder filter stays local until saved");
                    picker.Apply();
                    await ui.ScopeChanged();
                    Check(Config.ExcludesFolder(pack)&&ui.Mods.Items.Count==0&&ui.Editor.IsReadOnly,"exclude final project and clear editor");
                    var restore=new FolderExclusions(ui,Config,true);
                    Toggle(restore.onlyExcluded);
                    Check(restore.list.Items.Count==1,"only excluded filter and persisted settings");
                    Toggle((System.Windows.Controls.CheckBox)restore.list.Items[0]);
                    restore.Apply();
                    await ui.ScopeChanged();
                    Check(ui.Mods.Items.Count==1&&Config.ExcludedFolders.Length==0&&XNode.DeepEquals(doc,XElement.Load(target)),"restoring preserves translations and history");
                    WizardTest(ui,Config);
                    var publication=new Publication((Result)ui.Mods.SelectedItem,Config,Data);
                    var savedTemplates=PackTemplates.Load(Data);
                    savedTemplates.Workshop["schinese"]=new(){{"zh","{language} {packId}"}};
                    savedTemplates.Store(Data);
                    new PublishPanel(publication).Edit(ui,sheet=>{
                        new System.Windows.Interop.WindowInteropHelper(sheet).EnsureHandle();
                        var nodes=((Panel)sheet.Content).Children.OfType<FrameworkElement>().ToList();
                        nodes.AddRange(nodes.OfType<Panel>().SelectMany(x=>x.Children.OfType<FrameworkElement>()).ToArray());
                        if(sheet.Title.StartsWith("工坊描述模板")){
                            nodes.OfType<ComboBox>().Single().SelectedIndex=0;return true;
                        }
                        var choice=nodes.OfType<ComboBox>().Single(x=>x.Items.Count>10);
                        var enable=nodes.OfType<CheckBox>().Single(x=>Equals(x.Content,"提交此语言"));
                        void Press(string label)=>nodes.OfType<Button>().Single(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        choice.SelectedIndex=1;enable.IsChecked=true;Press("描述模板…");
                        var body=nodes.OfType<TextBox>().Last();
                        body.AppendText(" 简体");choice.SelectedIndex=2;body.Text="繁體";Press("保存草稿");
                        return false;
                    });
                    var draft=WorkshopDraft.Load(publication.DraftFile);
                    Check(draft.Pages["schinese"]==new Listing(true,"","schinese sample.zh 简体")&&draft.Pages["tchinese"]==new Listing(false,"","繁體"),"WPF Workshop template editing and language switching");
                }catch(Exception ex){error=ex;}
                finally{frame.Continue=false;}
            });
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if(error!=null)throw error;
            ui.Close();app.Shutdown();
        }finally{Environment.CurrentDirectory=original;}
    }
    static void WizardTest(Window owner,Settings cfg){
        var prefs=new Preferences{Versions=["1.7"],Enabled=["French"]};
        var source=Original.Catalog(cfg).Single(s=>!s.Local);
        var templates=new PackTemplates();
        templates.Names.Add("Name","{name} — {languages}");
        templates.Descriptions.Add("Info","{packName}\nBy {author} • {id}");
        templates.Store(Data);
        static IEnumerable<UIElement> Elements(Panel panel){
            foreach(UIElement node in panel.Children){
                yield return node;
                if(node is Panel nested)foreach(var child in Elements(nested))yield return child;
            }
        }
        var wizard=new PackWizard(sheet=>{
            new System.Windows.Interop.WindowInteropHelper(sheet).EnsureHandle();
            var controls=Elements((Panel)sheet.Content).ToArray();
            var fields=controls.OfType<TextBox>().Where(x=>!x.IsReadOnly).ToArray();
            if(sheet.Title.EndsWith("模板")){
                controls.OfType<ComboBox>().Single().SelectedIndex=0;
            }else if(sheet.Title.EndsWith("项目信息")){
                void Click(string text)=>controls.OfType<Button>().Single(x=>Equals(x.Content,text))
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                fields[0].Text="Jane";
                Click("命名模板…");
                fields[2].Text+=" v2";
                Click("描述模板…");
                fields[4].AppendText(" edited");
            }else fields[0].Text=source.WorkshopId;
            return true;
        });
        Check(wizard.Pick(owner,[source],prefs)==source,"wizard source search");
        var input=wizard.Edit(owner,source,cfg,prefs,null)!;
        Check(input.Name==source.Title+" — French v2"&&input.Description.ReplaceLineEndings("\n")==input.Name+"\nBy Jane • "+source.WorkshopId+" edited"
            &&PackTemplates.Load(Data).Descriptions["Info"]==templates.Descriptions["Info"],"WPF templates apply to editable fields only");
    }
    public static void Render(){
        var app=new Application();
        var ui=new Dashboard();
        app.Resources.MergedDictionaries.Add(ui.Resources);
        ui.PreviewData();
        var content=(FrameworkElement)ui.Content;
        ui.Content=null;
        var host=new System.Windows.Controls.Border{Background=ui.Background,Child=content};
        host.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,ui.FontFamily);
        host.Measure(new Size(1320,850));host.Arrange(new Rect(0,0,1320,850));host.UpdateLayout();
        for(int pass=0;pass<3;pass++){
            host.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
        }
        var bmp=new RenderTargetBitmap(1320,850,96,96,PixelFormats.Pbgra32);
        bmp.Render(host);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory("tmp");
        using var file=File.Create(@"tmp\dashboard.png");
        png.Save(file);
        ui.Close();app.Shutdown();
    }
}
