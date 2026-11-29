using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Poseframe
{
    internal sealed class ExternalControlApi : IDisposable
    {
        public const int DefaultPort = 8769;
        private const int MaxBodyBytes = 16384;
        private const string OverridesPath = "/api/overrides";
        private static readonly Regex CueId = new Regex(@"\A[A-Za-z0-9_-]{1,40}\z", RegexOptions.CultureInvariant);
        private static readonly Dictionary<string, Track> Tracks = new Dictionary<string, Track>
        {
            ["face"] = Track.Face, ["head"] = Track.Head, ["gaze"] = Track.Gaze
        };
        private readonly HttpListener listener = new HttpListener();
        private readonly Transport transport;
        private readonly object lifecycle = new object();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = MaxBodyBytes, RecursionLimit = 8 };
        private bool stopped;
        private volatile string error;
        public string Address { get; }
        public string Error => error;

        public ExternalControlApi(Transport transport, int port = DefaultPort)
        {
            this.transport = transport;
            Address = $"http://127.0.0.1:{port}";
            listener.Prefixes.Add(Address + "/");
            try { listener.Start(); }
            catch { listener.Close(); throw; }
            _ = Task.Run(ListenAsync);
        }

        private async Task ListenAsync()
        {
            try
            {
                while (listener.IsListening)
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    await HandleAsync(context).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                lock (lifecycle)
                {
                    if (!stopped) error = ex.Message;
                }
            }
        }

        private async Task HandleAsync(HttpListenerContext context)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
            using (timeout.Token.Register(() => Abort(context.Response)))
            {
                (int code, object body) reply;
                try
                {
                    var request = context.Request;
                    if (!request.IsLocal || request.Headers["Origin"] != null || request.Headers["Sec-Fetch-Site"] == "cross-site")
                        reply = Fail(403, "Use a same-PC HTTP client without a browser Origin header.");
                    else
                    {
                        string method = request.HttpMethod;
                        string path = request.Url.AbsolutePath;
                        if (method == "PUT" && IsCuePath(path))
                        {
                            var data = await ReadBodyAsync(request, timeout.Token).ConfigureAwait(false);
                            timeout.Token.ThrowIfCancellationRequested();
                            reply = PutCue(path.Substring(OverridesPath.Length + 1), data);
                        }
                        else
                        {
                            reply = Route(method, path);
                        }
                    }
                }
                catch (RequestError ex) { reply = Fail(ex.Code, ex.Message); }
                catch (Exception ex) when (ex is IOException || ex is HttpListenerException || ex is ObjectDisposedException || ex is OperationCanceledException)
                { Abort(context.Response); return; }

                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(json.Serialize(reply.body));
                    context.Response.StatusCode = reply.code;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    context.Response.Headers["Cache-Control"] = "no-store";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, timeout.Token).ConfigureAwait(false);
                    context.Response.Close();
                }
                catch (Exception ex) when (ex is IOException || ex is HttpListenerException || ex is ObjectDisposedException || ex is OperationCanceledException)
                { Abort(context.Response); }
            }
        }

        private (int, object) Route(string method, string path)
        {
            if (method == "GET" && path == "/api/status")
            {
                var state = transport.Status();
                return (200, new
                {
                    apiVersion = 1, playing = state.playing, loop = state.loop,
                    frame = Math.Round(state.frame, 3), lengthFrames = state.clip.Length, timebase = Clip.Timebase,
                    overrides = transport.Overrides.Status()
                });
            }
            if (method == "GET" && path == "/api/channels")
            {
                var definitions = Tracks.ToDictionary(pair => pair.Key, pair => new
                {
                    channels = Channels.All[(int)pair.Value].Select(c => new { id = c.Id, label = c.Label, min = c.Min, max = c.Max, unit = c.Unit }).ToArray(),
                    presets = Channels.Presets[(int)pair.Value].Select(p => p.Name).ToArray()
                });
                return (200, definitions);
            }
            if (method == "DELETE")
            {
                lock (lifecycle)
                {
                    if (stopped) return Fail(503, "External API is stopped.");
                    if (path == OverridesPath)
                    {
                        transport.Overrides.Clear();
                        return (200, new { ok = true });
                    }
                    if (IsCuePath(path))
                    {
                        string id = path.Substring(OverridesPath.Length + 1);
                        return (200, new { ok = true, released = transport.Overrides.Release(id) });
                    }
                }
            }
            return Fail(404, "Use GET /api/status, GET /api/channels, PUT or DELETE /api/overrides/{id}, or DELETE /api/overrides.");
        }

        private (int, object) PutCue(string id, Dictionary<string, object> data)
        {
            foreach (var key in data.Keys)
                if (key != "values" && key != "presets" && key != "durationMs" && key != "fadeInMs" && key != "fadeOutMs" && key != "priority")
                    throw new RequestError(400, $"Unknown field: {key}.");

            int duration = Integer(data, "durationMs", 1200, 1, 60000);
            int fadeIn = Integer(data, "fadeInMs", Math.Min(80, duration), 0, Math.Min(duration, 5000));
            int fadeOut = Integer(data, "fadeOutMs", 160, 0, 5000);
            int priority = Integer(data, "priority", 0, -100, 100);
            var values = new Dictionary<(Track, int), double>();

            if (data.TryGetValue("presets", out object presets))
            {
                foreach (var pair in Dictionary(presets, "presets"))
                {
                    var track = TrackFor(pair.Key);
                    var preset = Channels.Presets[(int)track].FirstOrDefault(p => p.Name == pair.Value as string);
                    if (preset == null) throw new RequestError(400, $"Unknown preset for {pair.Key}. See GET /api/channels.");
                    for (int i = 0; i < preset.Values.Length; i++) values[(track, i)] = preset.Values[i];
                }
            }
            if (data.TryGetValue("values", out object groups))
            {
                foreach (var pair in Dictionary(groups, "values"))
                {
                    var track = TrackFor(pair.Key);
                    var channels = Channels.All[(int)track];
                    foreach (var value in Dictionary(pair.Value, "values." + pair.Key))
                    {
                        int index = Array.FindIndex(channels, c => c.Id == value.Key);
                        if (index < 0) throw new RequestError(400, $"Unknown channel: {pair.Key}.{value.Key}.");
                        if (!Number(value.Value, out double number) || !(number >= channels[index].Min && number <= channels[index].Max))
                            throw new RequestError(400, $"Invalid value for {pair.Key}.{value.Key} ({channels[index].Min} to {channels[index].Max}).");
                        values[(track, index)] = number;
                    }
                }
            }
            if (values.Count == 0) throw new RequestError(400, "Provide at least one channel value or preset.");
            var channelsToApply = values.Select(pair => new OverrideChannel(pair.Key.Item1, pair.Key.Item2, pair.Value)).ToArray();
            lock (lifecycle)
            {
                if (stopped) return Fail(503, "External API is stopped.");
                if (!transport.Overrides.Put(id, priority, duration, fadeIn, fadeOut, channelsToApply))
                    return Fail(409, "All 32 override slots are in use.");
                return (200, new { ok = true, id, channels = values.Count, durationMs = duration, fadeInMs = fadeIn, fadeOutMs = fadeOut, priority });
            }
        }

        private async Task<Dictionary<string, object>> ReadBodyAsync(HttpListenerRequest request, CancellationToken token)
        {
            string contentType = request.ContentType?.Split(';')[0].Trim();
            if (!string.Equals(contentType, "application/json", StringComparison.OrdinalIgnoreCase))
                throw new RequestError(415, "Use Content-Type: application/json.");
            if (request.ContentLength64 > MaxBodyBytes) throw new RequestError(413, "Request body is too large.");
            using (var body = new MemoryStream())
            {
                var buffer = new byte[4096];
                int count;
                while ((count = await request.InputStream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    if (body.Length + count > MaxBodyBytes) throw new RequestError(413, "Request body is too large.");
                    body.Write(buffer, 0, count);
                }
                try
                {
                    var decoded = new UTF8Encoding(false, true).GetString(body.GetBuffer(), 0, (int)body.Length);
                    return Dictionary(json.DeserializeObject(decoded), "request");
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
                {
                    throw new RequestError(400, "Invalid UTF-8 JSON request.");
                }
            }
        }

        private static Track TrackFor(string name) => Tracks.TryGetValue(name, out Track track) ? track :
            throw new RequestError(400, $"Unknown track: {name}. Use face, head or gaze.");
        private static Dictionary<string, object> Dictionary(object value, string path) =>
            value as Dictionary<string, object> ?? throw new RequestError(400, $"{path} must be a JSON object.");
        private static bool Number(object value, out double number)
        {
            if (value is int || value is long || value is decimal || value is double)
            { number = Convert.ToDouble(value); return true; }
            number = 0;
            return false;
        }
        private static int Integer(Dictionary<string, object> data, string key, int fallback, int min, int max)
        {
            if (!data.TryGetValue(key, out object value)) return fallback;
            if (Number(value, out double number) && number >= min && number <= max && Math.Truncate(number) == number)
                return (int)number;
            throw new RequestError(400, $"{key} must be an integer from {min} to {max}.");
        }
        private static bool IsCuePath(string path) => path.StartsWith(OverridesPath + "/", StringComparison.Ordinal)
            && CueId.IsMatch(path.Substring(OverridesPath.Length + 1));
        private static (int, object) Fail(int code, string message) => (code, new { ok = false, error = message });
        private static void Abort(HttpListenerResponse response)
        {
            try { response.Abort(); } catch (ObjectDisposedException) { } catch (HttpListenerException) { }
        }

        private sealed class RequestError : Exception
        {
            public int Code { get; }
            public RequestError(int code, string message) : base(message) { Code = code; }
        }

        public void Dispose()
        {
            lock (lifecycle)
            {
                if (stopped) return;
                stopped = true;
                listener.Close();
                transport.Overrides.Clear();
            }
        }
    }
}
