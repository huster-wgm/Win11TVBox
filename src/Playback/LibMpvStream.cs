using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

partial class TV
{
    // A single, immutable URL per libmpv instance. No listener or local media file.
    sealed class LibMpvStream
    {
        public const string Location = "wintvbd://episode.mp4";
        const int Block = MediaRangeStream.MaxBlock, Ahead = 4;
        delegate int OpenFn(IntPtr user, IntPtr uri, IntPtr info);
        delegate long ReadFn(IntPtr cookie, IntPtr buffer, ulong count);
        delegate long SeekFn(IntPtr cookie, long offset);
        delegate long SizeFn(IntPtr cookie);
        delegate void CloseFn(IntPtr cookie);
        [DllImport("libmpv-2.dll")]
        static extern int mpv_stream_cb_add_ro(IntPtr handle, string protocol, IntPtr user, OpenFn open);
        readonly OpenFn open;
        readonly Delegate[] callbacks;
        readonly MediaRangeStream source;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        CancellationTokenSource window;
        readonly Dictionary<long, Task<byte[]>> blocks = new Dictionary<long, Task<byte[]>>();
        readonly Task<byte[]> header;
        long position;
        int opened;
        readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
        long firstBlockMs, received;
        public string Stats
        {
            get
            {
                return "，首段 " + Interlocked.Read(ref firstBlockMs) + "ms，已读取 " + Interlocked.Read(ref received) / 1024 + " KiB";
            }
        }

        public LibMpvStream(string url, string ua, string referer)
        {
            source = new MediaRangeStream(url, ua, referer);
            window = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            open = Open;
            callbacks = new Delegate[]
            {
                new ReadFn(Read),
                new SeekFn(Seek),
                new SizeFn(c => source.Length),
                new CloseFn(c => Stop()),
                new CloseFn(c => Stop())
            };
            header = Fetch(0, lifetime.Token);
        }

        public int Register(IntPtr handle)
        {
            return mpv_stream_cb_add_ro(handle, "wintvbd", IntPtr.Zero, open);
        }

        public void Stop()
        {
            try
            {
                lifetime.Cancel();
            }
            catch (AggregateException)
            {
            }
        }

        async Task<byte[]> Fetch(long start, CancellationToken token)
        {
            try
            {
                var data = await source.ReadBlock(start, token).ConfigureAwait(false);
                if (start == 0)
                    Interlocked.Exchange(ref firstBlockMs, timer.ElapsedMilliseconds);
                Interlocked.Add(ref received, data.Length);
                return data;
            }
            catch (Exception)
            {
                return null;
            }
        }

        int Open(IntPtr user, IntPtr uri, IntPtr info)
        {
            try
            {
                if (Marshal.PtrToStringAnsi(uri) != Location || Interlocked.Exchange(ref opened, 1) != 0 || header.GetAwaiter().GetResult() == null || lifetime.IsCancellationRequested)
                    return -13;
                Marshal.WriteIntPtr(info, IntPtr.Zero);
                for (int i = 0; i < callbacks.Length; i++)
                    Marshal.WriteIntPtr(info, (i + 1) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(callbacks[i]));
                return 0;
            }
            catch (Exception)
            {
                return -13;
            }
        }

        // Only libmpv's demux thread touches the cursor or the block map. The
        // separate cancel callback signals lifetime without taking a reader lock.
        long Seek(IntPtr cookie, long offset)
        {
            try
            {
                if (offset < 0 || offset > source.Length || lifetime.IsCancellationRequested)
                    return -20;
                if (!blocks.ContainsKey(offset / Block) && offset != position)
                {
                    window.Cancel();
                    window.Dispose();
                    blocks.Clear();
                    window = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                }

                return position = offset;
            }
            catch (Exception)
            {
                return -20;
            }
        }

        long Read(IntPtr cookie, IntPtr buffer, ulong count)
        {
            try
            {
                if (lifetime.IsCancellationRequested)
                    return -1;
                if (position == source.Length || count == 0)
                    return 0;
                long index = position / Block;
                int offset = (int)(position % Block);
                if (!blocks.ContainsKey(index) || offset == 0)
                {
                    foreach (long old in blocks.Keys.Where(k => k < index - 2).ToArray())
                        blocks.Remove(old);
                    for (long i = index; i < index + Ahead && i * Block < source.Length; i++)
                        if (!blocks.ContainsKey(i))
                            blocks.Add(i, i == 0 ? header : Fetch(i * Block, window.Token));
                }

                var bytes = blocks[index].GetAwaiter().GetResult();
                if (bytes == null || lifetime.IsCancellationRequested)
                    return -1;
                int n = (int)Math.Min(count, (ulong)(bytes.Length - offset));
                Marshal.Copy(bytes, offset, buffer, n);
                position += n;
                return n;
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
