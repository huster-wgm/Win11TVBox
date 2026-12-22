using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using D = System.Collections.Generic.Dictionary<string, object>;

public class Entry : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    internal Entry CopyWebRow()
    {
        var row = (Entry)MemberwiseClone();
        row.PropertyChanged = null;
        return row;
    }

    internal void AddPoster(Entry full)
    {
        if (Image == null)
            Image = full.Image;
        if (String.IsNullOrEmpty(Year))
            Year = full.Year;
        if (NativeRow == null)
            NativeRow = full.NativeRow;
        if (!String.IsNullOrWhiteSpace(full.Detail))
            Detail = full.Detail;
        var notify = PropertyChanged;
        if (notify != null)
            foreach (string field in new[]
            {
                "Image",
                "Detail",
                "PosterDetail"
            }

            )
                notify(this, new System.ComponentModel.PropertyChangedEventArgs(field));
    }

    public string Title { get; set; }
    public string Detail { get; set; }
    public string Label { get; set; }
    public string Image { get; set; }

    internal object EpisodeSet;
    public string QueueText
    {
        get
        {
            return EpisodeSet == null ? Title : Title + "   ·   " + Label;
        }
    }

    internal Source PlaylistSource;
    internal string ChannelSource, ChannelInfo, CategoryParent;
    public string LineDetail
    {
        get
        {
            return ChannelInfo ?? Detail;
        }
    }

    internal D[] FeedFilters;
    internal Entry IndexMatch;
    internal Entry[] IndexOptions;
    internal int IndexCount;
    public string ShelfAction
    {
        get
        {
            return IndexMatch == null && IndexOptions == null && IndexCount == 0 ? "\uE721" : "\uE8FD";
        }
    }

    internal string RelayUrl, SharePath, Referer;
    internal int LastPage; // Zero means this provider did not report a page count.
    public bool RabbitVideo { get; internal set; }

    public string VideoProvider
    {
        get
        {
            return RabbitVideo ? "兔小贝" : "B 站";
        }
    }

    public string ChannelCaption
    {
        get
        {
            return ChannelInfo != null ? ChannelInfo : ChannelSource != null ? ChannelSource + " · " + ChannelGroup : RelayUrl == null ? ChannelGroup : ChannelGroup + " · " + Room + " " + Id;
        }
    }

    internal D[] BiliFilters;
    internal DateTime MatchStart;
    internal bool Upcoming, GzTeams;
    internal DateTime SignalChecked;
    string signalNote;
    internal void ReportSignal(string text)
    {
        signalNote = text;
        SignalChecked = DateTime.UtcNow;
        var notify = PropertyChanged;
        if (notify != null)
        {
            notify(this, new System.ComponentModel.PropertyChangedEventArgs("MatchState"));
            notify(this, new System.ComponentModel.PropertyChangedEventArgs("MatchColor"));
        }
    }

    public string MatchColor
    {
        get
        {
            return signalNote == null ? "#9ACDEB" : signalNote.EndsWith("清单正常") ? "#76DEB1" : "#E9BB83";
        }
    }

    public string MatchState
    {
        get
        {
            return Upcoming ? "待开赛" : signalNote ?? (Room == "吃瓜" ? "已开赛" : "直播中");
        }
    }

    public string MatchSeparator
    {
        get
        {
            return Room == "吃瓜" && !GzTeams ? "北京时间" : "VS";
        }
    }

    public string HomeTeam { get; set; }
    public string AwayTeam { get; set; }
    public string ChannelGroup { get; set; }
    public string Number { get; set; }

    public string Mark
    {
        get
        {
            var name = Title.Trim();
            var cctv = Regex.Match(name, @"(?i)^CCTV[- ]?(\d+\+?)");
            if (cctv.Success)
                return "CCTV " + cctv.Groups[1].Value;
            return new System.Globalization.StringInfo(name).LengthInTextElements > 2 ? new System.Globalization.StringInfo(name).SubstringByTextElements(0, 2) : name;
        }
    }

    public string Tint
    {
        get
        {
            var colors = new[]
            {
                "#86C7FF",
                "#93E3CA",
                "#ECB578",
                "#BFAAFF",
                "#FF98A6",
                "#7EDDE6"
            };
            return colors[Mark.Sum(c => (int)c) % colors.Length];
        }
    }

    internal bool ShortForm;
    public System.Collections.Generic.Dictionary<string, object> NativeRow;
    internal bool AmbiguousFeedTitle, FeedSound;
    public Task<System.Collections.Generic.Dictionary<string, object>> OtherFeed;
    public Entry[] Versions, PanShares;
    internal Task<List<Entry>> ShareRequest;
    public string ListenCredit;
    public int OfficialSeconds;
    public int ListenPageNumber, ListenNumber;
    public string Year = "", Series = "";
    public string Room;
    public bool DirectInput, LiveInput;
    internal Entry[] DirectParts, DirectRoutes, DirectTitles;
    internal string ReplayDate, ReplayProvider, ReplayAlternate;
    internal int DirectTitleIndex;
    public string ShareLink, IndexId;
    internal string LibDiskPage;
    public string LibWebsitePath
    {
        get
        {
            if (LibDiskPage != null)
                return LibDiskPage;
            if (LibPath != null && LibPath.StartsWith("/detail/"))
                return LibPath;
            var item = Versions == null ? null : Versions.FirstOrDefault(e => e.LibPath != null && e.LibPath.StartsWith("/detail/"));
            return item == null ? null : item.LibPath;
        }
    }

    public Visibility LibWebsiteVisibility
    {
        get
        {
            return TV.IncludeCloudSources && LibDiskPage == null && LibWebsitePath != null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal string DriveHome;
    public bool IsIndexCard
    {
        get
        {
            return IndexId != null;
        }
    }

    internal sealed class IndexPicture
    {
        public string Url;
        public readonly System.Windows.Media.ImageBrush Brush = new System.Windows.Media.ImageBrush
        {
            Stretch = System.Windows.Media.Stretch.UniformToFill
        };
    }

    internal IndexPicture Picture;
    public System.Windows.Media.ImageBrush IndexArt
    {
        get
        {
            return Picture == null ? null : Picture.Brush;
        }
    }

    public bool IsBiliCollection { get; set; }

    internal string SeedQuery;
    internal bool WoggWeb;
    public Visibility PreviewVisibility
    {
        get
        {
            return TV.CanPreviewShare(ShareLink) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal string SeedTitle;
    internal string ShareTitle;
    public Visibility SeedFindVisibility
    {
        get
        {
            return SeedTitle == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public string SeedFindTip
    {
        get
        {
            return "使用「" + SeedTitle + "」检索点播源，不打开网盘";
        }
    }

    internal string LocalFile, FolderPath;
    public bool Single;
    internal string WorkType;
    public string PosterDetail
    {
        get
        {
            return WorkType == null || FilmId == null || (Detail ?? "").Contains(WorkType) ? Detail : WorkType + "  ·  " + Detail;
        }
    }

    public Catalog Site;
    public string FilmId, TypeId, PlayId, LibPath, Url, Id, UA, Keyword, Season, BV, EP, Cid, Part;
    public string ActionText
    {
        get
        {
            return Site != null && Site.Key == "1ting" ? (FilmId != null ? "查看曲目  ›" : "▶  试听") : Site != null && Site.Key == "mdd-preview" ? (FilmId != null ? "试看选集  ›" : "▶  试看") : FolderPath != null ? "打开  ›" : Site != null && Site.Key == TV.DiscoveryKey ? "全源搜索  ›" : ShareLink != null ? "复制链接" : Site != null && Site.Cloud && FilmId != null ? "查看资源" : FilmId != null ? "选集  ›" : TypeId != null || Keyword != null ? "浏览  ›" : (LibPath != null && LibPath.StartsWith("/detail/")) || Season != null || (BV != null && Cid == null) ? "选集  ›" : "▶  播放";
        }
    }
}
