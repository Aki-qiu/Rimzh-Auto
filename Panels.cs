using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Rimzh;

sealed class Sheet : Window
{
    readonly DockPanel body=new(){Margin=new Thickness(16)};
    public Sheet(Window owner,string title,double width=960,double height=680){
        Owner=owner;Title=title;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Min(width,SystemParameters.WorkArea.Width);Height=Math.Min(height,SystemParameters.WorkArea.Height);
        FontFamily=owner.FontFamily;FontSize=13;Content=body;Background=Brushes.White;
    }
    public T Add<T>(T c,Dock side=Dock.Top)where T:FrameworkElement{
        DockPanel.SetDock(c,side);body.Children.Add(c);return c;
    }
    public TextBlock Heading(string label)=>Add(new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,
        Margin=new Thickness(0,3,0,8),Foreground=Brushes.DarkSlateGray,FontWeight=FontWeights.SemiBold});
    public TextBox Input(string text)=>Add(new TextBox{Text=text,Padding=new Thickness(6),Margin=new Thickness(0,0,0,10)});
    public Button ActionBar(string title,Action? onSave=null){
        var buttons=Add(new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)},Dock.Bottom);
        var cancel=new Button{Content="关闭",IsCancel=true,Padding=new Thickness(16,7,16,7),Margin=new Thickness(6,0,6,0)};
        buttons.Children.Add(cancel);
        var confirm=new Button{Content=title,Background=Brushes.Teal,Foreground=Brushes.White,Padding=cancel.Padding};
        if(title!="")buttons.Children.Add(confirm);
        confirm.Click+=(_,_)=>{try{onSave?.Invoke();DialogResult=true;}catch(Exception e){MessageBox.Show(this,e.Message);}};
        return confirm;
    }
    public TextBox Viewer()=>Add(new TextBox{IsReadOnly=true,FontFamily=new FontFamily("Consolas"),Padding=new Thickness(10),
        Background=new SolidColorBrush(Color.FromRgb(245,249,251)),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto});
    public static bool ShowPlan(Window owner,Result r,Batch batch){
        if(batch.Files.Count==0){MessageBox.Show(owner,"当前选择没有需要写入的差异。");return false;}
        var dialog=new Sheet(owner,r.NameVersion+"   /   "+batch.Action);
        dialog.Heading($"{batch.Files.Count} 个文件   ·   已保存的手动改动会进入提取前快照。请先保存 VS Code 中的修改。");
        dialog.Heading(batch.Action=="建立版本"?"将继承可用的旧版语言文件。现有版本文件保持原样，请核对加载目录。":
            "下列操作会写入真实 Mods 目录。共享文件会影响其他加载它的版本。新增 TODO 在游戏中可能可见。");
        dialog.ActionBar("确认"+batch.Action);
        var files=dialog.Add(new ListBox{Height=138,ItemsSource=batch.Files.Select(x=>(x.Before==null?"+  ":x.After==null?"−  ":"~  ")+x.Relative).ToArray()});
        var view=dialog.Viewer();
        files.SelectionChanged+=(_,_)=>{
            if(files.SelectedIndex<0)return;
            var f=batch.Files[files.SelectedIndex];
            try{
                string Show(byte[]? bytes)=>bytes==null?"":new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true).ReadToEnd();
                var before=Show(f.Before).ReplaceLineEndings("\n").Split('\n');
                var after=Show(f.After).ReplaceLineEndings("\n").Split('\n');
                // Context near changed spans, without creating any files in the pack.
                var diff=new StringBuilder();int i=0,j=0;
                while(i<before.Length||j<after.Length){
                    if(i<before.Length&&j<after.Length&&before[i]==after[j]){i++;j++;continue;}
                    diff.AppendLine($"@@  -{i+1}   +{j+1} @@");
                    if(i>0)diff.AppendLine("  "+before[i-1]);
                    int a=i,b=j;
                    while(a<before.Length&&b<after.Length&&before[a]!=after[b]){
                        if(b+1<after.Length&&before[a]==after[b+1]){b++;break;}
                        if(a+1<before.Length&&before[a+1]==after[b]){a++;break;}
                        a++;b++;
                    }
                    if(a==before.Length)b=after.Length;
                    if(b==after.Length)a=before.Length;
                    while(i<a)diff.AppendLine("- "+before[i++]);
                    while(j<b)diff.AppendLine("+ "+after[j++]);
                    if(j<after.Length)diff.AppendLine("  "+after[j]);
                }
                view.Text=diff.ToString();
            }catch(Exception e){view.Text=e.Message;}
        };
        files.SelectedIndex=0;
        return dialog.ShowDialog()==true;
    }
    public static bool Configure(Window owner,Result? r){
        var p=Preferences.Load(Data,Config);
        var catalog=p.List(Config);
        var d=new Sheet(owner,"版本与语言",820,710);
        d.Heading("目标版本 · 可多选，独立检查。所有版本共用的文件仍只保留一份。");
        var versions=d.Add(new WrapPanel());
        var checks=new List<CheckBox>();
        foreach(string version in Layout.Versions(Config).Union(p.Versions)){
            var c=new CheckBox{Content=version,IsChecked=p.Versions.Contains(version),Margin=new Thickness(2,2,15,12)};
            versions.Children.Add(c);checks.Add(c);
        }
        var local=d.Add(new CheckBox{Content="只为当前包覆盖语言选择   "+r?.Name,IsEnabled=r!=null,
            IsChecked=r!=null&&p.Packs.ContainsKey(r.Id),Margin=new Thickness(0,3,0,10)});
        d.Heading("自定义语言  ·  每行填写 目录ID = 显示名称 = 现有目录别名（可省略），新增后自动勾选");
        var custom=d.Input(string.Join(Environment.NewLine,p.Custom.Select(x=>x.Key+" = "+x.Value+
            (p.Aliases.FirstOrDefault(a=>a.Value==x.Key).Key is string alias?" = "+alias:""))));
        custom.Height=62;custom.AcceptsReturn=true;custom.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var monitor=d.Add(new CheckBox{Content=$"窗口打开时每 {p.Minutes} 分钟检查 Steam（只读）",IsChecked=p.Monitor,Margin=new Thickness(0,0,0,10)});
        d.Heading("目标语言 · 未选中的语言保留原文件。取消单包覆盖后恢复全局选择。");
        var options=catalog.Where(l=>!Eq(l.Id,"English")).Select(l=>new CheckBox{Content=l.ToString(),Tag=l.Id,Margin=new Thickness(2,7,2,7),Width=342}).ToArray();
        void Reset(){
            var ids=local.IsChecked==true&&r!=null?p.For(r.Id):p.Enabled;
            foreach(var c in options)c.IsChecked=ids.Contains((string)c.Tag);
        }
        Reset();local.Click+=(_,_)=>Reset();
        d.ActionBar("保存并扫描",()=>{
            var next=Preferences.Load(Data,Config);
            next.Versions=checks.Where(c=>c.IsChecked==true).Select(c=>(string)c.Content).ToArray();
            next.Monitor=monitor.IsChecked==true;
            var selected=options.Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag).ToList();
            next.Custom.Clear();next.Aliases.Clear();
            foreach(var line in custom.Text.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
                var parts=line.Split('=',StringSplitOptions.TrimEntries);
                if(parts.Length is <2 or >3||parts[1]=="")throw new IOException("请填写 目录ID = 显示名称");
                next.Custom.Add(parts[0],parts[1]);
                if(parts.Length==3)next.Aliases.Add(parts[2],parts[0]);
                if(!p.Custom.ContainsKey(parts[0]))selected.Add(parts[0]);
            }
            if(p.Custom.Keys.Except(next.Custom.Keys).Any())throw new IOException("请保留已配置的语言 ID。停用语言只需取消勾选。");
            if(local.IsChecked==true&&r!=null)next.Packs[r.Id]=selected.ToArray();
            else{next.Enabled=selected.ToArray();if(r!=null)next.Packs.Remove(r.Id);}
            next.List(Config);next.Store(Data);
        });
        var scroll=d.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var panel=new WrapPanel();scroll.Content=panel;
        foreach(var c in options)panel.Children.Add(c);
        return d.ShowDialog()==true;
    }
}
