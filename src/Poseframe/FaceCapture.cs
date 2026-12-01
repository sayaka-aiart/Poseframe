using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace Poseframe
{
    internal sealed class FaceCapture : IDisposable
    {
        internal const int PhonePort = 49983;
        internal const int DefaultReceivePort = 49986;
        // A dense recording must fit the existing 32 MB project-file limit.
        internal const int MaxSeconds = 120;
        private const string FrameEnd = "___iFacialMocap";
        private const string Request = "iFacialMocap_UDPTCP_sahuasouryya9218sauhuiayeta91555dy3719|sendDataVersion=v2";
        private const string StopRequest = "iFacialMocap_UDPTCPSTOP_sahuasouryya9218sauhuiayeta91555dy3719";
        private const int MaxPacketLength = 8192;
        private readonly TcpListener listener;
        private readonly IPEndPoint phone;
        private readonly object gate = new object();
        private readonly List<(int frame, double[][] pose)> samples = new List<(int, double[][])>();
        private TcpClient client;
        private long firstTick;
        private bool disposed, complete, limitReached;
        private string error;

        internal FaceCapture(IPEndPoint phone, int listenPort = DefaultReceivePort)
        {
            this.phone = phone;
            listener = new TcpListener(IPAddress.Any, listenPort) { ExclusiveAddressUse = true };
            try
            {
                listener.Start();
                ReceivePort = ((IPEndPoint)listener.LocalEndpoint).Port;
                SendCommand(Request);
            }
            catch { listener.Stop(); throw; }
            _ = Task.Run(Receive);
        }

        internal int ReceivePort { get; }

        internal (int count, int frame, bool complete, bool limitReached, string error) Status()
        {
            lock (gate)
                return (samples.Count, samples.Count == 0 ? 0 : samples[samples.Count - 1].frame, complete, limitReached, error);
        }

        private void SendCommand(string command)
        {
            using (var udp = new UdpClient(AddressFamily.InterNetwork))
            {
                var data = Encoding.ASCII.GetBytes(command);
                udp.Send(data, data.Length, phone);
            }
        }

        private void Receive()
        {
            try
            {
                while (true)
                {
                    using (var incoming = listener.AcceptTcpClient())
                    {
                        if (!phone.Address.Equals(((IPEndPoint)incoming.Client.RemoteEndPoint).Address)) continue;
                        lock (gate)
                        {
                            if (disposed) return;
                            client = incoming;
                        }
                        ReadStream(incoming.GetStream());
                        return;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is SocketException || ex is InvalidOperationException)
            {
                lock (gate) { if (!disposed) error = ex.GetBaseException().Message; }
            }
            finally { lock (gate) complete = true; }
        }

        private void ReadStream(NetworkStream stream)
        {
            var buffer = new byte[4096];
            string pending = "";
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                pending += Encoding.ASCII.GetString(buffer, 0, count);
                int start = 0;
                int end;
                while ((end = pending.IndexOf(FrameEnd, start, StringComparison.Ordinal)) >= 0)
                {
                    if (end - start <= MaxPacketLength
                        && TryDecode(pending.Substring(start, end - start), out var pose)
                        && !AddSample(pose, Stopwatch.GetTimestamp())) return;
                    start = end + FrameEnd.Length;
                }
                pending = pending.Substring(start);
                if (pending.Length > MaxPacketLength + FrameEnd.Length - 1)
                    throw new InvalidDataException("iFacialMocapのフレーム形式を読み取れません。");
            }
        }

        private bool AddSample(double[][] pose, long tick)
        {
            lock (gate)
            {
                if (disposed) return false;
                if (samples.Count == 0) firstTick = tick;
                int frame = (int)Math.Min(MaxSeconds * Clip.Timebase,
                    Math.Round((tick - firstTick) * (double)Clip.Timebase / Stopwatch.Frequency));
                int last = samples.Count - 1;
                if (last >= 0 && samples[last].frame == frame) samples[last] = (frame, pose);
                else samples.Add((frame, pose));
                limitReached = frame == MaxSeconds * Clip.Timebase;
                return !limitReached;
            }
        }

        internal Clip Finish()
        {
            Dispose();
            if (samples.Count == 0) return null;
            int length = Math.Max(1, samples[samples.Count - 1].frame);
            var lanes = Channels.Tracks.Select(track => samples.Select((sample, index) =>
                new Keyframe(sample.frame, index + 1 < samples.Count && samples[index + 1].frame - sample.frame > Clip.Timebase / 4
                    ? Curve.Hold : Curve.Linear, sample.pose[(int)track])).ToArray()).ToArray();
            return new Clip(length, lanes);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                listener.Stop();
                client?.Close();
            }
            try { SendCommand(StopRequest); }
            catch (SocketException) { }
        }

        internal static bool TryDecode(string packet, out double[][] pose)
        {
            pose = null;
            var values = Channels.Tracks.Select(Channels.Neutral).ToArray();
            bool recognized = false;
            foreach (string field in packet.Split('|'))
            {
                int separator = field.IndexOf('#');
                if (separator >= 0)
                {
                    string name = field.Substring(0, separator);
                    var vector = field.Substring(separator + 1);
                    switch (name)
                    {
                        case "=head":
                            if (!ReadVector(vector, values, Track.Head, 0, 6)) return false;
                            break;
                        case "leftEye":
                            if (!ReadVector(vector, values, Track.Gaze, 0, 3)) return false;
                            break;
                        case "rightEye":
                            if (!ReadVector(vector, values, Track.Gaze, 3, 3)) return false;
                            break;
                        default: continue;
                    }
                }
                else
                {
                    separator = field.IndexOf('&');
                    if (separator < 0) separator = field.IndexOf('-');
                    if (separator <= 0) continue;
                    string id = field.Substring(0, separator);
                    Track track = id.StartsWith("eyeLook", StringComparison.Ordinal) ? Track.Gaze : Track.Face;
                    if (!Channels.TryAt(track, id, out int index)) continue;
                    if (!ReadValue(field.Substring(separator + 1), values, track, index)) return false;
                }
                recognized = true;
            }
            if (recognized) pose = values;
            return recognized;
        }

        private static bool ReadVector(string vector, double[][] pose, Track track, int offset, int size)
        {
            var parts = vector.Split(',', '#');
            if (parts.Length != size) return false;
            for (int i = 0; i < size; i++)
                if (!ReadValue(parts[i], pose, track, offset + i)) return false;
            return true;
        }

        private static bool ReadValue(string text, double[][] pose, Track track, int channel)
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value) || double.IsInfinity(value)) return false;
            var bounds = Channels.All[(int)track][channel];
            pose[(int)track][channel] = Math.Max(bounds.Min, Math.Min(bounds.Max, value));
            return true;
        }
    }
}
