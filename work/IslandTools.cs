using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// System clipboard history is opt-in. The other pages share the same lifecycle.
internal sealed partial class IslandTools : IDisposable {
    readonly Action close;
    readonly Action<IslandActivity> publish;
    readonly Action<string> clear;
    readonly Func<string,bool> enabled;
    bool disposed;
    internal IslandTools(Action close,Action<IslandActivity> publish,Action<string> clear,Func<string,bool> enabled){
        this.close=close;this.publish=publish;this.clear=clear;this.enabled=enabled;
    }
    public void Dispose(){
        disposed=true;
        if(copying!=null)copying.Cancel();
        StopAssistant();
        StopClipboard();paths.Clear();
        refreshFiles=null;fileProgress=null;
    }
    internal FrameworkElement Page(string id){
        if(disposed||!enabled(id))return Label("已停用此工具",Sub);
        FrameworkElement body;
        switch(id){
            case "clipboard":body=ClipboardPage();break;
            case "files":body=FilesPage();break;
            case "ai":body=AssistantPage();break;
            default:body=SearchPage();break;
        }
        return new Border{Width=368,MaxHeight=310,Padding=new Thickness(12,4,12,10),Child=body};
    }

    static SolidColorBrush Ink(byte r,byte g,byte b){
        var b1=new SolidColorBrush(Color.FromRgb(r,g,b));b1.Freeze();return b1;
    }
    static readonly Brush Sub=Ink(179,179,192),Blue=Ink(105,183,255),Mint=Ink(95,230,197),
        Lilac=Ink(203,164,255),Gold=Ink(255,203,81),Coral=Ink(255,144,137),
        Slate=Ink(35,35,40),Highlight=Ink(57,57,65);
    static readonly FontFamily Icons=new FontFamily("Segoe MDL2 Assets");
    internal static TextBlock Label(string text,Brush color=null,double size=13){
        return new TextBlock{Text=text,Foreground=color??Brushes.White,FontSize=size,
            TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    }
    internal static TextBlock Symbol(string glyph,Brush tint){
        var s=Label(glyph,tint,16);s.FontFamily=Icons;s.HorizontalAlignment=HorizontalAlignment.Center;return s;
    }
    internal static Grid Row(FrameworkElement primary,params FrameworkElement[] tools){
        var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition());row.Children.Add(primary);
        foreach(var tool in tools){
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetColumn(tool,row.ColumnDefinitions.Count-1);
            row.Children.Add(tool);
        }
        return row;
    }
    internal static ControlTemplate RoundedButton(){
        var edge=new FrameworkElementFactory(typeof(Border));
        edge.SetValue(Border.CornerRadiusProperty,new CornerRadius(11));
        edge.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        edge.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var body=new FrameworkElementFactory(typeof(ContentPresenter));
        body.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        edge.AppendChild(body);
        var t=new ControlTemplate(typeof(Button)){VisualTree=edge};
        foreach(var prop in new[]{UIElement.IsMouseOverProperty,UIElement.IsKeyboardFocusedProperty,System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty}){
            var hover=new Trigger{Property=prop,Value=true};
            hover.Setters.Add(new Setter(Control.BackgroundProperty,Highlight));t.Triggers.Add(hover);
        }
        return t;
    }
    readonly ControlTemplate buttonTemplate=RoundedButton();
    Button ActionButton(string name,FrameworkElement child,Action run){
        var b=new Button{Content=child,ToolTip=name,Foreground=Brushes.White,
            Background=Slate,Template=buttonTemplate,Padding=new Thickness(9,3,9,3),
            Margin=new Thickness(2),MinHeight=36,MinWidth=36,Cursor=Cursors.Hand};
        AutomationProperties.SetName(b,name);
        b.Click+=(s,e)=>{e.Handled=true;if(!disposed)run();};
        return b;
    }
    Button Chip(string name,Brush tint,Action run){
        var text=Label(name,tint);text.FontWeight=FontWeights.SemiBold;
        text.HorizontalAlignment=HorizontalAlignment.Center;
        return ActionButton(name,text,run);
    }
    Button Icon(string name,string glyph,Brush tint,Action run){
        return ActionButton(name,Symbol(glyph,tint),run);
    }
    Button Item(string name,string glyph,string note,Brush tint,Action run){
        var row=new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(26)});
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text=new StackPanel{Margin=new Thickness(6,0,0,0)};
        text.Children.Add(Label(name,null,14));
        if(!String.IsNullOrWhiteSpace(note))text.Children.Add(Label(note,Sub,11.5));
        row.Children.Add(Symbol(glyph,tint));Grid.SetColumn(text,1);row.Children.Add(text);
        var item=ActionButton(name,row,run);item.Background=Brushes.Transparent;return item;
    }
    internal static ScrollViewer Scroll(FrameworkElement content,double height){
        return new ScrollViewer{Content=content,Height=height,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly,
            CanContentScroll=false,Focusable=false};
    }
    static FrameworkElement Tip(string glyph,Brush tint,string title,string detail){
        var box=new StackPanel{Margin=new Thickness(2,26,2,0)};
        var mark=Symbol(glyph,tint);mark.FontSize=26;
        box.Children.Add(mark);
        var heading=Label(title,null,15);heading.TextAlignment=TextAlignment.Center;
        heading.Margin=new Thickness(0,10,0,4);heading.FontWeight=FontWeights.SemiBold;box.Children.Add(heading);
        var hint=Label(detail,Sub,12);hint.TextAlignment=TextAlignment.Center;hint.TextWrapping=TextWrapping.Wrap;
        box.Children.Add(hint);return box;
    }
    internal static FrameworkElement Field(TextBox input,string placeholder,Brush accent){
        input.MaxLength=400;input.FontSize=14;input.BorderThickness=new Thickness(0);input.Padding=new Thickness(0);
        input.VerticalContentAlignment=VerticalAlignment.Center;input.Foreground=Brushes.White;
        input.SelectionBrush=accent;input.Background=Brushes.Transparent;input.CaretBrush=accent;
        AutomationProperties.SetName(input,placeholder);
        var hint=Label(placeholder,Sub,14);hint.IsHitTestVisible=false;hint.Margin=new Thickness(2,0,0,0);
        input.TextChanged+=delegate{hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
        var box=new Grid();box.Children.Add(hint);box.Children.Add(input);
        input.Loaded+=delegate{
            input.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(input.IsVisible){input.Focus();Keyboard.Focus(input);}
            }));
        };
        return new Border{Background=Slate,Child=box,Height=38,CornerRadius=new CornerRadius(12),
            Padding=new Thickness(10,2,10,2),Margin=new Thickness(2)};
    }
    static string SingleLine(string text){
        if(text.Length>128)text=text.Substring(0,128)+"…";
        return text.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
    }
    void CopyText(string text,TextBlock status){
        try{Clipboard.SetText(text);status.Text="已复制到剪贴板";}
        catch(Exception){status.Text="剪贴板正忙，请稍后重试";}
    }
    static Uri WebAddress(string text){
        Uri link;string value=text.Trim();
        if(value.Length>2048||value.Any(ch=>char.IsWhiteSpace(ch)||char.IsControl(ch))||
            value.IndexOfAny(new[]{'\\','"','<','>'})>=0||!Uri.TryCreate(value,UriKind.Absolute,out link))return null;
        return (value.StartsWith("http://",StringComparison.OrdinalIgnoreCase)||value.StartsWith("https://",StringComparison.OrdinalIgnoreCase))
            &&String.IsNullOrEmpty(link.UserInfo)&&!String.IsNullOrEmpty(link.Host)?link:null;
    }
    readonly List<string> paths=new List<string>();
    internal bool HasFiles {get{return paths.Count>0;}}
    Action refreshFiles;
    TextBlock fileProgress;
    CancellationTokenSource copying;
    string fileStatus="仅暂存路径，移除不会删除原文件";
    internal void Drop(string[] dropped){
        if(disposed||dropped==null||!enabled("files"))return;
        int before=paths.Count;
        foreach(string path in dropped){
            if(paths.Count>=64)break;
            try{
                if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path)||path.IndexOf('"')>=0)continue;
                var full=Path.GetFullPath(path);
                if(!paths.Contains(full,StringComparer.OrdinalIgnoreCase))paths.Add(full);
            }catch(Exception){continue;}
        }
        if(copying==null)fileStatus=paths.Count>=64?"暂存区上限 64 项":"新增 "+(paths.Count-before)+" 项 · 点击定位，拖出复制";
        if(refreshFiles!=null)refreshFiles();
    }
    FrameworkElement FilesPage(){
        var box=new StackPanel();var list=new StackPanel();var toolbar=new Grid();
        var status=Label(fileStatus,Sub,12);status.Margin=new Thickness(6,5,2,4);
        box.Children.Add(toolbar);box.Children.Add(status);box.Children.Add(Scroll(list,218));
        Action redraw=()=>{
            toolbar.Children.Clear();
            toolbar.Children.Add(Row(Chip("添加文件",Gold,()=>{
                var pick=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Title="添加到暂存区",DereferenceLinks=false};
                try{if(pick.ShowDialog(Window.GetWindow(box))==true)Drop(pick.FileNames);}
                catch(Exception){status.Text="无法打开选择器，请稍后重试";}
            }),copying==null?Chip("复制到…",Blue,()=>{
                try{ChooseDestination(box);}catch(Exception){status.Text="无法打开目录选择器，请稍后重试";}
            }):
                Chip("取消传输",Coral,()=>{if(copying!=null)copying.Cancel();}),
                Chip("清空",Sub,()=>{paths.Clear();if(copying==null)fileStatus="已清空暂存，原文件不受影响";if(refreshFiles!=null)refreshFiles();})));
            status.Text=fileStatus;list.Children.Clear();
            if(!HasFiles)list.Children.Add(Tip("\uE8B7",Gold,"拖入文件或文件夹","点击条目在资源管理器中查看\n可将单个条目拖到其他应用"));
            foreach(string path in paths){
                var name=Path.GetFileName(path);
                var file=Item(String.IsNullOrEmpty(name)?path:name,"\uE8A5",Path.GetDirectoryName(path),Gold,()=>{
                    if(!File.Exists(path)&&!Directory.Exists(path)){status.Text="原文件已移动或暂时无法访问";return;}
                    OpenTarget("explorer.exe","/select,\""+path+"\"");
                });
                file.ToolTip=path;
                Point? origin=null;
                file.PreviewMouseLeftButtonDown+=(s,e)=>origin=e.GetPosition(file);
                file.PreviewMouseMove+=(s,e)=>{
                    if(!origin.HasValue||e.LeftButton!=MouseButtonState.Pressed)return;
                    var delta=e.GetPosition(file)-origin.Value;
                    if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                    origin=null;file.ReleaseMouseCapture();e.Handled=true;
                    try{DragDrop.DoDragDrop(file,new DataObject(DataFormats.FileDrop,new[]{path}),DragDropEffects.Copy);}
                    catch(Exception){status.Text="拖放未完成，原文件不受影响";}
                };
                list.Children.Add(Row(file,Icon("移出暂存区","\uE711",Sub,()=>{paths.Remove(path);if(refreshFiles!=null)refreshFiles();})));
            }
        };
        refreshFiles=redraw;fileProgress=status;
        // An independent window reparents the same visual. It unloads and loads again in one dispatcher turn.
        box.Unloaded+=delegate{box.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
            if(!box.IsLoaded&&refreshFiles==redraw){refreshFiles=null;fileProgress=null;}
        }));};
        redraw();return box;
    }
    void ChooseDestination(FrameworkElement owner){
        if(copying!=null)return;
        if(!HasFiles){fileStatus="请先添加文件";if(refreshFiles!=null)refreshFiles();return;}
        using(var picker=new System.Windows.Forms.FolderBrowserDialog()){
            picker.Description="复制暂存文件到此位置。重名文件自动编号，文件夹请直接拖出。";
            var handle=new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(owner)).Handle;
            if(picker.ShowDialog(new PickerOwner{Handle=handle})==System.Windows.Forms.DialogResult.OK&&!disposed)
                CopyFiles(paths.ToArray(),picker.SelectedPath);
        }
    }
    sealed class PickerOwner:System.Windows.Forms.IWin32Window {public IntPtr Handle {get;set;}}
    static string NewCopyName(string folder,string name,int n){
        return Path.Combine(folder,n==0?name:Path.GetFileNameWithoutExtension(name)+" ("+n+")"+Path.GetExtension(name));
    }
    delegate uint ProgressRoutine(long total,long transferred,long streamSize,long streamBytes,
        uint streamNumber,uint reason,IntPtr source,IntPtr target,IntPtr data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CopyFileEx(string source,string target,ProgressRoutine progress,IntPtr data,IntPtr cancel,uint flags);

    // CopyFileEx retains NTFS metadata (including Zone.Identifier). Stage only the
    // current file and never replace an existing destination, including races.
    internal static void CopyOne(string source,string folder,CancellationToken token,Action<double> progress){
        string partial=Path.Combine(folder,".chino-"+Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try{
            token.ThrowIfCancellationRequested();
            ProgressRoutine callback=(total,bytes,size,sent,number,reason,input,output,data)=>{
                try{
                    if(total>0)progress(Math.Min(1,bytes/(double)total));
                    return token.IsCancellationRequested?1u:0u;
                }catch(Exception){return 1;}
            };
            const uint FailIfExists=1;
            if(!CopyFileEx(source,partial,callback,IntPtr.Zero,IntPtr.Zero,FailIfExists)){
                int error=Marshal.GetLastWin32Error();
                token.ThrowIfCancellationRequested();
                throw new IOException("复制未完成",new System.ComponentModel.Win32Exception(error));
            }
            created=true;
            for(int i=0;i<10000;i++){
                token.ThrowIfCancellationRequested();
                var path=NewCopyName(folder,Path.GetFileName(source),i);
                if(File.Exists(path)||Directory.Exists(path))continue;
                try{File.Move(partial,path);created=false;return;}
                catch(IOException){if(!File.Exists(path)&&!Directory.Exists(path))throw;}
            }
            throw new IOException();
        }finally{if(created)try{
            var flags=File.GetAttributes(partial);
            if((flags&FileAttributes.ReadOnly)!=0)File.SetAttributes(partial,flags&~FileAttributes.ReadOnly);
            File.Delete(partial);
        }catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    async void CopyFiles(string[] files,string folder){
        var session=copying=new CancellationTokenSource();
        var token=session.Token;int done=0,skipped=0;
        Action<double> update=fraction=>{
            if(disposed||copying!=session||token.IsCancellationRequested)return;
            fileStatus="正在复制 "+files.Length+" 项 · "+fraction.ToString("P0");
            if(fileProgress!=null)fileProgress.Text=fileStatus;
            if(enabled("transfer"))publish(new IslandActivity{Id="transfer",Title="正在复制文件",Subtitle=fileStatus,
                Compact=fraction.ToString("P0"),Glyph="\uE8B7",Color="#FFCC55",Priority=40,Progress=fraction,
                Open=()=>OpenTarget(folder),ActionLabel="查看",Second=()=>{if(session==copying)session.Cancel();},SecondLabel="取消"});
        };
        var reporter=new Progress<double>(update);
        if(refreshFiles!=null)refreshFiles();
        update(0);
        try{
            await Task.Run(()=>{
                var timer=Stopwatch.StartNew();
                for(int i=0;i<files.Length;i++){
                    token.ThrowIfCancellationRequested();
                    try{
                        if(!File.Exists(files[i])){skipped++;continue;}
                        CopyOne(files[i],folder,token,value=>{
                            if(timer.ElapsedMilliseconds<120)return;
                            timer.Restart();
                            ((IProgress<double>)reporter).Report((i+value)/files.Length);
                        });
                        done++;
                    }catch(IOException){skipped++;}catch(UnauthorizedAccessException){skipped++;}
                }
            });
            fileStatus="已复制 "+done+" 项"+(skipped==0?"":" · 跳过 "+skipped+" 项（文件夹或不可访问）");
        }catch(OperationCanceledException){fileStatus="已取消 · 已完成的 "+done+" 项保留在目标文件夹";}
        catch(Exception){fileStatus="传输中断，请检查源文件和目标位置";}
        finally{copying=null;session.Dispose();}
        if(disposed)return;
        if(refreshFiles!=null)refreshFiles();
        clear("transfer");
        if(enabled("transfer"))publish(new IslandActivity{Id="transfer",Title=fileStatus,Subtitle=Path.GetFileName(folder),
            Compact=done+"/"+files.Length,Glyph="\uE8B7",Color=done==files.Length?"#58DFBA":"#FFCC55",
            Priority=80,Seconds=5,Open=()=>OpenTarget(folder),ActionLabel="查看"});
    }
}
