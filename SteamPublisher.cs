using Steamworks;
using System.Runtime.InteropServices;
namespace Rimzh;

sealed class SteamPublisher : IWorkshopApi,IDisposable
{
    static readonly AppId_t App=new(294100);
    public static void Probe(IntPtr native){
        foreach(string method in new[]{"CreateItem","SubmitItemUpdate","StartItemUpdate","SetItemContent","SetItemDescription","SetItemTitle",
            "SetItemUpdateLanguage","SetItemVisibility","SetItemPreview","AddDependency","RemoveDependency","GetQueryUGCChildren","SetReturnChildren",
            "CreateQueryUGCDetailsRequest","SendQueryUGCRequest","GetQueryUGCResult","ReleaseQueryUGCRequest"})
            NativeLibrary.GetExport(native,"SteamAPI_ISteamUGC_"+method);
        if(App.m_AppId!=294100||!Environment.Is64BitProcess)throw new IOException("需要 64 位 Steam 接口");
        foreach(var method in typeof(SteamPublisher).GetMethods(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.DeclaredOnly))
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
    }
    public SteamPublisher(){
        if(!SteamAPI.Init())throw new IOException("Steam 初始化失败，请先使用拥有 RimWorld 的账号登录桌面客户端，并检查游戏安装。");
    }
    public void Dispose()=>SteamAPI.Shutdown();
    static void Require(bool success,string message){
        if(!success)throw new IOException(message);
    }
    static void Result(EResult result,string step)=>Require(result==EResult.k_EResultOK,step+" · Steam "+result);
    static T Wait<T>(SteamAPICall_t call,string step,int seconds=60) where T:struct{
        Require(call.m_SteamAPICall!=0,step+" 未能发起");
        bool complete=false,error=false;
        T value=default;
        using var callback=CallResult<T>.Create((item,failed)=>{value=item;error=failed;complete=true;});
        callback.Set(call);
        var watch=Stopwatch.StartNew();
        while(!complete){
            if(watch.Elapsed.TotalSeconds>seconds)throw new IOException(step+" 超时，结果未知。请先检查工坊，避免重复提交。");
            SteamAPI.RunCallbacks();
            Thread.Sleep(40);
        }
        Require(!error,step+" 通信中断，请检查工坊实际状态");
        return value;
    }
    static RemoteItem Query(ulong id,ulong owner,bool children){
        var handle=SteamUGC.CreateQueryUGCDetailsRequest([new PublishedFileId_t(id)],1);
        Require(handle!=UGCQueryHandle_t.Invalid,"无法查询工坊 "+id);
        try{
            if(children)Require(SteamUGC.SetReturnChildren(handle,true),"无法读取项目依赖");
            var query=Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(handle),"查询 "+id);
            Result(query.m_eResult,"查询 "+id);
            Require(query.m_unNumResultsReturned==1,"工坊项目不可用 "+id);
            Require(SteamUGC.GetQueryUGCResult(handle,0,out var d),"无法读取工坊信息 "+id);
            Result(d.m_eResult,"读取 "+id);
            Require(d.m_nPublishedFileId.m_PublishedFileId==id&&d.m_nConsumerAppID==App&&!d.m_bBanned&&
                d.m_eFileType==EWorkshopFileType.k_EWorkshopFileTypeCommunity,"项目不可用或并非 RimWorld 模组 "+id);
            if(children)Require(d.m_ulSteamIDOwner==owner,"当前 Steam 账号不是此工坊项目的所有者 "+id);
            var ids=new PublishedFileId_t[children?d.m_unNumChildren:0];
            if(ids.Length>0)Require(SteamUGC.GetQueryUGCChildren(handle,0,ids,(uint)ids.Length),"无法读取依赖 "+id);
            return new(owner,d.m_rgchTitle,(int)d.m_eVisibility,ids.Select(x=>x.m_PublishedFileId).ToArray());
        }finally{SteamUGC.ReleaseQueryUGCRequest(handle);}
    }
    public RemoteItem Inspect(UploadRequest request){
        Require(SteamUtils.GetAppID()==App&&SteamUser.BLoggedOn(),"请先登录 Steam 并检查 RimWorld 安装");
        ulong account=SteamUser.GetSteamID().m_SteamID;
        RemoteItem current=request.Id==0?new(account,"新建私人项目",2,[]):Query(request.Id,account,true);
        foreach(ulong dep in request.Add(current))Query(dep,account,false);
        return current;
    }
    public (ulong Id,bool Agreement) Create(){
        var created=Wait<CreateItemResult_t>(SteamUGC.CreateItem(App,EWorkshopFileType.k_EWorkshopFileTypeCommunity),"创建项目");
        Result(created.m_eResult,"创建项目");
        return (created.m_nPublishedFileId.m_PublishedFileId,created.m_bUserNeedsToAcceptWorkshopLegalAgreement);
    }
    public bool Submit(ulong id,string language,Listing? page,string content,string image,int visibility,string note){
        var update=SteamUGC.StartItemUpdate(App,new PublishedFileId_t(id));
        Require(update!=UGCUpdateHandle_t.Invalid,"无法启动工坊更新");
        if(page!=null){
            Require(SteamUGC.SetItemUpdateLanguage(update,language),"不支持的 Steam 语言 "+language);
            if(!string.IsNullOrWhiteSpace(page.Title))Require(SteamUGC.SetItemTitle(update,page.Title),"设置标题失败");
            Require(SteamUGC.SetItemDescription(update,page.Description),"设置描述失败");
        }
        if(content!="")Require(SteamUGC.SetItemContent(update,content),"设置上传目录失败");
        if(image!="")Require(SteamUGC.SetItemPreview(update,image),"设置预览图失败");
        if(visibility>=0)Require(SteamUGC.SetItemVisibility(update,(ERemoteStoragePublishedFileVisibility)visibility),"设置可见性失败");
        var result=Wait<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update,note),"提交 "+language,900);
        Result(result.m_eResult,"提交 "+language);
        Require(result.m_nPublishedFileId.m_PublishedFileId==id,"提交回执 ID 不匹配，请核对工坊");
        return result.m_bUserNeedsToAcceptWorkshopLegalAgreement;
    }
    public void Dependency(ulong id,ulong child,bool add){
        PublishedFileId_t parentId=new(id),childId=new(child);
        if(add){
            var result=Wait<AddUGCDependencyResult_t>(SteamUGC.AddDependency(parentId,childId),"添加依赖 "+child);
            Result(result.m_eResult,"添加依赖 "+child);
        }else{
            var result=Wait<RemoveUGCDependencyResult_t>(SteamUGC.RemoveDependency(parentId,childId),"移除依赖 "+child);
            Result(result.m_eResult,"移除依赖 "+child);
        }
    }
}
