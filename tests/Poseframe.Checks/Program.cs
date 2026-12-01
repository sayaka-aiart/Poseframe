using Poseframe;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using UniformGrid = System.Windows.Controls.Primitives.UniformGrid;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class Program
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Near(double value, double expected) => Check(Math.Abs(value - expected) < .000001, value + " != " + expected);
    private static string PacketAt(Clip clip, int frame, bool v2 = false) => Encoding.UTF8.GetString(Packet.Encode(clip.Sample(frame), v2));
    private static double Get(Clip c, Track t, double f, string id) => c.Sample(t, f)[Channels.At(t, id)];
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            TimelineChecks(); WireChecks(); FileChecks(); CaptureChecks.Run(); UdpChecks(60); UdpChecks(30);
            VpoyoChecks().GetAwaiter().GetResult();
            VtsTrackingChecks();
            VtsApiChecks.Run().GetAwaiter().GetResult();
            ExternalApiChecks.Run().GetAwaiter().GetResult();
            EditorChecks(args.Length == 2 && args[0] == "--preview" ? args[1] : null);
            Console.WriteLine("PASS  all checks"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    private static void VtsTrackingChecks()
    {
        var clip = new Clip(60)
            .Put(Track.Face, 0, Channels.Values(Track.Face, ("jawOpen", 25.5), ("mouthSmile_R", 81), ("cheekPuff_R", 84)), Curve.Linear)
            .Put(Track.Face, 60, Channels.Values(Track.Face, ("jawOpen", 85)), Curve.Linear)
            .Put(Track.Head, 0, Channels.Values(Track.Head, ("rx", -12.25), ("ry", 8), ("tz", .2)), Curve.Linear)
            .Put(Track.Gaze, 0, Channels.Values(Track.Gaze, ("leftX", 1), ("rightX", -4), ("eyeLookOut_L", 44)), Curve.Linear);
        var transport = new Transport(clip);
        var settings = new OutputSettings(IPAddress.Loopback, 49983, 60, vtsTracking: true, vtsPort: FreeUdpPort());
        var json = new System.Web.Script.Serialization.JavaScriptSerializer();
        using (var first = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var second = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var requests = new UdpClient(AddressFamily.InterNetwork))
        using (var output = new UdpOutput(transport, settings))
        {
            first.Client.ReceiveTimeout = second.Client.ReceiveTimeout = 1500;
            int firstPort = ((IPEndPoint)first.Client.LocalEndPoint).Port;
            int secondPort = ((IPEndPoint)second.Client.LocalEndPoint).Port;
            var server = new IPEndPoint(IPAddress.Loopback, settings.VtsPort);
            void Send(string request)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(request);
                requests.Send(bytes, bytes.Length, server);
            }
            void Request(string duration, params int[] ports) => Send(
                $"{{\"messageType\":\"iOSTrackingDataRequest\",\"sentBy\":\"Receiver A\",\"time\":{duration},\"ports\":[{string.Join(",", ports)}]}}");
            Dictionary<string, object> Read(UdpClient client)
            {
                IPEndPoint peer = null;
                var bytes = client.Receive(ref peer);
                Check(peer.Equals(server), "VTS stream origin");
                return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(bytes));
            }
            IEnumerable<Dictionary<string, object>> Shapes(Dictionary<string, object> packet) =>
                ((System.Collections.IEnumerable)packet["BlendShapes"]).Cast<Dictionary<string, object>>();
            double Weight(Dictionary<string, object> packet, string key) =>
                Convert.ToDouble(Shapes(packet).Single(shape => (string)shape["k"] == key)["v"]);
            double Axis(Dictionary<string, object> packet, string vector, string axis) =>
                Convert.ToDouble(((Dictionary<string, object>)packet[vector])[axis]);

            Thread.Sleep(120);
            Check(output.Error == null && output.Count == 0 && !settings.UsesVpoyoAutoConnect, "VTS waits for a valid request");
            Send("{malformed");
            Request("0.2", firstPort);
            Request("5", firstPort, 0);
            Thread.Sleep(100);
            Check(output.Count == 0 && first.Available == 0, "VTS ignores malformed or out-of-range requests");
            Request("1.0", firstPort, secondPort, firstPort);
            long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var received = Read(first);
            Check((bool)received["FaceFound"] && (int)received["Hotkey"] == -1, "VTS face and hotkey flags");
            Check(Math.Abs(Convert.ToInt64(received["Timestamp"]) - before) < 2000, "VTS Unix timestamp");
            var shapes = Shapes(received).ToArray();
            Check(shapes.Length == 52 && shapes.Select(shape => shape["k"]).Distinct().Count() == 52
                && shapes.All(shape => char.IsUpper(((string)shape["k"])[0]) && !((string)shape["k"]).Contains("_")),
                "VTS blendshape names and count");
            Near(Weight(received, "JawOpen"), .255); Near(Weight(received, "MouthSmileRight"), .81);
            Near(Weight(received, "CheekPuff"), .42);
            Near(Weight(received, "EyeLookOutLeft"), .44);
            Near(Axis(received, "Rotation", "x"), -12.25); Near(Axis(received, "Position", "z"), .2);
            Near(Axis(received, "EyeLeft", "x"), 1); Near(Axis(received, "EyeRight", "x"), -4);
            Near(Weight(Read(second), "JawOpen"), .255);
            Thread.Sleep(200);
            Request("2.0", firstPort);
            transport.Play();
            bool animated = false;
            var playback = Stopwatch.StartNew();
            while (playback.ElapsedMilliseconds < 1150)
                animated |= Weight(Read(first), "JawOpen") > .5;
            Check(animated && output.Subscribers == 1, "VTS plays the timeline, renews one port and expires the other");
            while (second.Available > 0) Read(second);
            Thread.Sleep(80);
            Check(second.Available == 0, "expired VTS destination stops receiving");
            using (var conflict = new UdpOutput(transport, settings))
            {
                Check(SpinWait.SpinUntil(() => conflict.Error != null, 2000), "occupied VTS port reported");
                Check(conflict.Count == 0 && output.Error == null, "original VTS sender keeps running");
            }
        }
        Console.WriteLine("PASS  VTS iPhone payload, request to response port, expiry, renewal, playback and port conflict");
    }
    private static int FreeUdpPort()
    {
        using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            return ((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }
    private sealed class VpoyoApi : HttpMessageHandler
    {
        public string SelectedIp;
        public int Frames, Posts;
        public bool Running = true, ReceiveFrames;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Running) throw new HttpRequestException();
            if (request.Method == HttpMethod.Post)
            {
                Check(request.RequestUri.AbsolutePath == "/api/connect"
                    && request.Headers.GetValues("Origin").Single() == "http://127.0.0.1:3939"
                    && await request.Content.ReadAsStringAsync() == "{\"ip\":\"127.0.0.1\"}", "Vpoyo connect request");
                Posts++;
                SelectedIp = "127.0.0.1";
                Frames = 0;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            Check(request.RequestUri.AbsolutePath == "/api/status", "Vpoyo status request");
            if (ReceiveFrames && SelectedIp == "127.0.0.1") Frames++;
            string lastSender = Frames == 0 ? "" : SelectedIp;
            string body = $"{{\"app\":\"norinori-vrm\",\"udpPort\":49983,\"udpReady\":true,\"selectedIP\":\"{SelectedIp}\",\"lastSender\":\"{lastSender}\",\"frames\":{Frames}}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
    private static async Task VpoyoChecks()
    {
        var server = new VpoyoApi { SelectedIp = "", ReceiveFrames = true };
        using (var client = new HttpClient(server))
        {
            Check(await VpoyoConnection.ConnectAsync(49983, CancellationToken.None, client) == "Vpoyo 受信確認" && server.Posts == 1, "Vpoyo fresh connect");
            Check(await VpoyoConnection.ConnectAsync(49983, CancellationToken.None, client) == "Vpoyo 受信確認" && server.Posts == 1, "Vpoyo reuses existing connection");
            server.ReceiveFrames = false;
            using (var cancel = new CancellationTokenSource(250))
            {
                bool cancelled = false;
                try { await VpoyoConnection.ConnectAsync(49983, cancel.Token, client); }
                catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled && server.Posts == 1, "stale frames must not confirm receipt");
            }
            server.SelectedIp = "192.168.1.9";
            Check((await VpoyoConnection.ConnectAsync(49983, CancellationToken.None, client)).Contains("別の送信元")
                && server.Posts == 1, "preserve existing phone connection");
            Check((await VpoyoConnection.ConnectAsync(49984, CancellationToken.None, client)).Contains("49983")
                && server.Posts == 1, "Vpoyo port mismatch");
            server.Running = false;
            Check((await VpoyoConnection.ConnectAsync(49983, CancellationToken.None, client)).Contains("見つかりません"), "Vpoyo absent");
        }
        Check(OutputSettings.Default.UsesVpoyoAutoConnect
            && !new OutputSettings(IPAddress.Parse("192.168.1.9"), 49983, 60).UsesVpoyoAutoConnect
            && !new OutputSettings(IPAddress.Loopback, 49983, 60, autoConnectVpoyo: false).UsesVpoyoAutoConnect,
            "Vpoyo auto-connect scope and opt-out");
        Console.WriteLine("PASS  Vpoyo connection, reuse, fresh frames, phone preservation, absent receiver and opt-out");
    }
    private static void TimelineChecks()
    {
        var c = new Clip(120); var jaw = Channels.Values(Track.Face, ("jawOpen", 100));
        c = c.Put(Track.Face, 60, jaw, Curve.Linear);
        Near(Get(c, Track.Face, 0, "jawOpen"), 0); Near(Get(c, Track.Face, 15, "jawOpen"), 15.625);
        Near(Get(c, Track.Face, 120, "jawOpen"), 100); Near(Get(c, Track.Head, 60, "rx"), 0);
        c = c.Put(Track.Face, 120, Channels.Neutral(Track.Face), Curve.Smooth);
        Near(Get(c, Track.Face, 75, "jawOpen"), 75);
        c = c.Put(Track.Face, 60, jaw, Curve.Hold); Near(Get(c, Track.Face, 119.9, "jawOpen"), 100); Near(Get(c, Track.Face, 120, "jawOpen"), 0);
        Check(c.Move(Track.Face, 60, 120) == c, "occupied key was overwritten");
        c = c.Move(Track.Face, 60, 50); Check(c.KeyAt(Track.Face, 60) == null && c.KeyAt(Track.Face, 50) != null, "key move");
        c = c.Remove(Track.Face, 50); Near(Get(c, Track.Face, 50, "jawOpen"), 0);
        bool refused = false; try { c.Resize(100); } catch (ArgumentException) { refused = true; }
        Check(refused, "resize dropped last key");
        Console.WriteLine("PASS  interpolation, neutral lead-in, hold, independent tracks, move, delete, resize");
    }
    private static void WireChecks()
    {
        const string singles = "browInnerUp cheekPuff jawForward jawLeft jawOpen jawRight mouthClose mouthFunnel mouthLeft mouthPucker mouthRight mouthRollLower mouthRollUpper mouthShrugLower mouthShrugUpper tongueOut";
        const string pairs = "browDown browOuterUp cheekSquint eyeBlink eyeLookDown eyeLookIn eyeLookOut eyeLookUp eyeSquint eyeWide mouthDimple mouthFrown mouthLowerDown mouthPress mouthSmile mouthStretch mouthUpperUp noseSneer";
        var expected = new HashSet<string>(singles.Split(' '));
        foreach (string stem in pairs.Split(' ')) { expected.Add(stem + "_L"); expected.Add(stem + "_R"); }
        var c = new Clip().Put(Track.Face, 0, Channels.Values(Track.Face, ("mouthSmile_R", 81), ("cheekPuff", 30), ("cheekPuff_L", 80)), Curve.Linear)
            .Put(Track.Face, 1, Channels.Values(Track.Face, ("cheekPuff", 63)), Curve.Hold)
            .Put(Track.Head, 0, Channels.Values(Track.Head, ("rx", -12.25), ("ry", 8), ("rz", 3), ("tx", .031), ("ty", -.05), ("tz", .2)), Curve.Linear)
            .Put(Track.Gaze, 0, Channels.Values(Track.Gaze, ("leftX", 1), ("leftY", 2), ("leftZ", 3), ("rightX", -4), ("rightY", -5), ("rightZ", -6), ("eyeLookOut_L", 44)), Curve.Linear);
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            foreach (bool v2 in new[] { false, true })
            {
                string packet = PacketAt(c, 0, v2), delim = v2 ? "&" : "-";
                var tokens = packet.Split('|'); Check(tokens.Length == 56 && tokens.Last() == "", "one complete frame");
                var shapes = tokens.Take(52).Select(t => t.Split(delim[0])).ToArray();
                Check(shapes.All(a => a.Length == 2 && int.TryParse(a[1], out int v) && v >= 0 && v <= 100), "shape encoding");
                Check(expected.SetEquals(shapes.Select(a => a[0])), "52 canonical shape names");
                Check(packet.Contains("mouthSmile_R" + delim + "81|") && packet.Contains("eyeLookOut_L" + delim + "44|"), "authored values");
                Check(packet.Contains("cheekPuff" + delim + "55|") && PacketAt(c, 1, v2).Contains("cheekPuff" + delim + "63|"),
                    "asymmetric cheeks fold into the standard value, legacy cheek value is preserved");
                Check(tokens[52] == "=head#-12.25,8,3,0.031,-0.05,0.2" && tokens[53] == "rightEye#-4,-5,-6" && tokens[54] == "leftEye#1,2,3", "vector order/precision");
            }
        }
        finally { Thread.CurrentThread.CurrentCulture = culture; }
        Console.WriteLine("PASS  52 wire names, v1/v2, signed head + left/right eye vectors");
    }
    private static void FileChecks()
    {
        string path = Path.Combine(Path.GetTempPath(), "poseframe-check-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var demo = Clip.Greeting(); ProjectFile.Save(path, demo); var loaded = ProjectFile.Load(path);
            Check(demo.Length == loaded.Length, "duration");
            for (int f = 0; f <= demo.Length; f++) Check(PacketAt(demo, f) == PacketAt(loaded, f), "save/open frame " + f);
            ProjectFile.Save(path, new Clip().Put(Track.Face, 0,
                Channels.Values(Track.Face, ("cheekPuff_L", 82), ("cheekPuff_R", 24)), Curve.Smooth));
            var cheeks = ProjectFile.Load(path);
            Near(Get(cheeks, Track.Face, 0, "cheekPuff_L"), 82);
            Near(Get(cheeks, Track.Face, 0, "cheekPuff_R"), 24);
            Near(Get(cheeks, Track.Face, 0, "cheekPuff"), 0);
            ProjectFile.Save(path, new Clip(30)); Check(ProjectFile.Load(path).Length == 30, "atomic overwrite");
            File.WriteAllText(path, "{\"version\":99,\"lengthFrames\":60,\"keys\":[]}");
            bool refused = false; try { ProjectFile.Load(path); } catch (InvalidDataException) { refused = true; }
            Check(refused, "unsupported project");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
        Console.WriteLine("PASS  saved + reopened all 361 example frames, replacement, file validation");
    }
    private static string Receive(UdpClient listener)
    { IPEndPoint sender = null; return Encoding.UTF8.GetString(listener.Receive(ref sender)); }
    private static void UdpChecks(int fps)
    {
        using (var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            listener.Client.ReceiveTimeout = 2500;
            int port = ((IPEndPoint)listener.Client.LocalEndPoint).Port;
            var c = new Clip(12).Put(Track.Face, 0, Channels.Neutral(Track.Face), Curve.Linear)
                .Put(Track.Face, 12, Channels.Values(Track.Face, ("jawOpen", 100)), Curve.Hold);
            var t = new Transport(c);
            using (var output = new UdpOutput(t, new OutputSettings(IPAddress.Loopback, port, fps)))
            {
                Check(Receive(listener) == PacketAt(c, 0), "paused sends playhead"); t.Play();
                bool mid = false, end = false; var sw = Stopwatch.StartNew(); int total = 0;
                while (sw.ElapsedMilliseconds < 640)
                {
                    string packet = Receive(listener); total++;
                    int v = int.Parse(packet.Split('|')[0].Split('-')[1]); mid |= v > 0 && v < 100; end |= v == 100;
                }
                Check(mid && end && !t.Read().playing, "live interpolation and exact final pose");
                double measured = total / sw.Elapsed.TotalSeconds;
                Check(measured >= fps * .8 && measured <= fps * 1.2, "frame pacing: " + measured);
                t.SetLoop(true); t.Play(); Thread.Sleep(280); var snap = t.Read();
                Check(snap.playing && snap.frame >= 0 && snap.frame < 12, "loop wrap"); t.Pause();
                double held = t.Read().frame; Thread.Sleep(50); Near(t.Read().frame, held);
                Console.WriteLine("PASS  UDP loopback " + fps + " fps (" + measured.ToString("0.0", CultureInfo.InvariantCulture) + " received/s), endpoint hold, loop & pause");
            }
            while (listener.Available > 0) Receive(listener);
            Thread.Sleep(100); Check(listener.Available == 0, "packets after stop");
        }
    }
    private static T Named<T>(MainWindow w, string name) where T : FrameworkElement => (T)w.FindName(name);
    private static void Click(Button b) { Check(b.IsEnabled, "disabled " + b.Content); b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    private static void Pump(int ms)
    {
        var f = new DispatcherFrame(); var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (s, e) => { timer.Stop(); f.Continue = false; }; timer.Start(); Dispatcher.PushFrame(f);
    }
    private static T Descendant<T>(DependencyObject p) where T : DependencyObject
    {
        if (p is T result) return result;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(p); i++) { var child = Descendant<T>(VisualTreeHelper.GetChild(p, i)); if (child != null) return child; }
        return null;
    }
    private static void EditorChecks(string screenshot)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Poseframe;component/Theme.xaml") });
        var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -18000, Top = -18000, ShowInTaskbar = false, ShowActivated = false };
        w.Show(); Pump(130);
        var presets = Named<WrapPanel>(w, "Presets"); var tabs = Named<UniformGrid>(w, "TrackTabs");
        var project = Named<TextBlock>(w, "ProjectName"); var time = Named<TextBlock>(w, "Timecode");
        Click(Named<Button>(w, "NextKey")); Check(time.Text == "00:00:56", "example seek");
        if (screenshot != null)
        {
            w.UpdateLayout(); var content = (FrameworkElement)w.Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(screenshot)) png.Save(file);
        }
        Click((Button)tabs.Children[1]); Click((Button)presets.Children[1]);
        Check(project.Text.Contains("•") && Named<TextBlock>(w, "HeadReadout").Text.Contains("18.0"), "head preset via editor");
        Click(Named<Button>(w, "UndoButton")); Check(!project.Text.Contains("•"), "undo returns to original");
        Click(Named<Button>(w, "RedoButton")); Check(project.Text.Contains("•"), "redo");
        var slider = Descendant<Slider>(Named<StackPanel>(w, "Parameters")); slider.Value = -12.5;
        Check(Named<TextBlock>(w, "HeadReadout").Text.Contains("-12.5"), "slider exact edit");
        Click(Named<Button>(w, "DeleteKeyButton")); Check(Named<Button>(w, "AddKeyButton").IsEnabled, "key removed");
        Click(Named<Button>(w, "AddKeyButton")); Check(Named<Button>(w, "DeleteKeyButton").IsEnabled, "key inserted");
        Click((Button)tabs.Children[2]); Check(presets.Children.Count == 5, "eye editor");
        Click(Named<Button>(w, "PlayButton")); Pump(320); Click(Named<Button>(w, "PlayButton")); Check(time.Text != "00:00:56", "editor playback");
        while (Named<Button>(w, "UndoButton").IsEnabled) Click(Named<Button>(w, "UndoButton"));
        w.Width = 950; w.Height = 640; w.UpdateLayout();
        Check(Named<FrameworkElement>(w, "Timeline").ActualHeight > 80 && Named<FrameworkElement>(w, "Preview").ActualHeight > 140, "small window layout");
        w.Close(); app.Shutdown(); Console.WriteLine("PASS  native editor seek, preset, slider, history, key operations, playback and compact layout");
    }
}
