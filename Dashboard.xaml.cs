using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Rimzh;
public partial class Dashboard:Window
{
    List<Result> all=[];
    Scan? scan;
    bool busy,loading,render;
    internal bool TestMode {get;set;}
    internal bool IsWorking=>busy;
    internal Task TestRefresh()=>Refresh(false);
    internal Task TestSave(bool confirm)=>SaveOne(confirm);
    Result? Selected=>Mods.SelectedItem as Result;
    Change? Row=>Rows.SelectedItem as Change;
    FileSystemWatcher? watcher;
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(750)};
    readonly DispatcherTimer timer=new();
    readonly Dictionary<string,(Change Original,string Draft)> drafts=[];
    public Dashboard(){
        InitializeComponent();
        VersionLabel.Text="汉化工作台   /   "+FileVersionInfo.GetVersionInfo(typeof(Dashboard).Assembly.Location).ProductVersion;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        Filter.ItemsSource=new[]{"全部差异","全部文本","可提取","原文变更","缺译","TODO","待复核","疑似改键","疑似废弃","占位符","标签","重复键","受保护"};
        Filter.SelectedIndex=0;
        Loaded+=async (_,_)=>{if(!render)await Work(async ()=>{
            var cfg=File.Exists("settings.json")?Config:null;
            if((cfg==null||!Installation.Valid(cfg.SteamApps))&&!Installation.Projects(this,cfg))return;
            await Reload(false);
        });};
        PreviewKeyDown+=Shortcuts;
        Closing+=(_,e)=>{
            if(busy||drafts.Count>0&&MessageBox.Show(this,"有未保存草稿。确认放弃并关闭？","关闭",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
            if(!e.Cancel){watcher?.Dispose();debounce.Stop();timer.Stop();}
        };
        debounce.Tick+=async (_,_)=>{
            debounce.Stop();
            if(!busy&&Selected!=null)await Refresh(false,Selected.Id);
        };
        timer.Tick+=async (_,_)=>{if(!busy&&IsEnabled)await Refresh(true);};
    }
    internal void PreviewData(){
        render=true;
        scan=new Scan(Config,Data);
        all=scan.Run(false).GetAwaiter().GetResult();
        Bind("3771914705","1.7",null);
    }
    void Error(Exception e)=>MessageBox.Show(this,e.Message,"Rimzh Auto",MessageBoxButton.OK,MessageBoxImage.Warning);
    void Bind(string? id,string? version,string? identity){
        Summary.Text=$"汉化项目  {all.Select(x=>x.Id).Distinct().Count()}    /    {all.Count(m=>m.Changed>0)} 项原文变更";
        FilterMods(null!,null!);
        if(all.Find(x=>x.Id==id&&x.Version==version) is Result prev&&Mods.Items.Contains(prev))Mods.SelectedItem=prev;
        if(identity!=null&&Rows.Items.OfType<Change>().FirstOrDefault(x=>x.Identity==identity) is Change c){
            Rows.SelectedItem=c;Rows.ScrollIntoView(c);
        }
        if(Selected!=null)Mods.ScrollIntoView(Selected);
        Status.Text=$"{DateTime.Now:HH:mm:ss}   ·   {scan?.Message}    ·    正式文件位于 Mods";
    }
    void Watch(){
        watcher?.Dispose();watcher=null;
        if(Selected==null||render||busy)return;
        try{
            watcher=new FileSystemWatcher(Selected.Folder){IncludeSubdirectories=true,Filter="*.xml"};
            void Reload(object s,FileSystemEventArgs e)=>Dispatcher.InvokeAsync(()=>{
                if(!busy&&s==watcher){debounce.Stop();debounce.Start();}
            });
            watcher.Changed+=Reload;watcher.Created+=Reload;watcher.Deleted+=Reload;watcher.Renamed+=Reload;watcher.EnableRaisingEvents=true;
        }catch(IOException e){Status.Text=e.Message;}
    }
    async Task Work(Func<Task> task){
        if(busy)return;
        busy=true;Body.IsEnabled=false;watcher?.Dispose();watcher=null;debounce.Stop();
        try{await task();}
        catch(Exception ex){Status.Text=ex.Message;if(TestMode)throw;Error(ex);}
        finally{Body.IsEnabled=true;busy=false;Watch();}
    }
    async Task Reload(bool online,string? only=null,string? select=null){
        var id=Selected?.Id;var version=Selected?.Version;var identity=select??Row?.Identity;
        var f=Filter.SelectedIndex;var lang=Lang.SelectedItem as string;var query=Search.Text;
        var next=only!=null&&scan!=null?scan:new Scan(Config,Data);
        var progress=new Progress<string>(s=>Status.Text=s);
        var result=await Task.Run(()=>next.Run(online,((IProgress<string>)progress).Report,only));
        scan=next;all=result.ToList();
        Bind(id,version,identity);
        if(id==Selected?.Id){
            Filter.SelectedIndex=f;
            if(lang!=null&&Lang.Items.Contains(lang))Lang.SelectedItem=lang;
            Search.Text=query;
            if(Rows.Items.OfType<Change>().FirstOrDefault(x=>x.Identity==identity) is Change row){Rows.SelectedItem=row;Rows.ScrollIntoView(row);}
        }
        if(scan.Options.Monitor){timer.Interval=TimeSpan.FromMinutes(scan.Options.Minutes);timer.Start();}
        if(!scan.Options.Monitor)timer.Stop();
    }
    Task Refresh(bool online,string? only=null)=>Work(()=>Reload(online,only));
    async void Local(object sender,RoutedEventArgs e)=>await Refresh(false);
    async void Online(object sender,RoutedEventArgs e)=>await Refresh(true);
    async void NewPack(object sender,RoutedEventArgs e)=>await Work(async ()=>{
        if(drafts.Count!=0)throw new IOException("请先保存或放弃草稿");
        if(!File.Exists("settings.json")&&!Installation.Projects(this,null))return;
        var cfg=Config;
        var prefs=Preferences.Load(Data,cfg);
        Status.Text="正在读取可选原模组…";
        var sources=await Task.Run(()=>Original.Catalog(cfg).OrderBy(x=>x.Title).ToArray());
        Status.Text=$"可选原模组 {sources.Length} 个";
        var wizard=new PackWizard();
        if(wizard.Pick(this,sources,prefs) is not {} source)return;
        PackInput? draft=null;
        while((draft=wizard.Edit(this,source,cfg,prefs,draft))!=null){
            using var plan=new PackPlan(cfg,Data,"settings.json",draft);
            Status.Text="正在生成预览…";
            try{await Task.Run(plan.Prepare);}
            catch(Exception ex){Status.Text=ex.Message;Error(ex);continue;}
            Status.Text="等待确认建包";
            if(!wizard.Preview(this,plan))continue;
            Status.Text="正在创建汉化包和 Git 快照…";
            await Task.Run(plan.Create);
            ProjectSearch.Clear();
            await Reload(false);
            var created=all.FirstOrDefault(r=>r.Id==plan.Id&&r.Version==plan.Version);
            if(created!=null){
                Mods.SelectedItem=created;Mods.ScrollIntoView(created);
                if(CodeIntegration.Installed){
                    await Task.Run(()=>{using var guard=Scan.Lock(Data);new Repository(created.Mod,Data).Connect();});
                }
            }
            Status.Text="已创建本地汉化包   ·   "+plan.Destination;
            return;
        }
        Status.Text="已取消新建汉化包";
    });
    async void ExcludeFolders(object sender,RoutedEventArgs e)=>await Work(async ()=>{
        if(drafts.Count>0)throw new IOException("请先保存或放弃草稿");
        if(!File.Exists("settings.json")){
            if(Installation.Projects(this,null))await Reload(false);
            return;
        }
        var picker=new FolderExclusions(this,Config,true);
        if(picker.ShowDialog()==true)await ScopeChanged();
    });
    internal async Task ScopeChanged(){
        // A failed rescan must not leave the old project's editor or watcher active.
        timer.Stop();
        scan=null;
        all=[];
        Bind(null,null,null);
        await Reload(false);
    }
    async void ProjectOptions(object sender,RoutedEventArgs e)=>await Work(async ()=>{
        if(drafts.Count>0)throw new IOException("请先保存或放弃草稿");
        var panel=new Sheet(this,"项目与 Git",720,430);
        panel.Heading("每个汉化包单独管理历史。Git 数据和指针留在工作台目录，Mod 文件夹可直接用于工坊上传。");
        var options=new ListBox{Margin=new Thickness(0,15,0,15),Height=156};
        bool installed=CodeIntegration.Installed;
        foreach(var title in new[]{"选择要维护的项目",installed?"连接新增项目 / 检查 Git 入口":"连接 VS Code","在 VS Code 中打开当前项目","断开 VS Code 集成"})
            options.Items.Add(new ListBoxItem{Content=title,Padding=new Thickness(6),IsEnabled=options.Items.Count switch{2=>Selected!=null,3=>installed,_=>true}});
        options.SelectedIndex=0;
        panel.Add(options);
        panel.ActionBar("执行");
        panel.Heading("连接会初始化所选项目的本地仓库，并设置本机 VS Code 默认用户的 git.path。其他目录仍交给原 Git。不会更改系统 PATH。移动或删除工作台前请先断开。");
        if(panel.ShowDialog()!=true)return;
        switch(options.SelectedIndex){
            case 0: if(Installation.Projects(this,File.Exists("settings.json")?Config:null))await ScopeChanged();break;
            case 2: if(Selected!=null)CodeOpen("--new-window",Selected.Folder);break;
            case 1: case 3:
                bool connect=options.SelectedIndex==1;
                var progress=new Progress<string>(s=>Status.Text=s);
                await Task.Run(()=>CodeIntegration.Install(connect,((IProgress<string>)progress).Report));break;
        }
    });
    async void SettingsClick(object sender,RoutedEventArgs e)=>await Work(async ()=>{
        if(drafts.Count>0)throw new IOException("请先保存或清除草稿");
        if(Sheet.Configure(this,Selected))await Reload(false);
    });
    void FilterMods(object sender,RoutedEventArgs e){
        var query=ProjectSearch.Text.Trim();
        Mods.ItemsSource=all.Where(m=>(m.NameVersion+" "+m.Id+" "+m.Info).Contains(query,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m=>m.Changed>0).ThenByDescending(m=>m.Added>0).ThenBy(m=>m.Name).ThenByDescending(m=>m.Version).ToArray();
        Mods.SelectedIndex=Mods.Items.Count>0?0:-1;
        if(Mods.SelectedIndex<0)SelectMod(null!,null!);
    }
    void SelectMod(object sender,RoutedEventArgs e){
        var m=Selected;
        TitleText.Text=m?.NameVersion??"未选择项目";
        Stats.Text=m==null?"":$"原文 {m.Total}    缺译 {m.Added}    变更 {m.Changed}    疑似废弃 {m.Removed}    质检 {m.Quality}    可提取 {m.Ready} 行    /    最近更新 {m.Time}";
        Note.Text=m==null?"":string.Join("   ·   ",m.Notes.Distinct());
        Lang.ItemsSource=new[]{"全部语言","原文"}.Concat((m?.Targets??Languages).Select(Code)).ToArray();Lang.SelectedIndex=0;
        Search.Clear();Filter.SelectedIndex=0;
        FilterRows(null!,null!);Watch();
    }
    void FilterRows(object sender,RoutedEventArgs e){
        string search=Search.Text.Trim();
        var list=Filter.SelectedIndex==1?Selected?.Full:Selected?.Rows;
        Rows.ItemsSource=list?.Where(x=>
          (Lang.SelectedIndex<=0||x.Lang==(string)Lang.SelectedItem)&&
          (Filter.SelectedIndex<=1||x.Kind==(string)Filter.SelectedItem||x.State==(string)Filter.SelectedItem)&&
          (x.Key+" "+x.Old+" "+x.Current+" "+x.Chinese).Contains(search,StringComparison.OrdinalIgnoreCase))
          .OrderByDescending(x=>x.Kind=="原文变更").ThenBy(x=>x.Key).ThenByDescending(x=>x.Lang=="简中").ToArray();
        Rows.SelectedIndex=Rows.Items.Count>0?0:-1;
        SelectRow(null!,null!);
    }
    void SelectRow(object sender,RoutedEventArgs e){
        var row=Row;
        loading=true;
        ConfirmButton.IsEnabled=Rows.SelectedItems.OfType<Change>().Any(x=>x.Reviewable);
        Old.Text=row==null||row.Old==row.Current?"":row.Old;Current.Text=row?.Current??"";
        var other=Selected?.Full.FirstOrDefault(x=>x.Key==row?.Key&&x.Scope==row.Scope&&x.Lang!=row.Lang);
        OtherTitle.Text=other==null?"已有译文":other.Lang+"参考";
        Chinese.Text=other?.Chinese??row?.Chinese??"";
        foreach(var box in new[]{Old,Current,Chinese}){box.Select(0,0);box.ScrollToHome();}
        if(row?.Kind=="原文变更"){
            var a=Old.Text;var b=Current.Text;
            int left=0,right=0,n=Math.Min(a.Length,b.Length);
            while(left<n&&a[left]==b[left])left++;
            while(right<n-left&&a[^(right+1)]==b[^(right+1)])right++;
            foreach(var box in new[]{Old,Current}){
                box.IsInactiveSelectionHighlightEnabled=true;
                box.SelectionBrush=System.Windows.Media.Brushes.Goldenrod;
                box.Select(left,box.Text.Length-left-right);
            }
        }
        PathText.Text=row==null?"当前筛选下没有可显示的条目":$"{row.Key}    /    {row.Source}  {row.SourceFile}\n{(row.Target==""?row.TranslationFile:row.Target)}";
        Editor.IsReadOnly=row==null||row.Reason!=""||row.Target=="";
        Editor.IsUndoEnabled=false;
        Editor.Text=row==null?"":drafts.TryGetValue(row.Identity,out var d)?d.Draft:row.Chinese;
        Editor.IsUndoEnabled=true;
        Tokens.ItemsSource=Regex.Matches(Current.Text,@"\{[^{}\r\n]+\}|\[[A-Za-z_]+\]").Select(x=>x.Value).Distinct().ToArray();
        Tokens.SelectedIndex=-1;
        loading=false;Editing(null!,null!);
    }
    void Editing(object sender,TextChangedEventArgs e){
        if(loading)return;
        var row=Row;
        if(row!=null&&!Editor.IsReadOnly){
            if(Editor.Text.ReplaceLineEndings("\n")==row.Chinese)drafts.Remove(row.Identity);
            else drafts[row.Identity]=(drafts.TryGetValue(row.Identity,out var current)?current.Original:row,Editor.Text);
        }
        DraftButton.Content=$"草稿  {drafts.Count}";
        DraftButton.IsEnabled=drafts.Count>0;
        bool dirty=row!=null&&drafts.ContainsKey(row.Identity);
        SaveButton.IsEnabled=!Editor.IsReadOnly&&dirty;
        NextButton.IsEnabled=!Editor.IsReadOnly;
        EditTitle.Text=row==null?"译文":$"{row.Lang}  ·  {row.Name}     "+(row.Reason!=""?"只读   "+row.Reason:dirty?"● 未保存":"");
    }
    void BrowseDrafts(object sender,RoutedEventArgs e){
        if(busy||drafts.Count==0)return;
        var sheet=new Sheet(this,"未保存草稿",850,530);
        sheet.Heading("草稿仅保留在当前窗口。可在下方复制译文，即使对应的翻译键已被外部修改或删除。");
        var discard=sheet.ActionBar("放弃选中草稿");
        var list=sheet.Add(new ListBox{Height=160,Margin=new Thickness(0,0,0,10)});
        var text=sheet.Viewer();
        foreach(var (id,d) in drafts){
            var row=d.Original;
            var name=all.FirstOrDefault(m=>m.Id==row.Scope.Split('/')[1])?.Name;
            list.Items.Add(new ListBoxItem{Content=$"{name}    {row.Scope}    {row.Lang}    {row.Key}",Tag=id});
        }
        list.SelectionChanged+=(_,_)=>{
            discard.IsEnabled=list.SelectedItem!=null;
            text.Text=list.SelectedItem is ListBoxItem item?drafts[(string)item.Tag].Draft:"";
        };
        list.SelectedIndex=0;
        if(sheet.ShowDialog()==true&&list.SelectedItem is ListBoxItem selected){
            drafts.Remove((string)selected.Tag);
            SelectRow(null!,null!);
        }
    }
    void InsertToken(object sender,RoutedEventArgs e){
        if(!loading&&!Editor.IsReadOnly&&Tokens.SelectedItem is string text){
            Editor.SelectedText=text;Editor.CaretIndex+=text.Length;Editor.SelectionLength=0;Tokens.SelectedIndex=-1;Editor.Focus();
        }
    }
    async void Shortcuts(object s,KeyEventArgs e){
        if(busy)return;
        if(e.Key==Key.F8){Advance(s,e);e.Handled=true;return;}
        if(Keyboard.Modifiers!=ModifierKeys.Control)return;
        if(e.Key==Key.F){Search.Focus();Search.SelectAll();e.Handled=true;}
        if(e.Key is Key.S or Key.Enter){e.Handled=true;await SaveOne(e.Key==Key.Enter);}
    }
    void Advance(object s,RoutedEventArgs e){
        if(Rows.Items.Count==0)return;
        Rows.SelectedIndex=(Rows.SelectedIndex+1)%Rows.Items.Count;
        Rows.ScrollIntoView(Row);Editor.Focus();
    }

    async void SaveText(object s,RoutedEventArgs e)=>await SaveOne(false);
    async void SaveNext(object s,RoutedEventArgs e)=>await SaveOne(true);
    Task SaveOne(bool confirm)=>Work(async ()=>{
        if(Row is not Change row||Selected is not Result r||Editor.IsReadOnly||scan==null)return;
        var next=Rows.Items.OfType<Change>().Skip(Rows.SelectedIndex+1).FirstOrDefault(x=>x.Identity!=row.Identity)?.Identity;
        if(drafts.TryGetValue(row.Identity,out var draft)){
            if(draft.Original.Chinese!=row.Chinese||draft.Original.Target!=row.Target||draft.Original.Current!=row.Current){
                var conflict=new Sheet(this,"外部修改冲突",780,480);
                conflict.Heading("原文或同一条译文已变化。请先复制需要保留的内容，关闭窗口可继续编辑当前草稿。");
                conflict.ActionBar("放弃草稿并载入磁盘版本");
                conflict.Viewer().Text=$"打开时\n{draft.Original.Chinese}\n\n磁盘中\n{row.Chinese}\n\n未保存草稿\n{draft.Draft}";
                if(conflict.ShowDialog()==true){drafts.Remove(row.Identity);SelectRow(null!,null!);}
                return;
            }
            if(row.Kind=="缺译"&&draft.Original.TranslationFile!="")throw new IOException("目标已改变");
            if(!Diff.Placeholders(row.Current,draft.Draft)&&MessageBox.Show(this,"译文与原文的占位符不一致，仍要保存草稿到文件吗？","占位符检查",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var op=new Operations(r,Data);
            Status.Text="正在保存译文和 Git 快照…";
            await Task.Run(()=>op.Apply(op.Build([row],draft.Draft)));
            drafts.Remove(row.Identity);
            await Reload(false,r.Id,row.Identity);
            r=all.Single(x=>x.Id==r.Id&&x.Version==r.Version);
        }
        if(confirm){
            var pending=r.Rows.Where(x=>x.Identity==row.Identity&&x.Reviewable).ToArray();
            if(pending.Length!=0){
                await Task.Run(()=>scan.Confirm(pending));await Reload(false,r.Id,next);
            }else if(next!=null&&Rows.Items.OfType<Change>().FirstOrDefault(x=>x.Identity==next) is Change c){Rows.SelectedItem=c;Rows.ScrollIntoView(c);}
            else Advance(this,null!);
        }
    });
    async void Confirm(object s,RoutedEventArgs e)=>await Work(async ()=>{
        var rows=Rows.SelectedItems.OfType<Change>().Where(x=>x.Reviewable).ToArray();
        if(rows.Any(x=>drafts.ContainsKey(x.Identity)))throw new IOException("请先保存草稿");
        if(scan==null||rows.Length==0||MessageBox.Show(this,$"确认复核 {rows.Length} 条记录？原文基准将更新，疑似废弃的文件内容仍然保留。","确认复核",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        await Task.Run(()=>scan.Confirm(rows));await Reload(false,Selected?.Id);
    });
    void Clean(Result r){
        if(drafts.Keys.Any(k=>k.Split('/').ElementAtOrDefault(1)==r.Id))throw new IOException("这个包还有未保存草稿，请先保存或还原草稿");
    }
    async Task Preview(Result r,Batch batch){
        Clean(r);
        if(!Sheet.ShowPlan(this,r,batch))return;
        Status.Text="正在验证并写入 "+r.Name;
        await Task.Run(()=>new Operations(r,Data).Apply(batch));await Reload(false,r.Id);
    }
    async void Extract(object s,RoutedEventArgs e)=>await Work(async ()=>{
        if(Selected is not Result r)return;
        var rows=Rows.Items.OfType<Change>().Where(x=>x.Eligible).ToArray();
        var picks=Rows.SelectedItems.OfType<Change>().Where(x=>x.Eligible).ToArray();
        if(picks.Length!=0&&rows.Length>picks.Length){
            var choice=MessageBox.Show(this,$"只预览选中的 {picks.Length} 条吗？\n选「否」预览当前筛选内全部 {rows.Length} 条。","范围",MessageBoxButton.YesNoCancel);
            if(choice==MessageBoxResult.Cancel)return;
            if(choice==MessageBoxResult.Yes)rows=picks;
        }
        var op=new Operations(r,Data);
        await Preview(r,await Task.Run(()=>op.Build(rows)));
    });
    async void ReviewAll(object s,RoutedEventArgs e)=>await Work(async ()=>{
        var dialog=new Sheet(this,"批量预览",730,540);
        dialog.Heading("仅列出有可提取行的包。每包逐一查看真实文件差异，仍可单独跳过。");
        dialog.ActionBar("逐包预览");
        var view=dialog.Add(new ListBox{SelectionMode=SelectionMode.Multiple});
        foreach(var r in all.Where(x=>x.Ready>0))view.Items.Add(new ListBoxItem{Content=$"{r.NameVersion}    {r.Ready} 行    保护 {r.Protected} 行",Tag=r,Padding=new Thickness(6)});
        if(dialog.ShowDialog()!=true)return;
        foreach(var item in view.SelectedItems.Cast<ListBoxItem>()){
            var previous=(Result)item.Tag;
            var r=all.Single(x=>x.Id==previous.Id&&x.Version==previous.Version);
            var op=new Operations(r,Data);
            await Preview(r,await Task.Run(()=>op.Build(r.Rows.Where(x=>x.Eligible))));
        }
    });
    async void Migrate(object s,RoutedEventArgs e)=>await Work(async ()=>{
        if(Selected is Result r)await Preview(r,await Task.Run(()=>new Operations(r,Data).Migration()));
    });
    async void Undo(object s,RoutedEventArgs e)=>await Work(async ()=>{
        if(Selected is not Result r)return;
        var op=new Operations(r,Data);
        var history=op.History().Where(x=>x.Version==r.Version).ToList();
        if(history.Count==0)throw new IOException("此版本尚无写入记录");
        var sheet=new Sheet(this,r.NameVersion+"   /   写入历史");
        sheet.Heading("选择一次写入查看差异。撤销会校验文件，已被修改的内容不会被覆盖。");
        sheet.ActionBar("预览撤销");
        var box=sheet.Add(new ListBox{ItemsSource=history,DisplayMemberPath="Label",Height=130});
        var viewer=sheet.Viewer();
        box.SelectionChanged+=(_,_)=>{
            if(box.SelectedItem is not Batch b)return;
            try{viewer.Text=b.After==""?string.Join("\n",b.Files.Select(x=>x.Relative)):new Repository(r.Mod,Data).Diff(b.Before,b.After);}
            catch(Exception ex){viewer.Text=ex.Message;}
        };
        box.SelectedIndex=0;
        if(sheet.ShowDialog()==true&&box.SelectedItem is Batch previous){
            var batch=op.Undo(previous);
            if(batch.Files.Count==0&&previous.Status!="完成"){
                op.Apply(batch);Status.Text="已核验恢复";
            }else await Preview(r,batch);
        }
    });
    async void Audit(object s,RoutedEventArgs e)=>await Work(async ()=>{
        if(Selected is not Result r)return;
        Status.Text="核对 XML、待办和翻译范围…";
        string report=await Task.Run(()=>Checks.Audit(r));
        Save(Path.Combine(r.Output,"audit.txt"),report);
        var view=new Sheet(this,r.NameVersion+"   /   发布前检查");
        view.ActionBar("");view.Viewer().Text=report;view.ShowDialog();
        Status.Text="已检查 "+r.Name+"  ·  "+Path.Combine(r.Output,"audit.txt");
    });
    async void OpenGit(object s,RoutedEventArgs e)=>await Work(async ()=>{
        if(Selected is not Result r)return;
        Clean(r);
        var repo=new Repository(r.Mod,Data);Status.Text="正在核对 Git 历史…";
        var tree=await Task.Run(()=>{
            using var guard=Scan.Lock(Data);
            repo.Initialize();return repo.Capture();
        });
        var head=repo.Head();
        var files=repo.Changed(head,tree);
        var sheet=new Sheet(this,r.Name+"   /   Git 本地版本");
        sheet.Heading($"相对上次提交 {head[..8]}   ·   {files.Length} 个文件有变化。提交按文件生效，包含该文件的全部手工修改。");
        var caption=sheet.Input("更新汉化 "+r.Name+" "+DateTime.Now.ToString("yyyy-MM-dd"));
        var list=sheet.Add(new ListBox{Height=105,ItemsSource=files,SelectionMode=SelectionMode.Multiple});
        var save=sheet.ActionBar(files.Length==0?"":"提交所选文件");
        var view=sheet.Viewer();view.Text=repo.Log()+"\n\n"+repo.Diff(head,tree);
        if(files.Length>0)list.SelectAll();
        if(sheet.ShowDialog()!=true)return;
        using var guard=Scan.Lock(Data);
        var paths=list.SelectedItems.Cast<string>().ToArray();
        foreach(var f in paths.Where(f=>f.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))){
            string path=Guard.Inside(r.Folder,f);if(File.Exists(path))XDocument.Load(path);
        }
        var message=caption.Text;
        string commit=await Task.Run(()=>repo.Commit(tree,paths,message));
        Status.Text="已在本机提交 "+commit[..9];
    });
    static void Open(string? path){
        if(Directory.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
    }
    void OpenMod(object sender,RoutedEventArgs e)=>Open(Selected?.Folder);
    void OpenReport(object sender,RoutedEventArgs e)=>Open(Selected?.Output);
    static void CodeOpen(params string[] args){
        string exe=CodeIntegration.FindCode();
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var a in args)start.ArgumentList.Add(a);
        Process.Start(start);
    }
    async void InCode(object s,RoutedEventArgs e)=>await Work(async ()=>{
            if(Selected is not Result r)return;
            await Task.Run(()=>{using var guard=Scan.Lock(Data);new Repository(r.Mod,Data).Initialize();});
            if(Row is not Change row){CodeOpen(r.Folder);return;}
            var name=row.TranslationFile;
            if(name==""){CodeOpen(r.Folder);return;}
            string path=Guard.Inside(r.Folder,name);
            if(row.Area=="Strings"){CodeOpen(path);return;}
            var node=new XmlFile(File.ReadAllBytes(path)).Find(row.Name);
            CodeOpen("--reuse-window","--goto",path+":"+(node==null?1:XmlFile.Line(node)));
    });
    void InDiff(object s,RoutedEventArgs e){
        try{
            if(Selected is not Result r||Row is not Change row)return;
            string name=row.TranslationFile;
            var edits=new Operations(r,Data).History().Where(x=>x.Status=="完成"&&x.Version==r.Version)
                .SelectMany(x=>x.Files.Where(f=>Eq(f.Relative,name)).Select(f=>(x.Action,File:f))).ToList();
            var extraction=edits.FirstOrDefault(x=>x.Action=="提取").File;
            var edit=extraction??edits.FirstOrDefault().File;
            if(edit==null)throw new IOException("该文件还没有提取或编辑记录。原文变化可在下方直接对照。");
            var left=Path.Combine(Data,"diff",Guid.NewGuid().ToString("N"),Path.GetFileName(name));
            Directory.CreateDirectory(Path.GetDirectoryName(left)!);
            File.WriteAllBytes(left,(extraction==null?edit.Before:edit.After)??[]);File.SetAttributes(left,FileAttributes.ReadOnly);
            CodeOpen("--diff",left,Guard.Inside(r.Folder,name));
        }catch(Exception ex){Error(ex);}
    }
}
