using System;

internal sealed class IslandActivity
{
    internal string Id, Title, Subtitle, Compact, Glyph, Color;
    internal int Priority, Seconds;
    internal double? Progress;
    internal Action Open, Second;
    internal string ActionLabel, SecondLabel;
}
