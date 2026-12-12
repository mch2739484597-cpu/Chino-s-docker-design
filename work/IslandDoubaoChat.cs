using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

internal static partial class IslandClientChat {
    // The application's accessibility tree also has identical question text
    // in the sidebar and suggestions below each answer. Only inspect children
    // of the message list, and never use screen coordinates or chat titles.
    static bool ClassToken(string classes,string token){
        return (classes??"").Split(' ').Any(s=>s==token||token.EndsWith("-",StringComparison.Ordinal)&&s.StartsWith(token,StringComparison.Ordinal));
    }
    static List<AutomationElement> Groups(AutomationElement parent,string token,TreeScope scope){
        var result=new List<AutomationElement>();
        var cache=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        cache.Add(AutomationElement.ClassNameProperty);
        using(cache.Activate()){
            foreach(AutomationElement el in parent.FindAll(scope,TypeIs(ControlType.Group))){
                if(ClassToken(el.Cached.ClassName,token))result.Add(el);
            }
        }
        return result;
    }
    static bool NoDraft(AutomationElement edit){
        var tree=TreeWalker.RawViewWalker;
        var child=tree.GetFirstChild(edit);
        return child!=null&&tree.GetNextSibling(child)==null&&IslandDoubaoEditor.EmptyMarker(1,child.Current.ClassName);
    }
    static AutomationElement InputContainer(AutomationElement edit,int pid){
        var el=edit;
        for(int i=0;i<24&&el!=null;i++,el=TreeWalker.RawViewWalker.GetParent(el)){
            if(el.Current.ProcessId!=pid||el.Current.NativeWindowHandle!=0)return null;
            if(el.Current.AutomationId=="input-engine-container")return el;
        }
        return null;
    }
    static bool SendWrapper(AutomationElement button,AutomationElement container){
        var el=button;bool wrapper=false;
        for(int i=0;i<16&&el!=null;i++,el=TreeWalker.RawViewWalker.GetParent(el)){
            if(Automation.Compare(el,container))return wrapper;
            string cls=el.Current.ClassName;
            if(ClassToken(cls,"send-btn-wrapper")||ClassToken(cls,"send-btn-wrapper-"))wrapper=true;
        }
        return false;
    }
    static bool SendLabel(string name){
        return Is(name,Send)||name=="发送 (Enter)"||name=="发送消息 (Enter)"||
            name=="发送（Enter）"||name=="发送 Enter"||name=="Send (Enter)";
    }
    // UIA can change the input node and its descendants while ProseMirror
    // reconciles the draft. The enclosing composer, not the inner paragraph,
    // binds a submission to the intended chat.
    static bool EmptyToolbarIcon(AutomationElement icon,AutomationElement root){
        // In the empty composer Doubao shows a 20px voice icon in a 36px
        // action slot, outside a UIA Button. Do not exempt actual previews.
        if(!ClassToken(icon.Current.ClassName,"size-20"))return false;
        bool slot=false;
        var tree=TreeWalker.RawViewWalker;
        var node=tree.GetParent(icon);
        for(int i=0;i<6&&node!=null&&!Automation.Compare(node,root);i++,node=tree.GetParent(node)){
            if(node.Current.ControlType!=ControlType.Group)return false;
            var cls=node.Current.ClassName;
            if(ClassToken(cls,"size-36"))slot=true;
            if(ClassToken(cls,"guidance-input-actions"))return slot;
        }
        return false;
    }
    static void ReadComposer(Form f){
        var cache=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        using(cache.Activate()){
            var nodes=f.ComposerRoot.FindAll(TreeScope.Descendants,Automation.RawViewCondition);
            if(nodes.Count>400){f.HasExtras=true;return;}
            foreach(AutomationElement el in nodes){
                var c=el.Cached;
                string cls=c.ClassName??"";
                if(c.ControlType==ControlType.Button||c.ControlType==ControlType.Hyperlink){
                    var label=el.Current.Name;
                    if(Is(label,Stop))f.Generating=true;
                    if(Is(label,new[]{"移除","移除图片","移除附件","删除图片","删除文件","删除附件","取消上传","Remove attachment","Remove file"}))
                        f.HasExtras=true;
                    if(SendLabel(label)&&SendWrapper(el,f.ComposerRoot))f.Submit.Add(el);
                }
                if(c.ControlType==ControlType.ListItem||c.ControlType==ControlType.DataItem||
                    System.Text.RegularExpressions.Regex.IsMatch(cls,@"(?:^|\s)(?:attachment-item|attachment-card|file-card|file-item|upload-item|image-preview|file-preview|quote-content|mention-node|reference-item)(?:-|_|\s|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    f.HasExtras=true;
                if(c.ControlType==ControlType.Image){
                    var p=TreeWalker.RawViewWalker.GetParent(el);
                    while(p!=null&&!Automation.Compare(p,f.ComposerRoot)&&p.Current.ControlType!=ControlType.Button)
                        p=TreeWalker.RawViewWalker.GetParent(p);
                    if((p==null||p.Current.ControlType!=ControlType.Button)&&
                       !EmptyToolbarIcon(el,f.ComposerRoot))f.HasExtras=true;
                }
            }
        }
    }
    sealed class DoubaoView {
        internal string ListId="";
        internal readonly List<string> Items=new List<string>();
        internal AutomationElement Question,Response;
        internal bool Finished;
        internal string LinkedList,LinkedQuestion;
        static string Id(AutomationElement el){return String.Join(".",el.GetRuntimeId());}
        internal static DoubaoView Capture(AutomationElement list){
            var view=new DoubaoView{ListId=Id(list)};
            var sections=Groups(list,"list_items",TreeScope.Descendants);
            if(sections.Count!=1)return null;
            var rows=Groups(sections[0],"v_list_row",TreeScope.Children);
            foreach(var row in rows.Skip(Math.Max(0,rows.Count-6))){
                var children=Groups(row,"message-action-bar-",TreeScope.Children);
                var replies=Groups(row,"mergedSelectionScope-",TreeScope.Children);
                if(children.Count==0&&replies.Count==0)continue;
                if(children.Count+replies.Count!=1)return null;
                view.Items.Add(Id(row));
                if(children.Count==1){
                    var content=TreeWalker.RawViewWalker.GetPreviousSibling(children[0]);
                    if(content==null||content.Current.ControlType!=ControlType.Group)return null;
                    view.Question=content;view.Response=null;
                }else{
                    if(view.Response!=null)view.Question=null;
                    view.Response=replies[0];
                }
            }
            if(view.Response!=null){
                var last=TreeWalker.RawViewWalker.GetParent(view.Response);
                foreach(AutomationElement button in last.FindAll(TreeScope.Children,TypeIs(ControlType.Button))){
                    if(Is(button.Current.Name,new[]{"朗读","Read aloud","复制回答","Copy response"})){view.Finished=true;break;}
                }
            }
            return view;
        }
        internal bool Same(DoubaoView other){
            if(other==null||ListId!=other.ListId)return false;
            int n=Math.Min(Items.Count,other.Items.Count);
            if(n==0)return Items.Count==other.Items.Count&&ListId=="";
            return Items.Skip(Items.Count-n).SequenceEqual(other.Items.Skip(other.Items.Count-n));
        }
    }
    // Never reuse a prior pair (even if it contained exactly the same prompt).
    // A virtual list may evict older rows but must keep the preceding anchor.
    internal static bool IsNewPair(string before,string[] oldRows,string after,string[] rows){
        if(String.IsNullOrEmpty(after)||rows.Length<2||rows.Distinct().Count()!=rows.Length)return false;
        if(oldRows.Length==0)return before==""&&rows.Length==2;
        return before==after&&rows.Length>=3&&rows[rows.Length-3]==oldRows[oldRows.Length-1]&&
            !oldRows.Contains(rows[rows.Length-2])&&!oldRows.Contains(rows[rows.Length-1]);
    }
    static string Body(AutomationElement element){
        var lines=new List<string>();
        var cache=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        cache.Add(AutomationElement.NameProperty);
        using(cache.Activate()){
            var texts=element.FindAll(TreeScope.Descendants,TypeIs(ControlType.Text));
            if(texts.Count>3000)return null;
            foreach(AutomationElement item in texts)lines.Add(item.Cached.Name);
        }
        return String.Join("\n",lines).Trim();
    }
    static string DoubaoReply(AutomationElement page,DoubaoView before,string prompt){
        var lists=Groups(page,"message-list-",TreeScope.Descendants);
        if(lists.Count!=1)return null;
        var view=DoubaoView.Capture(lists[0]);
        if(view==null||view.Question==null||view.Items.Count==0)return null;
        int q=view.Items.Count-(view.Response==null?1:2);
        if(q<0)return null;
        if(before.LinkedQuestion==null){
            var tail=view.Items.Take(q+1).ToList();
            // While the response is streaming, retain the identity of the new
            // question. Its predecessor can scroll out of a virtualized list.
            tail.Add(view.Response==null?"pending":view.Items[q+1]);
            if(!IsNewPair(before.ListId,before.Items.ToArray(),view.ListId,tail.ToArray()))return null;
            if(Normal(Body(view.Question))!=Normal(prompt))return null;
            before.LinkedQuestion=view.Items[q];before.LinkedList=view.ListId;
        }
        if(!view.Finished||view.Response==null||before.LinkedList!=view.ListId||
           before.LinkedQuestion!=view.Items[q]||before.Items.Contains(view.Items[q+1])||
           Normal(Body(view.Question))!=Normal(prompt))return null;
        foreach(AutomationElement button in page.FindAll(TreeScope.Descendants,TypeIs(ControlType.Button)))
            if(Is(button.Current.Name,Stop))return null;
        return Body(view.Response);
    }
    static void DoubaoControls(Form f,AutomationElement root,CancellationToken token){
        var cache=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        cache.Add(AutomationElement.ClassNameProperty);
        bool guidance=false;AutomationElement list=null;
        using(cache.Activate()){
            foreach(AutomationElement el in root.FindAll(TreeScope.Descendants,TypeIs(ControlType.Group))){
                var cls=el.Cached.ClassName;
                if(ClassToken(cls,"guidance-input-"))guidance=true;
                if(ClassToken(cls,"message-list-")){
                    if(list!=null)return;
                    list=el;
                }
                if(!IslandDoubaoEditor.Classes(cls,"tiptap","ProseMirror"))continue;
                f.Editors++;f.Edit=el;
            }
        }
        Guard(f.Owner,token);
        var buttons=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        buttons.Add(AutomationElement.NameProperty);buttons.Add(AutomationElement.IsEnabledProperty);
        using(buttons.Activate()){
            foreach(AutomationElement action in root.FindAll(TreeScope.Descendants,new OrCondition(TypeIs(ControlType.Button),TypeIs(ControlType.Hyperlink)))){
                var c=action.Cached;
                if(c.IsEnabled&&Is(c.Name,SignIn))f.Login=true;
                if(c.IsEnabled&&Is(c.Name,Stop))f.Generating=true;
            }
        }
        if(f.Editors!=1||!f.Edit.Current.IsEnabled||f.Edit.Current.IsPassword)return;
        f.ComposerRoot=InputContainer(f.Edit,f.Owner.Pid);
        if(f.ComposerRoot==null)return;
        f.Draft=!NoDraft(f.Edit);
        ReadComposer(f);
        if(list==null&&guidance)f.View=new DoubaoView();
        if(list!=null){
            f.View=DoubaoView.Capture(list);
            if(f.View!=null&&!f.View.Finished)f.Generating=true;
        }
    }
    static bool Exact(string value,string prompt){
        return value!=null&&value.Replace("\r\n","\n").TrimEnd('\r','\n')==prompt.Replace("\r\n","\n");
    }
    // UIA may expose the same stale-node result as either a typed exception
    // or a COM error marker in the cached properties of a removed element.
    static bool Stale(COMException error){
        return error.ErrorCode==unchecked((int)0x80040201);
    }
    const string OtherDraft="豆包草稿与本次问题不同，已保留原文，未发送。请先在豆包处理草稿。";
    const string Extras="豆包输入区有附件、引用或其他内容，未发送。请先处理这些内容。";
    const string Changed="豆包当前对话已变化，未发送。请确认对话后再试。";
    static void SafeComposer(Form form){
        if(form.Login)throw new InvalidOperationException(Hint("login"));
        if(form.Generating)throw new InvalidOperationException(Hint("busy"));
        if(form.HasExtras)throw new InvalidOperationException(Extras);
        if(form.Editors!=1||form.View==null||form.ComposerRoot==null||form.Submit.Count>1)
            throw new InvalidOperationException(Changed);
    }
    static void Report(Form first,string message){
        if(first.Progress!=null)first.Progress.Report(message);
    }
    static bool Presented(Target owner){
        return Desktop.IsWindowVisible(owner.Hwnd)&&!Desktop.IsIconic(owner.Hwnd);
    }
    const string Hidden="豆包窗口尚未就绪，未提交。请先从托盘打开豆包，或在连接方式中选网页问答。";
    static string PresentDoubao(Form first,string prompt,CancellationToken token){
        var owner=first.Owner;
        Guard(owner,token);SafeComposer(first);
        if(first.Draft&&!DraftMatches(first,prompt))throw new InvalidOperationException(OtherDraft);
        if(!Presented(owner)){
            // Hidden Chromium controls can still report enabled and accept an
            // accessibility action without handling it. Consent explicitly
            // permits opening this signed window, never an arbitrary shortcut.
            Report(first,"正在显示豆包，请稍候…");
            Guard(owner,token);
            Desktop.ShowWindowAsync(owner.Hwnd,Desktop.IsIconic(owner.Hwnd)?9:4);
            for(int i=0;i<25&&!Presented(owner);i++){
                Pause(token,100);Guard(owner,token);
            }
            if(!Presented(owner))throw new InvalidOperationException(Hidden);
            Pause(token,550);
            if(first.Draft){
                // A pending click can be processed only on restore. Never
                // click again when the verified draft has left the editor.
                var restored=Inspect(owner,token);
                if(restored.Login)throw new InvalidOperationException(Hint("login"));
                if(!restored.Draft||restored.Generating||!first.View.Same(restored.View))
                    return AwaitDoubao(first,prompt,first.View,false,token);
            }
        }
        return SendDoubao(first,prompt,token);
    }
    static string SendDoubao(Form first,string prompt,CancellationToken token){
        var owner=first.Owner;
        Guard(owner,token);
        SafeComposer(first);
        if(!Presented(owner))throw new InvalidOperationException(Hidden);
        if(String.IsNullOrWhiteSpace(prompt)||prompt.Length>65536||prompt.Contains("\0"))
            throw new InvalidOperationException("请检查问题内容和长度。");
        // The original editor may no longer exist after the window woke.
        // Only submit the freshly inspected editor after a full text match.
        var fresh=Inspect(owner,token);
        if(first.Draft&&!fresh.Login&&(!fresh.Draft||fresh.Generating||!first.View.Same(fresh.View)))
            return AwaitDoubao(first,prompt,first.View,false,token);
        SafeComposer(fresh);
        if(!first.View.Same(fresh.View)||!Automation.Compare(first.ComposerRoot,fresh.ComposerRoot)||
            fresh.Draft!=first.Draft)throw new InvalidOperationException(Changed);
        if(fresh.Draft){
            if(!DraftMatches(fresh,prompt))throw new InvalidOperationException(OtherDraft);
        }else{
            Guard(owner,token);
            if(!Presented(owner))throw new InvalidOperationException(Hidden);
            Report(first,"正在输入并核对问题…");
            if(!IslandDoubaoEditor.TypePrompt(owner.Hwnd,fresh.Edit,prompt,token))
                throw new InvalidOperationException("豆包暂时无法接收文字。请检查输入框，或打开「连接方式」选择网页问答。");
        }
        // Chromium can recreate the editor before it publishes an enabled
        // button. Wait for two consistent observations in the SAME composer.
        // Nothing inside this loop clicks or writes, even on a transient error.
        var watch=Stopwatch.StartNew();
        Form pending=null,confirmed=null;
        bool matched=false;
        while(watch.ElapsedMilliseconds<8000){
            Pause(token,120);
            try{
                var now=Inspect(owner,token);
                if(now.Login||now.HasExtras||now.Editors>1||now.Submit.Count>1)SafeComposer(now);
                if(now.View==null||now.Editors==0||now.ComposerRoot==null){
                    pending=null;continue;
                }
                if(!fresh.View.Same(now.View)){
                    if((first.Draft||matched)&&!now.Draft)
                        return AwaitDoubao(first,prompt,fresh.View,false,token);
                    throw new InvalidOperationException(Changed);
                }
                if(!Automation.Compare(fresh.ComposerRoot,now.ComposerRoot))
                    throw new InvalidOperationException(Changed);
                if(now.Generating||now.Submit.Count!=1||!now.Submit[0].Current.IsEnabled){
                    pending=null;continue;
                }
                if(!DraftMatches(now,prompt)){
                    if(matched||first.Draft)throw new InvalidOperationException(OtherDraft);
                    pending=null;continue;
                }
                matched=true;
                if(pending!=null&&Automation.Compare(pending.Edit,now.Edit)&&Automation.Compare(pending.Submit[0],now.Submit[0])){
                    confirmed=now;break;
                }
                pending=now;
            }catch(ElementNotAvailableException){pending=null;}
            catch(COMException ex){if(!Stale(ex))throw;pending=null;}
        }
        if(confirmed==null){
            var current=Inspect(owner,token);
            if(current.Login)throw new InvalidOperationException(Hint("login"));
            if(!fresh.View.Same(current.View)||!current.Draft||current.Generating){
                if(first.Draft||matched)return AwaitDoubao(first,prompt,fresh.View,false,token);
                throw new InvalidOperationException("无法确认豆包已收到完整输入，请检查对话和草稿。");
            }
            SafeComposer(current);
            if(!Automation.Compare(fresh.ComposerRoot,current.ComposerRoot)||!DraftMatches(current,prompt))
                throw new InvalidOperationException(OtherDraft);
            return AwaitDoubao(first,prompt,fresh.View,true,token);
        }
        {
            if(!SendWrapper(confirmed.Submit[0],confirmed.ComposerRoot)||!DraftMatches(confirmed,prompt))
                throw new InvalidOperationException(OtherDraft);
            // One dispatch only. If the UI ignores it, we can observe the
            // user submitting the same question, but must not dispatch again.
            Guard(owner,token);
            if(!Presented(owner))throw new InvalidOperationException(Hidden);
            try{IslandDoubaoEditor.Press(owner.Hwnd,owner.Pid,confirmed.Edit,confirmed.ComposerRoot,confirmed.Submit[0]);}
            catch(InvalidOperationException){/* Treat dispatch as uncertain. */}
            catch(ElementNotAvailableException){/* The button may have been removed on submit. */}
        }
        return AwaitDoubao(first,prompt,confirmed.View,false,token);
    }
    static string AwaitDoubao(Form first,string prompt,DoubaoView before,bool manual,CancellationToken token){
        var owner=first.Owner;
        const string manualHint="未找到可用的发送按钮。请在豆包核对问题后手动发送，助手将继续等待回答。";
        Report(first,manual?manualHint:"正在确认豆包是否收到问题…");
        var watch=Stopwatch.StartNew();
        bool warned=manual;
        string last=null;int stable=0;
        bool acknowledged=false;
        while(watch.ElapsedMilliseconds<115000){
            Pause(token,watch.ElapsedMilliseconds<2000?180:540);
            string answer=null;
            try{
                answer=Reply(owner,prompt,before,null,token);
                if(!acknowledged&&before.LinkedQuestion!=null){
                    acknowledged=true;
                    Report(first,"豆包已收到问题，正在等待完整回答…");
                }
                if(!acknowledged&&!warned&&watch.ElapsedMilliseconds>6500){
                    warned=true;
                    Report(first,"请保持豆包窗口打开，等待确认。先不要重复发送。");
                }
            }catch(ElementNotAvailableException){/* The reply is being redrawn. */}
            catch(COMException ex){if(!Stale(ex))throw;}
            if(!String.IsNullOrWhiteSpace(answer)&&last==answer){
                if(++stable==2)return answer;
            }else stable=0;
            last=answer;
        }
        throw new InvalidOperationException(before.LinkedQuestion==null?
            "未能确认豆包是否提交。请查看当前对话，避免重复发送。":
            "豆包已收到问题，但未能确认完整回答。请在客户端查看。");
    }
    static bool DraftMatches(Form current,string prompt){
        if(current.Value!=null)return Exact(current.Value.Current.Value,prompt);
        object pattern;
        return current.View!=null&&current.Draft&&current.Edit.TryGetCurrentPattern(TextPattern.Pattern,out pattern)&&
            Exact(((TextPattern)pattern).DocumentRange.GetText(65537),prompt);
    }
}
