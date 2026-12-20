using System.Windows;
namespace Rimzh;
static class Program
{
    [STAThread]
    public static int Main(string[] args){
        try{
            var dir=new DirectoryInfo(AppContext.BaseDirectory);
            if(Eq(dir.Name,"release"))dir=dir.Parent!;
            else while(dir!=null&&!File.Exists(Path.Combine(dir.FullName,"settings.json"))&&!File.Exists(Path.Combine(dir.FullName,"Rimzh.csproj")))dir=dir.Parent;
            Directory.SetCurrentDirectory(dir?.FullName??throw new IOException("请保留 release 目录结构"));
            Console.OutputEncoding=Encoding.UTF8;
            if(args.Contains("--steam-worker"))return SteamWorker.Run(false);
            if(args.Contains("--steam-probe"))return SteamWorker.Run(true);
            if(args.Contains("--workshop-preview"))return Publication.Audit(Config,Array.IndexOf(args,"--mod") is int i&&i>=0?args.ElementAtOrDefault(i+1):null);
            if(args.Contains("--detect")){Console.WriteLine(Installation.Libraries().FirstOrDefault(Installation.Valid)??"没有自动找到 RimWorld");Console.WriteLine(CodeIntegration.FindGit());return 0;}
            if(args.Contains("--link-git")){CodeIntegration.Link(Console.WriteLine);return 0;}
            if(args.Contains("--connect-code")||args.Contains("--disconnect-code")){CodeIntegration.Install(args.Contains("--connect-code"),Console.WriteLine);return 0;}
            if(args.Contains("--test")){SelfTest.Run();return 0;}
            if(args.Contains("--render")){SelfTest.Render();return 0;}
            if(args.Contains("--ui-test")){SelfTest.EditorTest();return 0;}
            if(args.Contains("--rehearse")){SelfTest.Rehearse(args.Contains("--online"));return 0;}
            if(args.Any(x=>x is "--preview" or "--apply" or "--audit")){CommandLine.Run(args).GetAwaiter().GetResult();return 0;}
            if(args.Contains("--init-git")){
                using var guard=Scan.Lock(Data);
                foreach(var mod in new Workshop(Config).Discover()){
                    var repo=new Repository(mod,Data);
                    repo.Initialize();
                    Console.WriteLine(mod.Name+"  "+repo.Head()[..9]);
                }
                return 0;
            }
            if(args.Contains("--scan")){
                var prefs=Preferences.Load(Data,Config);
                string? Param(string name)=>Array.IndexOf(args,name) is int i&&i>=0?args.ElementAtOrDefault(i+1):null;
                if(Param("--versions") is string versions)prefs.Versions=versions.Split(',');
                if(Param("--languages") is string languages){prefs.Enabled=languages.Split(',');prefs.Packs.Clear();}
                var scan=new Scan(Config,Data,prefs);
                var results=scan.Run(args.Contains("--online"),Console.WriteLine).GetAwaiter().GetResult();
                Console.WriteLine(scan.Message+"\n"+scan.Output);
                foreach(var r in results)Console.WriteLine($"{r.NameVersion} {r.Status} 总计 {r.Total} 缺译 {r.Added} 变更 {r.Changed} 废弃 {r.Removed} 质检 {r.Quality} 可提取行 {r.Ready}");
                return 0;
            }
            return new Application().Run(new Dashboard());
        }catch(Exception e){
            if(args.Length==0)MessageBox.Show(e.Message,"Rimzh Auto");
            else Console.Error.WriteLine(e);
            return 1;
        }
    }
}
