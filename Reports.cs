namespace Rimzh;
static class Reports
{
    static string Note(string value){
        while(value.Contains("--"))value=value.Replace("--","- -");
        return " "+value.ReplaceLineEndings(@"\n")+" ";
    }
    public static void Export(Result r){
        Save(Path.Combine(r.Output,"review.json"),JsonSerializer.Serialize(r.Rows,Json));
        foreach(var group in r.Rows.Where(x=>x.Kind is "缺译" or "TODO" or "原文变更")
            .GroupBy(x=>(x.Source,x.Lang,Category:x.Kind=="原文变更"?"原文变更":"待翻译",Type:x.Key[..x.Key.LastIndexOf('/')]))){
            var g=group.Key;
            var doc=new List<string>();
            string folder=Path.Combine(r.Output,g.Source,g.Category,IdOf(g.Lang));
            foreach(var row in group.OrderBy(x=>x.Key,StringComparer.Ordinal)){
                if(row.Area=="Strings"){
                    string path=Path.Combine(folder,string.Join("/",row.Key.Split('/').Select(Safe)));
                    if(!Path.GetFullPath(path).StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
                    Save(path,row.Current);continue;
                }
                try{System.Xml.XmlConvert.VerifyNCName(row.Name);}catch(System.Xml.XmlException){continue;}
                if(row.Kind=="原文变更")doc.Add("  "+new XComment(Note("OLD EN: "+row.Old)));
                doc.Add("  "+new XComment(Note("EN: "+row.Current)));
                doc.Add("  "+XmlFile.Translation(row,row.Chinese.Length==0?XmlFile.DefaultText(row):row.Chinese));
            }
            if(doc.Count>0)Save(Path.Combine(folder,string.Join("/",g.Type.Split('/').Select(Safe)),"Rimzh.xml"),
                ("<LanguageData>\n"+string.Join("\n",doc)+"\n</LanguageData>").ReplaceLineEndings());
        }
    }
}
