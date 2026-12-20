using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json.Nodes;

namespace Rimzh;

// The list is a draft until the user explicitly saves. It never opens a mod's files.
sealed class FolderExclusions
{
    readonly Sheet dialog;
    readonly bool standalone;
    readonly string original;
    readonly HashSet<string> excluded;
    readonly List<CheckBox> boxes=[];
    readonly TextBlock count;
    internal readonly ListBox list;
    internal readonly TextBox search;
    internal readonly CheckBox onlyExcluded;
    public string[] Names=>excluded.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    public bool? ShowDialog()=>dialog.ShowDialog();

    public FolderExclusions(Window owner,Settings cfg,bool standalone){
        this.standalone=standalone;
        original=Fingerprint(Bytes("settings.json"));
        if(!Directory.Exists(cfg.Mods))throw new IOException("找不到 Mods 目录，请先在「项目与 Git」中选择项目。");
        dialog=new Sheet(owner,"排除文件夹",740,640);
        dialog.Heading("勾选要跳过的文件夹，取消勾选可恢复原有项目选择。不会删除模组、译文或 Git 历史。");
        dialog.Heading(cfg.Mods);
        dialog.ActionBar(standalone?"保存并扫描":"应用到项目选择",Apply);
        var bar=dialog.Add(new DockPanel{Margin=new Thickness(0,0,0,8)});
        onlyExcluded=new CheckBox{Content="只看已排除",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,6,0)};
        DockPanel.SetDock(onlyExcluded,Dock.Right);
        bar.Children.Add(onlyExcluded);
        bar.Children.Add(new TextBlock{Text="搜索文件夹",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});
        search=new TextBox{Padding=new Thickness(6)};
        bar.Children.Add(search);
        count=dialog.Heading("");
        list=dialog.Add(new ListBox{BorderBrush=Brushes.LightGray,Padding=new Thickness(4)});
        var present=Dirs(cfg.Mods).Select(path=>new DirectoryInfo(path).Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        excluded=new HashSet<string>(cfg.ExcludedFolders,StringComparer.OrdinalIgnoreCase);
        foreach(string name in present.Union(excluded,StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)){
            var label=new TextBlock{Text=name+(present.Contains(name)?"":"    ·    目录已不存在"),TextWrapping=TextWrapping.Wrap};
            var box=new CheckBox{Tag=name,Content=label,IsChecked=excluded.Contains(name),Margin=new Thickness(6,5,6,5)};
            box.Click+=(_,_)=>{
                if(box.IsChecked==true)excluded.Add(name);else excluded.Remove(name);
                Refresh();
            };
            boxes.Add(box);
        }
        search.TextChanged+=(_,_)=>Refresh();
        onlyExcluded.Click+=(_,_)=>Refresh();
        Refresh();
    }
    void Refresh(){
        var visible=boxes.Where(box=>(onlyExcluded.IsChecked!=true||box.IsChecked==true)
            &&((string)box.Tag).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
        if(!list.Items.Cast<CheckBox>().SequenceEqual(visible))
            list.ItemsSource=visible;
        count.Text=$"已排除 {excluded.Count} 个   ·   显示 {visible.Length} / {boxes.Count} 个文件夹"
            +(standalone?"":"   ·   保存项目后生效");
    }
    internal void Apply(){
        if(!standalone)return;
        using var guard=Scan.Lock(Data);
        var before=Bytes("settings.json");
        if(before==null||Fingerprint(before)!=original)throw new IOException("项目设置已变化，请重新打开排除列表");
        var json=JsonNode.Parse(Read("settings.json"))!.AsObject();
        json[nameof(Settings.ExcludedFolders)]=JsonSerializer.SerializeToNode(Names);
        Save("settings.json",json.ToJsonString(Json));
    }
}
