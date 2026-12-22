using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;

partial class TV
{
    const string GuideRoot = "https://m.youlai.cn/jijiu/";
    const string GuideHint = "有来医生  ·  急救指南  ·  可在右上角筛选课程，仅供学习";
    bool InLessons
    {
        get
        {
            return sub == null && parent == null && section != null && Lessons(section.Site);
        }
    }

    const string LessonRoot = "https://wjw.sz.gov.cn/ztzl/jjzskds/gzjjzs/";
    const string LessonHint = "深圳市卫健委  ·  急救知识口袋书  ·  公开替代片库，仅供学习";
    static bool Lessons(Catalog site)
    {
        return site != null && site.Key == "sz-aid";
    }

    static IEnumerable<Source> LessonSections(Catalog site)
    {
        yield return new Source
        {
            Site = site,
            Category = "lesson",
            Name = site.Name,
            Section = "有来医生",
            Url = GuideRoot
        };
        foreach (var dir in new[]
        {
            "jxsp",
            "xcsp"
        }

        )
            yield return new Source
            {
                Site = site,
                Category = "lesson",
                Name = site.Name,
                Section = dir == "jxsp" ? "教学视频" : "宣传视频",
                Url = LessonRoot + dir + "/"
            };
    }

    static async Task<string> CourseHtml(string url, string ua)
    {
        for (int attempt = 0;; attempt++)
        {
            try
            {
                using (var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url))
                {
                    req.Headers.Add("User-Agent", ua);
                    if (attempt > 0)
                        req.Headers.ConnectionClose = true;
                    using (var response = await http.SendAsync(req))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new System.IO.IOException("课程网站返回 HTTP " + (int)response.StatusCode);
                        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
                    }
                }
            }
            catch (System.Net.Http.HttpRequestException)
            {
                if (attempt != 0)
                    throw;
            }

            await Task.Delay(350);
        }
    }

    static async Task<List<Entry>> GuidePage(Source src)
    {
        var html = await CourseHtml(GuideRoot, mobile);
        var seen = new HashSet<string>();
        var result = new List<Entry>();
        foreach (Match m in Regex.Matches(html, @"href=""/jijiu/(article/[a-zA-Z0-9]+\.html)"">\s*<div class=""line-clamp1"">([^<]{1,100})</div>"))
        {
            string title = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            var relative = m.Groups[1].Value;
            if (title == "" || !seen.Add(relative))
                continue;
            result.Add(new Entry { Site = src.Site, Label = "指南 " + (result.Count + 1).ToString("D2"), Title = title, PlayId = GuideRoot + relative, Detail = "有来医生   ·   急救指南", UA = mobile });
        }

        if (result.Count == 0)
            throw new Exception("有来医生目录暂不可用，请切换教学视频或宣传视频");
        return result;
    }

    static async Task<List<Entry>> LessonPage(Source src, int p)
    {
        if (src.Url == GuideRoot)
            return await GuidePage(src);
        var html = await CourseHtml(src.Url + (p == 1 ? "" : "index_" + p + ".html"), desktop);
        var result = new List<Entry>();
        string card = "<li>\\s*<a href=\"(" + Regex.Escape(src.Url) + "content/post_[0-9]+\\.html)\"><img src=\"(https://wjw\\.sz\\.gov\\.cn/img/[0-9/]+\\.jpg)\"[^>]*>.*?<p>([^<]+)</p><span>([0-9-]+)</span>";
        foreach (Match m in Regex.Matches(html, card, RegexOptions.Singleline))
        {
            result.Add(new Entry { Site = src.Site, Label = src.Section, Title = WebUtility.HtmlDecode(m.Groups[3].Value), PlayId = m.Groups[1].Value, Image = m.Groups[2].Value, Detail = "深圳市卫健委    ·    " + m.Groups[4].Value, UA = desktop });
        }

        if (result.Count == 0)
            throw new Exception("深圳市卫健委视频列表暂不可用");
        src.MoreLessons = html.Contains("class=\"next\" href=\"" + src.Url + "index_" + (p + 1) + ".html\"");
        return result;
    }

    static async Task<string> LessonVideo(Entry ep)
    {
        if (Regex.IsMatch(ep.PlayId, "^" + Regex.Escape(GuideRoot) + @"article/[a-zA-Z0-9]+\.html$"))
        {
            var guide = await CourseHtml(ep.PlayId, mobile);
            var video = Regex.Match(guide, @"https://vod\.youlai\.cn/[a-zA-Z0-9/_-]+\.mp4\b");
            if (!video.Success)
                throw new Exception("此条目暂未提供可直接播放的视频");
            return video.Value;
        }

        if (!Regex.IsMatch(ep.PlayId, "^" + Regex.Escape(LessonRoot) + @"(?:jxsp|xcsp)/content/post_[0-9]+\.html$"))
            throw new Exception("课程地址无效");
        var html = await CourseHtml(ep.PlayId, desktop);
        var options = Regex.Match(html, @"var\s+playerOpt\s*=\s*(\{[^\r\n]+?\})\s*;");
        if (options.Success)
        {
            var streams = Json(Read(Json(options.Groups[1].Value), "source"));
            foreach (string key in new[]
            {
                "HD",
                "SD",
                "LD"
            }

            )
            {
                string url = Read(streams, key);
                if (Regex.IsMatch(url, @"^https://gdvideo\.southcn\.com/[a-zA-Z0-9/_-]+\.mp4$"))
                    return url;
            }
        }

        throw new Exception("课程未提供可播放的视频");
    }

    async Task CheckLessons()
    {
        ChangeTab(true);
        nav.SelectedItem = nav.Items.Cast<Source>().Single(x => Lessons(x.Site));
        await WaitShelf();
        if (section.Url != GuideRoot || list.Count < 2 || Find<Button>("search").IsEnabled)
            throw new Exception("指南列表或筛选范围错误");
        Log("有来医生目录 " + list.Count + " 项");
        var sample = list.First();
        query.Text = sample.Title;
        rows.UpdateLayout();
        if (!rows.Items.Contains(sample))
            throw new Exception("指南筛选错误");
        await Watch(sample, true);
        if (activeDeck != null || section.Url != GuideRoot || query.Text != sample.Title)
            throw new Exception("指南返回错误");
        query.Clear();
        await Task.Delay(250);
        Capture(w, "guide.png");
        Log("PASS 有来医生原生检索、主窗口实播及返回");
        SelectSection(sections.Single(x => x.Section == "教学视频"));
        await WaitShelf();
        if (!section.MoreLessons || Providers("测试", true).Any(x => Lessons(x.Site)))
            throw new Exception("课程分页或检索范围错误");
        var first = list;
        Log("教学视频首页 " + first.Count);
        await Task.Delay(900);
        Capture(w, "lessons.png");
        TurnPage(1);
        await WaitShelf();
        if (page != 2 || section.MoreLessons || list.Any(x => first.Any(y => y.PlayId == x.PlayId)))
            throw new Exception("课程翻页错误");
        Log("教学视频第二页 " + list.Count);
        await Watch(list.First(), true);
        SelectSection(sections.Single(x => x.Section == "宣传视频"));
        await WaitShelf();
        Log("宣传视频 " + list.Count);
        await Watch(list.First(), true);
        if (activeDeck != null || section.Section != "宣传视频" || page != 1)
            throw new Exception("未返回课程列表");
        Log("PASS 深圳市卫健委公开替代片库，分类、分页、主窗口实播和返回");
    }
}
