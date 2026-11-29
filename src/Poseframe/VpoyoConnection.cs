using System;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Poseframe
{
    internal static class VpoyoConnection
    {
        private const string Origin = "http://127.0.0.1:3939";
        private const string Sender = "127.0.0.1";
        private static readonly HttpClient LocalClient = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        })
        {
            Timeout = TimeSpan.FromSeconds(1), MaxResponseContentBufferSize = 16384
        };

        [DataContract]
        private sealed class ReceiverStatus
        {
            [DataMember(Name = "app")] public string App { get; set; }
            [DataMember(Name = "udpReady")] public bool UdpReady { get; set; }
            [DataMember(Name = "udpPort")] public int UdpPort { get; set; }
            [DataMember(Name = "selectedIP")] public string SelectedIp { get; set; }
            [DataMember(Name = "lastSender")] public string LastSender { get; set; }
            [DataMember(Name = "frames")] public long Frames { get; set; }
        }

        private static async Task<ReceiverStatus> ReadStatusAsync(HttpClient client, CancellationToken token)
        {
            using (var response = await client.GetAsync(Origin + "/api/status", token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                {
                    var status = (ReceiverStatus)new DataContractJsonSerializer(typeof(ReceiverStatus)).ReadObject(stream);
                    return status?.App == "norinori-vrm" ? status : null;
                }
            }
        }

        internal static async Task<string> ConnectAsync(int port, CancellationToken cancellation, HttpClient client = null)
        {
            client = client ?? LocalClient;
            bool found = false;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                var token = deadline.Token;
                try
                {
                    var initial = await ReadStatusAsync(client, token).ConfigureAwait(false);
                    if (initial == null) return "Vpoyo が見つかりません";
                    found = true;
                    if (!initial.UdpReady) return "Vpoyo のUDP受信が準備できていません";
                    if (initial.UdpPort != port) return $"Vpoyo の受信ポートは {initial.UdpPort} です";
                    if (!string.IsNullOrEmpty(initial.SelectedIp) && initial.SelectedIp != Sender)
                        return "Vpoyo には別の送信元が選択されています";

                    long previousFrames = initial.Frames;
                    if (string.IsNullOrEmpty(initial.SelectedIp))
                    {
                        token.ThrowIfCancellationRequested();
                        using (var request = new HttpRequestMessage(HttpMethod.Post, Origin + "/api/connect"))
                        {
                            request.Headers.Add("Origin", Origin);
                            request.Content = new StringContent("{\"ip\":\"" + Sender + "\"}", Encoding.UTF8, "application/json");
                            using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                                response.EnsureSuccessStatusCode();
                        }
                        previousFrames = 0;
                    }

                    while (true)
                    {
                        var current = await ReadStatusAsync(client, token).ConfigureAwait(false);
                        if (current == null || current.SelectedIp != Sender) return "Vpoyo の接続先を確認できません";
                        if (current.LastSender == Sender && current.Frames > previousFrames) return "Vpoyo 受信確認";
                        await Task.Delay(100, token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    return found ? "Vpoyo から受信確認がありません" : "Vpoyo が見つかりません";
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is SerializationException)
                {
                    return found ? "Vpoyo への自動接続に失敗しました" : "Vpoyo が見つかりません";
                }
            }
        }
    }
}
