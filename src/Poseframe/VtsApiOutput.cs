using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Poseframe
{
    internal sealed class VtsApiOutput : IDisposable
    {
        private const string PluginName = "Poseframe";
        private const string ApiName = "VTubeStudioPublicAPI";
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly Task worker;
        private readonly int port;
        private readonly string tokenPath;
        private long count;
        private int disposed, requestId;
        private volatile string status = "VTube Studio の API に接続中";
        private volatile string error;
        public long Count => Interlocked.Read(ref count);
        public string Status => status;
        public string Error => error;

        public VtsApiOutput(Transport transport, OutputSettings settings, string tokenDirectory = null)
        {
            port = settings.VtsApiPort;
            tokenDirectory = tokenDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PluginName);
            tokenPath = Path.Combine(tokenDirectory, $"vts-{port}.bin");
            worker = Task.Run(() => RunAsync(transport, settings, stop.Token));
        }

        private async Task RunAsync(Transport transport, OutputSettings settings, CancellationToken token)
        {
            bool connected = false;
            try
            {
                using (var socket = new ClientWebSocket())
                {
                    using (var connect = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        connect.CancelAfter(4000);
                        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), connect.Token).ConfigureAwait(false);
                    }
                    connected = true;
                    var serializer = new JavaScriptSerializer { MaxJsonLength = 256 * 1024, RecursionLimit = 32 };
                    var buffer = new byte[4096];
                    async Task<Dictionary<string, object>> Call(string type, object data = null, int timeoutMs = 2500)
                    {
                        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            deadline.CancelAfter(timeoutMs);
                            string id = (++requestId).ToString(System.Globalization.CultureInfo.InvariantCulture);
                            string request = serializer.Serialize(new { apiName = ApiName, apiVersion = "1.0", requestID = id, messageType = type + "Request", data });
                            var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(request));
                            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, deadline.Token).ConfigureAwait(false);
                            while (true)
                            {
                                var message = await ReadMessageAsync(socket, serializer, buffer, deadline.Token).ConfigureAwait(false);
                                if (Text(message, "requestID") != id) continue;
                                if (Text(message, "apiName") != ApiName) throw new IOException("VTube Studio API の応答を確認できません。");
                                var body = Record(message, "data");
                                string kind = Text(message, "messageType");
                                if (kind == "APIError") throw new VtsApiException(body);
                                if (kind != type + "Response") throw new IOException("VTube Studio API の応答形式が異なります。");
                                return body;
                            }
                        }
                    }

                    async Task<bool> Authenticate(string value) => Boolean(await Call("Authentication", new
                    {
                        pluginName = PluginName, pluginDeveloper = PluginName, authenticationToken = value
                    }).ConfigureAwait(false), "authenticated");

                    var state = await Call("APIState").ConfigureAwait(false);
                    if (!Boolean(state, "active")) throw new IOException("VTube Studio のプラグイン API を有効にしてください。");
                    string savedToken = ReadToken();
                    bool remembered = true;
                    if (string.IsNullOrEmpty(savedToken) || !await Authenticate(savedToken).ConfigureAwait(false))
                    {
                        status = "VTube Studio 側で Poseframe を許可してください";
                        var result = await Call("AuthenticationToken", new { pluginName = PluginName, pluginDeveloper = PluginName },
                            timeoutMs: Timeout.Infinite).ConfigureAwait(false);
                        string newToken = Text(result, "authenticationToken");
                        if (string.IsNullOrEmpty(newToken) || !await Authenticate(newToken).ConfigureAwait(false))
                            throw new IOException("VTube Studio のプラグイン認証に失敗しました。");
                        remembered = WriteToken(newToken);
                    }

                    status = "VTube Studio の入力パラメーターを確認中";
                    var input = await Call("InputParameterList").ConfigureAwait(false);
                    var available = new HashSet<string>(Records(input, "defaultParameters").Select(p => Text(p, "name")), StringComparer.Ordinal);
                    var selected = VtsApiParameters.Standard.Where(p => available.Contains(p.Name)).ToList();
                    int skipped = 0;
                    if (settings.VtsApiRaw)
                    {
                        var custom = Records(input, "customParameters").ToDictionary(p => Text(p, "name"), p => Text(p, "addedBy"), StringComparer.Ordinal);
                        int registered = 0;
                        foreach (var parameter in VtsApiParameters.Raw)
                        {
                            token.ThrowIfCancellationRequested();
                            status = $"Poseframe の入力を準備中 {registered + skipped}/{VtsApiParameters.Raw.Length}";
                            if (custom.TryGetValue(parameter.Name, out string owner))
                            {
                                if (owner != PluginName) { skipped++; continue; }
                            }
                            else
                            {
                                try
                                {
                                    await Call("ParameterCreation", new
                                    {
                                        parameterName = parameter.Name, explanation = "Poseframe timeline",
                                        min = parameter.Min, max = parameter.Max, defaultValue = 0
                                    }).ConfigureAwait(false);
                                }
                                catch (VtsApiException ex) when (ex.Id >= 350 && ex.Id <= 356) { skipped++; continue; }
                            }
                            selected.Add(parameter);
                            registered++;
                        }
                    }
                    if (selected.Count == 0) throw new IOException("送信できる VTube Studio 入力が見つかりません。");

                    string ready = "VTube Studio API 接続済み";
                    if (skipped > 0) ready += $" · 詳細入力 {skipped} 件を登録できません";
                    if (!remembered) ready += " · 再接続時は再許可が必要";
                    var timer = Stopwatch.StartNew();
                    double interval = 1000.0 / settings.Fps, next = 0;
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        double remaining = next - timer.Elapsed.TotalMilliseconds;
                        if (remaining > 0) await Task.Delay((int)Math.Ceiling(remaining), token).ConfigureAwait(false);
                        double start = timer.Elapsed.TotalMilliseconds;
                        double[][] pose = transport.OutputPose();
                        var values = selected.Select(p => new { id = p.Name, value = p.Value(pose) }).ToArray();
                        await Call("InjectParameterData", new { faceFound = true, mode = "set", parameterValues = values }).ConfigureAwait(false);
                        status = ready;
                        Interlocked.Increment(ref count);
                        next += interval;
                        if (next <= start) next = start + interval;
                    }
                }
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (OperationCanceledException)
            {
                error = connected ? "VTube Studio API から応答がありません。" : $"VTube Studio API ポート {port} に接続できません。";
            }
            catch (VtsApiException ex)
            {
                switch (ex.Id)
                {
                    case 1: error = "VTube Studio のプラグイン API を有効にしてください。"; break;
                    case 50: error = "VTube Studio で Poseframe の使用が許可されませんでした。"; break;
                    case 51: error = "VTube Studio に Poseframe の許可ダイアログが残っています。"; break;
                    case 454: error = "別の VTube Studio プラグインが同じ入力を制御しています。"; break;
                    default: error = ex.Message; break;
                }
            }
            catch (WebSocketException)
            {
                error = connected ? "VTube Studio API との接続が切れました。"
                    : $"VTube Studio の起動、プラグイン API の設定、ポート {port} を確認してください。";
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private static async Task<Dictionary<string, object>> ReadMessageAsync(ClientWebSocket socket,
            JavaScriptSerializer serializer, byte[] buffer, CancellationToken token)
        {
            using (var message = new MemoryStream())
            {
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) throw new WebSocketException("VTube Studio closed the connection.");
                    if (part.MessageType != WebSocketMessageType.Text || part.Count + message.Length > 256 * 1024)
                        throw new IOException("VTube Studio API の応答形式が異なります。");
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                return serializer.DeserializeObject(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length))
                    as Dictionary<string, object> ?? throw new IOException("VTube Studio API の JSON 応答を読み込めません。");
            }
        }

        private static object Field(Dictionary<string, object> data, string key) => data.TryGetValue(key, out object value) ? value : null;
        private static string Text(Dictionary<string, object> data, string key) => Field(data, key) as string ?? "";
        private static bool Boolean(Dictionary<string, object> data, string key) => Field(data, key) is bool value && value;
        private static Dictionary<string, object> Record(Dictionary<string, object> data, string key) =>
            Field(data, key) as Dictionary<string, object> ?? new Dictionary<string, object>();
        private static IEnumerable<Dictionary<string, object>> Records(Dictionary<string, object> data, string key) =>
            (Field(data, key) as IEnumerable ?? Array.Empty<object>()).OfType<Dictionary<string, object>>();

        private sealed class VtsApiException : IOException
        {
            public int Id { get; }
            public VtsApiException(Dictionary<string, object> body)
                : base($"VTube Studio API エラー {Field(body, "errorID")}  {Text(body, "message")}")
            {
                Id = Field(body, "errorID") is int id ? id : 0;
            }
        }

        private string ReadToken()
        {
            try
            {
                if (new FileInfo(tokenPath).Length > 4096) return null;
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(tokenPath), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException) { return null; }
        }
        private bool WriteToken(string value)
        {
            string folder = Path.GetDirectoryName(tokenPath);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
                if (File.Exists(tokenPath)) File.Replace(temp, tokenPath, null); else File.Move(temp, tokenPath);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException || cleanup is UnauthorizedAccessException) { }
                return false;
            }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            stop.Cancel();
            _ = worker.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
        }
    }
}
