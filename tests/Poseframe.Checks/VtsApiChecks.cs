using Poseframe;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class VtsApiChecks
{
    public static async Task Run()
    {
        var pose = new[]
        {
            Channels.Values(Track.Face, ("eyeBlink_L", 100), ("jawOpen", 80), ("mouthClose", 25), ("tongueOut", 71),
                ("cheekPuff", 20), ("cheekPuff_L", 86)),
            Channels.Values(Track.Head, ("rx", 8), ("ry", -12), ("rz", -6), ("tx", .1)),
            Channels.Values(Track.Gaze, ("eyeLookOut_L", 80), ("leftZ", 12))
        };
        double Value(string name) => VtsApiParameters.Standard.Single(p => p.Name == name).Value(pose);
        Check(Value("FaceAngleX") == -12 && Value("FaceAngleY") == -8 && Value("FaceAngleZ") == 6 && Value("FacePositionX") == 5,
            "VTS standard rotations and position");
        Check(Value("EyeOpenLeft") == 0 && Value("EyeOpenRight") == 1 && Math.Abs(Value("EyeLeftX") - .8) < .000001,
            "VTS standard eyes and gaze");
        Check(Math.Abs(Value("MouthOpen") - .6) < .000001 && Math.Abs(Value("TongueOut") - .71) < .000001, "VTS standard mouth");
        Check(Math.Abs(Value("CheekPuff") - .53) < .000001, "VTS standard shared cheek value");
        Check(VtsApiParameters.Raw.Length == 66 && VtsApiParameters.Raw.Select(p => p.Name).Distinct().Count() == 66
            && VtsApiParameters.Raw.All(p => p.Name.Length <= 32 && p.Name.All(char.IsLetterOrDigit)), "VTS custom input names");

        using (var server = new HttpListener())
        using (var deadline = new CancellationTokenSource(16000))
        {
            var reserve = new TcpListener(IPAddress.Loopback, 0);
            reserve.Start();
            int port = ((IPEndPoint)reserve.LocalEndpoint).Port;
            reserve.Stop();
            server.Prefixes.Add($"http://127.0.0.1:{port}/");
            server.Start();
            var fixture = new Fixture();
            string tokenDir = Path.Combine(Path.GetTempPath(), "poseframe-vts-" + Guid.NewGuid().ToString("N"));
            var settings = new OutputSettings(IPAddress.Loopback, 49983, 60, vtsDirect: true, vtsApiPort: port, vtsApiRaw: true);
            Check(!settings.UsesVpoyoAutoConnect, "VTS API mode does not trigger the Vpoyo handshake");
            try
            {
                var transport = new Transport(new Clip(60)
                    .Put(Track.Face, 0, pose[0], Curve.Linear)
                    .Put(Track.Face, 60, Channels.Neutral(Track.Face), Curve.Hold)
                    .Put(Track.Head, 0, pose[1], Curve.Hold).Put(Track.Gaze, 0, pose[2], Curve.Hold));
                var first = fixture.Serve(server, deadline.Token);
                using (var output = new VtsApiOutput(transport, settings, tokenDir))
                {
                    await WaitUntil(() => output.Count >= 2 || output.Error != null, deadline.Token);
                    Check(output.Error == null, "VTS connection failed: " + output.Error);
                    transport.Play();
                    await WaitUntil(() => fixture.Animated || output.Error != null, deadline.Token);
                    Check(fixture.Animated, "VTS receives live timeline values");
                }
                await first;
                Check(fixture.TokenRequests == 1 && fixture.Custom.Count == 66 && fixture.PausedFrameOk, "VTS first-time approval, registration and paused pose");
                Check(File.Exists(Path.Combine(tokenDir, $"vts-{port}.bin")), "VTS stores approval for next connection");
                transport.Seek(0);
                var second = fixture.Serve(server, deadline.Token);
                using (var output = new VtsApiOutput(transport, settings, tokenDir))
                {
                    await WaitUntil(() => output.Count > 0 || output.Error != null, deadline.Token);
                    Check(output.Error == null, "VTS reconnect failed: " + output.Error);
                }
                await second;
                Check(fixture.TokenRequests == 1 && fixture.Creations == 66, "VTS reuses saved approval and existing inputs");

                fixture.Deny = true;
                File.Delete(Path.Combine(tokenDir, $"vts-{port}.bin"));
                var third = fixture.Serve(server, deadline.Token);
                using (var output = new VtsApiOutput(transport, settings, tokenDir))
                {
                    await WaitUntil(() => output.Error != null, deadline.Token);
                    Check(output.Error.Contains("許可されません") && output.Count == 0, "VTS denial is reported without sending poses");
                }
                await third;
            }
            finally
            {
                string tokenFile = Path.Combine(tokenDir, $"vts-{port}.bin");
                if (File.Exists(tokenFile)) File.Delete(tokenFile);
                if (Directory.Exists(tokenDir)) Directory.Delete(tokenDir);
            }
        }
        Console.WriteLine("PASS  VTS direct WebSocket approval, 66 custom inputs, independent cheeks, animation, stop, reconnect and denied approval");
    }

    private static async Task WaitUntil(Func<bool> done, CancellationToken token)
    {
        while (!done()) await Task.Delay(20, token);
    }
    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private sealed class Fixture
    {
        public readonly HashSet<string> Custom = new HashSet<string>();
        public int TokenRequests, Creations;
        public volatile bool Animated, PausedFrameOk, Deny;
        public async Task Serve(HttpListener listener, CancellationToken token)
        {
            var upgrade = await listener.GetContextAsync();
            var accepted = await upgrade.AcceptWebSocketAsync(null);
            using (var ws = accepted.WebSocket)
            {
                try
                {
                    var json = new JavaScriptSerializer();
                    var buffer = new byte[16384];
                    bool authenticated = false;
                    while (!token.IsCancellationRequested)
                    {
                        var message = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                        if (message.MessageType == WebSocketMessageType.Close) return;
                        Check(message.EndOfMessage, "complete VTS API request");
                        var request = (Dictionary<string, object>)json.DeserializeObject(Encoding.UTF8.GetString(buffer, 0, message.Count));
                        Check((string)request["apiName"] == "VTubeStudioPublicAPI" && (string)request["apiVersion"] == "1.0", "VTS envelope");
                        string type = (string)request["messageType"];
                        string responseType = type.Replace("Request", "Response");
                        var data = request["data"] as Dictionary<string, object>;
                        object body;
                        switch (type)
                        {
                            case "APIStateRequest":
                                body = new { active = true };
                                break;
                            case "AuthenticationTokenRequest":
                                TokenRequests++;
                                Check((string)data["pluginName"] == "Poseframe", "VTS plugin approval identity");
                                responseType = Deny ? "APIError" : responseType;
                                body = Deny ? (object)new { errorID = 50, message = "Denied" } : new { authenticationToken = "fixture-token" };
                                break;
                            case "AuthenticationRequest":
                                authenticated = (string)data["authenticationToken"] == "fixture-token";
                                body = new { authenticated };
                                break;
                            case "InputParameterListRequest":
                                Check(authenticated, "query VTS parameters after authentication");
                                body = new
                                {
                                    defaultParameters = new[] { "FaceAngleX", "MouthOpen", "EyeOpenLeft", "UnsupportedInput" }.Select(name => new { name }).ToArray(),
                                    customParameters = Custom.Select(name => new { name, addedBy = "Poseframe" }).ToArray()
                                };
                                break;
                            case "ParameterCreationRequest":
                                Check(authenticated && Custom.Add((string)data["parameterName"]), "create a missing VTS input once");
                                Creations++;
                                body = new { parameterName = data["parameterName"] };
                                break;
                            case "InjectParameterDataRequest":
                                Check(authenticated && (bool)data["faceFound"] && (string)data["mode"] == "set", "VTS tracking injection");
                                var values = ((IEnumerable)data["parameterValues"]).Cast<Dictionary<string, object>>()
                                    .ToDictionary(p => (string)p["id"], p => Convert.ToDouble(p["value"]));
                                Check(values.Count == 69 && !values.ContainsKey("UnsupportedInput")
                                    && values["FaceAngleX"] == -12 && values["PoseframeEyeLeftRotationZ"] == 12, "VTS filters inputs and encodes raw pose");
                                PausedFrameOk |= Math.Abs(values["MouthOpen"] - .6) < .000001 && values["EyeOpenLeft"] == 0
                                    && values["PoseframeCheekPuffLeft"] == .86 && values["PoseframeCheekPuffRight"] == .20;
                                Animated |= values["PoseframeJawOpen"] < .6;
                                body = new { };
                                break;
                            default:
                                throw new InvalidOperationException("Unexpected VTS request " + type);
                        }
                        byte[] reply = Encoding.UTF8.GetBytes(json.Serialize(new
                        {
                            apiName = "VTubeStudioPublicAPI", apiVersion = "1.0", requestID = request["requestID"], messageType = responseType, data = body
                        }));
                        await ws.SendAsync(new ArraySegment<byte>(reply), WebSocketMessageType.Text, true, token);
                    }
                }
                catch (WebSocketException) { /* Disposing the output ends the test connection. */ }
            }
        }
    }
}
