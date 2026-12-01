using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class Program
{
    private const string Action = "com.poseframe.vpoyo-hotkeys.expression";

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3 && args[0] == "--tap")
            {
                if (!int.TryParse(args[2], out int hold) || hold < 80 || hold > 5000) return 2;
                using (var keyboard = new VpoyoKeys())
                {
                    keyboard.Down("test", VpoyoKeys.KeyCode(args[1]));
                    Thread.Sleep(hold);
                }
            }
            else
            {
                var options = new Dictionary<string, string>();
                for (int i = 0; i + 1 < args.Length; i += 2) options[args[i]] = args[i + 1];
                if (!options.TryGetValue("-port", out string portText) || !int.TryParse(portText, out int port)
                    || port < 1 || port > 65535 || !options.TryGetValue("-pluginUUID", out string uuid)
                    || !options.TryGetValue("-registerEvent", out string register)) return 2;
                Run(port, uuid, register).GetAwaiter().GetResult();
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static async Task Run(int port, string uuid, string register)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
        using (var keyboard = new VpoyoKeys())
        using (var socket = new ClientWebSocket())
        using (var connectTimeout = new CancellationTokenSource(5000))
        {
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), connectTimeout.Token);
            await Send(socket, json, new { @event = register, uuid });
            var buffer = new byte[4096];
            while (socket.State == WebSocketState.Open)
            {
                using (var message = new MemoryStream())
                {
                    WebSocketReceiveResult frame;
                    do
                    {
                        frame = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                        if (frame.MessageType == WebSocketMessageType.Close)
                        {
                            keyboard.Dispose();
                            using (var closeTimeout = new CancellationTokenSource(1000))
                                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", closeTimeout.Token);
                            return;
                        }
                        if (message.Length + frame.Count > 65536) throw new InvalidDataException("Stream Deckのイベントが長すぎます。");
                        message.Write(buffer, 0, frame.Count);
                    } while (!frame.EndOfMessage);

                    if (frame.MessageType != WebSocketMessageType.Text) continue;
                    var data = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(message.ToArray()));
                    if ((Field(data, "action") as string) != Action || !(Field(data, "context") is string context)) continue;
                    try
                    {
                        switch (Field(data, "event") as string)
                        {
                            case "keyDown":
                                var payload = Field(data, "payload") as Dictionary<string, object>;
                                var settings = Field(payload, "settings") as Dictionary<string, object>;
                                keyboard.Down(context, VpoyoKeys.KeyCode(Field(settings, "key") as string ?? "1"));
                                break;
                            case "keyUp":
                            case "willDisappear":
                                keyboard.Up(context);
                                break;
                        }
                    }
                    catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is ArgumentException)
                    {
                        await Send(socket, json, new { @event = "logMessage", payload = new { message = ex.Message } });
                        await Send(socket, json, new { @event = "showAlert", context });
                    }
                }
            }
        }
    }

    private static object Field(Dictionary<string, object> data, string key) =>
        data != null && data.TryGetValue(key, out var value) ? value : null;

    private static async Task Send(ClientWebSocket socket, JavaScriptSerializer json, object message)
    {
        var bytes = Encoding.UTF8.GetBytes(json.Serialize(message));
        using (var timeout = new CancellationTokenSource(1000))
            await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, timeout.Token);
    }
}
