using System;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Poseframe
{
    public sealed class Transport
    {
        internal PoseOverrides Overrides { get; } = new PoseOverrides();
        private readonly object gate = new object();
        private Clip clip;
        private double anchor;
        private long start;
        private bool playing, loop;
        public Transport(Clip clip) { this.clip = clip; }
        private double Position(long now)
        {
            if (!playing) return anchor;
            double frame = anchor + (now - start) * (double)Clip.Timebase / Stopwatch.Frequency;
            if (frame < clip.Length) return frame;
            if (loop) return frame % clip.Length;
            playing = false;
            return anchor = clip.Length;
        }
        public (Clip clip, double frame, bool playing) Read()
        {
            lock (gate) { double frame = Position(Stopwatch.GetTimestamp()); return (clip, frame, playing); }
        }
        internal (Clip clip, double frame, bool playing, bool loop) Status()
        {
            lock (gate)
            {
                double frame = Position(Stopwatch.GetTimestamp());
                return (clip, frame, playing, loop);
            }
        }
        internal double[][] OutputPose()
        {
            var snapshot = Read();
            var pose = snapshot.clip.Sample(snapshot.frame);
            Overrides.Apply(pose);
            return pose;
        }
        public void SetClip(Clip next)
        {
            lock (gate)
            {
                long now = Stopwatch.GetTimestamp();
                anchor = Math.Min(next.Length, Position(now));
                start = now; clip = next;
            }
        }
        public void Seek(int frame)
        {
            lock (gate) { playing = false; anchor = Math.Max(0, Math.Min(clip.Length, frame)); }
        }
        public void Play()
        {
            lock (gate)
            {
                if (playing) return;
                if (anchor >= clip.Length) anchor = 0;
                start = Stopwatch.GetTimestamp(); playing = true;
            }
        }
        public void Pause()
        {
            lock (gate) { anchor = Math.Round(Position(Stopwatch.GetTimestamp())); playing = false; }
        }
        public void SetLoop(bool enable)
        {
            lock (gate)
            {
                long now = Stopwatch.GetTimestamp();
                anchor = Position(now); start = now; loop = enable;
            }
        }
    }

    public static class Packet
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        public static byte[] Encode(double[][] pose, bool version2)
        {
            var text = new StringBuilder(1152);
            void Shape(string id, double value)
            {
                text.Append(id).Append(version2 ? '&' : '-')
                    .Append(((int)Math.Round(value, MidpointRounding.AwayFromZero)).ToString(Invariant)).Append('|');
            }
            void Vector(string name, double[] data, int offset, int count)
            {
                text.Append(name).Append('#');
                for (int i = offset; i < offset + count; i++)
                {
                    if (i > offset) text.Append(',');
                    text.Append(data[i].ToString("0.######", Invariant));
                }
                text.Append('|');
            }
            var face = Channels.All[(int)Track.Face];
            foreach (int i in Channels.StandardFaceIndices)
                Shape(face[i].Id, Channels.StandardFaceValue(pose[(int)Track.Face], i));
            var gaze = Channels.All[(int)Track.Gaze];
            for (int i = 6; i < gaze.Length; i++)
                Shape(gaze[i].Id, pose[(int)Track.Gaze][i]);
            Vector("=head", pose[1], 0, 6);
            Vector("rightEye", pose[2], 3, 3);
            Vector("leftEye", pose[2], 0, 3);
            return Encoding.UTF8.GetBytes(text.ToString());
        }
    }

    public sealed class OutputSettings
    {
        public const int DefaultVtsPort = 21412;
        public const int DefaultVtsApiPort = 8001;
        public IPAddress Address { get; }
        public int Port { get; }
        public int Fps { get; }
        public bool Version2 { get; }
        public bool AutoConnectVpoyo { get; }
        public bool VtsTracking { get; }
        public int VtsPort { get; }
        public bool VtsDirect { get; }
        public int VtsApiPort { get; }
        public bool VtsApiRaw { get; }
        public bool UsesVpoyoAutoConnect => !VtsTracking && !VtsDirect && AutoConnectVpoyo && IPAddress.Loopback.Equals(Address);
        public OutputSettings(IPAddress address, int port, int fps, bool version2 = false, bool autoConnectVpoyo = true,
            bool vtsTracking = false, int vtsPort = DefaultVtsPort, bool vtsDirect = false, int vtsApiPort = DefaultVtsApiPort, bool vtsApiRaw = false)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork || port < 1 || port > 65535
                || vtsPort < 1 || vtsPort > 65535 || vtsApiPort < 1 || vtsApiPort > 65535 || (fps != 30 && fps != 60)
                || (vtsTracking && vtsDirect))
                throw new ArgumentException("IPv4 アドレス、ポート、送信頻度を確認してください。");
            Address = address; Port = port; Fps = fps; Version2 = version2;
            AutoConnectVpoyo = autoConnectVpoyo;
            VtsTracking = vtsTracking; VtsPort = vtsPort;
            VtsDirect = vtsDirect; VtsApiPort = vtsApiPort; VtsApiRaw = vtsApiRaw;
        }
        public static OutputSettings Default => new OutputSettings(IPAddress.Loopback, 49983, 60);
    }

    public sealed class UdpOutput : IDisposable
    {
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly Thread thread;
        private readonly OutputSettings settings;
        private readonly Transport transport;
        private long count;
        private int disposed;
        private volatile string error;
        private volatile int subscribers;
        public long Count => Interlocked.Read(ref count);
        public string Error => error;
        public int Subscribers => subscribers;
        public UdpOutput(Transport transport, OutputSettings settings)
        {
            this.transport = transport; this.settings = settings;
            thread = new Thread(Run) { IsBackground = true, Name = "Poseframe UDP" };
            thread.Start();
        }
        private void Run()
        {
            bool timerActive = false;
            try
            {
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                {
                    udp.Client.SendTimeout = 300;
                    var target = new IPEndPoint(settings.Address, settings.Port);
                    VtsSubscriptions vts = null;
                    if (settings.VtsTracking)
                    {
                        udp.Client.ExclusiveAddressUse = true;
                        udp.Client.Bind(new IPEndPoint(IPAddress.Loopback, settings.VtsPort));
                        vts = new VtsSubscriptions();
                    }
                    timerActive = timeBeginPeriod(1) == 0;
                    var clock = Stopwatch.StartNew();
                    double next = 0, interval = 1000.0 / settings.Fps;
                    while (!stop.WaitOne(0))
                    {
                        double now = clock.Elapsed.TotalMilliseconds;
                        if (now < next)
                        {
                            if (stop.WaitOne((int)Math.Ceiling(next - now))) break;
                            continue;
                        }
                        if (vts != null)
                        {
                            vts.Read(udp, settings.VtsPort, now);
                            subscribers = vts.Count;
                        }
                        if (vts == null || subscribers > 0)
                        {
                            var pose = transport.OutputPose();
                            if (vts == null)
                            {
                                byte[] packet = Packet.Encode(pose, settings.Version2);
                                udp.Send(packet, packet.Length, target);
                                Interlocked.Increment(ref count);
                            }
                            else
                            {
                                byte[] packet = VtsTrackingPacket.Encode(pose, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                                foreach (var destination in vts.Destinations)
                                {
                                    if (stop.WaitOne(0)) break;
                                    udp.Send(packet, packet.Length, destination);
                                    Interlocked.Increment(ref count);
                                }
                            }
                        }
                        next += interval;
                        if (next <= now) next = now + interval;
                    }
                }
            }
            catch (SocketException ex) when (settings.VtsTracking && ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                error = $"VTSの待受ポート {settings.VtsPort} は使用中です。";
            }
            catch (Exception ex) { error = ex.Message; }
            finally { if (timerActive) timeEndPeriod(1); }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            stop.Set();
            thread.Join();
            stop.Dispose();
        }
    }
}
