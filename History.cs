using System.Runtime.InteropServices;
namespace Rimzh;

// One row per translation pack / game version / original. The review baseline
// is independent from the latest Git snapshot. All keys and text stay local.
sealed class History : IDisposable
{
    const string Lib="winsqlite3";
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open16([MarshalAs(UnmanagedType.LPWStr)]string path,out IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,Row? cb,IntPtr ctx,IntPtr error);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Row(IntPtr state,int count,IntPtr values,IntPtr columns);
    readonly IntPtr db;
    public History(string root){
        Directory.CreateDirectory(root);
        if(sqlite3_open16(Path.Combine(root,"review.sqlite"),out db)!=0)throw new IOException("无法打开复核数据库");
        Exec("CREATE TABLE IF NOT EXISTS baselines (id TEXT PRIMARY KEY, payload TEXT NOT NULL)");
    }
    void Exec(string query,Row? cb=null){
        if(sqlite3_exec(db,query,cb,IntPtr.Zero,IntPtr.Zero)!=0)
            throw new IOException(Marshal.PtrToStringUni(sqlite3_errmsg16(db)));
    }
    static string Q(string value)=>"'"+value.Replace("'","''")+"'";
    public Dictionary<string,string> Load(string id){
        string payload="{}";
        Exec($"SELECT payload FROM baselines WHERE id={Q(id)}",(_,_,values,_)=>{
            payload=Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values))!; return 0;
        });
        return JsonSerializer.Deserialize<Dictionary<string,string>>(payload)!;
    }
    public void Store(string id,Dictionary<string,string> values)=>
        Exec($"INSERT OR REPLACE INTO baselines VALUES ({Q(id)},{Q(JsonSerializer.Serialize(values,Json))})");
    public void Dispose()=>sqlite3_close(db);
}
