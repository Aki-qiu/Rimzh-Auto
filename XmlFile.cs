using System.Xml;
namespace Rimzh;

// Parse for identity and position. Splice only the original source spans.
sealed class XmlFile
{
    readonly Encoding codec;
    readonly byte[] bom;
    readonly XDocument doc;
    readonly int[] lines;
    public readonly string Text;
    public readonly string NL;
    public XElement Root=>doc.Root!;
    public XmlFile(byte[]? input,bool language=true){
        input??=Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<LanguageData>\r\n</LanguageData>\r\n");
        (codec,bom)=input switch{
            [0xFF,0xFE,..]=>((Encoding)new UnicodeEncoding(false,false,true),input[..2]),
            [0xFE,0xFF,..]=>(new UnicodeEncoding(true,false,true),input[..2]),
            [0xEF,0xBB,0xBF,..]=>(new UTF8Encoding(false,true),input[..3]),
            _=>(new UTF8Encoding(false,true),Array.Empty<byte>())
        };
        Text=codec.GetString(input,bom.Length,input.Length-bom.Length);
        NL=Text.Contains("\r\n")?"\r\n":Text.Contains('\r')&&!Text.Contains('\n')?"\r":"\n";
        doc=XDocument.Parse(Text,LoadOptions.PreserveWhitespace|LoadOptions.SetLineInfo);
        if(doc.DocumentType!=null||language&&Root.Name!="LanguageData")throw new InvalidDataException("仅支持普通 LanguageData XML");
        if(doc.Declaration?.Encoding is string enc&&Encoding.GetEncoding(enc).CodePage!=codec.CodePage)throw new IOException("声明编码与文件编码不符");
        lines=[0,..Regex.Matches(Text,@"\r\n|\r|\n").Select(m=>m.Index+m.Length)];
    }
    public byte[] Encode(string s)=>[..bom,..codec.GetBytes(s)];
    public static string Normalize(string text)=>text.ReplaceLineEndings("\n").Replace(@"\n","\n").Trim();
    public int Start(XObject node){
        var pos=(IXmlLineInfo)node;
        int offset=lines[pos.LineNumber-1]+pos.LinePosition-1;
        if(node is XComment){
            var i=Text.LastIndexOf("<!--",Math.Min(offset+2,Text.Length-1),StringComparison.Ordinal);
            if(i<0||i<offset-5)throw new IOException("无法定位注释");
            return i;
        }
        if(offset<=0||Text[offset-1]!='<')throw new IOException("无法定位 XML 节点");
        return offset-1;
    }
    public static int Line(XElement element)=>((IXmlLineInfo)element).LineNumber;
    public XElement? Find(string key){
        XmlConvert.VerifyNCName(key);
        var matches=Root.Elements(key).Take(2).ToArray();
        return matches.Length>1?throw new IOException("翻译键重复 "+key):matches.SingleOrDefault();
    }
    public string Indent(XObject node){
        int offset=Start(node);
        var s=Text[lines[((IXmlLineInfo)node).LineNumber-1]..offset];
        return string.IsNullOrWhiteSpace(s)?s:"  ";
    }
    static XComment? EN(XElement e){
        var prior=e.NodesBeforeSelf().LastOrDefault(n=>n is not XText t||!string.IsNullOrWhiteSpace(t.Value));
        return prior is XComment c&&Regex.IsMatch(c.Value,@"^\s*EN\s*:",RegexOptions.IgnoreCase)?c:null;
    }
    static string Note(string s){
        s=s.ReplaceLineEndings(@"\n");
        while(s.Contains("--"))s=s.Replace("--","- -");
        return "<!-- EN: "+s+" -->";
    }
    // In element text a greater-than sign is legal except at the end of "]]>".
    static string Escape(string text){
        XmlConvert.VerifyXmlChars(text);
        return text.IndexOfAny(['<','&'])>=0||text.Contains("]]>",StringComparison.Ordinal)
            ?new XCData(text).ToString(SaveOptions.DisableFormatting):text;
    }
    static string Canonical(XElement e){
        var copy=new XElement(e);
        foreach(var node in copy.DescendantNodes().OfType<XCData>().ToArray())node.ReplaceWith(new XText(node.Value));
        return copy.ToString(SaveOptions.DisableFormatting);
    }
    static string Note(Change row,string nl,string indent){
        if(!Rules(row.Name))return Note(row.Current);
        var body=string.Join(nl,row.Current.Split('\n').Select(line=>indent+"  <li>"+line+"</li>"));
        while(body.Contains("--"))body=body.Replace("--","- -");
        return "<!-- EN:"+nl+body+nl+indent+"-->";
    }
    public static bool Rules(string key)=>key.EndsWith(".rulesStrings",StringComparison.Ordinal);
    public static string RuleText(XElement e)=>string.Join("\n",e.Elements("li").Select(x=>x.Value.ReplaceLineEndings(@"\n")));
    public static string DefaultText(Change row){
        if(!Rules(row.Name))return "TODO";
        return string.Join("\n",row.Current.Split('\n').Select(line=>{
            int split=line.IndexOf("->",StringComparison.Ordinal)+2;
            if(split<=1)throw new IOException("规则缺少 -> "+row.Key);
            string rhs=line[split..];
            return Regex.IsMatch(rhs,@"^(?:\s|\[[^\]]+\])*$")?line:line[..split]+"TODO "+rhs;
        }));
    }
    public static string Translation(Change row,string value){
        string name=XmlConvert.VerifyNCName(row.Name);
        string body=Rules(name)?"\n"+string.Join("\n",value.ReplaceLineEndings("\n").Split('\n')
            .Select(line=>"    <li>"+Escape(line)+"</li>"))+"\n  ":Escape(value);
        return "<"+name+">"+body+"</"+name+">";
    }
    // A literal closing tag inside CDATA is text. Locate the real end tag without truncating it.
    int EndTag(int from,string name){
        for(int i=from;i<Text.Length;){
            int p=Text.IndexOf('<',i);
            if(p<0)break;
            var tail=Text.AsSpan(p);
            if(tail.StartsWith("</"+name)&&tail[name.Length+2] is '>' or ' ' or '\t' or '\n' or '\r')return p;
            string end=tail.StartsWith("<![CDATA[")?"]]>":tail.StartsWith("<!--")?"-->":">";
            i=Text.IndexOf(end,p,StringComparison.Ordinal);
            if(i<0)break;
            i+=end.Length;
        }
        throw new IOException("找不到结束标签 "+name);
    }
    int OpeningEnd(XElement e){
        char quote='\0';
        for(int i=Start(e)+1;i<Text.Length;i++){
            char c=Text[i];
            if(quote!='\0'){if(c==quote)quote='\0';continue;}
            if(c=='>')return i;
            if(c is '\'' or '"')quote=c;
        }
        throw new IOException("找不到起始标签末尾 "+e.Name);
    }
    public int Close=>Text.LastIndexOf("</"+Root.Name,StringComparison.Ordinal);
    public byte[] Patch(IEnumerable<Change> rows,string? manual=null){
        var edits=new List<(int Start,int End,string Content)>();
        var add=new StringBuilder();
        var touched=new Dictionary<string,string>();
        string padding=Root.Elements().FirstOrDefault() is XElement first?Indent(first):"  ";
        foreach(var row in rows){
            var e=Find(row.Name);
            bool rules=Rules(row.Name);
            string RenderRules(string value){
                var lines=value.ReplaceLineEndings("\n").Split('\n');
                static string Prefix(string rule){
                    int j=rule.IndexOf("->",StringComparison.Ordinal);
                    if(j<=0)throw new IOException("每行应为一条完整的规则，保留 ->");
                    return rule[..j];
                }
                if(!lines.Select(Prefix).SequenceEqual(row.Current.Split('\n').Select(Prefix)))
                    throw new IOException("规则名、条件或顺序与当前原文不同，请核对");
                return NL+string.Join(NL,lines.Select(line=>padding+"  <li>"+Escape(line)+"</li>"))+NL+padding;
            }
            if(e?.HasElements==true&&!rules)throw new IOException("复杂 XML 请使用 VS Code");
            if(e==null){
                if(row.TranslationFile!=""||manual==null&&row.Kind!="缺译")throw new IOException("目标键已消失 "+row.Name);
                string value=manual??DefaultText(row);
                add.Append(padding).Append(Note(row,NL,padding)).Append(NL).Append(padding)
                    .Append('<').Append(row.Name).Append('>').Append(rules?RenderRules(value):Escape(value))
                    .Append("</").Append(row.Name).Append('>').Append(NL);
                touched.Add(row.Name,value);
                continue;
            }
            if(row.TranslationFile==""||(rules?RuleText(e):Normalize(e.Value))!=row.Chinese)throw new IOException("同键内容已改变 "+row.Name+"，请刷新后比较");
            if(manual==null||row.Comment!=null&&row.Comment!=row.Current){
                var comment=EN(e)??throw new IOException("缺少 EN 注释 "+row.Name);
                var start=Start(comment);
                int end=Text.IndexOf("-->",start,StringComparison.Ordinal)+3;
                if(end<start)throw new IOException("无效的注释");
                edits.Add((start,end,Note(row,NL,padding)));
                if(manual==null){
                    touched.Add(row.Name,rules?RuleText(e):e.Value);
                    // Change only character data in the selected key. Never flatten child tags.
                    foreach(var leaf in e.DescendantsAndSelf().Where(n=>!n.IsEmpty&&!n.HasElements&&n.Nodes().All(t=>t is XText))){
                        if(leaf.Value.IndexOfAny(['<','>','&'])<0&&!leaf.Nodes().Any(t=>t is XCData))continue;
                        int valueStart=OpeningEnd(leaf)+1;
                        edits.Add((valueStart,EndTag(valueStart,leaf.Name.LocalName),Escape(leaf.Value.ReplaceLineEndings(NL))));
                    }
                }
            }
            if(manual!=null){
                int i=OpeningEnd(e);
                if(rules?e.Nodes().Any(n=>n is not XElement {Name.LocalName:"li",HasAttributes:false,HasElements:false}&&!(n is XText space&&string.IsNullOrWhiteSpace(space.Value)))||
                    e.Elements().Any(li=>li.Nodes().Any(n=>n is not XText)):e.Nodes().Any(n=>n is not XText))
                    throw new IOException("包含内嵌注释或混合内容，请使用 VS Code");
                string value=manual.ReplaceLineEndings(rules||e.Value.Contains('\n')?NL:@"\n");
                string encoded=rules?RenderRules(value):Escape(value);
                if(e.IsEmpty)edits.Add((i-1,i+1,">"+encoded+"</"+row.Name+">"));
                else edits.Add((i+1,EndTag(i+1,row.Name),encoded));
                touched.Add(row.Name,value);
            }
        }
        if(add.Length>0){
            int p=Close;
            if(Root.IsEmpty){
                int end=Text.IndexOf("/>",Start(Root),StringComparison.Ordinal);
                edits.Add((end,end+2,">"+NL+add+"</LanguageData>"));
            }else{
                while(p>0&&Text[p-1] is ' ' or '\t')p--;
                if(p<1)throw new IOException("无效 XML 末尾");
                edits.Add((p,p,(Text[p-1] is '\n' or '\r'?"":NL)+add));
            }
        }
        string result=Text;
        foreach(var edit in edits.OrderByDescending(x=>x.Start))result=result[..edit.Start]+edit.Content+result[edit.End..];
        byte[] output=Encode(result);
        var check=new XmlFile(output);
        foreach(var (key,value) in touched)
            if(Rules(key)?RuleText(check.Find(key)!)!=value.ReplaceLineEndings("\n"):Normalize(check.Find(key)?.Value??"")!=Normalize(value))throw new IOException("写入验证失败 "+key);
        if(manual==null&&!Root.Elements().Select(Canonical)
            .SequenceEqual(check.Root.Elements().Take(Root.Elements().Count()).Select(Canonical)))
            throw new IOException("自动提取不能修改现有译文");
        return output;
    }
}
