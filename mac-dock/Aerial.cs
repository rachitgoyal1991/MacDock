// Aerial video wallpapers: a bundled list of clip addresses (aerial_catalog.txt, no video is shipped), downloads that
// can pause and resume into <install folder>\aerial, and a first-frame picture for each finished clip. Every clip is
// linked from its own host. The network is used only after the user presses Download or Resume, and for the small
// preview pictures of the tiles on screen while the switch is on.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;

namespace MacDock
{
    static class Aerial
    {
        public enum State { None, Queued, Downloading, Paused, Ready, Failed }

        public sealed class Clip
        {
            public string Url, Name, Time, Category, File, Source, PreviewUrl;
            public bool Legacy; // a 2K clip an earlier version downloaded: listed only while its file is there
            public State Now;
            public long Done, Total;
            public string Error;
            internal CancellationTokenSource Stop;
        }

        public static readonly string[] Categories = { "All", "Landscapes", "Cities", "Space", "Underwater" };
        public static readonly string[] Times = { "Any time", "day", "night", "sunset" };
        public static readonly int[] CapsGb = { 2, 5, 10, 20, 50 };

        public static bool Wanted { get { return SetCfg.GetBool("wallpaper-aerial", false); } }
        public static int CapGb { get { int n; return int.TryParse(SetCfg.Get("wallpaper-aerial-cap"), out n) && n > 0 ? n : 5; } }
        public static string Dir { get { return WpPlace.Folder(WpPlace.Clips); } }
        public static string PathOf(Clip c) { return WpPlace.Find(WpPlace.Clips, c.File) ?? Path.Combine(Dir, c.File); }
        public static string Still(Clip c) { return Path.ChangeExtension(PathOf(c), ".jpg"); }
        static string Part(Clip c) { return Path.Combine(Dir, c.File) + ".part"; }

        // The download location changed or a drive came or went: look again at every clip that isn't downloading.
        public static void Rescan()
        {
            foreach (Clip c in All)
            {
                if (c.Now == State.Downloading || c.Now == State.Queued) continue;
                if (WpPlace.Find(WpPlace.Clips, c.File) != null) c.Now = State.Ready;
                else if (WpPlace.ChosenReachable && System.IO.File.Exists(Part(c))) { c.Now = State.Paused; c.Done = new FileInfo(Part(c)).Length; }
                else { c.Now = State.None; c.Done = 0; }
            }
            Tell();
        }

        public static event Action Changed; // a clip changed state (raised off the UI thread)

        static List<Clip> clips;
        static readonly object gate = new object();
        static int running;

        public static List<Clip> All
        {
            get
            {
                lock (gate)
                {
                    if (clips != null) return clips;
                    var list = new List<Clip>();
                    using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("aerial_catalog.txt"))
                    using (var r = new StreamReader(s))
                        for (string line = r.ReadLine(); line != null; line = r.ReadLine())
                        {
                            // 4K address | name | time | category | source | preview address | earlier 2K address
                            string[] p = line.Split('|');
                            if (p.Length != 7) continue;
                            list.Add(Look(new Clip { Url = p[0], Name = p[1], Time = p[2], Category = p[3], Source = p[4], PreviewUrl = p[5], File = Path.GetFileName(new Uri(p[0]).AbsolutePath) }));
                            if (p[6].Length == 0) continue;
                            var old = Look(new Clip { Url = p[6], Name = p[1] + " (2K)", Time = p[2], Category = p[3], Source = p[4], PreviewUrl = p[5], File = Path.GetFileName(new Uri(p[6]).AbsolutePath), Legacy = true });
                            if (old.Now != State.None) list.Add(old);
                        }
                    return clips = list;
                }
            }
        }

        // Memory saver (off unless switched on in Settings): play the clip's 2K copy, which takes far less graphics memory.
        public static bool MemorySaver { get { return SetCfg.GetBool("wallpaper-aerial-saver", false); } }

        // The file to play for a chosen clip. While the 2K copy is missing it is downloaded once and the chosen file plays.
        public static string Playable(string video)
        {
            if (!MemorySaver) return video;
            try
            {
                string name = Path.GetFileName(video), url = null, title = null;
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("aerial_catalog.txt"))
                using (var r = new StreamReader(s))
                    for (string line = r.ReadLine(); line != null && url == null; line = r.ReadLine())
                    {
                        string[] p = line.Split('|');
                        if (p.Length == 7 && p[6].Length > 0 && Path.GetFileName(new Uri(p[0]).AbsolutePath) == name) { url = p[6]; title = p[1]; }
                    }
                if (url == null) return video; // not a 4K clip with a 2K copy
                string file = Path.GetFileName(new Uri(url).AbsolutePath), have = WpPlace.Find(WpPlace.Clips, file);
                if (have != null) return have;
                Clip small;
                lock (gate)
                {
                    small = All.Find(c => c.File == file);
                    if (small == null)
                    {
                        small = new Clip { Url = url, Name = title + " (2K)", File = file, Legacy = true, Time = "day", Category = "", Source = "", PreviewUrl = "" };
                        Clip four = All.Find(c => c.File == name);
                        if (four != null) { small.Time = four.Time; small.Category = four.Category; small.Source = four.Source; small.PreviewUrl = four.PreviewUrl; }
                        clips = new List<Clip>(clips) { small }; // a new list: the Settings page may be reading the old one
                    }
                }
                if (small.Now == State.None && small.Error == null) Start(small);
            }
            catch (Exception ex) { Program.Log(ex); }
            return video;
        }

        static Clip Look(Clip c)
        {
            if (WpPlace.Find(WpPlace.Clips, c.File) != null) c.Now = State.Ready;
            else if (WpPlace.ChosenReachable && System.IO.File.Exists(Part(c))) { c.Now = State.Paused; c.Done = new FileInfo(Part(c)).Length; }
            return c;
        }

        // ---- preview pictures of clips that aren't downloaded: small, kept beside the dock, fetched one at a time ----

        public static string Preview(Clip c) { return Path.Combine(WpPlace.DefaultRoot, "previews", "aerial-" + Path.ChangeExtension(c.File, ".jpg")); }

        static readonly Queue<Clip> previews = new Queue<Clip>();
        static readonly HashSet<string> asked = new HashSet<string>();
        static bool loading;

        public static void LoadPreview(Clip c)
        {
            lock (previews)
            {
                if (!Wanted || !asked.Add(c.File)) return;
                previews.Enqueue(c);
                if (loading) return;
                loading = true;
            }
            Task.Run(async () =>
            {
                for (;;)
                {
                    Clip next;
                    lock (previews) { if (previews.Count == 0) { loading = false; return; } next = previews.Dequeue(); }
                    try
                    {
                        var address = new Uri(next.PreviewUrl);
                        if (address.Scheme != "https") continue;
                        byte[] data;
                        using (var stop = new CancellationTokenSource(30000))
                        using (HttpResponseMessage reply = await Client().GetAsync(address, stop.Token))
                        {
                            reply.EnsureSuccessStatusCode();
                            data = await reply.Content.ReadAsByteArrayAsync();
                        }
                        if (data.Length > 400000) continue;
                        // WebP: read by Windows' imaging codecs (GDI+ can't), saved as JPEG
                        var jpeg = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 88 };
                        using (var ms = new MemoryStream(data))
                            jpeg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad));
                        string path = Preview(next);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var file = System.IO.File.Create(path + ".tmp")) jpeg.Save(file);
                        System.IO.File.Delete(path);
                        System.IO.File.Move(path + ".tmp", path);
                    }
                    catch (Exception ex)
                    {
                        // Forget the failure after a minute, so the tile asks again rather than staying blank until a restart
                        // (a drop in the network otherwise left every tile blank), without retrying on every repaint.
                        string file = next.File;
                        Task.Delay(60000).ContinueWith(_ => { lock (previews) asked.Remove(file); });
                        Program.Log("Aerial preview failed: " + next.Name + ": " + ex.GetBaseException().Message);
                    }
                }
            });
        }

        public static long Used
        {
            get
            {
                long n = 0;
                foreach (string dir in WpPlace.Readable(WpPlace.Clips)) if (Directory.Exists(dir)) foreach (var f in new DirectoryInfo(dir).GetFiles()) n += f.Length;
                return n;
            }
        }

        static void Tell() { var h = Changed; if (h != null) h(); }

        // Download or resume. Two run at a time; the rest wait.
        public static void Start(Clip c)
        {
            lock (gate)
            {
                if (!Wanted || c.Now == State.Ready || c.Now == State.Downloading || c.Now == State.Queued) return;
                c.Now = State.Queued; c.Error = null;
            }
            Pump();
            Tell();
        }

        static void Pump()
        {
            lock (gate)
                foreach (Clip c in All)
                {
                    if (running >= 2) return;
                    if (c.Now != State.Queued) continue;
                    running++;
                    c.Now = State.Downloading;
                    c.Stop = new CancellationTokenSource();
                    Clip clip = c;
                    CancellationToken token = c.Stop.Token;
                    Task.Run(() => Run(clip, token));
                }
        }

        public static void Pause(Clip c)
        {
            lock (gate)
            {
                if (c.Now == State.Queued) c.Now = State.Paused;
                else if (c.Now == State.Downloading) { c.Now = State.Paused; c.Stop.Cancel(); }
                else return;
            }
            Tell();
        }

        public static void PauseAll() { foreach (Clip c in All) Pause(c); }

        public static void Delete(Clip c)
        {
            Pause(c);
            Task.Run(() =>
            {
                // a cancelled download may need a moment to let go of its file
                for (int i = 0; i < 20; i++)
                {
                    try
                    {
                        System.IO.File.Delete(Part(c)); System.IO.File.Delete(PathOf(c)); System.IO.File.Delete(Still(c));
                        c.Now = State.None; c.Done = c.Total = 0; c.Error = null;
                        break;
                    }
                    catch (Exception ex) { if (i == 19) Program.Log(ex); else Thread.Sleep(250); }
                }
                Tell();
            });
        }

        static HttpClient client;

        // A User-Agent is required: Amazon's video host refuses requests without one.
        static HttpClient Client()
        {
            lock (gate)
            {
                if (client == null)
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var made = new HttpClient(AerialTrust.Handler()) { Timeout = Timeout.InfiniteTimeSpan };
                    made.DefaultRequestHeaders.UserAgent.ParseAdd("MacDock/1.0");
                    client = made;
                }
                return client;
            }
        }

        // HTTPS first. Apple's video host now sends plain HTTP on to HTTPS anyway and chains to Apple's own root (see AerialTrust);
        // the HTTP retry is kept for that one host in case a server answers HTTP directly again.
        static async Task<HttpResponseMessage> Request(Clip c, long from, CancellationToken stop)
        {
            Client();
            Uri http = new Uri(c.Url);
            var secure = new UriBuilder(http) { Scheme = "https", Port = 443 }.Uri;
            foreach (Uri u in new[] { secure, http })
            {
                if (u.Scheme == "http" && u.Host != "sylvan.apple.com") break;
                var m = new HttpRequestMessage(HttpMethod.Get, u);
                if (from > 0) m.Headers.Range = new RangeHeaderValue(from, null);
                try
                {
                    var head = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    head.CancelAfter(30000);
                    return await client.SendAsync(m, HttpCompletionOption.ResponseHeadersRead, head.Token);
                }
                catch (HttpRequestException) { if (u.Scheme == "http") throw; }
            }
            throw new HttpRequestException("no secure connection to " + http.Host);
        }

        static async Task Run(Clip c, CancellationToken stop)
        {
            try
            {
                if (!WpPlace.ChosenReachable) throw new IOException("The download location is offline. Reconnect it or choose another.");
                Directory.CreateDirectory(Dir);
                long from = System.IO.File.Exists(Part(c)) ? new FileInfo(Part(c)).Length : 0;
                using (HttpResponseMessage reply = await Request(c, from, stop))
                {
                    reply.EnsureSuccessStatusCode();
                    if (reply.StatusCode != HttpStatusCode.PartialContent) from = 0; // the whole file again
                    long left = reply.Content.Headers.ContentLength ?? 0;
                    c.Total = from + left; c.Done = from;
                    if (Used + left > CapGb * 1073741824L) throw new IOException("Storage limit of " + CapGb + " GB reached. Delete a clip or raise the limit.");
                    using (Stream src = await reply.Content.ReadAsStreamAsync())
                    using (var dst = new FileStream(Part(c), from > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, true))
                    using (stop.Register(() => src.Dispose()))
                    {
                        var buffer = new byte[1 << 17];
                        for (;;)
                        {
                            var stall = CancellationTokenSource.CreateLinkedTokenSource(stop);
                            Task<int> read = src.ReadAsync(buffer, 0, buffer.Length, stop);
                            if (await Task.WhenAny(read, Task.Delay(60000, stall.Token)) != read) { stop.ThrowIfCancellationRequested(); throw new IOException("The connection stalled."); }
                            stall.Cancel();
                            int n = await read;
                            if (n == 0) break;
                            await dst.WriteAsync(buffer, 0, n, stop);
                            c.Done += n;
                        }
                    }
                }
                if (c.Total > 0 && c.Done < c.Total) throw new IOException("The download ended early.");
                System.IO.File.Move(Part(c), Path.Combine(Dir, c.File));
                try { FirstFrame(c); } catch (Exception ex) { Program.Log(ex); }
                c.Now = State.Ready;
                Program.Log("Aerial downloaded: " + c.Name + " " + c.Done + " bytes");
            }
            catch (Exception ex)
            {
                if (!stop.IsCancellationRequested)
                {
                    c.Now = State.Failed;
                    c.Error = ex is IOException ? ex.Message : "Couldn't download. Check the connection and press Resume.";
                    Program.Log(ex);
                }
            }
            finally
            {
                lock (gate) running--;
                Pump();
                Tell();
            }
        }

        // The clip's first frame as <name>.jpg: its thumbnail and the Windows picture under the video.
        public static void FirstFrame(Clip c)
        {
            StorageFile file = WinRt.Wait(StorageFile.GetFileFromPathAsync(PathOf(c)));
            MediaClip clip = WinRt.Wait(MediaClip.CreateFromFileAsync(file));
            var movie = new MediaComposition();
            movie.Clips.Add(clip);
            using (var picture = WinRt.Wait(movie.GetThumbnailAsync(TimeSpan.Zero, 1920, 1080, VideoFramePrecision.NearestFrame)))
            using (var reader = new DataReader(picture.GetInputStreamAt(0)))
            {
                var data = new byte[picture.Size];
                data = WinRt.Read(reader, (uint)data.Length);
                using (var ms = new MemoryStream(data))
                using (var b = new Bitmap(ms)) b.Save(Still(c), System.Drawing.Imaging.ImageFormat.Jpeg);
            }
        }
    }
}
