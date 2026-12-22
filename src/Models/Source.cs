using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

class Source
{
    internal TV.SeedPages SeedCache;
    internal Catalog PanAlternative;
    internal string CategoryParent;
    internal D[] FeedFilters;
    internal readonly Dictionary<string, string> FilterChoice = new Dictionary<string, string>();
    internal bool InlineChannels;
    internal int RelayTimeoutMs;
    internal DateTime ChannelsUntil, NextStationRefresh;
    internal List<Entry> Channels;
    internal D TopicData;
    internal bool RefreshTopic;
    internal D[] BiliFilters;
    internal Entry SearchPick;
    internal string SearchSummary;
    internal bool Searching;
    internal List<Entry> IndexVideos;
    internal Entry IndexSelected;
    internal double IndexOffset;
    internal bool MoreBili, DriveSearch;
    internal readonly Dictionary<string, string> BiliChoice = new Dictionary<string, string>();
    public bool ListenMore, MoreLessons, MoreMdd, MoreShares, MoreWasu;
    public string Room, RoomQuery;
    public int RoomGroup;
    public bool MoreRooms, RoomSearch;
    public bool RefreshSchedule;
    internal Task<string> BallScheduleRead;
    internal DateTime BallScheduleUntil;
    public string ScheduleNote;
    public Catalog Site;
    public string Name, Url, UA, Category, Section, Referer;
    internal string ReplayTerm;
    public string Caption
    {
        get
        {
            return ReplayTerm != null ? Section + "  ·  " + ReplayTerm : Site != null ? (Site.ShortType != null ? Name : Site.LineGroup ?? Site.Name) : Name.Replace("直播   ", "").Replace("   ·   ", "  ·  ");
        }
    }

    public override string ToString()
    {
        return Name;
    }
}
