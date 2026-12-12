using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;

internal sealed partial class IslandTools {
    FrameworkElement ClipboardPage(){return new ClipPanel(this).root;}

    sealed class ClipPanel {
        readonly IslandTools owner;
        internal readonly Grid root=new Grid{Height=294};
        readonly TextBlock status=Label("",Sub,11.5);
        readonly ContentControl surface=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        readonly List<IslandClip> selected=new List<IslandClip>();
        readonly List<Button> entries=new List<Button>();
        readonly Dictionary<IslandClip,ImageSource> thumbs=new Dictionary<IslandClip,ImageSource>();
        readonly TextBox query=new TextBox();
        readonly StackPanel rows=new StackPanel();
        readonly Grid tail=new Grid();
        readonly ScrollViewer scroll;
        readonly Grid filters=new Grid();
        readonly StackPanel main=new StackPanel();
        readonly string[] names={"最近","收藏","置顶","文本","链接","图片","文件"};
        int tab,index,limit=16;
        bool choosing;
        IslandClipStore Store{get{return owner.clipStore;}}
        bool Current{get{return !owner.disposed&&Store!=null&&owner.enabled("clipboard");}}

        internal ClipPanel(IslandTools tools){
            owner=tools;
            status.Margin=new Thickness(6,0,4,0);
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(32)});
            root.Children.Add(surface);Grid.SetRow(tail,1);root.Children.Add(tail);
            scroll=Scroll(rows,186);
            var add=owner.Icon("收录当前剪贴板","\uE710",Mint,()=>owner.ReadClip(true,Desktop.GetClipboardSequenceNumber()));
            var select=owner.Icon("多选或退出多选","\uE762",Lilac,()=>{choosing=!choosing;selected.Clear();Refresh();});
            var options=owner.Icon("剪贴板设置","\uE713",Sub,Options);
            main.Children.Add(Row(Field(query,"搜内容、标签、来源或日期",Blue),add,select,options));
            for(int i=0;i<names.Length;i++){
                int choice=i;filters.ColumnDefinitions.Add(new ColumnDefinition());
                var b=Small(names[i],Sub,()=>{tab=choice;ResetList();});
                Grid.SetColumn(b,i);filters.Children.Add(b);
            }
            main.Children.Add(filters);main.Children.Add(scroll);
            query.TextChanged+=delegate{if(Current)ResetList();};
            root.PreviewKeyDown+=Keys;
            root.MouseEnter+=delegate{owner.RememberTarget(Desktop.GetForegroundWindow());};
            root.Loaded+=async delegate{
                owner.clipRefresh=Refresh;owner.clipMessage=Message;
                if(Store==null)await owner.History();
                if(!Current||!root.IsLoaded||owner.clipRefresh!=Refresh)return;
                if(surface.Tag!=null)return;
                Home();
            };
            root.Unloaded+=delegate{
                if(owner.clipRefresh==Refresh){owner.clipRefresh=null;owner.clipMessage=null;}
            };
            if(!owner.liveClipboard&&Store==null)owner.clipStore=new IslandClipStore(false);
            if(Current)Home();else surface.Content=Tip("\uE77F",Blue,"正在打开剪贴板","正在读取本地历史");
        }
        Button Small(string text,Brush tint,Action action){
            var b=owner.Chip(text,tint,action);
            b.Padding=new Thickness(5,1,5,1);b.MinWidth=24;b.MinHeight=28;b.Height=28;b.Margin=new Thickness(1.5,2,1.5,2);
            ((TextBlock)b.Content).FontSize=12;
            return b;
        }
        void Message(string text){status.Text=text;status.ToolTip=text;}
        void Footer(string text,params FrameworkElement[] actions){
            tail.Children.Clear();
            var old=status.Parent as Panel;if(old!=null)old.Children.Remove(status);
            Message(text);tail.Children.Add(Row(status,actions));
        }
        void Home(){
            surface.Tag=null;surface.Content=main;
            if(Current)Refresh();
        }
        void ResetList(){index=0;limit=16;scroll.ScrollToTop();Refresh();}
        void ToggleHistory(){
            IslandOptions.Save("ClipboardAuto",owner.tracking?"0":"1");owner.SyncClipboard();
            if(surface.Content==main)Refresh();else Options();
            if(!owner.tracking&&IslandOptions.Read("ClipboardAuto")=="1")Message("开启失败，请重新尝试");
        }
        bool Include(IslandClip item,string[] words){
            if(tab==1&&!item.Star||tab==2&&!item.Pin||tab>2&&item.Kind!=names[tab])return false;
            if(words.Length==0)return true;
            var fields=new[]{item.Note,item.Tags,item.Source,item.Kind,item.Time.ToString("yyyy-MM-dd HH:mm"),item.Text};
            return words.All(word=>fields.Concat(item.Files??new string[0]).Any(x=>x!=null&&x.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0));
        }
        void Refresh(){
            if(!Current)return;
            owner.pendingPaste.RemoveAll(c=>!Store.Items.Contains(c));
            if(surface.Content!=main)return;
            selected.RemoveAll(c=>!Store.Items.Contains(c));
            foreach(var key in thumbs.Keys.Where(k=>!Store.Items.Contains(k)).ToArray())thumbs.Remove(key);
            for(int i=0;i<filters.Children.Count;i++){
                var chip=(Button)filters.Children[i];chip.Background=i==tab?Ink(31,66,91):Brushes.Transparent;
                ((TextBlock)chip.Content).Foreground=i==tab?Blue:Sub;
            }
            var words=query.Text.Trim().Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray();
            var result=Store.Items.Where(c=>Include(c,words)).OrderByDescending(c=>c.Pin).ToList();
            rows.Children.Clear();entries.Clear();
            index=Math.Max(0,Math.Min(result.Count-1,index));
            if(result.Count==0){
                bool empty=Store.Items.Count==0;
                rows.Children.Add(Tip(empty?"\uE77F":"\uE721",Blue,
                    empty?"把常用内容留在岛上":"没有匹配的记录",
                    empty?(owner.tracking?"下一次复制的文字、图片和文件会出现在这里。":"点击 ＋ 单次收录，也可以开启自动记录。\n历史仅在本机加密保存。"):"试试其他关键词，或切换到「最近」。"));
                if(empty){
                    var c=Small("新建常用文本",Mint,()=>Detail(null));
                    c.HorizontalAlignment=HorizontalAlignment.Center;c.Margin=new Thickness(0,12,0,0);rows.Children.Add(c);
                }
            }
            foreach(var item in result.Take(limit))AddRow(item);
            if(result.Count>limit)rows.Children.Add(Small("再显示 "+Math.Min(16,result.Count-limit)+" 条",Blue,()=>{limit+=16;Refresh();}));
            if(choosing){
                Footer("已选 "+selected.Count,Small("合并",Mint,Merge),Small("依次粘贴",Blue,Queue),
                    Small("删除",Coral,()=>Confirm(selected.ToArray())),Small("取消",Sub,()=>{choosing=false;selected.Clear();Refresh();}));
            }else if(owner.pendingPaste.Count>0){
                Footer("顺序粘贴 · 剩 "+owner.pendingPaste.Count+" 条",Small("粘贴下一条",Mint,()=>owner.UseClip(owner.pendingPaste.FirstOrDefault(),true,false,true)),
                    Small("结束",Sub,()=>{owner.pendingPaste.Clear();Refresh();}));
            }else{
                Footer(Store.Error!=""?Store.Error:result.Count+" 条 · 点击粘贴，右键详情",
                    Small("表情",Gold,Symbols),Small("新建",Lilac,()=>Detail(null)),Small(owner.tracking?"记录中":"开启自动记录",owner.tracking?Mint:Blue,ToggleHistory));
            }
        }
        void AddRow(IslandClip item){
            int n=entries.Count;
            var kind=item.Kind;
            var color=kind=="图片"?Lilac:kind=="链接"?Blue:kind=="文件"?Gold:Mint;
            var glyph=kind=="图片"?"\uEB9F":kind=="链接"?"\uE71B":kind=="文件"?"\uE8B7":"\uE8C8";
            var badge=new Border{Width=32,Height=32,CornerRadius=new CornerRadius(8),Background=Slate,Child=Symbol(glyph,color)};
            if(item.Png!=null){
                ImageSource thumb;
                if(!thumbs.TryGetValue(item,out thumb)){
                    thumb=IslandClipStore.Thumbnail(item,52);thumbs[item]=thumb;
                }
                if(thumb!=null)badge.Child=new Image{Source=thumb,Stretch=Stretch.Uniform};
            }
            var meta=new StackPanel{Margin=new Thickness(8,0,2,0)};
            bool hidden=Sensitive(item.Text)||Sensitive(item.Note)||Sensitive(item.Tags)||item.Files!=null&&item.Files.Any(Sensitive);
            string title=hidden?"••••••  敏感内容":String.IsNullOrEmpty(item.Note)?item.Preview:SingleLine(item.Note);
            string time=item.Time.ToString(item.Time.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm");
            meta.Children.Add(Label((item.Pin?"置顶 · ":"")+title,null,13));
            meta.Children.Add(Label(String.Join("  ·  ",new[]{time,item.Source,hidden?"":SingleLine(item.Tags)}.Where(x=>!String.IsNullOrWhiteSpace(x))),Sub,11));
            var lane=new DockPanel();DockPanel.SetDock(badge,System.Windows.Controls.Dock.Left);lane.Children.Add(badge);lane.Children.Add(meta);
            var pick=owner.ActionButton(choosing?"选择第 "+(n+1)+" 条":"粘贴第 "+(n+1)+" 条"+(n<9?"  Ctrl+"+(n+1):""),lane,()=>{
                index=n;
                if(!choosing){owner.UseClip(item,true);return;}
                if(!selected.Remove(item))selected.Add(item);
                Refresh();
            });
            pick.Padding=new Thickness(5,2,4,2);pick.Height=42;
            if(!hidden&&item.Png!=null){
                pick.ToolTipOpening+=delegate{
                    pick.ToolTip=new Border{Background=Slate,CornerRadius=new CornerRadius(10),Padding=new Thickness(6),
                        Child=new Image{Source=IslandClipStore.Thumbnail(item,380),MaxWidth=230,MaxHeight=150,Stretch=Stretch.Uniform}};
                };
                pick.ToolTipClosing+=delegate{pick.ToolTip="图片";};
            }else if(!hidden&&item.Text.Length>0){
                var preview=Label(item.Text.Length>400?item.Text.Substring(0,400)+"…":item.Text,Brushes.White,12);
                preview.TextWrapping=TextWrapping.Wrap;preview.MaxWidth=290;preview.MaxHeight=132;
                pick.ToolTip=new ToolTip{Content=preview,Background=Slate,BorderThickness=new Thickness(0),Padding=new Thickness(10)};
            }
            pick.Background=n==index?Slate:Brushes.Transparent;
            pick.MouseRightButtonUp+=(s,e)=>{e.Handled=true;Detail(item);};
            pick.Tag=item;entries.Add(pick);
            var star=owner.Icon(item.Star?"取消收藏":"收藏此条",item.Star?"\uE735":"\uE734",item.Star?Gold:Sub,()=>{
                item.Star=!item.Star;owner.SaveClips();
            });
            var more=owner.Icon("查看详情","\uE712",Sub,()=>Detail(item));
            star.Background=more.Background=Brushes.Transparent;
            if(choosing){
                int order=selected.IndexOf(item);
                if(order>=0)pick.Background=Ink(36,71,90);
                rows.Children.Add(Row(pick,Small(order<0?"选择":(order+1).ToString(),order<0?Sub:Mint,()=>pick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)))));
            }else rows.Children.Add(Row(pick,star,more));
        }
        void Keys(object sender,KeyEventArgs e){
            if(!Current)return;
            if(e.Key==Key.Escape&&(surface.Content!=main||choosing)){
                e.Handled=true;if(surface.Content==main){choosing=false;selected.Clear();}Home();return;
            }
            if(surface.Content!=main||entries.Count==0||!query.IsKeyboardFocusWithin)return;
            var mods=Keyboard.Modifiers;
            int digit=(int)e.Key-(int)Key.D1;
            if(e.Key==Key.Up||e.Key==Key.Down){
                e.Handled=true;
                int next=Math.Max(0,Math.Min(index+(e.Key==Key.Up?-1:1),entries.Count-1));
                if(next==index&&e.Key==Key.Down&&limit<Store.Items.Count){limit+=16;Refresh();next=Math.Min(index+1,entries.Count-1);}
                entries[index].Background=Brushes.Transparent;
                index=next;entries[index].Background=Highlight;entries[index].BringIntoView();return;
            }
            if(mods==ModifierKeys.Control&&digit>=0&&digit<Math.Min(9,entries.Count)){
                e.Handled=true;entries[digit].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;
            }
            if(e.Key==Key.Enter||e.Key==Key.C&&mods==ModifierKeys.Control&&query.SelectionLength==0){
                e.Handled=true;
                var b=entries[index];
                if(choosing)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else owner.UseClip((IslandClip)b.Tag,e.Key==Key.Enter,mods==ModifierKeys.Shift&&((IslandClip)b.Tag).Png==null);
            }
        }
        void Queue(){
            if(selected.Count==0){Message("请先选择内容");return;}
            owner.pendingPaste.Clear();owner.pendingPaste.AddRange(selected);selected.Clear();choosing=false;
            Refresh();
        }
        bool merging;
        async void Merge(){
            if(merging)return;
            if(selected.Count<2){Message("请至少选择两条");return;}
            var item=new IslandClip{Source="合并"};
            if(selected.All(x=>x.Files!=null))item.Files=selected.SelectMany(x=>x.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            else if(selected.All(x=>x.Png==null&&(x.Files!=null||x.Text.Length>0)))
                item.Text=String.Join(Environment.NewLine,selected.Select(x=>x.Files==null?x.Text:String.Join(Environment.NewLine,x.Files)));
            else if(selected.All(x=>x.Png!=null)){
                var ordered=selected.ToArray();
                merging=true;Message("正在拼图…");
                try{item.Png=await Task.Run(()=>IslandClipStore.StackImages(ordered));}
                finally{merging=false;}
                if(!Current||!root.IsLoaded||surface.Content!=main||!choosing||!selected.SequenceEqual(ordered))return;
                if(item.Png==null){Message("图片过大或无法合并");return;}
            }else{Message("混合内容请依次粘贴");return;}
            var combined=Store.Add(item);if(combined==null){Message("超出容量限制");return;}
            selected.Clear();choosing=false;tab=0;query.Clear();ResetList();Detail(combined);
        }
        static Border Edit(TextBox box,string help,string value,int max,double height){
            box.MaxLength=max;box.FontSize=13;box.Foreground=Brushes.White;box.Background=Brushes.Transparent;
            box.BorderThickness=new Thickness(0);box.CaretBrush=Blue;box.SelectionBrush=Blue;box.Padding=new Thickness(0);
            box.VerticalContentAlignment=height>48?VerticalAlignment.Top:VerticalAlignment.Center;
            box.AcceptsReturn=height>48;box.TextWrapping=height>48?TextWrapping.Wrap:TextWrapping.NoWrap;
            box.VerticalScrollBarVisibility=height>48?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            box.Text=value??"";AutomationProperties.SetName(box,help);
            var hint=Label(help,Sub,12);hint.IsHitTestVisible=false;
            hint.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            box.TextChanged+=delegate{hint.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
            var grid=new Grid();grid.Children.Add(hint);grid.Children.Add(box);
            return new Border{Height=height,CornerRadius=new CornerRadius(9),Padding=new Thickness(9,4,7,4),
                Background=Slate,Margin=new Thickness(2),Child=grid};
        }
        StackPanel Subpage(string title,params FrameworkElement[] actions){
            var page=new StackPanel();
            var header=Label(title,Brushes.White,14);header.Margin=new Thickness(5,0,0,0);header.FontWeight=FontWeights.SemiBold;
            page.Children.Add(Row(header,actions));
            surface.Tag=title;surface.Content=page;
            return page;
        }
        void Detail(IslandClip original){
            if(!Current)return;
            bool fresh=original==null;
            var item=fresh?new IslandClip{Source="常用文本",Star=true}:original.Snapshot();
            bool text=item.Png==null&&item.Files==null;
            var body=new TextBox();var title=new TextBox();var tags=new TextBox();
            var star=Small(item.Star?"已收藏":"收藏",Gold,delegate{});
            var pin=Small(item.Pin?"已置顶":"置顶",Mint,delegate{});
            star.Click+=delegate{item.Star=!item.Star;((TextBlock)star.Content).Text=item.Star?"已收藏":"收藏";};
            pin.Click+=delegate{item.Pin=!item.Pin;((TextBlock)pin.Content).Text=item.Pin?"已置顶":"置顶";};
            var panel=Subpage(fresh?"新建常用文本":item.Kind+"  ·  "+item.Time.ToString("MM/dd HH:mm"),star,pin,Small("返回",Sub,Home));
            if(item.Png!=null){
                panel.Children.Add(new Image{Source=IslandClipStore.Thumbnail(item,560),Stretch=Stretch.Uniform,Height=106,Margin=new Thickness(2)});
            }else{
                body.IsReadOnly=!text;
                panel.Children.Add(Edit(body,"输入常用文本",text?item.Text:String.Join(Environment.NewLine,item.Files),524288,106));
            }
            panel.Children.Add(Edit(title,"备注",item.Note,200,34));
            panel.Children.Add(Edit(tags,"标签，例如 工作 客户",item.Tags,240,34));
            Func<IslandClip> draft=()=>{
                var copy=item.Snapshot();
                copy.Note=title.Text.Trim();copy.Tags=tags.Text.Trim();
                if(text&&body.Text!=item.Text){copy.Text=body.Text;copy.Rtf="";copy.Html="";}
                return copy;
            };
            var bar=new WrapPanel();
            if(!fresh)bar.Children.Add(Small("删除",Coral,()=>Confirm(new[]{original})));
            if(item.Kind=="链接"&&WebAddress(item.Text)!=null)bar.Children.Add(Small("打开链接",Blue,()=>{
                var url=WebAddress(body.Text);
                if(url!=null)owner.OpenTarget(url.AbsoluteUri);else Message("需要有效的网页地址");
            }));
            if(!fresh){
                bar.Children.Add(Small("复制",Blue,()=>owner.UseClip(draft(),false)));
                bar.Children.Add(Small("粘贴",Mint,()=>owner.UseClip(draft(),true)));
                if(text&&item.Text.Length!=0)bar.Children.Add(Small("纯文本粘贴",Lilac,()=>owner.UseClip(draft(),true,true)));
                if(item.Files!=null)bar.Children.Add(Small("复制路径",Lilac,()=>owner.UseClip(new IslandClip{Text=body.Text},false,true)));
            }
            panel.Children.Add(bar);
            Footer(fresh?"新文本默认加入收藏":"编辑正文后另存为纯文本",Small("保存",Mint,()=>{
                if(!Current)return;
                var copy=draft();
                bool create=fresh||copy.Text!=item.Text;
                if(create&&String.IsNullOrWhiteSpace(copy.Text)){Message("请输入文本");return;}
                if(create){copy.Time=DateTime.Now;copy.Source="常用文本";}
                var saved=create?Store.Add(copy):original;
                if(saved==null||!Store.Items.Contains(saved)){Message("记录已过期或空间不足");return;}
                saved.Note=copy.Note;saved.Tags=copy.Tags;
                saved.Pin=create?saved.Pin||copy.Pin:copy.Pin;saved.Star=create?saved.Star||copy.Star:copy.Star;
                owner.SaveClips();if(create){tab=0;query.Clear();limit=16;index=0;}
                Home();Message(Store.Error!=""?Store.Error:"已保存");
            }));
            if(fresh)body.Focus();
        }
        void Confirm(IslandClip[] list){
            if(list.Length==0){Message("没有可删除的内容");return;}
            var page=Subpage("删除记录",Small("取消",Sub,Home));
            page.Children.Add(Tip("\uE74D",Coral,"删除这 "+list.Length+" 条记录？",
                "只移除灵动岛内的记录，保留原文件和系统剪贴板。\n删除后无法撤销。"));
            Footer(list.Any(x=>x.Star||x.Pin)?"包含收藏或置顶内容":"仅删除本地记录",Small("确认删除",Coral,()=>{
                if(!Current)return;
                Store.Items.RemoveAll(x=>list.Contains(x));selected.Clear();choosing=false;owner.SaveClips();Home();
            }));
        }
        void Symbols(){
            var panel=Subpage("表情与符号",Small("返回",Sub,Home));
            var input=new TextBox();
            panel.Children.Add(Field(input,"查找表情或符号，例如 爱心、箭头",Gold));
            var list=new StackPanel();
            panel.Children.Add(Scroll(list,184));
            var groups=new[]{
                "表情 笑脸 开心|😀 😃 😄 😆 😅 😂 🤣 😊 😍 🥳 😎 🤔 😭 😅 😴 🥺 😇 😘",
                "手势 赞 打招呼|👍 👏 🙌 👋 🤝 🙏 ✌ 👌 💪 🤞 ✍ 👀",
                "爱心 庆祝 鲜花|❤ 🧡 💛 💚 💙 💜 💕 🌹 🌸 🎉 🎂 🎁 🚀 ✨ 🔥",
                "办公 标记 勾选|✓ ✔ ✗ ✘ ✅ ❌ ⭐ ★ ☆ ● ○ ◆ ◇ □ ■ ① ② ③ ④ ⑤ ⑥ ⑦ ⑧ ⑨",
                "箭头 数学 单位|← ↑ → ↓ ↔ ➜ ⇒ ± × ÷ ≈ ≠ ≤ ≥ ∞ ∑ π ℃ ° ㎡ ‰ ¥ € £ © ®"
            };
            Action draw=()=>{
                list.Children.Clear();
                foreach(var group in groups){
                    if(group.IndexOf(input.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
                    var parts=group.Split('|');
                    var line=new WrapPanel();
                    list.Children.Add(Label("  "+parts[0],Sub,11.5));list.Children.Add(line);
                    foreach(string symbol in parts[1].Split(' ').Distinct()){
                        var t=Label(symbol,Brushes.White,17);t.FontFamily=new FontFamily("Segoe UI Emoji, Segoe UI Symbol");
                        t.HorizontalAlignment=HorizontalAlignment.Center;
                        var b=owner.ActionButton("粘贴 "+symbol,t,()=>owner.UseClip(new IslandClip{Text=symbol},true));
                        b.Width=36;b.Padding=new Thickness(1);line.Children.Add(b);
                    }
                }
                if(list.Children.Count==0)list.Children.Add(Tip("\uE899",Gold,"找不到符号","换一个关键词试试"));
            };
            input.TextChanged+=delegate{draw();};draw();Footer("点击即可粘贴到上一个窗口");
        }
        void Options(){
            if(!Current)return;
            var page=Subpage("剪贴板设置",Small("Windows 历史",Blue,()=>{owner.close();ShellBars.Shortcut(0x5B,0x56);}),Small("返回",Sub,Home));
            var items=new StackPanel();
            var exclude=new TextBox();
            var exclusion=Edit(exclude,"输入进程名，用逗号分隔",IslandOptions.Read("ClipboardExclude"),1024,34);
            Action save=()=>{IslandOptions.Save("ClipboardExclude",exclude.Text.Trim());owner.clipEpoch++;};
            items.Children.Add(Row(Label("  自动记录新复制的内容"),Small(owner.tracking?"已开启":"已关闭",owner.tracking?Mint:Sub,()=>{save();ToggleHistory();})));
            items.Children.Add(Row(Label("  全局快捷键   Ctrl + Shift + X"),Small(owner.shortcut?"已开启":"已关闭",owner.shortcut?Mint:Sub,()=>{
                save();IslandOptions.Save("ClipboardHotkey",owner.shortcut?"0":"1");owner.SyncClipboard();Options();
                if(!owner.shortcut&&IslandOptions.Read("ClipboardHotkey")=="1"){
                    IslandOptions.Save("ClipboardHotkey","0");Message("快捷键被占用，未开启");
                }
            })));
            var hint=Label("记录在本机加密保存，最多 200 条或 24 MiB。敏感预览会遮盖，请排除不希望记录的应用。关闭记录会保留已有历史。",Sub,11.5);
            hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(5,5,5,8);items.Children.Add(hint);
            items.Children.Add(Label("  排除应用  ·  例如 Weixin.exe, chrome",Sub,12));
            items.Children.Add(Row(exclusion,Small("保存",Blue,()=>{save();Message("已保存排除列表");})));
            var tips=Label("在搜索框按 ↑ ↓ 选择，Enter 粘贴，Shift + Enter 贴纯文本，Ctrl + C 复制，Ctrl + 1–9 快速粘贴。多选后可合并，或按选择顺序逐条粘贴。",Sub,11.5);
            tips.TextWrapping=TextWrapping.Wrap;tips.Margin=new Thickness(5);items.Children.Add(tips);
            page.Children.Add(Scroll(items,226));
            Footer(Store.Items.Count+" 条记录",Small("清理未收藏和未置顶",Sub,()=>Confirm(Store.Items.Where(x=>!x.Pin&&!x.Star).ToArray())),
                Small("全部清空",Coral,()=>Confirm(Store.Items.ToArray())));
        }
    }
}
