using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Threading;

// Reposition only standalone notification windows. The original window keeps
// ownership of its buttons, dismissal, image content and accessibility tree.
internal sealed class NotificationPlacement : IDisposable {
    sealed class Card {
        internal IntPtr Window;
        internal int Pid;
        internal Point Original,Placed;
        internal Screen Screen;
        internal bool RevealRequested;
    }
    readonly List<Card> cards=new List<Card>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
    readonly IntPtr bar;
    bool privateMode;
    bool islandMode;
    internal void SetIsland(bool value){
        if(islandMode==value)return;
        islandMode=value;
        // Let native cards already on screen finish when switching destinations.
        foreach(var c in cards)c.RevealRequested=value&&!privateMode;
        Arrange();
    }
    internal Action<IntPtr> OnPrivateCard;
    internal void SetPrivate(bool value){
        if(value==privateMode)return;
        foreach(var c in cards)c.RevealRequested=false;
        privateMode=value;Arrange();
        if(value&&OnPrivateCard!=null)foreach(var c in cards.ToArray())OnPrivateCard(c.Window);
    }
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    const uint MoveOnly=0x15; // NOSIZE | NOZORDER | NOACTIVATE
    internal NotificationPlacement(IntPtr bar){this.bar=bar;timer.Tick+=(s,e)=>Arrange();}
    static string Class(IntPtr window){
        var value=new StringBuilder(130);Desktop.GetClassName(window,value,value.Capacity);return value.ToString();
    }
    internal static bool SystemHost(string process){
        return String.Equals(process,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase)||
               String.Equals(process,"ShellHost",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Known(IntPtr window,string process){
        string cls=Class(window);
        if(SystemHost(process)){
            var name=new StringBuilder(80);Desktop.GetWindowText(window,name,name.Capacity);
            string title=name.ToString().Trim();
            return cls=="Windows.UI.Core.CoreWindow"&&(title=="新通知"||title=="新通知訊息"||
                title.Equals("New notification",StringComparison.OrdinalIgnoreCase));
        }
        if(!PopupStyle(window))return false;
        var caption=new StringBuilder(128);Desktop.GetWindowText(window,caption,caption.Capacity);
        string popupTitle=caption.ToString().Trim();
        if((Desktop.GetWindowLong(window,-16)&0x00c00000)==0&&
           (popupTitle.Equals("Notification",StringComparison.OrdinalIgnoreCase)||popupTitle=="新通知"||popupTitle=="通知"))return true;
        return cls.IndexOf("ToastWindow",StringComparison.OrdinalIgnoreCase)>=0||
               cls.IndexOf("NotificationPopup",StringComparison.OrdinalIgnoreCase)>=0||
               cls.IndexOf("NotificationWindow",StringComparison.OrdinalIgnoreCase)>=0;
    }
    internal static bool PopupStyle(IntPtr window){
        int ex=Desktop.GetWindowLong(window,-20);
        return (Desktop.GetWindowLong(window,-16)&0x40000000)==0&&(ex&0x8)!=0&&(ex&(0x80|0x08000000))!=0;
    }
    internal static bool NearCorner(IntPtr window){
        Desktop.Rect r;if(!Desktop.GetWindowRect(window,out r))return false;
        var screen=Screen.FromHandle(window);var area=screen.WorkingArea;
        double scale=Desktop.WindowDpi(window)/96.0;
        int w=r.Right-r.Left,h=r.Bottom-r.Top;
        return w>=100*scale&&w<=Math.Min(840*scale,area.Width)&&h>=25*scale&&h<=area.Height&&
               r.Right>=area.Right-110*scale&&r.Left<area.Right&&r.Bottom>area.Top+area.Height*.45;
    }
    internal bool Reveal(IntPtr window){
        var card=cards.FirstOrDefault(c=>c.Window==window);
        Desktop.Rect bounds;
        if(card==null||!Bounds(card,out bounds))return false;
        card.RevealRequested=true;Arrange();return true;
    }
    internal bool Track(IntPtr window){
        if(cards.Any(c=>c.Window==window))return true;
        if(!Desktop.IsWindowVisible(window)||!NearCorner(window))return false;
        Desktop.Rect r;int pid;
        if(Desktop.GetWindowThreadProcessId(window,out pid)==0||!Desktop.GetWindowRect(window,out r))return false;
        var point=new Point(r.Left,r.Top);
        cards.Add(new Card{Window=window,Pid=pid,Original=point,Placed=point,Screen=Screen.FromHandle(window)});
        Arrange();bool tracked=cards.Any(c=>c.Window==window);
        if(tracked&&privateMode&&OnPrivateCard!=null)OnPrivateCard(window);
        return tracked;
    }
    static bool Bounds(Card c,out Desktop.Rect r){
        int pid;r=new Desktop.Rect();
        return Desktop.GetWindowThreadProcessId(c.Window,out pid)!=0&&pid==c.Pid&&Desktop.IsWindowVisible(c.Window)&&
               Desktop.GetWindowRect(c.Window,out r)&&r.Bottom>r.Top&&r.Right>r.Left;
    }
    void Arrange(){
        var offsets=new Dictionary<string,int>();
        foreach(var c in cards.ToArray()){
            Desktop.Rect r;
            if(!Bounds(c,out r)){cards.Remove(c);continue;}
            var screen=c.Screen;var area=screen.WorkingArea;
            if((privateMode||islandMode)&&!c.RevealRequested){
                // Leave the original action alive for Notification Center while the
                // Dock displays the redacted banner. Restore placement on exit.
                var outside=new Point(SystemInformation.VirtualScreen.Left-(r.Right-r.Left)-32,SystemInformation.VirtualScreen.Top);
                if((r.Left!=outside.X||r.Top!=outside.Y)&&!SetWindowPos(c.Window,IntPtr.Zero,outside.X,outside.Y,0,0,MoveOnly)){cards.Remove(c);continue;}
                c.Placed=outside;continue;
            }
            int gap=(int)Math.Ceiling(8*Desktop.WindowDpi(c.Window)/96.0);
            int y;
            if(!offsets.TryGetValue(screen.DeviceName,out y)){
                y=area.Top;Desktop.Rect b;
                if(Desktop.GetWindowRect(bar,out b)&&b.Right>area.Left&&b.Left<area.Right&&b.Top<area.Top+100&&b.Bottom>y)y=b.Bottom;
                y+=gap;
            }
            int height=r.Bottom-r.Top;
            int x=area.Right-(r.Right-r.Left)-gap;
            y=Math.Max(area.Top,Math.Min(y,area.Bottom-height));
            var dest=new Point(x,y);
            if((r.Left!=x||r.Top!=y)&&!SetWindowPos(c.Window,IntPtr.Zero,x,y,0,0,MoveOnly)){cards.Remove(c);continue;}
            c.Placed=dest;offsets[screen.DeviceName]=y+height+gap;
        }
        if(cards.Count==0)timer.Stop();else if(!timer.IsEnabled)timer.Start();
    }
    public void Dispose(){
        timer.Stop();
        foreach(var c in cards){
            Desktop.Rect r;
            if(Bounds(c,out r)&&r.Left==c.Placed.X&&r.Top==c.Placed.Y)
                SetWindowPos(c.Window,IntPtr.Zero,c.Original.X,c.Original.Y,0,0,MoveOnly);
        }
        cards.Clear();
    }
}
