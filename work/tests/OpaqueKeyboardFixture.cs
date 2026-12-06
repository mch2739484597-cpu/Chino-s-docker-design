using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The app owns the editing surface and draws the caret. Its accessibility
// provider exposes separate host and surface panes, like a composited client.
class OpaqueKeyboardFixture : Form {
    readonly Panel field=new Panel(),blank=new Panel();
    readonly Timer blink=new Timer();
    bool lit,editing;
    OpaqueKeyboardFixture(){
        Text="Dock custom editor test";ClientSize=new Size(580,330);
        StartPosition=FormStartPosition.CenterScreen;
        TopMost=true;
        Shown+=(s,e)=>Activate();
        field.Bounds=new Rectangle(30,40,510,60);blank.Bounds=new Rectangle(30,170,510,60);
        field.AccessibleName="Test input";blank.AccessibleName="Test blank";
        field.AccessibleRole=blank.AccessibleRole=AccessibleRole.Pane;
        field.BackColor=blank.BackColor=Color.White;
        Controls.Add(field);Controls.Add(blank);
        field.MouseDown+=(s,e)=>{editing=lit=true;blink.Stop();blink.Start();field.Invalidate();};
        blank.MouseDown+=(s,e)=>{editing=lit=false;blink.Stop();field.Invalidate();};
        field.Paint+=(s,e)=>{if(editing&&lit)e.Graphics.FillRectangle(Brushes.Black,12,19,2,22);};
        blink.Interval=780;
        blink.Tick+=(s,e)=>{lit=!lit;field.Invalidate();};
    }
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [STAThread] static void Main(){SetProcessDpiAwarenessContext(new IntPtr(-4));Application.Run(new OpaqueKeyboardFixture());}
}
