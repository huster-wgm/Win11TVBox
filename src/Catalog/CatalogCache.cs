using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;

// Only configuration and catalogue metadata are persisted. Search terms stay
// in this process, including any HLS URLs embedded in search results.
partial class TV
{
    static readonly string cachePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTVBox", "Catalog-v1");
    static string CachedText(string name, int minutes)
    {
        DateTime written;
        return CachedText(name, minutes, out written);
    }

    static string CachedText(string name, int minutes, out DateTime written)
    {
        written = DateTime.MinValue;
        try
        {
            var file = new FileInfo(Path.Combine(cachePath, name));
            if (file.Exists && file.Length < 8000000 && file.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-minutes))
            {
                written = file.LastWriteTimeUtc;
                return File.ReadAllText(file.FullName, Encoding.UTF8);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return null;
    }

    static bool SaveText(string name, string text)
    {
        try
        {
            Directory.CreateDirectory(cachePath);
            string path = Path.Combine(cachePath, name), tmp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            try
            {
                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }

            return true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return false;
    }

    // Keep the last usable subscription independent of the shorter catalogue TTL.
    static string LastConfig(string url)
    {
        return CachedText(FileKey(url), 5256000);
    }

    static string UsableConfig(ConfigData data)
    {
        if (!data.Usable && data.Lines.Count > 0)
            throw new IOException("请在设置中选择具体线路。");
        if (!data.Usable)
            throw new IOException("配置中没有可用的片源，已保留本地配置。");
        return data.JsonText;
    }

    static async Task<D> LoadConfig(string snapshot, bool force, Func<Task<string>> fetch)
    {
        D current = null;
        if (snapshot != null)
            try
            {
                current = Json(snapshot);
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }

        if (current != null && !force)
            return current;
        try
        {
            return Json(await fetch());
        }
        catch (Exception)
        {
            return current ?? new D();
        }
    }

    static async Task CheckCachedConfig()
    {
        const string cached = "{\"sites\":[{\"key\":\"厂长\",\"api\":\"csp_NewCzGuard\",\"type\":3}]}";
        int calls = 0;
        Func<Task<string>> offline = () =>
        {
            calls++;
            throw new TaskCanceledException();
        };
        var prior = await LoadConfig(cached, false, offline);
        if (calls != 0 || !Items(prior, "sites").Any())
            throw new IOException("未先读取缓存");
        var restored = await LoadConfig(cached, true, offline);
        if (calls != 1 || Scan(DefaultAddress, Items(restored, "sites").ToList()).Indexes != 1)
            throw new IOException("刷新失败丢失配置");
        var unusable = ParseConfig(DefaultAddress, Encoding.UTF8.GetBytes("{\"sites\":[{\"type\":3,\"api\":\"csp_Unknown\"}]}"));
        var retained = await LoadConfig(cached, true, () => Task.FromResult(UsableConfig(unusable)));
        if (!Items(retained, "sites").Any(x => Read(x, "key") == "厂长"))
            throw new IOException("无可用条目的订阅覆盖了缓存");
        Log("PASS 缓存优先、更新超时与不可用配置均保留厂长检索");
    }

    static async Task<string> FetchConfig(string url)
    {
        var data = IsFtyHttps(url) ? await MirroredConfig(url, SecureConfig, 1500) : await DownloadConfig(url);
        UsableConfig(data);
        SaveText(FileKey(url), data.JsonText);
        return data.JsonText;
    }

    static async void RenewConfig(string url)
    {
        try
        {
            await FetchConfig(url);
        }
        catch (Exception)
        { /* keep last usable snapshot */
        }
    }

    static async void FetchCategories(string url, string key)
    {
        try
        {
            SaveText(key, Encoding.UTF8.GetString(await Get(url)));
        }
        catch (Exception)
        { /* optional provider; keep built-in categories */
        }
    }

    static string HomeKey(Catalog site)
    {
        // Keys come from built-in names or hashed subscription URLs, never from a remote path.
        bool grouped = site.Api != null || site.Key == "光影" || site.Key == "热播" || site.Key == "奶酪";
        return (site.LineGroup != null ? "lines-v1-home-" : grouped ? "native-v2-home-" : "native-v1-home-") + site.Key + ".json";
    }

    static string CategoryKey(Source src, int page)
    {
        var site = src.Site;
        if (src.Category != "catalogCategory" || site == null || String.IsNullOrEmpty(src.Url) || page < 1 || page > 3 || !(StandardFeed(site) || site.Format == "4" && site.Api != null || site.Api == null && new[]
        {
            "光影",
            "热播",
            "奶酪",
            "韩迷"
        }.Contains(site.Key)))
            return null;
        return "category-v1-" + FileKey(String.Join("\n", site.Key, site.Api, site.Format, site.Agent, site.Referer, src.Url, FeedExt(src), page.ToString()));
    }

    static List<Entry> CachedHome(Catalog site, string category = null)
    {
        bool fresh;
        return CachedHome(site, category, out fresh);
    }

    static List<Entry> CachedHome(Catalog site, string category, out bool fresh)
    {
        DateTime written;
        var text = CachedText(category ?? HomeKey(site), 1440, out written);
        fresh = written > DateTime.UtcNow.AddMinutes(-10);
        if (text == null)
            return null;
        try
        {
            var items = Items(Json(text), "items").Select(x => new Entry { WorkType = WorkTypeOf(Read(x, "workType")), ShortForm = ShortDrama(site) || Read(x, "shortForm") == "True", Site = site, Title = Read(x, "title"), Label = Read(x, "label"), Detail = Read(x, "detail"), Image = Read(x, "image").StartsWith("https://") ? Read(x, "image") : null, FilmId = Read(x, "film") == "" ? null : Read(x, "film"), CategoryParent = Read(x, "group"), FeedFilters = site.Format == "4" ? ReadFilters(x, "filters") : null, TypeId = Read(x, "type") == "" ? null : Read(x, "type"), Year = Read(x, "year"), LastPage = Convert.ToInt32(Read(x, "last", "0")) }).Where(x => x.TypeId != null || x.FilmId != null).ToList();
            if (category == null && StandardFeed(site) && items.Any(x => x.FilmId != null) && items.All(x => x.Image == null))
                fresh = false;
            return items.Count > 0 ? items : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static bool RememberHome(Catalog site, List<Entry> data, string category = null)
    {
        if (data.Count == 0)
            return false;
        if (category != null && (data.Count > 320 || data.Any(e => e.Site != site || e.TypeId != null || !System.Text.RegularExpressions.Regex.IsMatch(e.FilmId ?? "", @"\A(?:(?:gy|nl|hj|ff|lz):)?[0-9]{1,18}\z"))))
            return false;
        var rows = data.Take(320).Select(e => new { workType = e.WorkType, shortForm = e.ShortForm, group = e.CategoryParent, filters = e.FeedFilters, title = e.Title, label = e.Label, detail = e.Detail, image = category != null && e.Image != null && e.Image.Contains("?") ? null : e.Image, film = e.FilmId, type = e.TypeId, year = e.Year, last = e.LastPage }).ToArray();
        try
        {
            var payload = new JavaScriptSerializer
            {
                MaxJsonLength = 8000000
            }.Serialize(new { items = rows });
            return Encoding.UTF8.GetByteCount(payload) < 8000000 && SaveText(category ?? HomeKey(site), payload);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    async Task UpdateHome(Source src, int id, int pageNumber = 1, string category = null)
    {
        try
        {
            var updated = await NativePage(src, pageNumber);
            if (id != version || parent != null)
                return;
            if (updated.Count == 0)
            {
                status.Text = "未取得新片单，正在显示本地片单。";
                return;
            }

            if (!RememberHome(src.Site, updated, category))
            {
                status.Text = "无法保存新片单，正在显示本地片单。";
                return;
            }

            // Never move a poster out from under a click. Use this snapshot next time.
            if (!String.IsNullOrEmpty(query.Text))
                return;
            status.Text = category == null ? "已更新首页缓存，重新进入片源可查看最新内容。" : "已更新分类缓存，重新进入可查看最新内容。";
        }
        catch (Exception)
        {
            if (id == version && parent == null)
                status.Text = "暂时无法更新，正在显示本地片单。";
        }
    }
}
