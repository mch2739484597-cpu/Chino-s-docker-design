using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class IslandTools {
    static readonly Brush VioletCard=Ink(58,42,86),VioletAction=Ink(95,66,170),AnswerCard=Ink(27,28,35);
    static TextBlock Eyebrow(string title,Brush tint,double size=12){
        var t=Label(title,tint,size);t.FontWeight=FontWeights.SemiBold;t.Margin=new Thickness(6,4,3,4);return t;
    }
    static Grid Stacked(FrameworkElement top,FrameworkElement bottom){
        var g=new Grid();g.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        g.RowDefinitions.Add(new RowDefinition());g.Children.Add(top);Grid.SetRow(bottom,1);g.Children.Add(bottom);return g;
    }
    FrameworkElement ChatPanel(){
        var top=new StackPanel();
        var model=Eyebrow("",Lilac);
        var clearChat=Icon("清空对话","\uE74D",Sub,()=>{if(asking==null&&!writingOffice){ResetChat();ShowAssistant(0);}});
        var mode=Eyebrow("",Mint);
        clearChat.Margin=new Thickness(8,2,2,2);clearChat.MinHeight=31;clearChat.MinWidth=31;
        clearChat.Background=Brushes.Transparent;
        top.Children.Add(Row(model,mode,clearChat));
        var input=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var field=(Border)Field(input,"输入问题  ·  Shift + 回车换行",Lilac);
        input.MaxLength=8000;input.Text=question;input.CaretIndex=input.Text.Length;
        field.Height=58;field.Padding=new Thickness(11,5,6,5);
        var send=Chip("发送",Brushes.White,()=>{
            if(asking!=null){asking.Cancel();return;}
            SendQuestion();
        });
        send.MinWidth=57;send.Margin=new Thickness(6,2,2,2);
        top.Children.Add(Row(field,send));
        input.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&!input.IsReadOnly){
                e.Handled=true;SendQuestion();
            }
        };
        var result=new Grid();result.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        result.RowDefinitions.Add(new RowDefinition());result.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var status=Eyebrow("",Sub);
        var copy=Icon("复制回答","\uE8C8",Lilac,()=>CopyText(reply,status));
        copy.MinHeight=29;copy.MinWidth=32;copy.Background=Brushes.Transparent;
        result.Children.Add(Row(status,copy));
        var output=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),
            Background=Brushes.Transparent,Foreground=Brushes.White,SelectionBrush=Lilac,FontSize=13.5,IsReadOnlyCaretVisible=false,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Padding=new Thickness(4,1,5,5),Margin=new Thickness(0,3,0,0)};
        AutomationProperties.SetName(output,"回答");Grid.SetRow(output,1);result.Children.Add(output);
        var actions=new UniformGrid{Rows=1};Grid.SetRow(actions,2);result.Children.Add(actions);
        var card=AIFrame(result,AnswerCard,8);
        card.Margin=new Thickness(2,7,2,3);
        var content=Stacked(top,card);
        input.TextChanged+=delegate{
            if(input.IsReadOnly||content.Parent==null)return;
            question=input.Text;
            if(confirmSend||proposal!=null||document.Length>0){
                proposal=null;confirmSend=false;notice=reply=document="";
                RefreshAssistant();
            }
            send.IsEnabled=provider!="auto"&&question.Trim().Length>0;
            send.Opacity=send.IsEnabled?1:.55;
        };
        Action render=()=>{
            var busy=asking!=null;
            model.Text=provider=="auto"?"正在检测本机服务…":AssistantName();model.ToolTip=model.Text;
            mode.Text=agent?"办公 Agent":"对话";mode.Foreground=agent?Mint:Sub;
            input.IsReadOnly=busy||writingOffice;
            ((TextBlock)send.Content).Text=busy?"停止":agent?"预览":"发送";
            AutomationProperties.SetName(send,((TextBlock)send.Content).Text);send.ToolTip=((TextBlock)send.Content).Text;
            send.Background=busy?Ink(116,50,59):VioletAction;
            send.IsEnabled=busy||(provider!="auto"&&!writingOffice&&!confirmSend&&question.Trim().Length>0);
            send.Opacity=send.IsEnabled?1:.55;
            clearChat.IsEnabled=!input.IsReadOnly;
            bool hasText=reply.Length>0;
            bool loginNeeded=provider==DoubaoWeb&&!busy&&!writingOffice&&!DoubaoReady()&&proposal==null&&document.Length==0;
            status.Text=loginNeeded?"连接豆包":notice.Length>0?notice:agent?"操作预览":"回答";
            status.ToolTip=status.Text;status.Foreground=proposal!=null?Mint:confirmSend?Gold:Sub;
            copy.Visibility=hasText&&!confirmSend?Visibility.Visible:Visibility.Collapsed;
            string empty=agent?"输入「新建 Word 会议纪要：周五交付初稿」试试。\n确认后才会在文档目录新建文件。":
                "回答会显示在这里。\n右上角的齿轮可切换模型和办公模式。";
            if(provider==DoubaoWeb&&!agent)empty="直接发送即可在这里查看回答。\n会带上最近四轮岛内对话，点垃圾桶可清空。";
            string value=hasText?reply:loginNeeded?DoubaoLoginTip:busy?"生成中，可以先收起灵动岛。":notice.Length>0?notice:empty;
            output.Foreground=hasText?Brushes.White:Sub;
            if(output.Text!=value){output.Text=value;output.ScrollToHome();}
            actions.Children.Clear();
            if(loginNeeded){
                actions.Children.Add(Chip("登录豆包",Lilac,()=>SignInPage(IslandClientChat.ById("doubao"))));
            }else if(confirmSend){
                actions.Children.Add(Chip("取消",Sub,()=>{confirmSend=false;notice=reply="";RefreshAssistant();}));
                actions.Children.Add(Chip("同意并发送",Lilac,()=>{
                    if(!confirmSend||writingOffice||asking!=null||aiView!=0)return;
                    consent=pendingDestination;CancelConsent();SendQuestion();
                }));
            }else if(proposal!=null){
                var plan=proposal;
                actions.Children.Add(Chip("取消",Sub,()=>{proposal=null;notice="已取消，未创建文件";reply="";RefreshAssistant();}));
                actions.Children.Add(Chip("确认创建",Mint,()=>SaveDocument(plan)));
            }else if(!busy&&notice=="暂时无法回答"&&IslandClientChat.Service(provider)!=null){
                var service=IslandClientChat.Service(provider);
                CatalogApp installed;
                if(provider==DoubaoWeb)actions.Children.Add(Chip("管理登录",Blue,()=>SignInPage(service)));
                else if(!IslandClientChat.Web(provider)&&ChannelState(service)=="login"&&clients.TryGetValue(service.Name,out installed)){
                    string target=installed.Target;
                    actions.Children.Add(Chip("打开应用并登录",Blue,()=>OpenTarget(target)));
                }
                actions.Children.Add(Chip("连接方式",Lilac,()=>ChooseChannel(service)));
            }else if(document.Length>0){
                actions.Children.Add(Chip("打开文件夹",Blue,()=>OpenTarget("explorer.exe","/select,\""+document+"\"")));
                actions.Children.Add(Chip("打开文件",Mint,()=>OpenTarget(document)));
            }
        };
        refreshAI=render;render();return content;
    }
    void Pick(string id,bool office){
        id=BackgroundProvider(id);
        if(asking!=null||writingOffice)return;
        if(id!=provider||agent!=office){
            ResetChat();consent=null;
        }
        provider=id;agent=office;
        if(!IslandAssistantPrefs.Save("Provider",provider)||!IslandAssistantPrefs.Save("Agent",agent?"1":"0"))
            notice="当前选择仅在本次运行有效";
        ShowAssistant(0);
    }
    Button Option(string name,string note,string glyph,Brush tint,Action run,bool selected=false,bool available=true){
        var mark=Symbol(glyph,tint);mark.Width=23;mark.Margin=new Thickness(0,0,8,0);
        var arrow=Symbol(selected?"\uE73E":available?"\uE76C":"\uE738",selected?Mint:Sub);arrow.FontSize=12;
        arrow.Margin=new Thickness(8,0,2,0);DockPanel.SetDock(arrow,System.Windows.Controls.Dock.Right);
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        labels.Children.Add(Label(name,Brushes.White,13.5));labels.Children.Add(Label(note,Sub,11.5));
        var result=ActionButton(name,new DockPanel{Children={mark,arrow,labels}},run);
        result.Padding=new Thickness(10,6,9,6);result.MinHeight=47;result.Margin=new Thickness(2,3,2,3);
        result.ToolTip=name+" · "+note;result.Background=selected?VioletCard:Slate;
        result.IsEnabled=available;result.Opacity=available?1:.69;
        AutomationProperties.SetHelpText(result,note);
        return result;
    }
    Grid AssistantHeader(string backName,Action goBack,string heading,FrameworkElement right=null){
        var back=Icon(backName,"\uE72B",Lilac,goBack);
        back.Margin=new Thickness(2,2,8,2);
        var title=Eyebrow(heading,Brushes.White,14);
        title.HorizontalAlignment=HorizontalAlignment.Center;
        var line=new Grid();
        back.HorizontalAlignment=HorizontalAlignment.Left;
        line.Children.Add(back);line.Children.Add(title);
        if(right!=null){right.HorizontalAlignment=HorizontalAlignment.Right;line.Children.Add(right);}
        return line;
    }
    FrameworkElement AssistantSettings(){
        var body=new StackPanel();
        var scroll=Scroll(body,249);scroll.Margin=new Thickness(0,5,0,0);
        var refresh=Icon("重新检测","\uE72C",Blue,Discover);
        var header=AssistantHeader("返回对话",()=>ShowAssistant(0),"助手设置",refresh);
        var settings=new StackPanel{Children={header,scroll}};
        refreshAI=()=>{
            var offset=scroll.VerticalOffset;body.Children.Clear();
            bool can=asking==null&&!writingOffice;
            refresh.IsEnabled=!looking&&can;
            if(!can)body.Children.Add(Paragraph("请等当前操作结束，或返回对话停止生成。",Gold));
            var tabs=new UniformGrid{Rows=1};
            var chat=Chip("对话",agent?Sub:Lilac,()=>{
                if(provider=="office"||provider=="auto"){
                    if(accountReady)Pick("account",false);
                    else if(models.Length>0)Pick("ollama:"+models[0],false);
                    else if(IslandAssistantPrefs.Profile()!=null)Pick("custom",false);
                    else ShowAssistant(2);
                }else Pick(provider,false);
            });
            var office=Chip("办公 Agent",agent?Mint:Sub,()=>Pick(provider=="auto"?"office":provider,true));
            chat.Margin=new Thickness(2,2,4,2);office.Margin=new Thickness(4,2,2,2);
            chat.Background=agent?Slate:VioletCard;office.Background=agent?Ink(29,66,61):Slate;
            tabs.Children.Add(chat);tabs.Children.Add(office);tabs.IsEnabled=can;body.Children.Add(tabs);
            var desc=Paragraph(agent?"Word、Excel 和待办清单。先预览，再确认创建。":"上方输入，下方回答。切换服务会清空对话。",Sub,11.5);
            desc.Margin=new Thickness(6,3,2,3);body.Children.Add(desc);
            var api=IslandAssistantPrefs.Profile();
            var group=new StackPanel{IsEnabled=can};body.Children.Add(group);
            group.Children.Add(Eyebrow(looking?"正在检测账号和本机模型…":"岛内回答",Lilac));
            if(accountReady||provider=="account")group.Children.Add(Option("ChatGPT · Codex",
                accountReady?"使用已登录的 ChatGPT 账号额度":"登录不可用，请重新检测","\uE8BD",Lilac,()=>Pick("account",agent&&provider!="office"),provider=="account",accountReady));
            foreach(var app in IslandClientChat.Services.Where(a=>clients.ContainsKey(a.Name)||CanTry(a,ChannelState(a))||IslandWebChat.Connected(a.Id)))
                ChannelRow(group,app);
            group.Children.Add(Eyebrow("本机与自定义服务",Mint));
            group.Children.Add(Option("自定义 API",api==null?"设置协议、地址和密钥 · 可能收费":api.Model+" · 编辑或选用",
                "\uE943",Lilac,()=>ShowAssistant(2),provider=="custom"));
            foreach(var model in models){
                var item=model;
                group.Children.Add(Option(item,"Ollama · 仅在本机运行","\uE7F8",Mint,()=>Pick("ollama:"+item,agent&&provider!="office"),provider=="ollama:"+item));
            }
            if(models.Length==0)group.Children.Add(Option("本机 Ollama",looking?"检查中…":"未检测到本地模型 · 点此重试","\uE7F8",Mint,Discover,false,!looking));
            group.Children.Add(Option("本机办公","按指定内容新建文件 · 离线可用","\uE8A5",Mint,()=>Pick("office",true),provider=="office"));
            group.Children.Add(Eyebrow("其他服务",Lilac));
            foreach(var app in IslandClientChat.Services.Where(a=>!clients.ContainsKey(a.Name)&&!CanTry(a,ChannelState(a))&&!IslandWebChat.Connected(a.Id)))
                ChannelRow(group,app);
            group.Children.Add(Eyebrow("客户端快捷打开",Blue));
            var info=Paragraph("这些按钮只启动应用，不会传递问题。",Sub,11.5);
            info.Margin=new Thickness(6,0,2,4);group.Children.Add(info);
            foreach(var entry in IslandAssistantPrefs.Clients.Where(x=>clients.ContainsKey(x[0])&&!IslandClientChat.Services.Any(a=>a.Name==x[0]))){
                var id=entry[0];CatalogApp app;
                bool available=clients.TryGetValue(id,out app);
                string text=id=="ChatGPT"&&!accountReady&&!looking?"打开应用并登录":"打开应用 ↗";
                group.Children.Add(Option(id,text,"\uE8A7",Blue,()=>{if(app!=null)OpenTarget(app.Target);},false,available));
            }
            group.Children.Add(Eyebrow("Windows 快捷设置",Blue));
            group.Children.Add(new UniformGrid{Rows=1,Children={
                Chip("显示设置",Blue,()=>OpenTarget("ms-settings:display")),
                Chip("蓝牙与设备",Blue,()=>OpenTarget("ms-settings:bluetooth")),
                Chip("声音设置",Blue,()=>OpenTarget("ms-settings:sound"))}});
            scroll.ScrollToVerticalOffset(offset);
        };
        refreshAI();
        return settings;
    }
    FrameworkElement ApiEditor(){
        var current=IslandAssistantPrefs.Profile();
        int protocol=current==null?0:current.Format;
        var title=AssistantHeader("返回助手设置",()=>ShowAssistant(1),"自定义 API");
        var form=new StackPanel();
        var scroll=Scroll(form,249);scroll.Margin=new Thickness(0,5,0,0);
        var editor=new StackPanel{Children={title,scroll}};
        var formats=new UniformGrid{Columns=2};
        var url=new TextBox();var model=new TextBox();
        var secret=new PasswordBox{MaxLength=4096,Foreground=Brushes.White,CaretBrush=Lilac,Background=Brushes.Transparent,
            BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,FontSize=13};
        AutomationProperties.SetName(secret,"API Key");
        Action draw=()=>{
            formats.Children.Clear();
            for(int i=0;i<IslandAssistantPrefs.Protocols.Length;i++){
                int value=i;
                var button=Chip(IslandAssistantPrefs.Protocols[i],protocol==i?Lilac:Sub,()=>{protocol=value;DrawProtocol(formats,value);});
                formats.Children.Add(button);
            }
            DrawProtocol(formats,protocol);
        };
        draw();form.Children.Add(formats);
        form.Children.Add(Eyebrow("接口地址",Sub));
        form.Children.Add(InputLine(url,"https://服务地址/v1",2048));
        form.Children.Add(Eyebrow("模型 ID",Sub));form.Children.Add(InputLine(model,"填写服务商提供的模型名",240));
        if(current!=null){url.Text=current.Url;model.Text=current.Model;}
        var keyLabel=Eyebrow("API Key  ·  无需鉴权可留空",Sub);
        form.Children.Add(keyLabel);
        form.Children.Add(AIFrame(secret,Slate,9));
        Func<bool> reuse=()=>current!=null&&!String.IsNullOrEmpty(current.Key)&&url.Text.Trim()==current.Url&&protocol==current.Format;
        Action label=()=>keyLabel.Text=reuse()?"API Key  ·  留空沿用已保存密钥":"API Key  ·  无需鉴权可留空";
        label();url.TextChanged+=delegate{label();};
        formats.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>label()),true);
        var info=Paragraph("支持服务根地址、版本前缀或完整端点。自定义前缀以 / 结尾。仅本机可用 HTTP。密钥按当前 Windows 用户加密保存。请求可能收费。",Sub,11.5);
        info.Margin=new Thickness(5,4,5,4);form.Children.Add(info);
        var save=Chip("保存并选用",Lilac,()=>{
            if(asking!=null||writingOffice||aiView!=2)return;
            try{
                var next=new IslandApi{Format=protocol,Model=model.Text.Trim(),Url=url.Text.Trim(),
                    Key=secret.Password.Length==0&&reuse()?current.Key:secret.Password};
                IslandAssistantPrefs.SaveProfile(next);
                secret.Clear();ResetChat();consent=null;Pick("custom",agent&&provider!="office");
            }catch(InvalidOperationException e){info.Text=e.Message;info.Foreground=Coral;}
             catch(Exception){info.Text="无法加密保存，请检查 Windows 账户权限。";info.Foreground=Coral;}
        });
        bool removing=false;
        var forget=Chip("移除配置",Coral,()=>{
            if(current==null||asking!=null||writingOffice)return;
            if(!removing){
                removing=true;info.Text="再次点「移除配置」将删除地址、模型名和密钥。返回可取消。";
                info.Foreground=Gold;scroll.ScrollToEnd();return;
            }
            try{
                IslandAssistantPrefs.SaveProfile(null);secret.Clear();consent=null;
                if(provider=="custom")Pick("office",true);else ShowAssistant(1);
            }catch(Exception){info.Text="移除失败，请检查权限。";info.Foreground=Coral;}
        });
        forget.IsEnabled=current!=null;forget.Opacity=current==null?.5:1;
        form.Children.Add(Row(save,forget));
        return editor;
    }
    static void DrawProtocol(UniformGrid buttons,int selected){
        int index=0;foreach(Button b in buttons.Children){
            bool active=index++==selected;
            b.Background=active?VioletCard:Slate;((TextBlock)b.Content).Foreground=active?Lilac:Sub;
            AutomationProperties.SetItemStatus(b,active?"已选中":"");
        }
    }
    static Border InputLine(TextBox box,string placeholder,int limit){
        box.Background=Brushes.Transparent;box.BorderThickness=new Thickness(0);box.MaxLength=limit;
        box.Foreground=Brushes.White;box.FontSize=13;box.CaretBrush=Lilac;
        AutomationProperties.SetName(box,placeholder);
        var hint=Label(placeholder,Sub,12);hint.IsHitTestVisible=false;
        box.TextChanged+=delegate{hint.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
        return AIFrame(new Grid{Children={hint,box}},Slate,8);
    }
}
