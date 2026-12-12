using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

internal sealed class IslandExtras : IDisposable {
    readonly Random random=new Random();
    readonly Stopwatch stopwatch=new Stopwatch();
    DispatcherTimer timer;
    int best;
    static readonly CultureInfo Numbers=CultureInfo.InvariantCulture;
    static Brush ColorOf(byte r,byte g,byte b){
        var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;
    }
    static readonly Brush Sky=ColorOf(116,192,255),Green=ColorOf(99,229,184),Violet=ColorOf(207,174,255),
        Amber=ColorOf(255,207,100),Rose=ColorOf(255,149,163),Hint=ColorOf(183,186,197),
        Surface=ColorOf(35,36,43),Hover=ColorOf(54,55,64);
    readonly ControlTemplate template=ButtonTemplate();
    internal FrameworkElement Page(string id){
        var page=new Border{Width=368,MaxHeight=310,Background=ColorOf(17,18,22),Padding=new Thickness(12,4,12,10)};
        page.Child=id=="graph"?Graph():id=="games"?Games():Kit();
        if(id=="games"){
            current=page;
            page.Unloaded+=delegate{page.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                if(!page.IsLoaded&&current==page){Stop();current=null;}
            }));};
        }
        return page;
    }
    Border current;
    void Stop(){
        if(timer!=null){timer.Stop();timer=null;}
        stopwatch.Reset();
    }
    public void Dispose(){Stop();current=null;}
    void After(int ms,Action action){
        Stop();
        var next=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        next.Tick+=delegate{next.Stop();if(timer==next){timer=null;action();}};
        timer=next;next.Start();
    }
    static TextBlock Text(string text,Brush ink,double size=13){
        return new TextBlock{Text=text,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis,FontSize=size,Foreground=ink,Margin=new Thickness(2)};
    }
    static ControlTemplate ButtonTemplate(){
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        border.AppendChild(content);
        var ct=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(var p in new[]{UIElement.IsMouseOverProperty,UIElement.IsKeyboardFocusedProperty,ButtonBase.IsPressedProperty}){
            var trigger=new Trigger{Property=p,Value=true};
            trigger.Setters.Add(new Setter(Control.BackgroundProperty,Hover));ct.Triggers.Add(trigger);
        }
        return ct;
    }
    Button Key(string name,Brush ink,Action run){
        var item=new Button{Content=name,FontSize=13.5,FontWeight=FontWeights.SemiBold,
            Foreground=ink,Template=template,Background=Surface,Cursor=Cursors.Hand,Margin=new Thickness(2),MinHeight=36};
        item.Click+=(s,e)=>{e.Handled=true;run();};return item;
    }
    static UniformGrid Row(params FrameworkElement[] kids){
        var row=new UniformGrid{Rows=1};foreach(var c in kids)row.Children.Add(c);return row;
    }
    static Border Input(string text,string description,out TextBox input){
        input=new TextBox{Text=text,Background=Brushes.Transparent,CaretBrush=Green,Foreground=Brushes.White,
            MaxLength=144,VerticalContentAlignment=VerticalAlignment.Center,FontSize=16,BorderThickness=new Thickness(0),
            FontFamily=new FontFamily("Consolas, Microsoft YaHei UI")};
        AutomationProperties.SetName(input,description);
        var focus=input;
        input.Loaded+=delegate{focus.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
            if(focus.IsVisible){focus.Focus();Keyboard.Focus(focus);focus.SelectAll();}
        }));};
        return new Border{Child=input,Padding=new Thickness(10,1,10,1),Margin=new Thickness(2),
            CornerRadius=new CornerRadius(11),Height=38,Background=Surface};
    }
    static void Copy(string value,TextBlock result){
        if(String.IsNullOrEmpty(value))return;
        try{Clipboard.SetText(value);result.Text="已复制  "+value;}
        catch(Exception){result.Text="剪贴板正忙，请重试";}
    }
    static bool Finite(double value){return !Double.IsInfinity(value)&&!Double.IsNaN(value);}
    static string Format(double value){return Finite(value)?value.ToString("G10",Numbers):"未定义";}

    // Bounded arithmetic grammar. Expressions can only combine constants, x and the listed math functions.
    internal sealed class Formula {
        readonly string line;
        int cursor;
        Formula(string source){
            if(String.IsNullOrWhiteSpace(source)||source.Length>144)throw new FormatException();
            line=source.Trim().ToLowerInvariant().Replace('×','*').Replace('÷','/').Replace('−','-');
            if(line.StartsWith("y=",StringComparison.Ordinal))cursor=2;
        }
        char Next {
            get{
                while(cursor<line.Length&&char.IsWhiteSpace(line[cursor]))cursor++;
                return cursor<line.Length?line[cursor]:'\0';
            }
        }
        bool Eat(char c){if(Next!=c)return false;cursor++;return true;}
        public static Func<double,double> Parse(string source){
            var reader=new Formula(source);var f=reader.Sum();
            if(reader.Next!='\0'||reader.cursor!=reader.line.Length)throw new FormatException();
            return f;
        }
        Func<double,double> Sum(){
            var f=Product();
            while(Next=='+'||Next=='-'){
                var left=f;bool add=line[cursor++]=='+';var right=Product();
                f=x=>add?left(x)+right(x):left(x)-right(x);
            }
            return f;
        }
        Func<double,double> Product(){
            var f=Unary();
            while(Next=='*'||Next=='/'||Next=='%'||Next=='('||char.IsLetter(Next)){
                var left=f;char op=Next;
                if(op=='*'||op=='/'||op=='%')cursor++;
                var right=Unary();
                f=x=>op=='/'?left(x)/right(x):op=='%'?left(x)%right(x):left(x)*right(x);
            }
            return f;
        }
        Func<double,double> Unary(){
            if(Eat('+'))return Unary();
            if(Eat('-')){var inner=Unary();return x=>-inner(x);}
            var left=Atom();
            if(!Eat('^'))return left;
            var right=Unary();return x=>Math.Pow(left(x),right(x));
        }
        Func<double,double> Group(){
            if(!Eat('('))throw new FormatException();
            var value=Sum();if(!Eat(')'))throw new FormatException();return value;
        }
        Func<double,double> Atom(){
            if(Next=='(')return Group();
            if(Next=='x'){cursor++;return x=>x;}
            if(Next=='π'){cursor++;return x=>Math.PI;}
            int start=cursor;
            if(char.IsLetter(Next)){
                while(cursor<line.Length&&char.IsLetter(line[cursor]))cursor++;
                string name=line.Substring(start,cursor-start);
                if(name=="pi")return x=>Math.PI;
                if(name=="e")return x=>Math.E;
                var arg=Group();
                switch(name){
                    case "sin":return x=>Math.Sin(arg(x));
                    case "cos":return x=>Math.Cos(arg(x));
                    case "tan":return x=>Math.Tan(arg(x));
                    case "sqrt":return x=>Math.Sqrt(arg(x));
                    case "abs":return x=>Math.Abs(arg(x));
                    case "ln":return x=>Math.Log(arg(x));
                    case "log":return x=>Math.Log10(arg(x));
                    default:throw new FormatException();
                }
            }
            while(cursor<line.Length&&(char.IsDigit(line[cursor])||line[cursor]=='.'))cursor++;
            double n;
            if(!double.TryParse(line.Substring(start,cursor-start),NumberStyles.AllowDecimalPoint,Numbers,out n)||!Finite(n))throw new FormatException();
            return x=>n;
        }
    }
    FrameworkElement Graph(){
        var body=new StackPanel();TextBox input;
        body.Children.Add(Input("sin(x)","输入算式或关于 x 的函数",out input));
        var output=Text("",Green,14);output.Height=22;body.Children.Add(output);
        var plot=new Canvas{Width=336,Height=154,ClipToBounds=true,Background=Brushes.Transparent};
        body.Children.Add(plot);
        var scale=6.0;Func<double,double> formula=null;
        Action<double> show=x=>output.Text="x = "+Format(x)+"      y = "+Format(formula(x));
        Action draw=()=>{
            plot.Children.Clear();formula=null;
            try{formula=Formula.Parse(input.Text);}
            catch(FormatException){output.Text="请检查算式、括号或函数名";return;}
            for(int i=-5;i<=5;i++)plot.Children.Add(new Line{X1=168+i*28,X2=168+i*28,Y2=154,Stroke=i==0?Hover:Surface});
            for(int i=-2;i<=2;i++)plot.Children.Add(new Line{Y1=77+i*28,Y2=77+i*28,X2=336,Stroke=i==0?Hover:Surface});
            var geometry=new StreamGeometry();
            bool connected=false,seen=false;
            using(var pen=geometry.Open()){
                double last=0;
                for(int step=0;step<=672;step++){
                    double px=step*.5,py=77-formula((px-168)*scale/168)*168/scale;
                    if(!Finite(py)||Math.Abs(py-77)>180){connected=false;continue;}
                    var point=new Point(px,py);
                    if(!connected||Math.Abs(last-py)>154)pen.BeginFigure(point,false,false);
                    else pen.LineTo(point,true,false);
                    last=py;connected=true;seen|=py>=0&&py<=154;
                }
            }
            geometry.Freeze();
            plot.Children.Add(new Path{Data=geometry,Stroke=Green,StrokeThickness=2.25,IsHitTestVisible=false});
            if(input.Text.IndexOf("x",StringComparison.OrdinalIgnoreCase)<0)output.Text="=  "+Format(formula(0));
            else if(seen)output.Text="x ∈ [−"+Format(scale)+", "+Format(scale)+"]   ·   移动指针查看坐标";
            else output.Text="当前范围没有可见曲线，可尝试缩小";
        };
        plot.MouseMove+=(s,e)=>{if(formula!=null)show(Math.Round((e.GetPosition(plot).X-168)*scale/168,3));};
        input.TextChanged+=delegate{draw();};
        body.Children.Add(Row(Key("sin(x)",Sky,()=>input.Text="sin(x)"),Key("x² − 1",Sky,()=>input.Text="x^2-1"),
            Key("1/x",Sky,()=>input.Text="1/x"),Key("−",Green,()=>{scale=Math.Min(384,scale*2);draw();}),
            Key("＋",Green,()=>{scale=Math.Max(.09375,scale*.5);draw();})));
        body.Children.Add(Text("弧度   ·   sin   cos   tan   sqrt   abs   ln   log   π   ^",Hint,11.5));
        draw();return body;
    }

    FrameworkElement Games(){
        var body=new StackPanel();var arena=new Border{Height=250};
        Action memory=null,reaction=null;
        memory=()=>{
            Stop();
            var symbols=new[]{"月","光","云","雨","风","雪"};
            var colors=new[]{Sky,Amber,Violet,Green,Rose,Brushes.White};
            var order=Enumerable.Range(0,12).Select(i=>i%6).OrderBy(i=>random.Next()).ToArray();
            var cards=new UniformGrid{Columns=4,Rows=3,Height=211};
            var status=Text("翻开两张相同的牌   ·   0 / 6",Hint);
            var panel=new StackPanel();panel.Children.Add(status);panel.Children.Add(cards);
            arena.Child=panel;int first=-1,matched=0,attempts=0;bool waiting=false;
            for(int i=0;i<order.Length;i++){
                int index=i;
                var card=Key("•",Hint,()=>{
                    if(waiting||index==first)return;
                    var now=(Button)cards.Children[index];
                    now.Content=symbols[order[index]];now.Foreground=colors[order[index]];
                    if(first<0){first=index;return;}
                    var old=(Button)cards.Children[first];attempts++;
                    if(order[first]==order[index]){
                        matched++;now.IsEnabled=old.IsEnabled=false;now.Opacity=old.Opacity=.65;
                    }else{
                        waiting=true;
                        After(680,()=>{old.Content=now.Content="•";old.Foreground=now.Foreground=Hint;waiting=false;});
                    }
                    first=-1;
                    status.Text=matched==6?"配对完成 · 共 "+attempts+" 次   再点「记忆翻牌」重玩":
                        "尝试 "+attempts+" 次   ·   "+matched+" / 6";
                });
                card.FontSize=22;AutomationProperties.SetName(card,"卡片 "+(index+1));cards.Children.Add(card);
            }
        };
        reaction=()=>{
            Stop();int phase=0;
            var panel=new StackPanel();
            var record=Text(best==0?"等提示变为绿色后，尽快点按":"本次最佳  "+best+" ms",Hint);
            panel.Children.Add(record);Button pad=null;
            pad=Key("点按开始",Sky,()=>{
                if(phase==0){
                    phase=1;pad.Content="稍等，先别点";pad.Foreground=Amber;
                    After(random.Next(1000,3600),()=>{phase=2;pad.Content="现在点！";pad.Foreground=Green;stopwatch.Restart();});
                }else{
                    int elapsed=(int)stopwatch.ElapsedMilliseconds;
                    Stop();
                    if(phase==1){pad.Content="太早了 · 再试一次";pad.Foreground=Rose;}
                    else{
                        best=best==0?elapsed:Math.Min(best,elapsed);
                        record.Text="本次最佳  "+best+" ms";
                        pad.Content=elapsed+" ms  ·  再来";pad.Foreground=Sky;
                    }
                    phase=0;
                }
            });
            pad.Height=205;pad.FontSize=22;panel.Children.Add(pad);arena.Child=panel;
        };
        body.Children.Add(Row(Key("记忆翻牌",Violet,memory),Key("反应挑战",Amber,reaction)));
        body.Children.Add(arena);memory();return body;
    }

    internal static bool ParseColor(string code,out Color color){
        color=Colors.Transparent;
        string value=code.Trim().TrimStart('#');
        if(value.Length==3)value=String.Concat(value.Select(c=>new string(c,2)));
        uint hex;
        if(value.Length==6&&uint.TryParse(value,NumberStyles.HexNumber,Numbers,out hex)){
            color=Color.FromRgb((byte)(hex>>16),(byte)(hex>>8),(byte)hex);return true;
        }
        var parts=code.Trim().Split(new[]{',',' ','，'},StringSplitOptions.RemoveEmptyEntries);
        byte r,g,b;
        if(parts.Length!=3||!byte.TryParse(parts[0],out r)||!byte.TryParse(parts[1],out g)||!byte.TryParse(parts[2],out b))return false;
        color=Color.FromRgb(r,g,b);return true;
    }
    FrameworkElement Kit(){
        var body=new StackPanel();var area=new Border();
        Action colors=()=>{
            var panel=new StackPanel();TextBox input;
            panel.Children.Add(Input("#63E5B8","输入 HEX 或 RGB 值",out input));
            var swatch=new Border{Height=80,Margin=new Thickness(3,4,3,4),CornerRadius=new CornerRadius(14)};
            panel.Children.Add(swatch);
            var outcome=Text("",Hint);panel.Children.Add(outcome);
            string hex=null,rgb=null;
            Action change=()=>{
                Color c;bool valid=ParseColor(input.Text,out c);
                swatch.Background=new SolidColorBrush(c);
                hex=valid?"#"+c.R.ToString("X2")+c.G.ToString("X2")+c.B.ToString("X2"):null;
                rgb=valid?c.R+", "+c.G+", "+c.B:null;
                outcome.Text=valid?hex+"      ·      RGB  "+rgb:"输入 #RGB、#RRGGBB 或 3 个 RGB 数值";
            };
            panel.Children.Add(Row(Key("复制 HEX",Sky,()=>Copy(hex,outcome)),Key("复制 RGB",Green,()=>Copy(rgb,outcome))));
            panel.Children.Add(Text("示例   #A8F   或   170, 136, 255",Hint,12));
            input.TextChanged+=delegate{change();};change();area.Child=panel;
        };
        Action units=()=>{
            var panel=new StackPanel();TextBox value;
            var labels=new[]{"千米 → 英里","米 → 英尺","厘米 → 英寸","千克 → 磅","摄氏 → 华氏"};
            var factors=new[]{1/1.609344,1/.3048,1/2.54,1/.45359237,1.8};
            int unit=0;bool reverse=false;string result=null;
            var field=Input("1","输入要换算的数值",out value);
            var output=Text("",Green,23);output.Height=56;
            Action calculate=null;
            var choice=Key(labels[0],Sky,()=>{unit=(unit+1)%labels.Length;calculate();});
            calculate=()=>{
                var parts=labels[unit].Split('→');
                choice.Content=reverse?parts[1].Trim()+" → "+parts[0].Trim():labels[unit];
                double n,offset=unit==4?32:0;
                if(!double.TryParse(value.Text,NumberStyles.Float,Numbers,out n)||!Finite(n)){
                    output.Text="请输入有效数字";result=null;return;
                }
                var v=reverse?(n-offset)/factors[unit]:n*factors[unit]+offset;
                result=Finite(v)?Format(v):null;
                output.Text=result==null?"超出计算范围":result+" "+parts[reverse?0:1].Trim();
            };
            panel.Children.Add(Row(choice,Key("反向换算",Violet,()=>{reverse=!reverse;calculate();})));
            panel.Children.Add(field);panel.Children.Add(output);
            panel.Children.Add(Key("复制数值",Green,()=>Copy(result,output)));
            panel.Children.Add(Text("点按左上方单位，切换长度、重量和温度",Hint,12));
            value.TextChanged+=delegate{calculate();};calculate();area.Child=panel;
        };
        body.Children.Add(Row(Key("单位换算",Sky,units),Key("色值转换",Violet,colors)));
        body.Children.Add(area);units();return body;
    }
}
