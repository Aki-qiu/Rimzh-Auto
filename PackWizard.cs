using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rimzh;

sealed class PackWizard
{
    readonly Func<Sheet,bool?> show;
    public PackWizard(Func<Sheet,bool?>? present=null)=>show=present??(sheet=>sheet.ShowDialog());
    static Button Button(string label,Action click){
        var b=new Button{Content=label,Padding=new Thickness(12,5,12,5),Margin=new Thickness(4,0,0,5)};
        b.Click+=(_,_)=>{try{click();}catch(Exception e){MessageBox.Show(Window.GetWindow(b),e.Message,"Rimzh Auto");}};
        return b;
    }
    static TextBox Multiline(string value)=>new(){
        Text=value,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        Padding=new Thickness(8),MinHeight=70
    };
    public Original? Pick(Window owner,Original[] catalog,Preferences prefs){
        var sheet=new Sheet(owner,"新建汉化包   ·   选择原模组",840,625);
        sheet.Heading("搜索原模组名称、packageId 或创意工坊 ID。已排除的本地目录不会出现在这里。");
        var search=sheet.Input("");
        var available=sheet.Heading("");
        var next=sheet.ActionBar("填写汉化包信息");
        var detail=sheet.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)},Dock.Bottom);
        var list=sheet.Add(new ListBox{Padding=new Thickness(4)});
        void Select(){
            var source=list.SelectedItem as Original;
            var versions=source?.Active(prefs)??[];
            next.IsEnabled=versions.Length>0;
            detail.Text=source==null?"没有匹配的原模组":source.Folder+"\n"+(versions.Length>0
                ?"提取版本："+string.Join("、",versions)+"    ·    目标语言："+string.Join("、",prefs.Enabled)
                :"此原作支持 "+string.Join("、",source.Versions)+"，请先在「版本与语言」中启用相应版本。");
        }
        void Filter(){
            var matches=catalog.Where(s=>s.ToString().Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            available.Text=$"可选原作   {matches.Length} / {catalog.Length}";
            list.ItemsSource=matches;
            list.SelectedIndex=matches.Length==0?-1:0;Select();
        }
        list.SelectionChanged+=(_,_)=>Select();
        search.TextChanged+=(_,_)=>Filter();
        Filter();
        sheet.Loaded+=(_,_)=>search.Focus();
        return show(sheet)==true?list.SelectedItem as Original:null;
    }

    public void Template(Window owner,bool description,TextBox target,Func<string,string> expand,string? language=null){
        var store=PackTemplates.Load(Data);
        var rules=description?store.Descriptions:store.Names;
        if(language!=null){
            if(!store.Workshop.ContainsKey(language))store.Workshop[language]=[];
            rules=store.Workshop[language];
        }
        var sheet=new Sheet(owner,language!=null?"工坊描述模板   ·   "+language:description?"描述模板":"命名模板",790,680);
        sheet.Heading("选择已有模板，或填写新模板。点击变量可插入正文。应用后可继续修改本次内容，保存模板才会更新模板库。");
        var names=sheet.Add(new ComboBox{Padding=new Thickness(6),Margin=new Thickness(0,0,0,8),ItemsSource=rules.Keys.ToArray()});
        sheet.Heading("模板名称");
        var title=sheet.Input("");
        var buttons=sheet.Add(new WrapPanel());
        var pattern=sheet.Add(Multiline(target.Text));
        pattern.Height=description?145:75;
        pattern.AcceptsReturn=description;
        var actions=sheet.Add(new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,2)});
        var notice=sheet.Heading("应用预览");
        var apply=sheet.ActionBar(language==null?"应用到本次建包":"应用到此语言");
        var preview=sheet.Viewer();preview.TextWrapping=TextWrapping.Wrap;
        preview.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        var hints=new Dictionary<string,string>{{"name","原模组名称"},{"packageId","原作包名"},{"author","汉化作者"},
            {"languages","目标语言 ID"},{"versions","游戏版本"},{"date","日期"},{"id","原作工坊 ID"},{"url","工坊链接"},{"packId","汉化包 packageId"}};
        hints.Add("sourceAuthor","原作者");
        if(description){
            hints.Add("packName","当前汉化包名称");
            hints.Add("description","原作说明");
        }
        if(language!=null)hints=Publication.Hints;
        foreach(var (token,hint) in hints){
            string text="{"+token+"}";
            var button=Button(text,()=>{
                int start=pattern.SelectionStart;
                pattern.SelectedText=text;pattern.Select(start+text.Length,0);pattern.Focus();
            });
            button.ToolTip=hint;buttons.Children.Add(button);
        }
        void Update(){
            preview.Text=expand(pattern.Text);
            apply.IsEnabled=!string.IsNullOrWhiteSpace(pattern.Text);
        }
        pattern.TextChanged+=(_,_)=>Update();
        names.SelectionChanged+=(_,_)=>{
            if(names.SelectedItem is string key){title.Text=key;pattern.Text=rules[key];}
        };
        actions.Children.Add(Button("新模板",()=>{names.SelectedIndex=-1;title.Clear();pattern.Clear();title.Focus();}));
        actions.Children.Add(Button("保存模板",()=>{
            string key=title.Text.Trim();
            if(key==""||string.IsNullOrWhiteSpace(pattern.Text))throw new IOException("请填写模板名称和正文");
            if(rules.ContainsKey(key)&&MessageBox.Show(sheet,"更新模板「"+key+"」？","保存模板",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            rules[key]=pattern.Text;store.Store(Data);
            names.ItemsSource=rules.Keys.ToArray();names.SelectedItem=key;notice.Text="已保存   ·   应用预览";
        }));
        actions.Children.Add(Button("删除选中模板",()=>{
            if(names.SelectedItem is not string key)return;
            if(MessageBox.Show(sheet,"删除本机模板「"+key+"」？","删除模板",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            rules.Remove(key);store.Store(Data);names.ItemsSource=rules.Keys.ToArray();title.Clear();pattern.Clear();
        }));
        Update();
        if(show(sheet)==true)target.Text=preview.Text;
    }

    public PackInput? Edit(Window owner,Original original,Settings cfg,Preferences prefs,PackInput? prior){
        var date=DateTime.Today;
        var sheet=new Sheet(owner,"新建汉化包   ·   项目信息",810,735);
        sheet.Heading(original.Title+"    ·    "+string.Join(" / ",original.Active(prefs))+"\n"+string.Join("、",prefs.Enabled));
        sheet.Heading("汉化作者");
        var author=sheet.Input(prior?.Author??cfg.PackAuthor);
        sheet.Heading("汉化包 packageId   ·   请使用独立标识，创建后保持不变");
        var package=sheet.Input(prior?.Package??original.Package+".translation");
        var nameBar=sheet.Add(new DockPanel());
        var name=sheet.Input(prior?.Name??"");
        sheet.Heading("本地文件夹   ·   留空时根据汉化包名称生成");
        var folder=sheet.Input(prior!=null&&prior.Folder!=PackInput.SuggestFolder(prior.Name)?prior.Folder:"");
        string Folder()=>folder.Text.Trim()==""?PackInput.SuggestFolder(name.Text):folder.Text.Trim();
        var path=sheet.Heading("");
        void Update()=>path.Text=Path.Combine(cfg.Mods,Folder());
        folder.TextChanged+=(_,_)=>Update();name.TextChanged+=(_,_)=>Update();Update();
        var descBar=sheet.Add(new DockPanel());
        var description=Multiline(prior?.Description??"");
        void Heading(DockPanel bar,string title,bool desc,TextBox target){
            var b=Button(desc?"描述模板…":"命名模板…",()=>Template(sheet,desc,target,
                s=>PackTemplates.Expand(s,original,prefs,author.Text.Trim(),package.Text.Trim(),name.Text.Trim(),date)));
            DockPanel.SetDock(b,Dock.Right);bar.Children.Add(b);
            bar.Children.Add(new TextBlock{Text=title,Foreground=Brushes.DarkSlateGray,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        }
        Heading(nameBar,"汉化包名称   ·   直接填写，或应用模板后调整",false,name);
        Heading(descBar,"描述   ·   可直接输入多行文本和游戏富文本",true,description);
        PackInput Input()=>new(original,name.Text.Trim(),author.Text.Trim(),package.Text.Trim(),Folder(),description.Text,date);
        sheet.ActionBar("预览提取",()=>Input().Validate(cfg,false));
        sheet.Add(description);
        return show(sheet)==true?Input():null;
    }

    public bool Preview(Window owner,PackPlan plan){
        var sheet=new Sheet(owner,"新建汉化包   ·   确认文件",930,720);
        sheet.Heading(plan.Summary);
        sheet.Heading("将建立独立的本地 Git 历史。受保护的条目留待核对。关闭可返回调整，本次不会上传。");
        sheet.ActionBar("创建到 Mods");
        var files=sheet.Add(new ListBox{ItemsSource=plan.Files.Keys.ToArray(),Height=134,Margin=new Thickness(0,0,0,9)});
        var xml=sheet.Viewer();
        files.SelectionChanged+=(_,_)=>{if(files.SelectedItem is string key)xml.Text=Encoding.UTF8.GetString(plan.Files[key]);};
        files.SelectedIndex=0;
        return show(sheet)==true;
    }
}
