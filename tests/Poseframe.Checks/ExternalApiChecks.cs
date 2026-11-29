using Poseframe;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class ExternalApiChecks
{
    public static async Task Run()
    {
        int jaw = Channels.At(Track.Face, "jawOpen");
        int yaw = Channels.At(Track.Head, "ry");
        double time = 0;
        var mixer = new PoseOverrides(() => time);
        var neutral = new Clip();
        double SampleJaw()
        {
            var pose = neutral.Sample(0);
            mixer.Apply(pose);
            return pose[0][jaw];
        }
        mixer.Put("background", 0, 1000, 0, 0, new[] { new OverrideChannel(Track.Face, jaw, 20) });
        mixer.Put("speech", 10, 300, 100, 200, new[] { new OverrideChannel(Track.Face, jaw, 80) });
        time = 50;
        Check(SampleJaw() == 50, "fade-in blends with the next override");
        mixer.Put("speech", 10, 300, 100, 200, new[] { new OverrideChannel(Track.Face, jaw, 80) });
        Check(SampleJaw() == 50, "renewal keeps the current fade weight");
        time = 150;
        Check(SampleJaw() == 80, "higher priority wins despite other cues");
        mixer.Put("reaction", 1, 300, 0, 0, new[] { new OverrideChannel(Track.Face, jaw, 30) });
        Check(SampleJaw() == 80, "later lower priority does not win");
        mixer.Release("speech");
        time = 250;
        Check(SampleJaw() == 55, "release fades into the current lower priority value");
        time = 360;
        Check(SampleJaw() == 30, "expired cue drops out");

        var transport = new Transport(Clip.Greeting());
        transport.SetLoop(true);
        transport.Play();
        using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var output = new UdpOutput(transport, new OutputSettings(IPAddress.Loopback, ((IPEndPoint)udp.Client.LocalEndPoint).Port, 60)))
        using (var server = new ExternalControlApi(transport, FreePort()))
        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(server.Address), Timeout = TimeSpan.FromSeconds(4) })
        {
            udp.Client.ReceiveTimeout = 2000;
            var parser = new JavaScriptSerializer();
            async Task<Dictionary<string, object>> Status()
                => (Dictionary<string, object>)parser.DeserializeObject(await http.GetStringAsync("/api/status"));
            async Task<HttpStatusCode> Put(string id, string body)
            {
                using (var payload = new StringContent(body, Encoding.UTF8, "application/json"))
                using (var response = await http.PutAsync("/api/overrides/" + id, payload))
                    return response.StatusCode;
            }
            var before = await Status();
            Check((bool)before["loop"] && (bool)before["playing"], "API reports the running loop");
            Check((await http.GetStringAsync("/api/channels")).Contains("eyeBlink_L"), "API publishes supported channels");
            using (var foreign = new HttpRequestMessage(HttpMethod.Delete, "/api/overrides"))
            {
                foreign.Headers.Add("Origin", "https://example.invalid");
                using (var response = await http.SendAsync(foreign))
                    Check(response.StatusCode == HttpStatusCode.Forbidden, "browser origins cannot mutate local controls");
            }
            Check(await Put("speech", "{\"priority\":10,\"durationMs\":1200,\"fadeInMs\":0,\"fadeOutMs\":0,\"values\":{\"face\":{\"jawOpen\":72}}}") == HttpStatusCode.OK,
                "external speech values accepted");
            Check(await Put("reaction", "{\"durationMs\":1000,\"fadeInMs\":0,\"fadeOutMs\":0,\"presets\":{\"face\":\"笑顔\"},\"values\":{\"head\":{\"ry\":-28}}}") == HttpStatusCode.OK,
                "external preset and pose accepted");
            Check(await Put("speech", "{\"values\":{\"face\":{\"jawOpen\":101}}}") == HttpStatusCode.BadRequest, "invalid values rejected");
            var rendered = transport.OutputPose();
            Check(rendered[0][jaw] == 72 && rendered[1][yaw] == -28, "two cue IDs mix without replacing the clip");
            bool wire = false;
            for (int i = 0; i < 60 && !wire; i++)
            {
                IPEndPoint peer = null;
                string data = Encoding.UTF8.GetString(udp.Receive(ref peer));
                wire = data.Contains("jawOpen-72|") && data.Contains(",-28,");
            }
            Check(wire, "overrides reach normal iFacialMocap UDP output");
            using (var response = await http.DeleteAsync("/api/overrides/reaction"))
                Check(response.IsSuccessStatusCode && transport.OutputPose()[0][jaw] == 72 && transport.OutputPose()[1][yaw] != -28,
                    "one cue releases without affecting another");
            await Task.Delay(1400);
            var after = await Status();
            Check((bool)after["playing"] && (bool)after["loop"] && Convert.ToDouble(after["frame"]) > Convert.ToDouble(before["frame"])
                && transport.OutputPose()[0][jaw] != 72, "loop keeps moving and returns to the current base pose");
            Check(await Put("clip", "{\"values\":{\"head\":{\"ry\":35}}}") == HttpStatusCode.OK, "restart a cue after expiry");
            server.Dispose();
            Check(!transport.Overrides.HasActive && server.Error == null, "stopping the API clears all cues");
        }
        Console.WriteLine("PASS  external API channel discovery, priority, fades, loop continuity, UDP output, expiry and stop");
    }

    private static int FreePort()
    {
        var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        try { return ((IPEndPoint)socket.LocalEndpoint).Port; }
        finally { socket.Stop(); }
    }

    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
