using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace Poseframe
{
    internal static class VtsTrackingPacket
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly string[] Face = Channels.StandardFaceIndices
            .Select(i => ShapeName(Channels.All[(int)Track.Face][i].Id)).ToArray();
        private static readonly string[] Gaze = Channels.All[(int)Track.Gaze].Skip(6).Select(channel => ShapeName(channel.Id)).ToArray();

        internal static string ShapeName(string id)
        {
            if (id.EndsWith("_L", StringComparison.Ordinal)) id = id.Substring(0, id.Length - 2) + "Left";
            if (id.EndsWith("_R", StringComparison.Ordinal)) id = id.Substring(0, id.Length - 2) + "Right";
            return char.ToUpperInvariant(id[0]) + id.Substring(1);
        }

        internal static byte[] Encode(double[][] pose, long timestamp)
        {
            var json = new StringBuilder(2400);
            json.Append("{\"Timestamp\":").Append(timestamp.ToString(Invariant)).Append(",\"Hotkey\":-1,\"FaceFound\":true");
            Vector("Rotation", pose[(int)Track.Head], 0);
            Vector("Position", pose[(int)Track.Head], 3);
            Vector("EyeLeft", pose[(int)Track.Gaze], 0);
            Vector("EyeRight", pose[(int)Track.Gaze], 3);
            json.Append(",\"BlendShapes\":[");
            for (int i = 0; i < Face.Length; i++)
            {
                if (i > 0) json.Append(',');
                Shape(Face[i], Channels.StandardFaceValue(pose[(int)Track.Face], Channels.StandardFaceIndices[i]));
            }
            for (int i = 0; i < Gaze.Length; i++)
            {
                json.Append(',');
                Shape(Gaze[i], pose[(int)Track.Gaze][i + 6]);
            }
            json.Append("]}");
            return Encoding.UTF8.GetBytes(json.ToString());

            void Number(double value) => json.Append(value.ToString("0.######", Invariant));
            void Vector(string key, double[] values, int offset)
            {
                json.Append(",\"").Append(key).Append("\":{\"x\":"); Number(values[offset]);
                json.Append(",\"y\":"); Number(values[offset + 1]);
                json.Append(",\"z\":"); Number(values[offset + 2]);
                json.Append('}');
            }
            void Shape(string name, double value)
            {
                json.Append("{\"k\":\"").Append(name).Append("\",\"v\":");
                Number(value / 100);
                json.Append('}');
            }
        }
    }

    internal sealed class VtsSubscriptions
    {
        private const int MaxDestinations = 32;
        private const int MaxRequestBytes = 4096;
        private readonly Dictionary<IPEndPoint, double> expiry = new Dictionary<IPEndPoint, double>();
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(TrackingRequest),
            new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 128 });
        public IEnumerable<IPEndPoint> Destinations => expiry.Keys;
        public int Count => expiry.Count;

        [DataContract]
        private sealed class TrackingRequest
        {
            [DataMember(Name = "messageType")] public string Type { get; set; }
            [DataMember(Name = "sentBy")] public string SentBy { get; set; }
            [DataMember(Name = "time")] public double Time { get; set; }
            [DataMember(Name = "ports")] public int[] Ports { get; set; }
        }

        public void Read(UdpClient listener, int listenPort, double nowMilliseconds)
        {
            foreach (var pair in expiry.Where(pair => pair.Value <= nowMilliseconds).ToArray())
                expiry.Remove(pair.Key);

            for (int i = 0; i < 24 && listener.Client.Poll(0, SelectMode.SelectRead); i++)
            {
                IPEndPoint source = null;
                byte[] bytes;
                try { bytes = listener.Receive(ref source); }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
                if (bytes.Length == 0 || bytes.Length > MaxRequestBytes || !IPAddress.IsLoopback(source.Address)) continue;
                TrackingRequest request;
                try
                {
                    using (var stream = new MemoryStream(bytes, false))
                        request = (TrackingRequest)serializer.ReadObject(stream);
                }
                catch (Exception ex) when (ex is SerializationException || ex is XmlException) { continue; }
                if (request?.Type != "iOSTrackingDataRequest" || string.IsNullOrEmpty(request.SentBy) || request.SentBy.Length > 64
                    || !(request.Time >= .5 && request.Time <= 10) || request.Ports == null || request.Ports.Length < 1
                    || request.Ports.Length > MaxDestinations || request.Ports.Any(port => port < 1 || port > 65535)) continue;

                foreach (int port in request.Ports)
                {
                    if (port == listenPort) continue;
                    var destination = new IPEndPoint(source.Address, port);
                    if (expiry.Count < MaxDestinations || expiry.ContainsKey(destination))
                        expiry[destination] = nowMilliseconds + request.Time * 1000;
                }
            }
        }
    }
}
