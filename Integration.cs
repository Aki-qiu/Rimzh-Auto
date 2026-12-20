using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace Rimzh;
static class Installation
{
    public static IEnumerable<string> Libraries(){
        string? steam=null;
        try{steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;}
        catch(Exception e) when(e is System.Security.SecurityException or UnauthorizedAccessException){Trace.WriteLine(e);}
        steam??=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
        var root=Path.Combine(steam,"steamapps");
        yield return Path.GetFullPath(root);
        foreach(Match m in Regex.Matches(Read(Path.Combine(root,"libraryfolders.vdf")),"\"path\"\\s+\"([^\"]+)\""))
            yield return Path.Combine(m.Groups[1].Value.Replace(@"\\",@"\"),"steamapps");
    }
    public static bool Valid(string path)=>Directory.Exists(Path.Combine(path,@"common\RimWorld\Mods"))&&Directory.Exists(Path.Combine(path,@"workshop\content\294100"));
    public static Settings New(string root){
        if(!Valid(root))throw new IOException("请选择同时含有 RimWorld 和工坊内容的 steamapps 目录");
        var version=Regex.Match(Read(Path.Combine(root,@"common\RimWorld\Version.txt")),@"^1\.\d+").Value;
        return new Settings(Path.GetFullPath(root),version==""?"1.7":version,[],[]){Managed=[]};
    }
    public static bool Projects(Window owner,Settings? cfg){
        if(cfg==null||!Valid(cfg.SteamApps)){
            string? path=Libraries().FirstOrDefault(Valid);
            if(path==null){
                var picker=new OpenFolderDialog{Title="选择安装 RimWorld 的 steamapps 文件夹"};
                if(picker.ShowDialog(owner)!=true)return false;
                path=picker.FolderName;
            }
            cfg=cfg==null?New(path):cfg with{SteamApps=path};
        }
        var sheet=new Sheet(owner,"选择要维护的本地汉化包",800,610);
        sheet.Heading(cfg.Mods+"\n勾选要维护的已发布项目或工作台创建的本地包。首次使用也可直接保存，再点「新建汉化包」。");
        var exclude=sheet.Add(new Button{HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(10,5,10,5),Margin=new Thickness(0,0,0,8)});
        var list=new ListBox();
        var boxes=new Dictionary<string,CheckBox>(StringComparer.OrdinalIgnoreCase);
        var saved=Fingerprint(Bytes("settings.json"));
        void Populate(){
            exclude.Content=$"排除文件夹  ·  已排除 {cfg.ExcludedFolders.Length} 个";
            var visible=new List<CheckBox>();
            foreach(string dir in cfg.ProjectFolders()){
                string id;
                try{id=cfg.ProjectId(dir);}
                catch(Exception e) when(e is UnauthorizedAccessException or IOException){continue;}
                if(id=="")continue;
                if(!boxes.TryGetValue(dir,out var box))
                    boxes[dir]=box=new CheckBox{Content=new TextBlock{Text=Path.GetFileName(dir)+"    ·    "+(LocalPack.Valid(id)?"本地项目":id)},Tag=id,Margin=new Thickness(5),
                        IsChecked=!cfg.Exclude.Contains(id)&&(cfg.Managed==null||cfg.Managed.Contains(id))};
                visible.Add(box);
            }
            list.ItemsSource=visible;
        }
        exclude.Click+=(_,_)=>{
            var picker=new FolderExclusions(sheet,cfg,false);
            if(picker.ShowDialog()!=true)return;
            cfg=cfg with{ExcludedFolders=picker.Names};
            Populate();
        };
        Populate();
        sheet.ActionBar("保存项目",()=>{
            using var guard=Scan.Lock(Data);
            if(Fingerprint(Bytes("settings.json"))!=saved)throw new IOException("项目设置已变化，请重新打开");
            var active=list.Items.Cast<CheckBox>().ToLookup(b=>(string)b.Tag);
            if(active.Any(g=>g.Count()>1&&g.Any(b=>b.IsChecked==true)))throw new IOException("工坊 ID 重复，请用「排除文件夹」排除副本。");
            // An explicit folder exclusion should not forget a previously selected ID.
            var hidden=(cfg.Managed??[]).Where(id=>!active.Contains(id));
            var ids=active.Where(g=>g.Any(b=>b.IsChecked==true)).Select(g=>g.Key).Union(hidden).ToArray();
            var next=cfg with {Managed=ids,Exclude=cfg.Exclude.Except(ids).ToArray()};
            Save("settings.json",JsonSerializer.Serialize(next,Json));
        });
        sheet.Add(list);
        return sheet.ShowDialog()==true;
    }
}

static class CodeIntegration
{
    public static string Bridge=>Path.GetFullPath(@"release\GitBridge\git.exe");
    public static string SettingsFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Code\User\settings.json");
    public static string FindGit(){
        var files=(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Where(Path.IsPathFullyQualified).Select(d=>Path.Combine(d,"git.exe"))
            .Concat(new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Git\cmd\git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Git\cmd\git.exe")});
        return files.FirstOrDefault(f=>File.Exists(f)&&!Eq(Path.GetFullPath(f),Bridge))??throw new IOException("未找到 Git for Windows");
    }
    public static string FindCode()=>new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ProgramFilesX86}
        .SelectMany(f=>new[]{Path.Combine(Environment.GetFolderPath(f),@"Microsoft VS Code\Code.exe"),Path.Combine(Environment.GetFolderPath(f),@"Programs\Microsoft VS Code\Code.exe")})
        .FirstOrDefault(File.Exists)??throw new IOException("未找到桌面版 VS Code");
    public static void Link(Action<string> report){
        using var guard=Scan.Lock(Data);
        if(!File.Exists(Bridge))throw new IOException("请安装完整的 release 文件夹");
        string git=FindGit();
        var projects=new Workshop(Config).Discover();
        if(projects.Count==0)throw new IOException("请先选择项目");
        foreach(var p in projects)Guard.Verify(p);
        Save(Path.Combine(Data,"native-git.txt"),git);
        foreach(var p in projects){
            var repo=new Repository(p,Data);
            repo.Connect();
            report(p.Name+"  "+repo.Head());
        }
    }
    // Preserve JSONC comments, formatting and unrelated changes on both install and removal.
    static readonly JsonDocumentOptions Options=new(){CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true};
    static string Entry(string git)=>"\"git.path\": "+JsonSerializer.Serialize(new[]{Bridge,git});
    public static bool Installed=>File.Exists(SettingsFile)&&Read(SettingsFile).Contains(Entry(Read(Path.Combine(Data,"native-git.txt"))));
    public static void Configure(bool enable,string file,string native){
        var before=Bytes(file);
        string text=before==null?"{}":Encoding.UTF8.GetString(before).TrimStart('\uFEFF');
        using var doc=JsonDocument.Parse(text,Options);
        string entry=Entry(native);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new IOException("VS Code 配置不是 JSON 对象");
        if(enable){
            if(root.TryGetProperty("git.path",out _)){
                if(text.Contains(entry))return;
                throw new IOException("已自定义 git.path，保留原设置。请检查 VS Code 的 Git 路径。");
            }
            int start=text.IndexOf(root.GetRawText(),StringComparison.Ordinal)+1;
            string nl=text.Contains("\r\n")?"\r\n":"\n";
            text=text.Insert(start,nl+"    "+entry+(root.EnumerateObject().Any()?",":""));
        }else{
            if(!root.TryGetProperty("git.path",out _))return;
            int start=text.IndexOf(entry,StringComparison.Ordinal);
            if(start<0)throw new IOException("git.path 已由外部更改，未覆盖。请核对设置");
            int end=start+entry.Length;
            if(end<text.Length&&text[end]==',')end++;
            int pos=start;
            while(pos>0&&text[pos-1]==' ')pos--;
            if(pos>0&&text[pos-1]=='\n'){pos--;if(pos>0&&text[pos-1]=='\r')pos--;}
            text=text.Remove(pos,end-pos);
        }
        using var check=JsonDocument.Parse(text,Options);
        if(check.RootElement.TryGetProperty("git.path",out _)!=enable)throw new IOException("git.path 校验失败");
        if(Fingerprint(before)!=Fingerprint(Bytes(file)))throw new IOException("VS Code 设置已变化，请重试");
        if(before!=null&&before.AsSpan().StartsWith(Encoding.UTF8.Preamble))text="\uFEFF"+text;
        Save(file,text);
    }
    public static void Install(bool enable,Action<string> report){
        if(enable){FindCode();Link(report);}
        Configure(enable,SettingsFile,Read(Path.Combine(Data,"native-git.txt")));
        report(enable?"VS Code 已连接。请重新加载已有窗口。":"已移除 VS Code 的 git.path 设置，保留仓库和译文。");
    }
}
