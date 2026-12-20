using System.Runtime.Loader;
using System.Runtime.InteropServices;
namespace Rimzh;

record RemoteItem(ulong Account,string Title,int Visibility,ulong[] Children);
record UploadRequest(string Folder,ulong Id,string Receipt,string AboutHash,string Content,string Image,string Digest,
    Dictionary<string,Listing> Pages,string Note,int Visibility,ulong[] Required,bool Replace)
{
    public ulong[] Add(RemoteItem current)=>Required.Except(current.Children).ToArray();
    public ulong[] Remove(RemoteItem current)=>Replace?current.Children.Except(Required).ToArray():[];
    public void ValidateFiles(){
        string file=Guard.Inside(Folder,@"About\PublishedFileId.txt");
        if(Fingerprint(Bytes(Guard.Inside(Folder,@"About\About.xml")))!=AboutHash)throw new IOException("About.xml 已更改，请重新打开上传窗口");
        if(Id==0?File.Exists(file)||File.Exists(Receipt):Read(file)!=Id.ToString())throw new IOException("发布 ID 有变化，请重新检查");
        if(Digest!=UploadStage.Hash(Content,Image))throw new IOException("暂存清单有变化，已取消上传");
    }
}
interface IWorkshopApi
{
    RemoteItem Inspect(UploadRequest request);
    (ulong Id,bool Agreement) Create();
    bool Submit(ulong id,string language,Listing? page,string content,string image,int visibility,string note);
    void Dependency(ulong id,ulong child,bool add);
}

static class PublishFlow
{
    public const string Agreement="https://steamcommunity.com/sharedfiles/workshoplegalagreement";
    static void Accept(bool needed){
        if(needed)throw new IOException("请在 Steam 接受创意工坊协议后核对已完成的步骤。\n"+Agreement);
    }
    static void NewFile(string path,string value){
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(Encoding.UTF8.GetBytes(value));file.Flush(true);
    }
    public static void Execute(IWorkshopApi api,UploadRequest request,RemoteItem before,Action<string> log){
        request.ValidateFiles();
        var current=api.Inspect(request);
        if(current.Account!=before.Account||current.Title!=before.Title||current.Visibility!=before.Visibility||
            !current.Children.Order().SequenceEqual(before.Children.Order()))throw new IOException("Steam 账号或工坊项目已变化，请重新预览");
        ulong id=request.Id;
        if(id==0){
            log("正在创建私人项目…");
            NewFile(request.Receipt,"创建结果未确认，请勿重复创建");
            var result=api.Create();
            id=result.Id;
            if(id==0||id==ulong.MaxValue)throw new IOException("创建结果未知，请先核对个人工坊");
            Save(request.Receipt,id.ToString());
            log("已创建 "+Publication.Url(id));
            NewFile(Guard.Inside(request.Folder,@"About\PublishedFileId.txt"),id.ToString());
            Accept(result.Agreement);
        }
        void Submit(string lang,Listing? page,string content,string preview,int visibility,string note,string label){
            log("正在提交 "+label);
            bool agreement=api.Submit(id,lang,page,content,preview,visibility,note);
            log("已提交 "+label);
            Accept(agreement);
        }
        bool first=true;
        var langs=request.Pages.Keys.OrderBy(l=>l=="english"?0:1).ToList();
        if(langs.Count==0&&(request.Content!=""||request.Image!=""))langs.Add("");
        // Restrict a public page before changing content. Widen access only after all writes succeed.
        bool restrict=request.Visibility>0&&current.Visibility==0||request.Visibility==2&&current.Visibility!=2;
        if(restrict)Submit("",null,"","",request.Visibility,langs.Count==0?request.Note:"","可见性 · "+Publication.Visibility[request.Visibility]);
        foreach(var lang in langs){
            var content=first?request.Content:"";
            var image=first?request.Image:"";
            Submit(lang,request.Pages.GetValueOrDefault(lang),content,image,request.Id==0&&first?2:-1,
                first?request.Note:"",string.Join(" + ",new[]{content!=""?"文件":"",image!=""?"预览图":"",lang}.Where(x=>x!="")));
            first=false;
        }
        foreach(var child in request.Add(current)){
            api.Dependency(id,child,true);log("已添加依赖 "+child);
        }
        foreach(var child in request.Remove(current)){
            api.Dependency(id,child,false);log("已移除依赖 "+child);
        }
        if(!restrict&&request.Visibility>=0&&request.Visibility!=current.Visibility)
            Submit("",null,"","",request.Visibility,first?request.Note:"","可见性 · "+Publication.Visibility[request.Visibility]);
        log("完成 "+Publication.Url(id));
    }
}

// SteamAPI operates in a separate process so that the game DLLs and steam_appid.txt
// are scoped to that process. The parent never loads the game or initializes Steam.
static class SteamWorker
{
    const string Prefix="RIMZH ";
    record Message(string Kind,string Text,RemoteItem? Item=null);
    static void Send(string kind,string value,RemoteItem? item=null){
        Console.WriteLine(Prefix+JsonSerializer.Serialize(new Message(kind,value,item)));
        Console.Out.Flush();
    }
    public static int Run(bool probe){
        try{
            string game=Path.GetDirectoryName(Config.Mods)!;
            if(Read(Path.Combine(game,"steam_appid.txt"))!="294100")throw new IOException("请检查 RimWorld 安装，steam_appid.txt 不是 294100");
            Directory.SetCurrentDirectory(game);
            var managed=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(game,"com.rlabrecque.steamworks.net.dll"));
            var native=NativeLibrary.Load(Path.Combine(game,"steam_api64.dll"));
            NativeLibrary.SetDllImportResolver(managed,(name,_,_)=>name is "steam_api64" or "steam_api64.dll"?native:IntPtr.Zero);
            return Bound(probe,native);
        }catch(Exception e){Send("error",e.Message);return 1;}
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Bound(bool probe,IntPtr native){
            if(probe){
                SteamPublisher.Probe(native);
                Console.WriteLine("PASS Steam bindings (offline, no initialization)");return 0;
            }
            Console.InputEncoding=new UTF8Encoding(false);
            var request=JsonSerializer.Deserialize<UploadRequest>(Console.ReadLine()??"")!;
            request.ValidateFiles();
            using var api=new SteamPublisher();
            var remote=api.Inspect(request);
            string nonce=Guid.NewGuid().ToString("N");
            Send("ready",nonce,remote);
            if(Console.ReadLine()!=nonce)return 0;
            PublishFlow.Execute(api,request,remote,line=>Send("progress",line));
            Send("done","");return 0;
    }
    public static async Task<bool> Start(UploadRequest request,Func<RemoteItem,bool> confirm,Action<string> log){
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Rimzh.exe"),"--steam-worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        using var child=Process.Start(info)??throw new IOException("无法启动 Steam 上传进程");
        bool confirmed=false,done=false;
        try{
            await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            await child.StandardInput.FlushAsync();
            while(await child.StandardOutput.ReadLineAsync() is string line){
                if(!line.StartsWith(Prefix,StringComparison.Ordinal))continue;
                var message=JsonSerializer.Deserialize<Message>(line[Prefix.Length..])!;
                switch(message.Kind){
                    case "ready":
                        confirmed=confirm(message.Item!);
                        await child.StandardInput.WriteLineAsync(confirmed?message.Text:"cancel");
                        break;
                    case "progress":log(message.Text);break;
                    case "done":done=true;break;
                    case "error":throw new IOException(message.Text);
                }
            }
            await child.WaitForExitAsync();
            if(child.ExitCode!=0||confirmed&&!done)throw new IOException("Steam 进程意外退出，请核对工坊状态及发布记录");
            return done;
        }finally{
            if(!child.HasExited){
                child.StandardInput.Close();
                await child.WaitForExitAsync();
            }
        }
    }
}
