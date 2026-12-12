using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

// Both local commands and model replies produce data only. The UI shows Preview
// and requests confirmation before it calls Execute with that same plan.
internal static class IslandOfficeAgent {
    const int MaxRequest=32000,MaxReply=65000,MaxRows=200,MaxColumns=24;
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static readonly Regex Command=new Regex(
        @"\A(?:请\s*)?(?:帮我\s*|给我\s*|为我\s*)?(?:新建|创建|生成|制作|做|建|写|整理成|导出为|保存为|记录|添加|列出|列)" +
        @"\s*(?:一?[个份张篇]\s*)?(?<kind>word(?:\s*文档)?|文档|excel(?:\s*表格?)?|表格|待办(?:事项|清单)?|任务清单|清单)" +
        @"[ \t]*(?<title>[^：:\r\n]{0,80})[：:\n](?<text>.+)\z",
        RegexOptions.Singleline|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Number=new Regex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?\z");
    static readonly Regex FileSymbols=new Regex(@"[^\p{L}\p{N}\p{M}()（） _-]+");
    static readonly Regex UnsafeText=new Regex(@"[\u202A-\u202E\u2066-\u2069]");
    static readonly Regex ExcelEscape=new Regex("_[xX][0-9a-fA-F]{4}_");

    internal static string Prompt(string question){
        return "为下面的办公需求拟一份可预览的文件内容。只能回复一个 JSON 对象，按需求选其中一种格式。\n"+
            "Word 文档 {\"type\":\"word\",\"title\":\"标题\",\"content\":\"第一段\\n第二段\"}\n"+
            "Excel 表格 {\"type\":\"excel\",\"title\":\"表名\",\"rows\":[[\"项目\",\"金额\"],[\"示例\",120]]}\n"+
            "待办清单 {\"type\":\"todo\",\"title\":\"标题\",\"items\":[\"任务一\",\"任务二\"]}\n"+
            "表格首行是表头，每行列数一致。最多 200 行、24 列。只写纯文本或数字，不能指定路径、脚本或公式。"+
            "资料不足时保留待填项，不编造事实。不要声称已执行。需求无法用上述文件完成时，用普通文字说明。\n\n"+question;
    }

    // Only take a local shortcut if the user supplied actual content after
    // a separator. Open-ended drafting requests should go to the chosen model.
    internal static Plan Local(string question){
        if(String.IsNullOrWhiteSpace(question)||question.Length>MaxRequest)return null;
        var parsed=Command.Match(Normalize(question).Trim());
        if(!parsed.Success)return null;
        string kind=parsed.Groups["kind"].Value.ToLowerInvariant();
        string name=parsed.Groups["title"].Value.Trim(' ','\t','《','》','「','」','“','”');
        string text=parsed.Groups["text"].Value.Trim();
        if(kind.StartsWith("word",StringComparison.Ordinal)||kind=="文档")
            return Word(name.Length==0?"新建文档":name,text);
        if(kind.StartsWith("excel",StringComparison.Ordinal)||kind=="表格")
            return Sheet(name.Length==0?"工作表":name,Delimited(text),false);
        return Todo(name.Length==0?"待办清单":name,text.Split(new[]{'\n','、','；',';','，',','},StringSplitOptions.RemoveEmptyEntries));
    }

    static string[][] Delimited(string text){
        var rows=new List<string[]>();
        var row=new List<string>();
        var cell=new StringBuilder();
        bool quoted=false;
        char separator=text.Contains("\t")?'\t':text.Contains("|")?'|':',';
        for(int i=0;i<=text.Length;i++){
            char c=i==text.Length?'\n':text[i];
            if(c=='"'){
                if(quoted&&i+1<text.Length&&text[i+1]=='"'){cell.Append('"');i++;}
                else if(quoted||cell.Length==0)quoted=!quoted;
                else cell.Append(c);
                continue;
            }
            bool end=c=='\n'||c==';'||c=='；';
            if(quoted||!end&&c!=separator&&!(separator==','&&c=='，')){cell.Append(c);continue;}
            row.Add(cell.ToString().Trim());cell.Clear();
            if(row.Count>MaxColumns)return null;
            if(end){
                if(row.Count>1||row[0].Length>0)rows.Add(row.ToArray());
                if(rows.Count>MaxRows)return null;
                row.Clear();
            }
        }
        return quoted?null:rows.ToArray();
    }

    // Decode into a bounded JSON data tree. No CLR type resolution, file
    // names, executable directives or unknown/duplicate fields are accepted.
    internal static Plan Propose(string reply){
        if(String.IsNullOrWhiteSpace(reply)||reply.Length>MaxReply)return null;
        string value=reply.Trim();
        if(value.StartsWith("```",StringComparison.Ordinal)&&value.EndsWith("```",StringComparison.Ordinal)){
            int split=value.IndexOf('\n');
            if(split<3||split>=value.Length-3)return null;
            string tag=value.Substring(3,split-3).Trim();
            if(tag.Length!=0&&!String.Equals(tag,"json",StringComparison.OrdinalIgnoreCase))return null;
            value=value.Substring(split+1,value.Length-split-4).Trim();
        }
        if(!value.StartsWith("{",StringComparison.Ordinal)||!value.EndsWith("}",StringComparison.Ordinal))return null;
        try{
            var limits=new XmlDictionaryReaderQuotas{MaxDepth=6,MaxStringContentLength=MaxRequest,MaxNameTableCharCount=256};
            var tree=new XmlDocument{XmlResolver=null,PreserveWhitespace=true};
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(new UTF8Encoding(false,true).GetBytes(value),limits))
                tree.Load(reader);
            var root=tree.DocumentElement;
            if(!OfType(root,"object")||root.ChildNodes.Count!=3)return null;
            var kind=Text(root["type"],false);
            var title=Text(root["title"],false);
            if(kind=="word")return Word(title,Text(root["content"],false));
            var data=root[kind=="todo"?"items":"rows"];
            if(!OfType(data,"array")||data.ChildNodes.Count>MaxRows)return null;
            if(kind=="todo")return Todo(title,data.ChildNodes.Cast<XmlElement>().Select(n=>Text(n,false)).ToArray());
            if(kind!="excel")return null;
            var rows=new List<string[]>();
            foreach(XmlElement row in data.ChildNodes){
                if(!OfType(row,"array")||row.ChildNodes.Count>MaxColumns)return null;
                rows.Add(row.ChildNodes.Cast<XmlElement>().Select(n=>Text(n,true)).ToArray());
            }
            return Sheet(title,rows.ToArray(),false);
        }catch(XmlException){return null;}
        catch(ArgumentException){return null;}
        catch(FormatException){return null;}
        catch(InvalidCastException){return null;}
    }
    static bool OfType(XmlElement e,string type){
        return e!=null&&e.Attributes.Count==1&&e.GetAttribute("type")==type;
    }
    static string Text(XmlElement e,bool numeric){
        if(OfType(e,"string")||numeric&&OfType(e,"number"))return Normalize(e.InnerText);
        return null;
    }
    static string Normalize(string text){return text.Replace("\r\n","\n").Replace('\r','\n');}
    static bool Valid(string s,int limit){
        if(s==null||s.Length>limit||UnsafeText.IsMatch(s))return false;
        try{XmlConvert.VerifyXmlChars(s);return true;}catch(XmlException){return false;}
    }
    static bool TitleValid(string name){
        return !String.IsNullOrWhiteSpace(name)&&Valid(name,80)&&name.IndexOfAny(new[]{'\n','\t','/','\\',':'})<0;
    }
    static Plan Word(string name,string text){
        if(!TitleValid(name)||String.IsNullOrWhiteSpace(text)||!Valid(text,MaxRequest))return null;
        var paragraphs=Normalize(text).Split('\n');
        if(paragraphs.Length>500)return null;
        return new Plan(name.Trim(),paragraphs,null,"Word 文档 · "+text.Length+" 字符");
    }
    static Plan Todo(string name,string[] tasks){
        if(tasks.Length==0||tasks.Length>=MaxRows)return null;
        var rows=new List<string[]>{new[]{"序号","待办事项","进度","完成日期","备注"}};
        foreach(var task in tasks){
            if(String.IsNullOrWhiteSpace(task))return null;
            rows.Add(new[]{rows.Count.ToString(Invariant),task.Trim(),"待办","",""});
        }
        return Sheet(name,rows.ToArray(),true);
    }
    static Plan Sheet(string name,string[][] rows,bool tasks){
        if(!TitleValid(name)||rows==null||rows.Length==0||rows.Length>MaxRows)return null;
        int columns=rows[0].Length;
        if(columns==0||columns>MaxColumns||rows[0].Any(String.IsNullOrWhiteSpace))return null;
        foreach(var row in rows)if(row.Length!=columns||row.Any(s=>!Valid(s,2048)))return null;
        return new Plan(name.Trim(),null,rows,tasks?"Excel 清单 · "+(rows.Length-1)+" 项":
            "Excel 表格 · "+rows.Length+" 行 × "+columns+" 列");
    }

    internal sealed class Plan {
        readonly string[] paragraphs;
        readonly string[][] rows;
        readonly string fileName;
        int used;
        internal string Title {get;private set;}
        internal string Summary {get;private set;}
        internal string Preview {get;private set;}
        internal Plan(string name,string[] lines,string[][] table,string summary){
            Title=name;paragraphs=lines;rows=table;Summary=summary;
            var slug=FileSymbols.Replace(name," ").Trim();
            if(slug.Length>38)slug=slug.Substring(0,38).TrimEnd();
            fileName=DateTime.Now.ToString("yyyyMMdd-HHmmss",Invariant)+(slug.Length>0?" "+slug:"")+
                (table==null?".docx":".xlsx");
            string content=table==null?String.Join("\n",lines):String.Join("\n",table.Select(r=>String.Join("  │  ",r)));
            Preview=Title+"\n"+content+"\n\n同名时自动编号，保留原文件。\n将新建到 文档\\Chino 办公\\"+fileName;
        }
        internal string Save(){
            if(Interlocked.Exchange(ref used,1)!=0)throw new InvalidOperationException("这份计划已执行。");
            using(var buffer=new MemoryStream()){
                using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true)){
                    if(rows==null)WriteWord(zip,Title,paragraphs);else WriteExcel(zip,rows);
                }
                var destination=Destination();
                for(int i=1;i<=99;i++){
                    string name=i==1?fileName:Path.GetFileNameWithoutExtension(fileName)+" ("+i+")"+Path.GetExtension(fileName);
                    string path=Path.Combine(destination,name);
                    FileStream output;
                    try{output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
                    catch(IOException e){
                        int code=e.HResult&0xffff;
                        if(code==80||code==183)continue;
                        throw;
                    }
                    using(output){buffer.Position=0;buffer.CopyTo(output);output.Flush(true);}
                    return path;
                }
                throw new IOException("同名文件过多，请修改标题。");
            }
        }
    }
    internal static string Execute(Plan confirmed){
        if(confirmed==null)throw new ArgumentNullException("confirmed");
        return confirmed.Save();
    }
#if CHINO_OFFICE_TEST
    internal static string FixtureDocuments;
#endif
    static string Destination(){
#if CHINO_OFFICE_TEST
        string documents=FixtureDocuments;
#else
        string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify);
#endif
        if(String.IsNullOrEmpty(documents)||documents.Length<3||documents[1]!=':'||documents[2]!='\\')
            throw new IOException("请先设置本机文档目录。");
        var root=new DirectoryInfo(documents);
        if(new DriveInfo(root.Root.FullName).DriveType!=DriveType.Fixed)throw new IOException("仅支持本机文档目录。");
        var chain=new Stack<DirectoryInfo>();
        for(var p=root;p!=null;p=p.Parent)chain.Push(p);
        foreach(var p in chain)
            if((p.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("不支持重定向的文档目录。");
        var dir=Directory.CreateDirectory(Path.Combine(root.FullName,"Chino 办公"));
        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("办公目录不能是链接。");
        return dir.FullName;
    }

    const string Office="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string SheetNS="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static string Escape(string value){return SecurityElement.Escape(value);}
    static void Part(ZipArchive zip,string path,string xml){
        using(var stream=zip.CreateEntry(path,CompressionLevel.Optimal).Open())
        using(var writer=new StreamWriter(stream,new UTF8Encoding(false,true))){
            writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            writer.Write(xml);
        }
    }
    static string Mime(string part,string type){
        return "<Override PartName='/"+part+"' ContentType='application/vnd.openxmlformats-officedocument."+type+"+xml'/>";
    }
    static void Relations(ZipArchive zip,string path,string entries){
        Part(zip,path,"<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>"+entries+"</Relationships>");
    }
    static void Root(ZipArchive zip,string main,string types){
        Part(zip,"[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>"+
            "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
            "<Default Extension='xml' ContentType='application/xml'/>"+types+"</Types>");
        Relations(zip,"_rels/.rels","<Relationship Id='rId1' Type='"+Office+"/officeDocument' Target='"+main+"'/>");
    }
    static void WriteWord(ZipArchive zip,string title,string[] paragraphs){
        Root(zip,"word/document.xml",Mime("word/document.xml","wordprocessingml.document.main"));
        var xml=new StringBuilder("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body>");
        bool heading=true;
        foreach(var text in new[]{title}.Concat(paragraphs)){
            xml.Append("<w:p><w:pPr>").Append(heading?"<w:keepNext/><w:spacing w:after='300'/>":
                "<w:spacing w:after='130' w:line='355' w:lineRule='auto'/>");
            xml.Append("</w:pPr><w:r><w:rPr><w:rFonts w:ascii='Calibri' w:hAnsi='Calibri' w:eastAsia='Microsoft YaHei'/>");
            xml.Append(heading?"<w:b/><w:color w:val='115268'/><w:sz w:val='40'/>":"<w:color w:val='23394A'/><w:sz w:val='23'/>");
            xml.Append("</w:rPr><w:t xml:space='preserve'>").Append(Escape(text).Replace("\t","</w:t><w:tab/><w:t xml:space='preserve'>"));
            xml.Append("</w:t></w:r></w:p>");
            heading=false;
        }
        xml.Append("<w:sectPr><w:pgSz w:w='11906' w:h='16838'/><w:pgMar w:top='1440' w:right='1440' w:bottom='1440' "+
            "w:left='1440' w:header='720' w:footer='720' w:gutter='0'/></w:sectPr></w:body></w:document>");
        Part(zip,"word/document.xml",xml.ToString());
    }
    static void WriteExcel(ZipArchive zip,string[][] rows){
        Root(zip,"xl/workbook.xml",Mime("xl/workbook.xml","spreadsheetml.sheet.main")+
            Mime("xl/styles.xml","spreadsheetml.styles")+Mime("xl/worksheets/sheet1.xml","spreadsheetml.worksheet"));
        Relations(zip,"xl/_rels/workbook.xml.rels","<Relationship Id='rId1' Type='"+Office+"/worksheet' Target='worksheets/sheet1.xml'/>"+
            "<Relationship Id='rId2' Type='"+Office+"/styles' Target='styles.xml'/>");
        Part(zip,"xl/workbook.xml","<workbook xmlns='"+SheetNS+"' xmlns:r='"+Office+
            "'><sheets><sheet name='明细' sheetId='1' r:id='rId1'/></sheets></workbook>");
        Part(zip,"xl/styles.xml",Styles);
        var xml=new StringBuilder("<worksheet xmlns='"+SheetNS+"'><sheetViews><sheetView showGridLines='0' workbookViewId='0'>"+
            "<pane ySplit='1' topLeftCell='A2' activePane='bottomLeft' state='frozen'/></sheetView></sheetViews>"+
            "<sheetFormatPr defaultRowHeight='22'/><cols>");
        int columns=rows[0].Length;
        var widths=new int[columns];
        for(int c=0;c<columns;c++){
            int widest=rows.Max(r=>Width(r[c]));
            widths[c]=Math.Min(52,Math.Max(14,widest+5));
            xml.AppendFormat(Invariant,"<col min='{0}' max='{0}' width='{1}' customWidth='1'/>",c+1,widths[c]);
        }
        xml.Append("</cols><sheetData>");
        for(int r=0;r<rows.Length;r++){
            int lines=1;
            for(int c=0;c<columns;c++){
                int wrap=widths[c]-(r==0?4:2);
                lines=Math.Max(lines,rows[r][c].Split('\n').Sum(s=>Math.Max(1,(Width(s)+wrap-1)/wrap)));
            }
            xml.AppendFormat(Invariant,"<row r='{0}' ht='{1}' customHeight='1'>",r+1,Math.Min(400,16*lines+(r==0?12:6)));
            for(int c=0;c<columns;c++){
                string value=rows[r][c];
                xml.AppendFormat(Invariant,"<c r='{0}{1}' s='{2}'", (char)('A'+c),r+1,r==0?1:r%2==0?2:0);
                // Only simple short decimal literals become numbers. No input is
                // ever written to an Excel formula, relationship or executable part.
                if(r>0&&value.Length<=15&&Number.IsMatch(value))xml.Append("><v>").Append(value).Append("</v></c>");
                else xml.Append(" t='inlineStr'><is><t xml:space='preserve'>")
                    .Append(Escape(ExcelEscape.Replace(value,m=>"_x005F_"+m.Value.Substring(1)))).Append("</t></is></c>");
            }
            xml.Append("</row>");
        }
        xml.AppendFormat(Invariant,"</sheetData><autoFilter ref='A1:{0}{1}'/></worksheet>",(char)('A'+columns-1),rows.Length);
        Part(zip,"xl/worksheets/sheet1.xml",xml.ToString());
    }
    static int Width(string value){return value.Sum(c=>c>255?2:1);}
    const string Styles="<styleSheet xmlns='"+SheetNS+"'>"+
        "<fonts count='2'><font><sz val='11'/><color rgb='FF23394A'/><name val='Microsoft YaHei'/></font>"+
        "<font><b/><sz val='11'/><color rgb='FFFFFFFF'/><name val='Microsoft YaHei'/></font></fonts>"+
        "<fills count='4'><fill><patternFill patternType='none'/></fill><fill><patternFill patternType='gray125'/></fill>"+
        "<fill><patternFill patternType='solid'><fgColor rgb='FF115268'/></patternFill></fill>"+
        "<fill><patternFill patternType='solid'><fgColor rgb='FFEEF5F7'/></patternFill></fill></fills>"+
        "<borders count='1'><border/></borders><cellStyleXfs count='1'><xf numFmtId='0' fontId='0' fillId='0' borderId='0'/></cellStyleXfs>"+
        "<cellXfs count='3'><xf numFmtId='0' fontId='0' fillId='0' borderId='0' xfId='0' applyAlignment='1'><alignment wrapText='1' vertical='center'/></xf>"+
        "<xf numFmtId='0' fontId='1' fillId='2' borderId='0' xfId='0' applyFont='1' applyFill='1' applyAlignment='1'><alignment wrapText='1' vertical='center'/></xf>"+
        "<xf numFmtId='0' fontId='0' fillId='3' borderId='0' xfId='0' applyFill='1' applyAlignment='1'><alignment wrapText='1' vertical='center'/></xf></cellXfs>"+
        "<cellStyles count='1'><cellStyle name='Normal' xfId='0' builtinId='0'/></cellStyles></styleSheet>";
}
