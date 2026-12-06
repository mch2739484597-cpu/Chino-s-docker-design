using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

internal sealed class AppShelf : Grid {
    const int CellWidth=103,CellHeight=87;
    const int RowHeight=39;
    ContextMenu actions;
    volatile int menuRequest;
    static readonly SemaphoreSlim menuReader=new SemaphoreSlim(1);
    internal bool MenuOpen {get{return actions!=null && actions.IsOpen;}}
    internal bool InMenu(IntPtr hwnd){
        var src=actions==null?null:PresentationSource.FromVisual(actions) as System.Windows.Interop.HwndSource;
        return src!=null && src.Handle==hwnd;
    }
    readonly bool indexed;
    readonly ScrollViewer scroll=new ScrollViewer();
    readonly UniformGrid letters=new UniformGrid{Columns=1,Rows=5,Visibility=Visibility.Hidden};
    readonly Dictionary<char,int> sections=new Dictionary<char,int>();
    readonly Dictionary<int,char> headers=new Dictionary<int,char>();
    readonly List<CatalogApp> rows=new List<CatalogApp>();
    readonly Windows.Globalization.Collation.CharacterGroupings alphabet;
    readonly ScaleTransform scale=new ScaleTransform();
    int transition;
    readonly Canvas canvas=new Canvas();
    readonly Dictionary<int,StackPanel> visible=new Dictionary<int,StackPanel>();
    readonly Func<string,ImageSource> getIcon;
    readonly Action<CatalogApp> launch,pin;
    readonly Action<CatalogApp,CatalogCommand> execute;
    readonly SemaphoreSlim workers;
    List<CatalogApp> all=new List<CatalogApp>(),matches=new List<CatalogApp>();
    string query="";bool ready;
    readonly TextBlock message=new TextBlock{Margin=new Thickness(6)};
    internal AppShelf(bool indexed,Func<string,ImageSource> icon,SemaphoreSlim workers,Action<CatalogApp> launch,Action<CatalogApp> pin,Action<CatalogApp,CatalogCommand> execute){
        this.getIcon=icon;this.workers=workers;this.launch=launch;this.pin=pin;this.execute=execute;
        this.indexed=indexed;
        if(indexed)alphabet=new Windows.Globalization.Collation.CharacterGroupings("zh-CN");
        scroll.PanningMode=PanningMode.VerticalOnly;canvas.Background=Brushes.Transparent;
        scroll.Content=canvas;scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        ClipToBounds=true;
        scroll.Margin=new Thickness(5);letters.Margin=new Thickness(6);
        Children.Add(scroll);Children.Add(letters);RenderTransformOrigin=new Point(.5,.5);RenderTransform=scale;
        Resources[typeof(ScrollBar)]=QuickControls.ScrollStyle();
        Unloaded+=(s,e)=>{if(actions!=null)actions.IsOpen=false;visible.Clear();canvas.Children.Clear();};
        SizeChanged+=(s,e)=>LayoutPage();scroll.ScrollChanged+=(s,e)=>LayoutPage();Filter("");
    }
    List<CatalogApp> pendingCatalog;
    bool waitingForRelease;
    string indexKeys;
    internal void SetApps(List<CatalogApp> apps){
        if(MenuOpen){pendingCatalog=apps;return;}
        if(IsMouseOver&&Mouse.LeftButton==MouseButtonState.Pressed){
            pendingCatalog=apps;
            if(!waitingForRelease)RefreshAfterRelease();
            return;
        }
        pendingCatalog=null;
        if(ready&&all.Count==apps.Count&&all.Zip(apps,(a,b)=>a.Name==b.Name&&a.Target==b.Target).All(equal=>equal))return;
        // Keep the row at the top in place when AppsFolder finishes after the shortcut scan.
        double offset=scroll.VerticalOffset;
        int top=(int)(offset/RowHeight);
        char group='\0';
        CatalogApp anchor=null;
        if(indexed&&top<rows.Count){
            anchor=rows[top];group=anchor==null?headers[top]:Initial(anchor.Name);
        }
        all=apps;ready=true;Rebuild();
        if(indexed&&sections.ContainsKey(group)){
            int row=anchor==null?-1:rows.FindIndex(a=>a!=null&&String.Equals(a.Target,anchor.Target,StringComparison.OrdinalIgnoreCase));
            offset=(row<0?sections[group]:row)*RowHeight+offset%RowHeight;
        }
        scroll.ScrollToVerticalOffset(offset);
    }
    async void RefreshAfterRelease(){
        waitingForRelease=true;
        try{
            while(IsLoaded&&Mouse.LeftButton==MouseButtonState.Pressed)await Task.Delay(60);
            if(IsLoaded&&pendingCatalog!=null)SetApps(pendingCatalog);
        }finally{waitingForRelease=false;}
    }
    internal void OpenFirst(){if(matches.Count>0)launch(matches[0]);}
    internal void Filter(string text){
        query=text;
        transition++;ResetZoom();letters.Visibility=Visibility.Hidden;scroll.Visibility=Visibility.Visible;
        Rebuild();scroll.ScrollToTop();
    }
    void Rebuild(){
        matches=all.Where(a=>a.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
        canvas.Children.Clear();visible.Clear();
        if(indexed){
            sections.Clear();headers.Clear();rows.Clear();
            foreach(var group in matches.GroupBy(a=>Initial(a.Name)).OrderBy(g=>g.Key)){
                sections.Add(group.Key,rows.Count);headers.Add(rows.Count,group.Key);rows.Add(null);
                rows.AddRange(group.OrderBy(a=>a.Name,StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),true)));
            }
            string keys=(sections.ContainsKey('#')?"#":"")+"ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            if(keys!=indexKeys){
                indexKeys=keys;letters.Children.Clear();
                int next=0;
                for(int i=0;i<letters.Rows;i++){
                    int count=keys.Length/letters.Rows+(i<keys.Length%letters.Rows?1:0);
                    var line=new UniformGrid{Rows=1,Columns=count};letters.Children.Add(line);
                    for(int j=0;j<count;j++){
                        char letter=keys[next++];var tile=QuickControls.ActionButton(letter.ToString(),()=>SwitchIndex(false,letter));
                        tile.FontSize=18;tile.HorizontalContentAlignment=HorizontalAlignment.Center;
                        tile.Tag=letter;line.Children.Add(tile);
                    }
                }
            }
            foreach(var tile in letters.Children.Cast<UniformGrid>().SelectMany(line=>line.Children.Cast<Button>())){
                tile.IsEnabled=sections.ContainsKey((char)tile.Tag);tile.Opacity=tile.IsEnabled?1:.38;
            }
        }
        if(matches.Count==0){message.Text=ready?"没有匹配的应用":"正在读取应用…";canvas.Children.Add(message);}
        LayoutPage();
    }
    char Initial(string name){
        string group=alphabet.Lookup(name.TrimStart());
        if(!String.IsNullOrEmpty(group)){
            char letter=Char.ToUpperInvariant(group[group.Length-1]);if(letter>='A'&&letter<='Z')return letter;
        }
        return '#';
    }
    void ResetZoom(){
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,null);scale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        BeginAnimation(OpacityProperty,null);
    }
    void Zoom(double from,double to,double alpha,double end,int ms,Action done){
        var time=TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?ms:0);
        var ease=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut};
        var size=new System.Windows.Media.Animation.DoubleAnimation(from,to,time){EasingFunction=ease};
        scale.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,size);scale.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,size);
        var fade=new System.Windows.Media.Animation.DoubleAnimation(alpha,end,time){EasingFunction=ease};
        if(done!=null)fade.Completed+=(s,e)=>done();this.AnimateAtDisplayRate(OpacityProperty,fade);
    }
    void SwitchIndex(bool show,char letter){
        int id=++transition;
        Zoom(1,show?.78:1.08,1,0,120,()=>{
            if(id!=transition)return;
            scroll.Visibility=show?Visibility.Hidden:Visibility.Visible;
            letters.Visibility=show?Visibility.Visible:Visibility.Hidden;
            int row;
            if(!show&&sections.TryGetValue(letter,out row)){scroll.ScrollToVerticalOffset(row*RowHeight);scroll.UpdateLayout();}
            Zoom(show?1.07:.78,1,0,1,180,null);
        });
    }
    void LayoutPage(){
        int columns=indexed?1:Math.Max(1,(int)(scroll.ViewportWidth/CellWidth));
        int height=indexed?RowHeight:CellHeight,count=indexed?rows.Count:matches.Count;
        canvas.Height=Math.Max(28,Math.Ceiling(count/(double)columns)*height+(indexed&&headers.Count>0?Math.Max(0,scroll.ViewportHeight-(count-sections.Values.Max())*height):0));
        int first=Math.Max(0,(int)(scroll.VerticalOffset/height)*columns);
        int end=Math.Min(count,first+((int)Math.Ceiling(scroll.ViewportHeight/height)+2)*columns);
        foreach(int i in visible.Keys.Where(i=>i<first||i>=end).ToArray()){canvas.Children.Remove(visible[i]);visible.Remove(i);}
        for(int i=first;i<end;i++){
            StackPanel cell;
            if(!visible.TryGetValue(i,out cell)){
                var app=indexed?rows[i]:matches[i];
                if(app==null){
                    char letter=headers[i];cell=new StackPanel();
                    var header=QuickControls.ActionButton(letter.ToString(),()=>SwitchIndex(true,letter));
                    header.Padding=new Thickness(12,0,12,0);header.FontSize=16;header.Height=height-4;
                    header.Margin=new Thickness(0);header.Background=Brushes.Transparent;header.BorderThickness=new Thickness(0);
                    cell.Children.Add(header);visible.Add(i,cell);canvas.Children.Add(cell);
                }
                else{
                    cell=new StackPanel{Orientation=indexed?Orientation.Horizontal:Orientation.Vertical,Width=indexed?Math.Max(1,scroll.ViewportWidth-8):CellWidth-4,Height=height-4,Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip=app.Name};
                    visible.Add(i,cell);canvas.Children.Add(cell);
                    var pic=new Grid{Height=indexed?32:50,Width=indexed?45:CellWidth-4};cell.Children.Add(pic);
                    pic.Children.Add(new TextBlock{Text=app.Name.Substring(0,1),FontSize=25,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center});
                    cell.Children.Add(new TextBlock{Text=app.Name,FontSize=indexed?14:12,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                    var normal=Brushes.Transparent;
                    cell.MouseEnter+=(s,e)=>cell.SetResourceReference(Panel.BackgroundProperty,"PanelHover");cell.MouseLeave+=(s,e)=>cell.Background=normal;
                    bool pressedHere=false;
                    cell.MouseLeftButtonDown+=(s,e)=>pressedHere=true;
                    cell.MouseLeave+=(s,e)=>pressedHere=false;
                    cell.MouseLeftButtonUp+=(s,e)=>{if(pressedHere){pressedHere=false;launch(app);}};
                    cell.ContextMenu=AppMenu(app);
                    Fill(i,cell,pic,app.Target);
                }
            }
            if(indexed)cell.Width=Math.Max(1,scroll.ViewportWidth-4);
            Canvas.SetLeft(cell,(i%columns)*CellWidth+2);Canvas.SetTop(cell,(i/columns)*height+2);
        }
    }
    ContextMenu AppMenu(CatalogApp app){
        var menu=GlassMenu.ForPanel(indexed?GlassPanel.StartMenu:GlassPanel.Applications);
        menu.Items.Add(Dock.AppCommand("固定到 Dock","\uE718",()=>pin(app)));
        var admin=CatalogItem(app,"以管理员身份运行","\uEA18");
        var location=CatalogItem(app,"打开文件位置","\uE838");
        var uninstall=CatalogItem(app,"卸载","\uE74D");
        menu.Items.Add(admin);menu.Items.Add(location);menu.Items.Add(uninstall);
        menu.Opened+=async (s,e)=>{
            actions=menu;
            int request=++menuRequest;
            foreach(var row in new[]{admin,location,uninstall})SetCommand(row,null,"正在读取此应用的可用操作…");
            await menuReader.WaitAsync().ConfigureAwait(false);
            CatalogActions available=null;
            try{
                if(menuRequest!=request)return;
                available=await CatalogActions.ReadAsync(app.Target).ConfigureAwait(false);
            }catch(Exception error){
                RunLog.Error("catalog.actions",error);
            }finally{menuReader.Release();}
            try{
                await Dispatcher.InvokeAsync(()=>{
                    if(actions!=menu||!menu.IsOpen||menuRequest!=request)return;
                    if(available==null){
                        foreach(var row in new[]{admin,location,uninstall})SetCommand(row,null,"暂时无法读取，请重新打开菜单。");
                        return;
                    }
                    SetCommand(admin,available.Administrator,"Windows 未为此应用提供管理员启动。");
                    SetCommand(location,available.Location,"Windows 未公开此应用的文件位置。");
                    SetCommand(uninstall,available.Uninstall,"此项目没有可用的应用卸载入口。");
                });
            }catch(TaskCanceledException){} // Dispatcher shutdown.
        };
        menu.Closed+=(s,e)=>{if(actions==menu){actions=null;menuRequest++;
            if(pendingCatalog!=null){var next=pendingCatalog;pendingCatalog=null;SetApps(next);}
        }};
        return menu;
    }
    MenuItem CatalogItem(CatalogApp app,string title,string glyph){
        MenuItem row=null;
        row=Dock.AppCommand(title,glyph,()=>{
            var command=row.Tag as CatalogCommand;
            if(command!=null)execute(app,command);
        });
        row.IsEnabled=false;
        ToolTipService.SetShowOnDisabled(row,true);
        return row;
    }
    static void SetCommand(MenuItem row,CatalogCommand command,string unavailable){
        row.Tag=command;
        row.IsEnabled=command!=null;
        row.ToolTip=command==null?unavailable:null;
    }
    async void Fill(int index,StackPanel cell,Grid pic,string target){
        await workers.WaitAsync();
        try{
            StackPanel current;if(!visible.TryGetValue(index,out current)||current!=cell)return;
            var image=await Task.Run(()=>getIcon(target));
            if(image!=null && visible.TryGetValue(index,out current)&&current==cell){
                pic.Children.Clear();pic.Children.Add(new Image{Source=image,Height=indexed?27:40,Width=indexed?27:40});
            }
        }finally{workers.Release();}
    }
}
