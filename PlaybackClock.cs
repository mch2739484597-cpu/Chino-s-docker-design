using System;
using System.Diagnostics;

internal sealed class PlaybackClock {
    readonly Stopwatch clock=Stopwatch.StartNew();
    double position,rate;
    internal double Position {get{return position+clock.Elapsed.TotalSeconds*rate;}}
    internal void Reset(){rate=0;Align(0);}
    internal void Align(double seconds){position=Math.Max(0,seconds);clock.Restart();}
    internal void Update(bool playing,double speed){
        double next=playing?speed:0;
        if(next==rate)return;
        Align(Position);rate=next;
    }
}
