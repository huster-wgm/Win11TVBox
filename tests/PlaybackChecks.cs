using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

partial class TV
{
    async Task CheckNativeFrames(bool clickOnly = false, bool burst = false)
    {
        var original = list;
        if (BiliCdn("https://a.bilivideo.com.example.org/v.mp4") || BiliCdn("http://a.bilivideo.com/v.mp4") || BiliCdn("https://a.bilivideo.com:4483/v.mp4") || !BiliCdn("https://a.edge.mountaintoys.cn:4483/v.mp4") || BiliCdn("https://127.0.0.1/v.mp4") || !BiliCdn("https://zz12.yirujs.com/v.mp4"))
            throw new Exception("媒体地址范围错误");
        try
        {
            var site = sources.First(s => s.Site != null && s.Site.Key == "光影").Site;
            var films = await NativePage(new Source { Site = site, Category = "catalogSearch", Url = "心诉" }, 1);
            list = await ReadFilm(films.First(f => f.Title == "心诉"));
            var ep = list.First(x => NativeHls(x));
            var deck = new Deck(this, ep, true);
            try
            {
                await deck.Start(true);
                deck.AssertFrames();
                if (burst)
                {
                    await deck.VerifySeekBurst();
                    return;
                }

                if (clickOnly)
                {
                    await deck.VerifyPlayingSeek();
                    return;
                }
            }
            finally
            {
                deck.Close();
            }
        }
        finally
        {
            list = original;
        }
    }

    partial class Deck
    {
        public async Task VerifySeekBurst()
        {
            if (!testingDeck || !(engine is MediaEngine) || live)
                throw new InvalidOperationException();
            await Task.Delay(250);
            SeekTo(32);
            SeekTo(120);
            SeekTo(70);
            Send("seek", 10, "relative");
            Send("seek", 10, "relative");
            Send("set", "pause", true);
            await WaitFor(() => paused && Math.Abs(pos - 90) < 2, 15000, "burst paused target");
            await Task.Delay(2300);
            if (!paused || Math.Abs(pos - 90) > 2)
                throw new IOException("连续跳转未保留最后位置或暂停状态");
            Send("set", "pause", false);
            await WaitFor(() => !paused && pos > 91 && pos < 100, 22000, "resume after burst");
            Log("PASS 连续三次定位和两次快进，保留暂停并从 90 秒恢复出画");
        }

        public async Task VerifyPlayingSeek()
        {
            if (!testingDeck || !(engine is MediaEngine) || live)
                throw new InvalidOperationException();
            Send("set", "pause", false);
            await WaitFor(() => !paused && length > 0, 8000, "resume for click seek");
            seek.UpdateLayout();
            var track = (System.Windows.Controls.Primitives.Track)seek.Template.FindName("PART_Track", seek);
            double thumb = track.Thumb.ActualWidth;
            var point = new System.Windows.Point(thumb / 2 + (track.ActualWidth - thumb) * .25, track.ActualHeight / 2);
            double target = length * .25;
            TestTimelineClick(seek, track, point);
            await WaitFor(() => !paused && pos > target + .5 && pos < target + 10, 22000, "playing click seek");
            Log("PASS 播放中单击进度条 25% 后继续出画 " + pos + " 秒");
            Send("set", "pause", true);
            await WaitFor(() => paused, 4000, "pause for edge clicks");
            foreach (var fraction in new[]
            {
                .65,
                .15
            }

            )
            {
                seek.UpdateLayout();
                double x = thumb / 2 + (track.ActualWidth - thumb) * fraction;
                double y = fraction > .5 ? 1 : seek.ActualHeight - 1;
                var edge = seek.TranslatePoint(new System.Windows.Point(seek.ActualWidth / 2, y), track);
                TestTimelineClick(seek, track, new System.Windows.Point(x, edge.Y));
                await WaitFor(() => paused && !drag && Math.Abs(pos - length * fraction) < 3, 22000, "paused edge click");
                Log("PASS 暂停时单击进度条边缘 " + fraction * 100 + "% 后保持暂停 " + pos + " 秒");
            }
        }

        public void AssertFrames()
        {
            if (!(engine is MediaEngine) || preview != null || !testingDeck)
                throw new Exception("未通过 libmpv 出画");
            AssertEmbedded();
        }
    }
}
