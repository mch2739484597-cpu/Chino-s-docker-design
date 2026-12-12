using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
#if CHINO_OPENXML
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
#endif
using Agent=IslandOfficeAgent;

internal static class IslandOfficeAgentTests {
    static int checks;
    static readonly List<string> Created=new List<string>();
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        checks++;
    }
    static string Save(Agent.Plan plan,string extension){
        var path=Agent.Execute(plan);
        Created.Add(path);
        Check(Path.GetDirectoryName(path)==Path.Combine(Agent.FixtureDocuments,"Chino 办公"),"wrong folder");
        Check(Path.GetExtension(path)==extension,"wrong file extension");
        using(var zip=new ZipArchive(File.OpenRead(path),ZipArchiveMode.Read)){
            Check(zip.Entries.Count==(extension==".docx"?3:6),"unexpected package entry");
            foreach(var file in zip.Entries){
                var xml=new XmlDocument{XmlResolver=null};
                using(var source=file.Open())xml.Load(source);
                Check(xml.SelectSingleNode("//*[local-name()='f' or local-name()='instrText' or @TargetMode='External']")==null,
                    "unexpected formula or external reference");
            }
        }
#if CHINO_OPENXML
        Validate(path,extension);
#endif
        return path;
    }
#if CHINO_OPENXML
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Validate(string path,string extension){
        using(var package=extension==".docx"?(OpenXmlPackage)WordprocessingDocument.Open(path,false):SpreadsheetDocument.Open(path,false)){
            var errors=new OpenXmlValidator().Validate(package).ToArray();
            if(errors.Length!=0)throw new Exception(String.Join("\n",errors.Select(e=>e.Path.XPath+" "+e.Description)));
        }
    }
#endif
    static XmlDocument Read(string path,string part){
        var xml=new XmlDocument{XmlResolver=null};
        using(var zip=new ZipArchive(File.OpenRead(path),ZipArchiveMode.Read))
        using(var file=zip.GetEntry(part).Open())xml.Load(file);
        return xml;
    }
    static void Run(){
        Check(Agent.Local("给我解释一下 Excel 的用法")==null,"ordinary chat");
        Check(Agent.Local("写一篇 Word 周报")==null,"open-ended model request");
        Check(Agent.Local("新建 Word ../出界：内容")==null,"unsafe title");
        Check(Agent.Local("创建 Excel 报表：A,B；1,2,3")==null,"ragged row");
        Check(Agent.Local("新建 Excel: x,y\n\"hello,world")==null,"unterminated quote");
        var word=Agent.Local("请帮我创建一份 Word 文档《会议纪要》：周五交付初稿\n预算 < 10000 & 保持进度");
        var excel=Agent.Local("创建 Excel 预算表：项目,金额；\"交通,差旅\",120；资料,0012；=1+1,-12.50");
        var todo=Agent.Local("新建待办清单：补合同、寄快递");
        Check(word!=null&&word.Title=="会议纪要"&&word.Preview.Contains("周五交付初稿"),"Word plan");
        Check(excel!=null&&excel.Preview.Contains("交通,差旅")&&excel.Preview.Contains("0012"),"Excel plan");
        Check(todo!=null&&todo.Summary.Contains("2 项"),"task plan");
        const string json="{\"type\":\"word\",\"title\":\"纪要\",\"content\":\"标题 <&> \\n中文 x 📝\"}";
        var answer=Agent.Propose("```json\n"+json+"\n```");
        Check(answer!=null&&answer.Preview.Contains("中文 x"),"fenced proposal");
        var table=Agent.Propose("{\"type\":\"excel\",\"title\":\"预算\",\"rows\":[[\"说明\",\"合计\"],[\"=1+1\",50]]}");
        Check(table!=null&&table.Preview.Contains("50"),"numeric cells");
        var items=Agent.Propose("{\"type\":\"todo\",\"title\":\"提醒\",\"items\":[\"核对报表\",\"准备材料\"]}");
        Check(items!=null&&items.Preview.Contains("核对报表"),"model task list");
        foreach(string bad in new[]{
            null,"",json+json,"hello\n"+json,"{",json.Replace("word","open"),json.Replace("纪要","..\\\\escape"),
            json.Replace("纪要","test\\u202Etxt"),json.Replace("纪要","run\\u0000"),json.Replace("纪要",new string('X',81)),
            json.Replace("纪要",new string('X',70000)),json.Replace("\"content\"","\"path\""),
            json.Replace("\"content\"","\"type\":\"word\",\"content\""),json.Replace("\"content\"","\"script\":\"xyz\",\"content\""),
            "{\"type\":\"word\",\"title\":\"x\",\"content\":{\"data\":\"x\"}}",
            "{\"type\":\"excel\",\"title\":\"x\",\"rows\":[[\"Name\"],[]]}",
            "{\"type\":\"excel\",\"title\":\"x\",\"rows\":[[\"Name\"],[null]]}",
            "{\"type\":\"todo\",\"title\":\"x\",\"items\":[true]}",
            "{\"type\":\"todo\",\"title\":\"x\",\"items\":[[[[[[\"test\"]]]]]]}",
            "{\"type\":\"todo\",\"title\":\"x\",\"items\":[]}"
        })Check(Agent.Propose(bad)==null,"malformed or unsafe reply accepted");
        Check(!Directory.EnumerateFileSystemEntries(Agent.FixtureDocuments).Any(),"side effects before confirmation");
        var doc=Save(word,".docx");
        var content=Read(doc,"word/document.xml");
        Check(content.InnerText.Contains("预算 < 10000 & 保持进度"),"word text");
        bool rejected=false;
        try{Agent.Execute(word);}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"same plan reused");
        Save(answer,".docx");
        var sheet=Save(excel,".xlsx");
        var grid=Read(sheet,"xl/worksheets/sheet1.xml");
        Check(grid.SelectSingleNode("//*[@r='A4' and @t='inlineStr']").InnerText=="=1+1","formula stored literally");
        Check(grid.SelectSingleNode("//*[@r='B3' and @t='inlineStr']").InnerText=="0012","leading zeros");
        Check(grid.SelectSingleNode("//*[@r='B2']/*[local-name()='v']").InnerText=="120","numbers");
        Save(table,".xlsx");Save(todo,".xlsx");Save(items,".xlsx");
        var copy=Agent.Local("创建 Word 文档 重名：文件二");
        string original=Path.Combine(Path.GetDirectoryName(doc),copy.Preview.Split('\n').Last().Split('\\').Last());
        File.WriteAllText(original,"原文件");Created.Add(original);
        var alternate=Save(copy,".docx");
        Check(original!=alternate&&File.ReadAllText(original)=="原文件","collision overwrote file");
        Check(Directory.EnumerateFiles(Path.GetDirectoryName(doc)).Count()==Created.Count,"unexpected files");
    }
    static int Main(string[] args){
#if CHINO_OPENXML
        var sdk=System.Reflection.Assembly.LoadFrom(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>e.Name==sdk.FullName?sdk:null;
#endif
        var temp=Path.Combine(Path.GetTempPath(),"ChinoOfficeTest-"+Guid.NewGuid().ToString("N"));
        Agent.FixtureDocuments=temp;
        Directory.CreateDirectory(temp);
        try{
            Run();
            Console.WriteLine("PASS {0} checks, 7 temporary documents, proposals, file isolation, formulas, conflicts",checks);
#if CHINO_OPENXML
            Console.WriteLine("PASS Microsoft Open XML schema validation on each Word and Excel package");
#endif
            return 0;
        }catch(Exception error){
            Console.Error.WriteLine(error);return 1;
        }finally{
            var output=Path.Combine(temp,"Chino 办公");
            foreach(var p in Created)if(Path.GetDirectoryName(p)==output)File.Delete(p);
            if(Directory.Exists(output))Directory.Delete(output);
            Directory.Delete(temp);
        }
    }
}
