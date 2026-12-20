global using System.IO;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Xml.Linq;
global using System.Diagnostics;
global using System.Globalization;
global using static Rimzh.Util;
namespace Rimzh;

record LocalPack(string Id,string Package,string? SourceFolder)
{
    public static bool Valid(string id)=>Regex.IsMatch(id,@"^local-[a-f0-9]{32}$");
}
record Settings(string SteamApps, string Version, string[] Exclude, Dictionary<string,string[]> Sources)
{
    [System.Text.Json.Serialization.JsonIgnore] public string? TestMods {get;init;}
    public string[]? Managed {get;init;}
    public Dictionary<string,LocalPack> LocalPacks {get;init;}=[];
    [System.Text.Json.Serialization.JsonIgnore] public string? LocalSourcesRoot {get;init;}
    public string PackAuthor {get;init;}="";
    public LocalPack? Registration(string folder)=>LocalPacks.FirstOrDefault(x=>Eq(x.Key,Path.GetFileName(folder))).Value;
    public string ProjectId(string folder){
        if(Registration(folder) is {} local){
            if(!LocalPack.Valid(local.Id))throw new IOException("无效的本地项目 ID "+local.Id);
            return local.Id;
        }
        var published=Read(Path.Combine(folder,@"About\PublishedFileId.txt"));
        return Regex.IsMatch(published,@"^\d+$")?published:"";
    }
    public string[] ExcludedFolders {get;init;}=[];
    public bool ExcludesFolder(string directory)=>
        ExcludedFolders.Contains(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)),StringComparer.OrdinalIgnoreCase);
    public IEnumerable<string> ProjectFolders()=>Dirs(Mods).Where(dir=>!ExcludesFolder(dir));
    public string? OfflineSteamApps {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    public string Mods => TestMods??Path.Combine(SteamApps, @"common\RimWorld\Mods");
    [System.Text.Json.Serialization.JsonIgnore]
    public string Workshop => Path.Combine(SteamApps, @"workshop\content\294100");
    [System.Text.Json.Serialization.JsonIgnore]
    public string Acf => Path.Combine(SteamApps, @"workshop\appworkshop_294100.acf");
}
static class Util
{
    public static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    public static string Data => Path.GetFullPath(@"data\v2");
    public static Settings Config => JsonSerializer.Deserialize<Settings>(File.ReadAllText("settings.json"))!;
    public static string Read(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    public static void Save(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,content);
        File.Move(temp,path,true);
    }
    public static string Safe(string name) => Regex.Replace(name,@"[^\w.-]","_").Trim('.');
    public static string[] Languages = ["ChineseSimplified","ChineseTraditional"];
    public static string Code(string lang) => lang switch {"ChineseSimplified"=>"简中","ChineseTraditional"=>"繁中",_=>lang};
    public static string IdOf(string code)=>code switch {"简中"=>"ChineseSimplified","繁中"=>"ChineseTraditional",_=>code};
    public static string Fingerprint(byte[]? data)=>data==null?"-":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
    public static byte[]? Bytes(string file)=>File.Exists(file)?File.ReadAllBytes(file):null;
    public static string[] Dirs(string path) => Directory.Exists(path)
        ? Directory.GetDirectories(path).Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
    public static bool Eq(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    public static string Label(long time) => time>0 ? DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("yyyy-MM-dd HH:mm") : "—";
}
record Source(string Package,string Id,string? Path);
record Mod(string Id,string Name,string Folder,List<Source> Sources)
{
    public string? LocalPackage {get;init;}
}
record Entry(string Text,string? Comment,string File);
record Change(string Kind,string Lang,string Key,string Old,string Current,string Chinese,string SourceFile,string TranslationFile)
{
    public string Scope {get;set;}="";
    public string Source=>Scope.Split('/').Last();
    public string Area=>Key.Split('/')[0];
    public string Name=>Key[(Key.LastIndexOf('/')+1)..];
    public string Reason {get;set;}="";
    public string Target {get;set;}="";
    public string? Comment {get;set;}
    public string Language=>IdOf(Lang);
    public bool Reviewable=>Kind is "原文变更" or "疑似废弃" or "待复核";
    public bool Eligible=>Reason=="" && (Kind=="缺译"||Kind=="原文变更"&&Comment!=Current&&Comment!=null);
    public string State=>Reason!=""?"受保护":Eligible?"可提取":Reviewable?"待复核":"";
    public string Identity=>Scope+"|"+Lang+"|"+Key;
}
class Result(Mod mod)
{
    public Mod Mod {get;}=mod;
    public string Name=>Mod.Name;
    public string Id=>Mod.Id;
    public List<string> Notes {get;}=[];
    public List<Change> Rows {get;}=[];
    public List<Change> Full {get;}=[];
    public string Version {get;set;}="";
    public string[] Targets {get;set;}=Languages;
    public Dictionary<string,string> Stamps {get;}=new(StringComparer.OrdinalIgnoreCase);
    public bool Partial {get;set;}
    public string NameVersion=>Name+"  ·  "+Version;
    public int Protected=>Rows.Count(x=>x.Reason.Length>0);
    public int Ready=>Rows.Count(x=>x.Eligible);
    public string Folder=>Mod.Folder;
    public string Output {get;set;}="";
    public string Time {get;set;}="—";
    public string Status {get;set;}="未扫描";
    public int Total {get;set;}
    public int Count(string kind)=>Rows.Where(x=>x.Kind==kind).Select(x=>(x.Scope,x.Key)).Distinct().Count();
    public int Added=>Rows.Where(x=>x.Kind is "缺译" or "TODO").Select(x=>(x.Scope,x.Key)).Distinct().Count();
    public int Changed=>Count("原文变更");
    public int Removed=>Count("疑似废弃");
    public int Quality=>Count("占位符")+Count("标签")+Count("重复键");
    public string Info=>string.Join("  ·  ",Notes.Distinct());
}
