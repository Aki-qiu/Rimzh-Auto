using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Rimzh;

public partial class Dashboard
{
    async void Publish(object sender,RoutedEventArgs e)=>await Work(async ()=>{
        var r=Selected??throw new IOException("请先选中一个汉化包");
        Clean(r);
        Status.Text="读取汉化包与 About 依赖…";
        var p=await Task.Run(()=>new Publication(r,Config,Data));
        Status.Text="编辑工坊页面   ·   "+p.Name;
        var panel=new PublishPanel(p);
        while(panel.Edit(this)){
            try{
                using var guard=Scan.Lock(Data);
                using var stage=new UploadStage();
                Status.Text="正在建立独立的上传目录…";
                var request=await Task.Run(()=>{
                    Guard.Verify(r.Mod);
                    var check=new Publication(r,Config,Data);
                    if(!XNode.DeepEquals(p.About,check.About)||p.Id!=check.Id||!p.Dependencies.Items.SequenceEqual(check.Dependencies.Items))
                        throw new IOException("About 或工坊 ID 已变化，请关闭后重新打开");
                    return panel.Prepare(stage);
                });
                if(!panel.Review(this,stage,request))continue;
                Status.Text="正在核对当前 Steam 账号、工坊项目与依赖…";
                string file=Path.Combine(p.DirectoryPath,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".log");
                List<string> lines=[];
                void Log(string text){
                    Status.Text=text;
                    lines.Add(DateTime.Now.ToString("HH:mm:ss")+"  "+text);
                    Save(file,string.Join("\n",lines));
                }
                try{
                    var done=await SteamWorker.Start(request,remote=>{
                        string summary=panel.Summary(request,remote);
                        var sheet=new Sheet(this,"最后确认   ·   上传至 Steam 创意工坊",840,690);
                        sheet.Heading("确认后立即提交。文件、各语言页面和依赖分步生效，已完成的步骤无法自动撤销。");
                        var terms=sheet.Heading("提交表示同意 ");
                        var link=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Steam 创意工坊协议"));
                        link.Click+=(_,_)=>{
                            try{Process.Start(new ProcessStartInfo(PublishFlow.Agreement){UseShellExecute=true});}
                            catch(Exception e){MessageBox.Show(sheet,e.Message+"\n"+PublishFlow.Agreement);}
                        };
                        terms.Inlines.Add(link);
                        sheet.ActionBar("确认上传至 Steam");
                        sheet.Viewer().Text=summary;
                        if(sheet.ShowDialog()!=true)return false;
                        Log(summary);return true;
                    },Log);
                    if(!done)continue;
                    panel.Completed();
                }catch(Exception ex){
                    if(lines.Count==0)throw;
                    Log("已停止 "+ex.Message);
                    MessageBox.Show(this,ex.Message+"\n请先核对已提交的内容，再决定是否重试。\n记录 "+file,"上传中断");
                    break;
                }
                MessageBox.Show(this,string.Join("\n",lines.Skip(1).TakeLast(6))+"\n记录 "+file,"已提交至 Steam");
                break;
            }catch(Exception ex){Error(ex);}
        }
        await Reload(false,r.Id);
    });
}

sealed class PublishPanel
{
    readonly Publication p;
    readonly WorkshopDraft draft;
    string image;
    bool files=true,replace,skip,useImage;
    public PublishPanel(Publication publication){
        p=publication;
        draft=WorkshopDraft.Load(p.DraftFile);
        if(p.Id==0){
            draft.Pages.TryAdd("english",new(true,p.Name,p.Description));
            if(draft.Visibility<0)draft.Visibility=2;
        }
        image=Directory.EnumerateFiles(Path.Combine(p.Mod.Folder,"About"))
            .FirstOrDefault(f=>Eq(Path.GetFileName(f),"Preview.png")||Eq(Path.GetFileName(f),"Preview.jpg"))??"";
        useImage=p.Id==0;
    }
    public void Completed(){
        draft.Note="";draft.Visibility=-1;
        foreach(var key in draft.Pages.Keys.ToArray())draft.Pages[key]=draft.Pages[key] with{Enabled=false};
        draft.Store(p.DraftFile);
    }
    public UploadRequest Prepare(UploadStage stage){
        stage.Build(p,files,useImage?image:"");
        return p.Prepare(draft,stage,replace,skip);
    }
    static Button Button(Panel parent,string label,Action action){
        var b=new Button{Content=label,Padding=new Thickness(12,5,12,5),Margin=new Thickness(0,0,8,0)};
        b.Click+=(_,_)=>{try{action();}catch(Exception ex){MessageBox.Show(Window.GetWindow(b),ex.Message);}};
        parent.Children.Add(b);
        return b;
    }
    static CheckBox Check(Panel parent,string label,bool value){
        var c=new CheckBox{Content=label,IsChecked=value,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,5,16,5)};
        parent.Children.Add(c);return c;
    }
    static WrapPanel Row(Sheet sheet)=>sheet.Add(new WrapPanel{Margin=new Thickness(0,0,0,7)});
    public bool Edit(Window owner,Func<Sheet,bool?>? show=null){
        var sheet=new Sheet(owner,"上传创意工坊   ·   "+p.Name,920,770);
        sheet.Heading((p.Id==0?"首次发布   ·   默认页预填 About，可改为任意语言":"更新 "+p.Id+"   ·   只提交勾选的语言，留空标题保留原值")+"   ·   当前包所有版本");
        var options=Row(sheet);
        var upload=Check(options,"上传整个汉化包",files);upload.IsEnabled=p.Id!=0;
        var cover=Check(options,image==""?"更新预览图":"预览图 · "+Path.GetFileName(image),useImage);cover.IsEnabled=p.Id!=0;
        Button(options,"选择图片…",()=>{
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter="预览图 |*.png;*.jpg;*.jpeg"};
            if(dialog.ShowDialog(sheet)!=true)return;
            image=dialog.FileName;cover.IsChecked=true;cover.ToolTip=image;cover.Content="预览图 · "+Path.GetFileName(image);
        });
        cover.ToolTip=image;
        int offset=p.Id==0?0:1;
        var visibility=new ComboBox{Width=205,Padding=new Thickness(5),ItemsSource=p.Id==0?Publication.Visibility:new[]{"保留工坊可见性"}.Concat(Publication.Visibility).ToArray(),
            SelectedIndex=draft.Visibility+offset};
        options.Children.Add(new TextBlock{Text="可见性  ",VerticalAlignment=VerticalAlignment.Center});
        options.Children.Add(visibility);
        var deps=Row(sheet);
        var remove=Check(deps,"同时移除工坊多出的依赖",replace);
        remove.IsEnabled=p.Id!=0&&p.Dependencies.Unknown.Length==0;
        var ignore=Check(deps,"跳过未识别的依赖",skip);
        ignore.Visibility=p.Dependencies.Unknown.Length>0?System.Windows.Visibility.Visible:System.Windows.Visibility.Collapsed;
        Button(deps,$"About 依赖  {p.Dependencies.Items.Count}   ·   未识别 {p.Dependencies.Unknown.Length}",()=>{
            var detail=new Sheet(sheet,"仅同步 About 必需项目",720,440);
            detail.ActionBar("");detail.Viewer().Text=DependencyText();detail.ShowDialog();
        });
        sheet.Heading("工坊页面   ·   描述支持 Steam BBCode，模板按语言独立保存");
        var row=Row(sheet);
        var choice=new ComboBox{Width=175,Padding=new Thickness(5),Margin=new Thickness(0,0,12,0)};
        row.Children.Add(choice);
        var enabled=Check(row,"提交此语言",false);
        sheet.Heading("页面标题（选填）");
        var title=sheet.Input("");
        var bottom=sheet.Add(new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)},Dock.Bottom);
        var note=sheet.Add(new TextBox{Text=draft.Note,Padding=new Thickness(6),Height=52,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Dock.Bottom);
        sheet.Add(new TextBlock{Text="本次更新说明（选填）",Margin=new Thickness(0,10,0,5)},Dock.Bottom);
        var count=sheet.Heading("");
        var body=sheet.Add(new TextBox{TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,Padding=new Thickness(9),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        string current="";
        bool changing=false;
        void Capture(){
            if(changing||current=="")return;
            draft.Pages[current]=new(enabled.IsChecked==true,title.Text.Trim(),body.Text);
            count.Text="描述   "+Encoding.UTF8.GetByteCount(body.Text)+" / 7999 字节     ·     提交语言    "+
                string.Join("、",draft.Pages.Where(x=>x.Value.Enabled).Select(x=>Publication.Language(x.Key)));
        }
        choice.ItemsSource=Publication.Languages.Select(lang=>lang=="english"?"English（默认页）":Publication.Language(lang)).ToArray();
        choice.SelectionChanged+=(_,_)=>{
            Capture();changing=true;
            current=Publication.Languages[choice.SelectedIndex];
            var page=draft.Pages.GetValueOrDefault(current,new Listing(false,"",""));
            enabled.IsChecked=page.Enabled;enabled.IsEnabled=p.Id!=0||current!="english";
            title.Text=page.Title;body.Text=page.Description;
            changing=false;Capture();
        };
        enabled.Checked+=(_,_)=>Capture();enabled.Unchecked+=(_,_)=>Capture();
        body.TextChanged+=(_,_)=>Capture();title.TextChanged+=(_,_)=>Capture();
        choice.SelectedIndex=Math.Max(0,Array.FindIndex(Publication.Languages,l=>draft.Pages.GetValueOrDefault(l)?.Enabled==true));
        Button(row,"填入 About 描述",()=>body.Text=p.Description);
        Button(row,"描述模板…",()=>new PackWizard(show).Template(sheet,true,body,s=>p.Expand(s,current),current));
        void SaveDraft(){
            Capture();draft.Note=note.Text;
            draft.Visibility=visibility.SelectedIndex-offset;
            if(p.Id==0&&draft.Visibility<0)draft.Visibility=2;
            draft.Store(p.DraftFile);
            files=upload.IsChecked==true;useImage=cover.IsChecked==true;
            replace=remove.IsChecked==true;skip=ignore.IsChecked==true;
        }
        Button(bottom,"关闭",()=>sheet.Close());
        Button(bottom,"保存草稿",()=>{SaveDraft();sheet.Title="草稿已保存   ·   "+p.Name;});
        var submit=Button(bottom,"保存并预览上传",()=>{SaveDraft();sheet.DialogResult=true;});
        submit.Background=Brushes.Teal;submit.Foreground=Brushes.White;
        return show!=null?show(sheet)==true:sheet.ShowDialog()==true;
    }
    string DependencyText()=>string.Join("\n",p.Dependencies.Items.Select(x=>x.Key+"    "+x.Value)
        .Concat(p.Dependencies.Unknown.Select(x=>"未识别    "+x)));
    static string VisibilityName(int value)=>value<0?"保持不变":Publication.Visibility[value];
    public bool Review(Window owner,UploadStage stage,UploadRequest request){
        var sheet=new Sheet(owner,"本地预览   ·   "+p.Name,900,700);
        sheet.Heading($"上传 {stage.Included.Count} 个文件   ·   跳过 {stage.Skipped.Count} 项   ·   可见性  "+VisibilityName(request.Visibility));
        sheet.Heading(files?"Steam 将用以下完整清单替换原内容。请检查跳过的文件。下一步仅读取 Steam 信息。":"保留工坊上的模组文件。下一步仅读取 Steam 信息。");
        sheet.ActionBar("连接 Steam 并核对");
        var text=new StringBuilder("预览图    "+(request.Image==""?"不更新":image)+"\n更新说明    "+request.Note);
        foreach(var (lang,page) in request.Pages)text.Append("\n\n【"+lang+"】 "+page.Title+"\n"+page.Description);
        text.Append("\n\nAbout 依赖\n"+DependencyText()+"\n\n上传文件\n"+string.Join("\n",stage.Included)+"\n\n跳过\n"+string.Join("\n",stage.Skipped));
        var viewer=sheet.Viewer();viewer.TextWrapping=TextWrapping.Wrap;viewer.Text=text.ToString();
        return sheet.ShowDialog()==true;
    }
    public string Summary(UploadRequest request,RemoteItem remote){
        static string Join(IEnumerable<ulong> ids)=>string.Join(", ",ids.DefaultIfEmpty().Select(id=>id==0?"无":id.ToString()));
        if(request.Content==""&&request.Image==""&&request.Pages.Count==0&&request.Add(remote).Length==0&&request.Remove(remote).Length==0&&
           (request.Visibility<0||request.Visibility==remote.Visibility))throw new IOException("没有需要提交的更改");
        return $"Steam 账号   {remote.Account}\n目标   {remote.Title}   {(p.Id==0?"首次发布":Publication.Url(p.Id))}\n本地   {p.Mod.Folder}\n"+
            $"可见性   {VisibilityName(remote.Visibility)} → {VisibilityName(request.Visibility)}\n"+
            $"整包替换   {(files?"是":"否")}     预览图   {(useImage?"更新":"保留")}\n页面   {string.Join(", ",request.Pages.Keys)}\n"+
            $"新增依赖   {Join(request.Add(remote))}\n移除依赖   {Join(request.Remove(remote))}\n"+
            $"保留依赖   {Join(remote.Children.Except(request.Remove(remote)))}\n\n{DependencyText()}\n\n清单指纹   {request.Digest}";
    }
}
