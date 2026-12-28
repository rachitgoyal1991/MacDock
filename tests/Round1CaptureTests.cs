using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MacDock.Tests
{
    // LocalSend, Esc while recording, and putting a damaged settings file back. In-memory streams, loopback and temp folders only.
    static class Round1CaptureTests
    {
        const string Api = "/api/localsend/v2/";

        // What the sender wrote on one side, our reply on the other. An early end of "input" is a dropped connection.
        sealed class Wire : Stream
        {
            readonly MemoryStream input; public readonly MemoryStream Reply = new MemoryStream();
            public Action AtEnd; public bool Reset;
            public Wire(byte[] sent) { input = new MemoryStream(sent); }
            public override int Read(byte[] b, int o, int c)
            {
                int n = input.Read(b, o, Math.Min(c, 1000));
                if (n == 0 && AtEnd != null) { Action a = AtEnd; AtEnd = null; a(); }
                if (n == 0 && Reset) throw new IOException("connection reset");
                return n;
            }
            public override void Write(byte[] b, int o, int c) { Reply.Write(b, o, c); }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }

        // One transfer: prepare-upload on "node", then uploads by file number.
        sealed class Transfer
        {
            readonly LocalSendNode node; public readonly string Id; readonly Dictionary<string, object> tokens;
            public Transfer(LocalSendNode node, params KeyValuePair<string, int>[] files)
            {
                this.node = node;
                var list = new Dictionary<string, object>();
                for (int i = 0; i < files.Length; i++) list["f" + i] = new Dictionary<string, object> { { "id", "f" + i }, { "fileName", files[i].Key }, { "size", files[i].Value } };
                string json = new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "files", list } });
                string reply = Ask(node, new Wire(Request("prepare-upload", Encoding.UTF8.GetBytes(json), null)));
                Assert.Equal("200", Code(reply), "prepare-upload");
                var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(reply.Substring(reply.IndexOf("\r\n\r\n") + 4));
                Id = (string)d["sessionId"]; tokens = (Dictionary<string, object>)d["files"];
            }
            // Announces "length" bytes and sends the given ones.
            public Wire Wire(int file, byte[] data, int length) { return new Wire(Request("upload?sessionId=" + Id + "&fileId=f" + file + "&token=" + tokens["f" + file], data, length)); }
            public string Upload(int file, byte[] data) { return Code(Ask(node, Wire(file, data, data.Length))); }
        }

        static byte[] Request(string path, byte[] body, int? length)
        {
            return Encoding.ASCII.GetBytes("POST " + Api + path + " HTTP/1.1\r\nContent-Length: " + (length ?? body.Length) + "\r\n\r\n").Concat(body).ToArray();
        }
        static string Ask(LocalSendNode node, Wire w) { node.Answer(w, "10.0.0.2"); return Encoding.UTF8.GetString(w.Reply.ToArray()); }
        static string Code(string reply) { return reply.Split(' ')[1]; }
        static KeyValuePair<string, int> F(string name, int size) { return new KeyValuePair<string, int>(name, size); }
        static byte[] Bytes(int n) { var b = new byte[n]; new Random(n).NextBytes(b); return b; }
        static string[] Tree(string dir) { return !Directory.Exists(dir) ? new string[0] : Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(p => p.Substring(dir.Length + 1)).OrderBy(p => p, StringComparer.Ordinal).ToArray(); }
        static IDictionary Sessions(LocalSendNode n) { return (IDictionary)typeof(LocalSendNode).GetField("sessions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(n); }

        // ---------- receiving ----------

        [Test]
        public static void ACompleteFileIsSaved()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path); byte[] data = Bytes(200000);
                Assert.Equal("200", new Transfer(n, F("a.bin", data.Length)).Upload(0, data), "reply");
                Assert.True(File.ReadAllBytes(d.File("a.bin")).SequenceEqual(data), "same bytes");
                Assert.Equal(1, Tree(d.Path).Length, "nothing else left");
                Assert.Equal(0, Sessions(n).Count, "finished");
            }
        }

        [Test]
        public static void AShortFileIsNotSavedAndCanBeSentAgain()
        {
            using (var d = new TempDir())
            {
                string stopped = null;
                var n = new LocalSendNode("pc", d.Path) { Stopped = x => stopped = x }; byte[] data = Bytes(5000);
                var t = new Transfer(n, F("video.mp4", data.Length));
                Assert.Equal("400", Code(Ask(n, t.Wire(0, data.Take(3000).ToArray(), data.Length))), "connection closed early");
                Assert.Equal(0, Tree(d.Path).Length, "no short file, no .part");
                Assert.Equal("video.mp4", stopped, "told");
                Wire reset = t.Wire(0, data.Take(3000).ToArray(), data.Length); reset.Reset = true;
                Assert.Equal("500", Code(Ask(n, reset)), "connection reset");
                Assert.Equal(0, Tree(d.Path).Length, "no .part after a reset");
                Assert.Equal("200", t.Upload(0, data), "another try");
                Assert.Equal("video.mp4", string.Join("|", Tree(d.Path)), "saved under its own name");
            }
        }

        [Test]
        public static void ACancelledTransferSavesNothingMore()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path); byte[] data = Bytes(5000);
                var t = new Transfer(n, F("a.bin", data.Length));
                Wire w = t.Wire(0, data.Take(3000).ToArray(), data.Length);
                w.AtEnd = () => Ask(n, new Wire(Request("cancel?sessionId=" + t.Id, new byte[0], null)));
                Assert.Equal("400", Code(Ask(n, w)), "cancelled halfway");
                Assert.Equal(0, Tree(d.Path).Length, "nothing saved");
                Assert.Equal("403", t.Upload(0, data), "the session is over");
            }
        }

        [Test]
        public static void AFileLargerThanAnnouncedIsDropped()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path);
                Assert.Equal("400", new Transfer(n, F("a.bin", 100)).Upload(0, Bytes(5000)), "too big");
                Assert.Equal(0, Tree(d.Path).Length, "nothing saved");
                Assert.Equal(0, Sessions(n).Count, "session dropped");
            }
        }

        [Test]
        public static void TwoUploadsWithOneNameDontMeet()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path); byte[] one = Bytes(4000), two = Bytes(4001);
                var a = new Transfer(n, F("a.bin", one.Length)); var b = new Transfer(n, F("a.bin", two.Length));
                Wire w = a.Wire(0, one.Take(3999).ToArray(), one.Length);
                w.AtEnd = () => Assert.Equal("200", b.Upload(0, two), "the second while the first is still going");
                Ask(n, w);
                Assert.Equal("200", a.Upload(0, one), "the first again");
                Assert.True(File.ReadAllBytes(d.File("a (1).bin")).SequenceEqual(two), "second kept apart");
                Assert.True(File.ReadAllBytes(d.File("a.bin")).SequenceEqual(one), "first intact");
            }
        }

        [Test]
        public static void OnlyAnIdleSessionExpires()
        {
            DateTime now = new DateTime(2026, 1, 1, 12, 0, 0);
            Assert.False(LocalSendNode.Expired(0, now.AddMinutes(-4), now), "a pause between files");
            Assert.True(LocalSendNode.Expired(0, now.AddMinutes(-6), now), "the sender went away");
            Assert.False(LocalSendNode.Expired(1, now.AddHours(-3), now), "a long upload");
        }

        [Test]
        public static void AbortedTransfersDontBlockReceiving()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path);
                for (int i = 0; i < 4; i++) { var t = new Transfer(n, F("a.bin", 100)); Ask(n, t.Wire(0, Bytes(10), 100)); }
                foreach (object s in Sessions(n).Values) s.GetType().GetField("LastActivity").SetValue(s, DateTime.UtcNow.AddMinutes(-6));
                new Transfer(n, F("b.bin", 100)); // asserts that it is accepted
                Assert.Equal(1, Sessions(n).Count, "the dead ones are gone");
            }
        }

        // ---------- folders ----------

        [Test]
        public static void AFolderKeepsItsShape()
        {
            using (var d = new TempDir())
            {
                string[] saved = null; var done = new ManualResetEvent(false);
                var n = new LocalSendNode("pc", d.Path) { Received = (who, p) => { saved = p; done.Set(); } };
                for (int round = 0; round < 2; round++)
                {
                    done.Reset();
                    var t = new Transfer(n, F("Trip/Day1/IMG_1.jpg", 10), F("Trip/Day2/IMG_1.jpg", 11), F("note.txt", 3));
                    for (int i = 0; i < 3; i++) Assert.Equal("200", t.Upload(i, Bytes(new[] { 10, 11, 3 }[i])), "file " + i);
                    Assert.True(done.WaitOne(5000), "received");
                }
                Assert.Equal(@"Trip (1)\Day1\IMG_1.jpg|Trip (1)\Day2\IMG_1.jpg|Trip\Day1\IMG_1.jpg|Trip\Day2\IMG_1.jpg|note (1).txt|note.txt", string.Join("|", Tree(d.Path)), "two transfers, two folders");
                Assert.Equal(d.File("Trip (1)"), LocalSendNode.TopItem(d.Path, saved[0]), "Explorer selects the folder");
                Assert.Equal(d.File("note.txt"), LocalSendNode.TopItem(d.Path, d.File("note.txt")), "or the file");
            }
        }

        [Test]
        public static void TransfersAtTheSameTimeGetTheirOwnFolder()
        {
            using (var d = new TempDir())
            {
                var n = new LocalSendNode("pc", d.Path);
                var a = new Transfer(n, F("Trip/1", 1)); var b = new Transfer(n, F("trip/2", 1));
                a.Upload(0, Bytes(1)); b.Upload(0, Bytes(1));
                Assert.Equal(@"Trip\1|trip (1)\2", string.Join("|", Tree(d.Path)), "not mixed");
            }
        }

        [Test]
        public static void NamesFromTheNetworkStayInside()
        {
            foreach (string[] c in new[]
            {
                new[] { "a.jpg", "a.jpg" }, new[] { "Trip/Day1/a.jpg", @"Trip\Day1\a.jpg" }, new[] { @"..\..\evil.exe", "evil.exe" }, new[] { "a/../../b", @"a\b" },
                new[] { "/etc/x", @"etc\x" }, new[] { @"\\server\share\x", @"server\share\x" }, new[] { @"C:\Windows\x.dll", @"C_\Windows\x.dll" }, new[] { ".. /.. ./x", "x" },
                new[] { "Trip /a. .", @"Trip\a" }, new[] { "CON/nul.txt", @"_CON\_nul.txt" }, new[] { "com1", "_com1" }, new[] { "console", "console" }, new[] { "a:stream", "a_stream" },
                new[] { "..", "file" }, new[] { "", "file" }, new[] { "///", "file" }, new[] { string.Join("/", Enumerable.Repeat("d", 40)) + "/x", "x" }
            })
            {
                string got = LocalSendNode.SafeRelative(c[0]);
                Assert.Equal(c[1], got, "\"" + c[0] + "\"");
                Assert.Equal(@"C:\Save\" + got, LocalSendNode.Destination(@"C:\Save", got), "destination of \"" + c[0] + "\"");
            }
        }

        [Test]
        public static void ADestinationNeverLeavesTheFolder()
        {
            Assert.Equal(@"C:\Save\x", LocalSendNode.Destination(@"C:\Save\", @"..\Save2\x"), "a sibling that starts the same");
            Assert.Equal(@"C:\Save\x", LocalSendNode.Destination(@"C:\Save", @"D:\x"), "another drive");
            Assert.Equal(@"D:\a\x", LocalSendNode.Destination(@"D:\", @"a\x"), "a drive as the folder");
            Assert.Equal(@"C:\Save\x", LocalSendNode.Destination(@"C:\Save", new string('d', 240) + @"\x"), "too long for Windows");
        }

        // ---------- sending ----------

        [Test]
        public static void ProgressPutsThePercentageFirst()
        {
            Assert.Equal("Sending 42%: a.mp4 (1/3)", LocalSendNode.SendingText("a.mp4", 1, 3, 42, 100), "of several");
            Assert.Equal("Sending 100%: a.mp4", LocalSendNode.SendingText("a.mp4", 1, 1, 150, 100), "a file that grew");
            Assert.Equal("Sending a.txt", LocalSendNode.SendingText("a.txt", 1, 1, 0, 0), "an empty file");
        }

        [Test]
        public static void CopyingStopsWhenCancelled()
        {
            var cancel = new LsCancel(); var to = new MemoryStream(); long last = 0;
            Assert.Throws<OperationCanceledException>(() => LocalSendNode.CopyBody(new MemoryStream(new byte[1000000]), to, cancel, n => { last = n; cancel.Cancel(); }), "cancel after the first block");
            Assert.Equal(last, to.Length, "nothing more was written");
            Assert.True(last > 0 && last < 1000000, "stopped early");
        }

        // A receiver on 127.0.0.1 with a throw-away certificate. "hang" names the requests it never answers.
        sealed class Peer : IDisposable
        {
            public readonly LocalSendNode Node; public readonly LsPeer Address; public readonly List<string> Asked = new List<string>();
            public readonly ManualResetEvent Hanging = new ManualResetEvent(false);
            readonly ManualResetEvent over = new ManualResetEvent(false); readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0); readonly X509Certificate2 cert;

            public Peer(string dir, string hang)
            {
                Node = new LocalSendNode("peer", dir);
                using (RSA rsa = RSA.Create(2048))
                using (X509Certificate2 self = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)))
                    cert = new X509Certificate2(self.Export(X509ContentType.Pfx, ""), "", X509KeyStorageFlags.Exportable);
                listener.Start();
                Address = new LsPeer { Alias = "Peer", Ip = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Fingerprint = BitConverter.ToString(SHA256.Create().ComputeHash(cert.RawData)).Replace("-", "") };
                new Thread(() => { try { while (true) { TcpClient c = listener.AcceptTcpClient(); new Thread(() => Serve(c, hang)) { IsBackground = true }.Start(); } } catch (Exception) { } }) { IsBackground = true }.Start();
            }

            void Serve(TcpClient c, string hang)
            {
                try
                {
                    using (c) using (var ssl = new SslStream(c.GetStream()))
                    {
                        ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12, false);
                        var head = new List<byte>();
                        while (!(head.Count > 3 && head[head.Count - 1] == 10 && head[head.Count - 3] == 10)) head.Add((byte)ssl.ReadByte());
                        string text = Encoding.ASCII.GetString(head.ToArray()), what = text.Split(' ')[1].Substring(Api.Length).Split('?')[0];
                        lock (Asked) Asked.Add(what);
                        if (what == hang) { Hanging.Set(); over.WaitOne(); return; }
                        Node.Answer(new Rest(head.ToArray(), ssl), "127.0.0.1");
                    }
                }
                catch (Exception) { } // the sender hung up
            }

            public void Dispose() { over.Set(); listener.Stop(); cert.Dispose(); }
        }

        // The header that was looked at, then the rest of the connection.
        sealed class Rest : Stream
        {
            readonly MemoryStream head; readonly Stream inner;
            public Rest(byte[] head, Stream inner) { this.head = new MemoryStream(head); this.inner = inner; }
            public override int Read(byte[] b, int o, int c) { int n = head.Read(b, o, c); return n > 0 ? n : inner.Read(b, o, c); }
            public override void Write(byte[] b, int o, int c) { inner.Write(b, o, c); }
            public override void Flush() { inner.Flush(); }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }

        [Test]
        public static void AFolderArrivesWhole()
        {
            using (var from = new TempDir()) using (var to = new TempDir()) using (var peer = new Peer(to.Path, null))
            {
                Directory.CreateDirectory(from.File(@"Trip\Day1")); byte[] data = Bytes(3000000);
                File.WriteAllBytes(from.File(@"Trip\Day1\a.bin"), data); File.WriteAllText(from.File(@"Trip\b.txt"), "b");
                bool ok; string said = new LocalSendNode("me", from.Path).SendFiles(peer.Address, new[] { from.File("Trip") }, null, new LsCancel(), out ok);
                Assert.Equal("Sent 2 files to Peer.", said, "result"); Assert.True(ok, "success");
                Assert.Equal(@"Trip\Day1\a.bin|Trip\b.txt", string.Join("|", Tree(to.Path)), "same folders");
                Assert.True(File.ReadAllBytes(to.File(@"Trip\Day1\a.bin")).SequenceEqual(data), "same bytes");
            }
        }

        static void CancelWhile(string hang, bool tellsPeer)
        {
            using (var from = new TempDir()) using (var to = new TempDir()) using (var peer = new Peer(to.Path, hang))
            {
                File.WriteAllBytes(from.File("big.bin"), new byte[30000000]); // more than the socket buffers hold
                var cancel = new LsCancel(); bool ok = true;
                Task<string> sending = Task.Run(() => new LocalSendNode("me", from.Path).SendFiles(peer.Address, new[] { from.File("big.bin") }, null, cancel, out ok));
                Assert.True(peer.Hanging.WaitOne(10000), "the peer got " + hang);
                Thread.Sleep(200);
                Assert.False(sending.IsCompleted, "still waiting");
                cancel.Cancel();
                Assert.True(sending.Wait(5000), "stops at once");
                Assert.Equal("Sending cancelled", sending.Result, "not shown as a failure"); Assert.False(ok, "not sent");
                lock (peer.Asked) Assert.Equal(tellsPeer, peer.Asked.Contains("cancel"), "peer told");
                Assert.Equal(0, Sessions(peer.Node).Count, "nothing left open on the peer");
                Assert.Equal(0, Tree(to.Path).Length, "nothing saved");
            }
        }

        [Test] public static void CancelStopsAnUploadAndTellsThePeer() { CancelWhile("upload", true); }
        [Test] public static void CancelStopsWaitingForTheAnswer() { CancelWhile("prepare-upload", false); }

        [Test]
        public static void ADeclinedSendIsAFailure()
        {
            using (var from = new TempDir()) using (var to = new TempDir()) using (var peer = new Peer(to.Path, null))
            {
                peer.Node.Confirm = (who, n, what) => false;
                File.WriteAllText(from.File("a.txt"), "a");
                bool ok; string said = new LocalSendNode("me", from.Path).SendFiles(peer.Address, new[] { from.File("a.txt") }, null, null, out ok);
                Assert.Equal("Peer declined the transfer.", said, "why"); Assert.False(ok, "the window stays open");
            }
        }

        [Test]
        public static void AFailedSendFreesThePeerForTheNextTry()
        {
            using (var from = new TempDir()) using (var to = new TempDir()) using (var peer = new Peer(to.Path, null))
            {
                File.WriteAllText(from.File("a.txt"), "a");
                var me = new LocalSendNode("me", from.Path); bool ok;
                using (new FileStream(from.File("a.txt"), FileMode.Open, FileAccess.Read, FileShare.None)) // open in another app
                    Assert.True(me.SendFiles(peer.Address, new[] { from.File("a.txt") }, null, null, out ok).StartsWith("Could not send to Peer"), "reported");
                Assert.False(ok, "not sent");
                Assert.Equal(0, Sessions(peer.Node).Count, "the peer is not left waiting");
                me.SendFiles(peer.Address, new[] { from.File("a.txt") }, null, null, out ok);
                Assert.True(ok, "the next try works");
            }
        }

        // ---------- Esc while recording ----------

        [Test]
        public static void EscNeverDeletesAVideoForGood()
        {
            using (var d = new TempDir())
            {
                string f = d.File("r.mp4");
                Assert.Equal("Recording cancelled", ScreenCapture.Discard(f, p => { throw new AssertFailed("nothing to recycle"); }), "no file");
                File.WriteAllBytes(f, new byte[0]);
                Assert.Equal("Recording cancelled", ScreenCapture.Discard(f, p => { throw new AssertFailed("nothing to recycle"); }), "empty file"); Assert.False(File.Exists(f), "no empty file left");
                File.WriteAllText(f, "video");
                Assert.Equal("Recording kept", ScreenCapture.Discard(f, p => false), "the bin can't take it"); Assert.True(File.Exists(f), "still there");
                Assert.Equal("Recording moved to the Recycle Bin", ScreenCapture.Discard(f, p => { File.Delete(p); return true; }), "in the bin");
                File.WriteAllText(f, "video");
                Assert.Equal("Recording deleted", ScreenCapture.Discard(f, p => { File.Delete(p); return false; }), "Windows deleted it");
            }
        }

        // ---------- a damaged settings file ----------

        [Test]
        public static void AHeldSettingsFileCanBePutBack()
        {
            using (var d = new TempDir())
            {
                string f = d.File("dock.txt"), copy = d.File("good.txt");
                File.WriteAllBytes(f, new byte[64]); File.WriteAllText(copy, "@size 50");
                Priv.Call(typeof(SettingsStore), "Hold", f);
                try
                {
                    Assert.Throws<IOException>(() => File.WriteAllText(f, "x"), "nothing writes over a damaged file");
                    var reader = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using (new Timer(_ => reader.Dispose(), null, 200, Timeout.Infinite)) SettingsStore.PutBack(f, copy); // waits for a short read to end
                    Assert.Equal("@size 50", File.ReadAllText(f), "the good copy is back");
                    Assert.Equal(64L, new FileInfo(f + ".damaged").Length, "the damaged file is kept");
                    Assert.True(File.Exists(copy), "so is the copy");
                    Assert.Throws<IOException>(() => File.WriteAllText(f, "x"), "still protected until the restart");
                    SettingsStore.Replace(f, () => File.WriteAllText(f, "restored"));
                    Assert.Equal("restored", File.ReadAllText(f), "restore from a backup");
                    Assert.Throws<InvalidOperationException>(() => SettingsStore.Replace(f, () => { throw new InvalidOperationException(); }), "a failed restore is reported");
                    Assert.Throws<IOException>(() => File.WriteAllText(f, "x"), "and leaves it protected");
                }
                finally
                {
                    var held = (List<FileStream>)typeof(SettingsStore).GetField("held", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                    foreach (FileStream h in held.Where(x => x.Name == f).ToList()) { held.Remove(h); h.Dispose(); }
                }
            }
        }
    }
}
