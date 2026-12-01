using Poseframe;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

internal static class CaptureChecks
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static double Value(Clip clip, Track track, int frame, string id) => clip.Sample(track, frame)[Channels.At(track, id)];

    internal static void Run()
    {
        const string end = "___iFacialMocap";
        Check(!FaceCapture.TryDecode("not tracking data", out _), "unrecognized data was accepted");
        Check(!FaceCapture.TryDecode("jawOpen&NaN|", out _), "non-finite face value was accepted");
        Check(!FaceCapture.TryDecode("=head#2,3,4", out _), "truncated head packet was accepted");
        using (var phone = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            phone.Client.ReceiveTimeout = 2000;
            string ReceiveCommand()
            {
                IPEndPoint remote = null;
                return Encoding.ASCII.GetString(phone.Receive(ref remote));
            }
            var phoneAddress = (IPEndPoint)phone.Client.LocalEndPoint;
            using (var capture = new FaceCapture(phoneAddress, listenPort: 0))
            {
                Check(ReceiveCommand().StartsWith("iFacialMocap_UDPTCP_"), "start command missing");
                using (var sender = new TcpClient())
                {
                    sender.Connect(IPAddress.Loopback, capture.ReceivePort);
                    var stream = sender.GetStream();
                    void Send(string text)
                    {
                        byte[] bytes = Encoding.ASCII.GetBytes(text);
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    Send("jawOpen-15|eyeLookUp_L-33|cheekPuff-21|=head#-8,4,12,0.1,-0.2,0.3|leftEye#1,2,3|rightEye#-4,-5,-6|___iFacial");
                    Send("Mocap");
                    Check(SpinWait.SpinUntil(() => capture.Status().count == 1, 2000), "fragmented frame was not recorded");
                    Thread.Sleep(60);
                    Send("unknown&1|" + end + "jawOpen&70.5|=head#-25#8#0#0.25#0#-0.5|rightEye#-8,4,3|" + end);
                    Check(SpinWait.SpinUntil(() => capture.Status().count == 2, 2000), "batched frame was not recorded");
                }
                Check(SpinWait.SpinUntil(() => capture.Status().complete, 2000), "closed connection was not reported");

                var clip = capture.Finish();
                Check(ReceiveCommand().StartsWith("iFacialMocap_UDPTCPSTOP_"), "stop command missing");
                Check(clip != null && clip.Length > 0 && clip.LastKey == clip.Length, "capture clips must use receive time");
                foreach (var track in Channels.Tracks)
                    Check(clip.Keys(track).Length == 2 && clip.KeyAt(track, 0) != null, "missing editable recording keys");
                Check(Value(clip, Track.Face, 0, "jawOpen") == 15
                    && Value(clip, Track.Face, 0, "cheekPuff") == 21, "legacy face values changed");
                Check(Value(clip, Track.Head, 0, "rx") == -8 && Value(clip, Track.Head, 0, "ty") == -.2, "head coordinates changed");
                Check(Value(clip, Track.Gaze, 0, "eyeLookUp_L") == 33
                    && Value(clip, Track.Gaze, 0, "leftY") == 2
                    && Value(clip, Track.Gaze, 0, "rightY") == -5, "gaze values changed");
                Check(Value(clip, Track.Face, clip.Length, "jawOpen") == 70.5
                    && Value(clip, Track.Head, clip.Length, "tz") == -.5, "v2 values changed");
                var edited = clip.Put(Track.Head, 0, Channels.Values(Track.Head, ("ry", 33)), Curve.Smooth);
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".poseframe.json");
                try
                {
                    ProjectFile.Save(path, edited);
                    var reopened = ProjectFile.Load(path);
                    Check(reopened.Length == clip.Length && Value(reopened, Track.Head, 0, "ry") == 33
                        && Value(reopened, Track.Face, reopened.Length, "jawOpen") == 70.5, "saved take could not be reopened");
                }
                finally { if (File.Exists(path)) File.Delete(path); }
            }
            using (var noFrames = new FaceCapture(phoneAddress, listenPort: 0))
                Check(noFrames.Finish() == null, "an empty take must not replace the timeline");
        }
        Console.WriteLine("PASS  iFacialMocap recording handshake, TCP framing, v1/v2, timeline editing and save/reopen");
    }
}
