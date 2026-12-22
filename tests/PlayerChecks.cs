using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Integration;
using System.Diagnostics;
using System.Linq;

partial class TV
{
    partial class Deck
    {
        async Task VerifyControls(Entry ep)
        {
            if (live)
            {
                if (ep.Room == BallLabel)
                {
                    double start = pos;
                    await WaitFor(() => width > 0 && height > 0 && pos >= start + 5, 14000, "直播连续播放");
                }

                AssertEmbedded();
                Log("PASS 直播 " + ep.Title + " " + width + "x" + height + " position=" + pos);
                return;
            }

            {
                AssertEmbedded();
                if (Clips(ep.Site) && !queue.SequenceEqual(tv.rows.Items.Cast<Entry>()))
                    throw new Exception("短视频队列未遵循筛选");
                if (!Clips(ep.Site) && (ep.Cid != null || ep.EP != null))
                {
                    var expected = ep.DirectParts ?? tv.list.Where(x => x.Label == ep.Label).ToArray();
                    if (!queue.SequenceEqual(expected) || queue.Any(x => x.IsBiliCollection != ep.IsBiliCollection))
                        throw new Exception("B 站队列与所选分组不符");
                }

                if (audioOnly)
                {
                    if (!Get<Grid>("musicPanel").IsVisible || Get<WindowsFormsHost>("surface").IsVisible)
                        throw new Exception("音乐播放页未显示");
                    Capture(win, "music-player.png");
                }

                ShowQueue();
                await Task.Delay(180);
                if (Replay(ep.Site) && episodes.Items.Count != tv.rows.Items.Count)
                    throw new Exception("回放队列未遵循筛选");
                if (Lessons(ep.Site) && episodes.Items.Count != tv.rows.Items.Count)
                    throw new Exception("课程筛选和队列不一致");
                if (Music(ep.Site) && !episodes.Items.Cast<Entry>().SequenceEqual(tv.rows.Items.Cast<Entry>()))
                    throw new Exception("音乐筛选与播放队列不一致");
                if (ep.LocalFile != null && episodes.Items.Count != (ep.DirectParts == null ? tv.rows.Items.Cast<Entry>().Count(x => x.LocalFile != null) : ep.DirectParts.Length))
                    throw new Exception("目录筛选结果与播放队列不一致");
                if (!drawer.IsVisible || episodes.SelectedItem != ep)
                    throw new Exception("播放列表选择不一致");
                Capture(win, "controls.png");
                ShowQueue();
                Log((preview != null ? (Pd(ep.Site) ? "片帝官网 " : Wencai(ep.Site) ? "文采官网 " : Gz(ep.Site) ? "瓜子官网 " : Wasu(ep.Site) ? "华数官网 " : "官网试看 ") + width + "x" + height : bookPlayer != null ? "音频 " + ep.Label : "mpv " + ep.Label + " " + width + "x" + height) + " " + Stamp(length) + " position=" + pos);
                if (bookPlayer != null)
                {
                    Send("set", "mute", true);
                    await WaitFor(() => muted, 3000, "mute");
                    Send("set", "mute", false);
                    await WaitFor(() => !muted, 3000, "unmute");
                    Send("set", "speed", 1.5);
                    Send("set", "volume", 35);
                    await WaitFor(() => Math.Abs(bookSpeed - 1.5) < .01 && Math.Abs(bookVolume - .35) < .01, 4000, "speed/volume");
                    Send("set", "speed", 1.0);
                    Send("set", "volume", volume.Value);
                    Log("PASS 音频静音、音量和倍速");
                }

                Send("set", "pause", true);
                await WaitFor(() => paused, 4000, "pause");
                double target = Clips(ep.Site) || ep.LocalFile != null ? Math.Min(25, length / 2) : 25;
                seek.UpdateLayout();
                var track = (Track)seek.Template.FindName("PART_Track", seek);
                if (seek.IsMoveToPointEnabled || track.ActualWidth <= track.Thumb.ActualWidth)
                    throw new Exception("进度条布局错误");
                double thumb = track.Thumb.ActualWidth;
                foreach (double seconds in length > 120 ? new[]
                {
                    length * .4,
                    target
                }

                : new[]
                {
                    target
                }

                )
                {
                    double x = thumb / 2 + (track.ActualWidth - thumb) * seconds / length;
                    SetTimelinePoint(seek, track, new Point(x, track.ActualHeight / 2), SeekTo);
                    var stable = new Stopwatch();
                    await WaitFor(() =>
                    {
                        if (Math.Abs(pos - seconds) >= (length < 15 ? .5 : 3))
                            stable.Reset();
                        else
                            stable.Start();
                        return stable.ElapsedMilliseconds >= 600;
                    }, 22000, "click seek");
                    if (!paused || drag)
                        throw new Exception("进度条定位改变了暂停或拖动状态");
                    Log("PASS 进度条按坐标定位 " + pos + " 秒并保持暂停");
                }

                Toggle();
                await Task.Delay(250);
                if (win.WindowState != WindowState.Maximized)
                    throw new Exception("fullscreen failed");
                Toggle();
                var before = pos;
                Send("set", "pause", false);
                await WaitFor(() => !paused && pos > before + 1.2 && pos < target + 10, 18000, "resume");
                Log("PASS pause, seek, fullscreen, resume " + pos);
            }
        }

        public async Task VerifyClipEnd()
        {
            if (!testingDeck || queue.Length < 3 || !Clips(queue[current].Site) || current != 1 || length <= 3)
                throw new Exception("未找到短视频后续节目");
            int prior = generation;
            Send("seek", length - 2, "absolute");
            await WaitFor(() => generation > prior && current == 2 && !changing && width > 0 && pos > .5, 24000, "短视频片尾连播");
            if (episodes.SelectedItem != queue[2] || commentId != queue[2].Cid)
                throw new Exception("自动连播队列或弹幕未更新");
            AssertEmbedded();
            Log("PASS 短视频片尾自动连播 " + width + "x" + height);
        }

        public void VerifyRefreshedStation(Entry old)
        {
            if (current != 1 || queue.Length != 3 || !SameStation(old, queue[current]) || old.Url == queue[current].Url || episodes.SelectedItem != queue[current] || !old.PlaylistSource.Channels.Contains(queue[current]))
                throw new Exception("更新直播地址后丢失选中频道或队列位置");
            AssertEmbedded();
        }

        public void VerifyGroupedStation(Entry backup)
        {
            if (queue.Length != 3 || current != 1 || queue[current] != backup || episodes.SelectedItem != backup || StationRoutes(backup).Length < 2)
                throw new Exception("合并频道换源丢失线路或位置");
            AssertEmbedded();
            Log("PASS 模拟首线中断，河南卫视隐藏线路主窗口实播，保留换台位置和手动选线");
        }

        public async Task VerifyManualStation()
        {
            var target = queue[current];
            var failed = target.CopyWebRow();
            failed.Url = "https://example.invalid/interrupted.m3u8";
            int index = current;
            queue = (Entry[])queue.Clone();
            queue[index] = failed;
            episodes.ItemsSource = queue;
            pool = new[]
            {
                target
            }.Concat(pool).ToArray();
            try
            {
                await Start(false, false, true);
            }
            catch (Exception)
            {
                if (!OfferDirectRoutes())
                    throw;
            }

            if (!drawer.IsVisible)
                throw new Exception("未显示直播备线");
            var menu = Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single().ContextMenu;
            var choice = menu.Items.OfType<MenuItem>().Single(x => x.Tag == target);
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitFor(() => !changing && engine is MediaEngine && width > 0 && pos > .7, 18000, "手选直播线路");
            if (tv.autoSwitch || current != index || episodes.SelectedItem != target || queue[index] != target)
                throw new Exception("手动直播换线队列错误");
            AssertFrames();
            Log("PASS 关闭自动换源后，手动选择同台线路，原位置主窗口出画");
        }

        public async Task VerifyManualDirect()
        {
            if (!testingDeck || queue.Length != 2)
                throw new Exception("缺少手动换线样本");
            try
            {
                await Start(false, false, true);
            }
            catch (Exception)
            {
                if (!OfferDirectRoutes())
                    throw;
            }

            if (!drawer.IsVisible)
                throw new Exception("首线失败未显示备选线路");
            var button = Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single(x => x.IsEnabled && x.Tag is Entry);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(() => !changing && pos > .5, 20000, "手动换线");
            if (queue[0] != button.Tag || current != 0 || episodes.SelectedItem != queue[0] || queue[1].Label != queue[0].Label || width <= 0)
                throw new Exception("手动换线队列异常");
            AssertEmbedded();
            Log("PASS 关闭自动换源后手动选择线路 2 原窗口实播，保留后续分集");
        }

        public async Task VerifyTitleSwitch()
        {
            if (!drawer.IsVisible)
                ShowQueue();
            var button = Get<WrapPanel>("directRoutes").Children.OfType<Button>().Single(x => x.ContextMenu != null);
            var choice = button.ContextMenu.Items.OfType<MenuItem>().Single(x => x.IsEnabled);
            int before = generation;
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitFor(() => !changing && generation > before && pos > .7 && width > 0, 22000, "切换节目");
            if (queue.Length != 1 || current != 0 || queue[0] != choice.Tag || queue[0].DirectTitleIndex != 1 || episodes.SelectedItem != queue[0] || queue[0].DirectRoutes != null)
                throw new Exception("切片后队列异常");
            AssertEmbedded();
            Log("PASS 同名集号分片隔离，切换节目主窗口实播");
        }

        public async Task VerifyDirectNext()
        {
            if (!testingDeck || queue.Length != 2 || !episodes.Items.Cast<Entry>().SequenceEqual(queue) || queue[0].DirectParts != queue)
                throw new Exception("推送片单队列错误");
            int before = generation;
            await Switch(1);
            await VerifySecondEpisode(before, "片单");
        }

        public async Task VerifyBiliNext()
        {
            if (!testingDeck || queue.Length < 2 || queue[0].Cid == queue[1].Cid)
                throw new Exception("缺少第二集");
            int before = generation;
            ToggleComments();
            var previousRequest = pendingComments;
            await Switch(1);
            if (biliPart != queue[1] || HasBiliBackup(queue[0]))
                throw new Exception("切集后仍保留上一集备线");
            if (commentId != queue[1].Cid || previousRequest != null && previousRequest == pendingComments)
                throw new Exception("切集后仍使用上一集弹幕");
            Log("PASS 切集后绑定新弹幕 ID");
            await VerifySecondEpisode(before, "B 站");
        }

        async Task VerifySecondEpisode(int before, string kind)
        {
            // Compare the track generation before and after switching episodes.
            if (current != 1 || trackGeneration != before + 1 || !DecoderActive || episodes.SelectedItem != queue[1] || width <= 0)
                throw new Exception("第二集切换失败 " + clock.Text);
            double start = pos;
            await WaitFor(() => pos > start + .8, 8000, "第二集播放");
            AssertEmbedded();
            Log("PASS " + kind + "切到 " + queue[1].Title + " " + width + "x" + height + " " + Stamp(pos));
        }

        public void TestReturn()
        {
            Get<Button>("returnToLibrary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void AssertEmbedded()
        {
            if (engine != null && (!(engine is MediaEngine) || !panel.IsHandleCreated || Get<WindowsFormsHost>("surface").Child != panel || Window.GetWindow(Get<WindowsFormsHost>("surface")) != tv.w))
                throw new Exception("libmpv 未绑定主窗口");
            if (Window.GetWindow(view) != tv.w || !view.IsVisible || library.IsVisible || tv.activeDeck != this || Application.Current.Windows.Cast<Window>().Any(x => x != win && x.IsVisible))
                throw new Exception("播放未嵌入主界面");
            Log("PASS 主窗口内播放 " + Origin(queue[current]));
        }
    }
}
