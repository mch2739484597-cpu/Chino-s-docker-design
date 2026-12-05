using System;

internal static class DesktopRecovery {
    [STAThread]
    static int Main(string[] args){
        if(args.Length!=3||args[0]!="--restore")return 2;
        return DockRecovery.Run(args);
    }
}