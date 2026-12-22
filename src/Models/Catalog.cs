using System;
using System.Collections.Generic;

public class Catalog
{
    internal string LineGroup, ShortType;
    internal DateTime FeedRetry;
    internal bool FeedTimedOut;
    internal Queue<Tuple<DateTime, List<Entry>>> FeedHistory;
    internal readonly Dictionary<string, Tuple<DateTime, List<Entry>>> WebCache = new Dictionary<string, Tuple<DateTime, List<Entry>>>();
    public string Key, Name, Api, Format;
    internal string PlaybackUrl;
    public bool Searchable = true, Changeable = true, Cloud;
    public string PanRoot, PanTerm, DiskType;
    internal bool Wogg, ClassicSearch;
    internal TV.MacPaging SharePaging;
    internal Catalog[] WoggMirrors;
    internal Catalog WoggActive;
    internal DateTime NuomiRetry, NuomiMapUntil;
    internal List<Entry> NuomiMap, NuomiPages;
    internal string Agent, Referer;
    internal TV.SixCache SixSearch;
    public DateTime PanUntil;
    public List<Entry> PanHits;
}
