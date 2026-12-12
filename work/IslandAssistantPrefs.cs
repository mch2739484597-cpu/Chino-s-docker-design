using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

internal static class IslandAssistantPrefs {
    const string Path=@"Software\LumaDock\Assistant";
    static readonly byte[] Context=Encoding.UTF8.GetBytes("Chino.Docker.Assistant.Custom.v1");
    internal static readonly string[] Protocols={"OpenAI Chat","OpenAI Responses","Claude Messages","Gemini"};
    internal static readonly string[][] Clients={
        new[]{"ChatGPT","OpenAI ChatGPT","OpenAI.Codex_2p2nqsd0c76g0!App"},
        new[]{"Claude","Claude Desktop","Anthropic Claude"},
        new[]{"千问","通义千问","千问应用","千问桌面版","Qianwen","Qwen","Qwen Chat"},
        new[]{"DeepSeek Harness","DSH","DeepSeek-Harness","com.deepseek.dsh","DSH Desktop"},
        new[]{"豆包","豆包桌面版","Doubao","Doubao.ChatApp"},
        new[]{"Kimi","Kimi 智能助手","Kimi 智能助手桌面版","Kimi Chat","Kimi Code","Kimi Desktop","Kimi.ai"},
        new[]{"MiniMax","MiniMax Agent","MiniMax Code","MiniMax Desktop","海螺AI","海螺"},
        new[]{"DeepSeek","DeepSeek Chat"},new[]{"Gemini","Google Gemini","com.google.gemini.windows"},
        new[]{"Copilot","Microsoft Copilot","Microsoft 365 Copilot"},new[]{"腾讯元宝","元宝","Yuanbao"},
        new[]{"文心一言","文小言"},new[]{"LM Studio"},new[]{"Ollama"},new[]{"Codex","OpenAI Codex"}
    };
    static string Normalize(string name){
        return new string((name??"").Where(ch=>!Char.IsWhiteSpace(ch)&&ch!='-'&&ch!='_').ToArray());
    }
    internal static string Recognize(CatalogApp app){
        if(app==null)return null;
        string name=Normalize(app.Name);
        string target=app.Target??"";
        foreach(var item in Clients)
            foreach(string alias in item)
                if(name.Equals(Normalize(alias),StringComparison.OrdinalIgnoreCase)||
                    target.Equals(@"shell:AppsFolder\"+alias,StringComparison.OrdinalIgnoreCase))return item[0];
        return null;
    }
    internal static string Read(string name,string fallback=""){
        try{using(var k=Registry.CurrentUser.OpenSubKey(Path))return k==null?fallback:(k.GetValue(name) as string??fallback);}
        catch(Exception){return fallback;}
    }
    internal static bool Save(string name,string value){
        try{using(var k=Registry.CurrentUser.CreateSubKey(Path))k.SetValue(name,value,RegistryValueKind.String);return true;}
        catch(Exception){return false;}
    }
    // One encrypted record binds the key to its exact endpoint and protocol.
    // No separate address setting can redirect an existing stored credential.
    internal static byte[] Seal(IslandApi profile){
        profile.Validate();
        using(var ms=new MemoryStream())using(var writer=new BinaryWriter(ms,Encoding.UTF8)){
            writer.Write(profile.Format);writer.Write(profile.Url);writer.Write(profile.Model);writer.Write(profile.Key??"");writer.Flush();
            return ProtectedData.Protect(ms.ToArray(),Context,DataProtectionScope.CurrentUser);
        }
    }
    internal static IslandApi Unseal(byte[] data){
        if(data==null||data.Length>65536)return null;
        using(var stream=new MemoryStream(ProtectedData.Unprotect(data,Context,DataProtectionScope.CurrentUser)))
        using(var reader=new BinaryReader(stream,Encoding.UTF8)){
            var p=new IslandApi{Format=reader.ReadInt32(),Url=reader.ReadString(),Model=reader.ReadString(),Key=reader.ReadString()};
            if(p.Format<0||p.Format>=Protocols.Length)return null;
            p.Validate();return p;
        }
    }
    internal static IslandApi Profile(){
        try{using(var k=Registry.CurrentUser.OpenSubKey(Path))return k==null?null:Unseal(k.GetValue("Custom") as byte[]);}
        catch(Exception){return null;}
    }
    internal static void SaveProfile(IslandApi p){
        using(var k=Registry.CurrentUser.CreateSubKey(Path)){
            if(p==null)k.DeleteValue("Custom",false);
            else k.SetValue("Custom",Seal(p),RegistryValueKind.Binary);
        }
    }
}
