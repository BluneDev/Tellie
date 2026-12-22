namespace Tellie.Core.Settings;

/// <summary>The width of the guide's channel column, in the guide's own units, for each Channel Name Width.</summary>
public static class GuideColumn
{
    public static double For(ChannelNameWidth width) => width switch
    {
        ChannelNameWidth.Small => 220,
        ChannelNameWidth.Large => 370,
        ChannelNameWidth.XLarge => 450,
        _ => 290,
    };
}
