using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace Poseframe
{
    internal static class WindowTheme
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        public static void DarkTitle(Window window)
        {
            window.SourceInitialized += (s, e) =>
            {
                int useDark = 1;
                DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref useDark, sizeof(int));
            };
        }
    }
    internal sealed class EditorDialog : Window
    {
        private readonly StackPanel fields = new StackPanel();
        private readonly TextBlock error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Drawing.Brush("#F3B090"), Margin = new Thickness(0, 10, 0, 0) };
        private readonly Button apply = new Button { Content = "適用", MinWidth = 78, IsDefault = true };
        private EditorDialog(Window owner, string title)
        {
            SetResourceReference(StyleProperty, typeof(Window));
            Owner = owner; Title = title; Width = 382; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; WindowTheme.DarkTitle(this);
            var body = new StackPanel { Margin = new Thickness(22, 17, 22, 19) };
            body.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 13) });
            body.Children.Add(fields); body.Children.Add(error);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = "キャンセル", IsCancel = true, Margin = new Thickness(0, 0, 6, 0) };
            buttons.Children.Add(cancel); apply.Style = (Style)FindResource("Primary"); buttons.Children.Add(apply); body.Children.Add(buttons); Content = body;
        }
        private T Row<T>(string caption, T input) where T : FrameworkElement
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(111) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = caption, Foreground = Drawing.Brush("#A9BAB6") });
            Grid.SetColumn(input, 1); System.Windows.Automation.AutomationProperties.SetName(input, caption);
            row.Children.Add(input); fields.Children.Add(row); return input;
        }
        internal static Clip Record(Window owner)
        {
            var dialog = new EditorDialog(owner, "iFacialMocapから録画") { Width = 438 };
            var address = dialog.Row("iPhoneのIPv4", new TextBox());
            dialog.fields.Children.Add(new TextBlock
            {
                Text = "同じネットワークのiPhoneでiFacialMocapのトラッキング画面を開いてください。",
                TextWrapping = TextWrapping.Wrap, Foreground = Drawing.Brush("#A5B9B4"),
                Margin = new Thickness(0, 8, 0, 0)
            });
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
            dialog.fields.Children.Add(status);
            dialog.apply.Content = "録画開始";
            FaceCapture capture = null;
            Clip recorded = null;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) =>
            {
                var state = capture.Status();
                string progress = $"{state.frame / (double)Poseframe.Clip.Timebase:0.0} 秒  ·  {state.count:N0} フレーム";
                if (state.complete)
                {
                    timer.Stop();
                    dialog.apply.Content = state.count > 0 ? "タイムラインを作成" : "停止";
                    status.Text = state.limitReached ? $"録画上限に達しました。  {progress}"
                        : state.count > 0 ? $"受信終了  ·  {progress}" : "フレームを受信できませんでした。";
                    if (state.error != null) dialog.error.Text = state.error;
                }
                else
                    status.Text = state.count == 0 ? $"iPhoneからの接続を待機中（TCP {FaceCapture.DefaultReceivePort}）" : $"録画中  ·  {progress}";
            };
            dialog.apply.Click += (s, e) =>
            {
                if (capture != null)
                {
                    timer.Stop();
                    recorded = capture.Finish();
                    capture = null;
                    if (recorded != null) { dialog.DialogResult = true; return; }
                    address.IsEnabled = true;
                    address.Focus();
                    dialog.apply.Content = "録画開始";
                    status.Text = "";
                    dialog.error.Text = "受信がありません。iPhoneのIPv4、ローカルネットワークへのアクセス許可、PCのTCP受信設定を確認してください。";
                    return;
                }
                string host = address.Text.Trim();
                if (host.Split('.').Length != 4 || !IPAddress.TryParse(host, out var ip)
                    || ip.AddressFamily != AddressFamily.InterNetwork || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.Broadcast))
                {
                    dialog.error.Text = "iFacialMocapに表示されているiPhoneのIPv4アドレスを入力してください。";
                    address.Focus();
                    return;
                }
                try { capture = new FaceCapture(new IPEndPoint(ip, FaceCapture.PhonePort)); }
                catch (SocketException ex)
                {
                    dialog.error.Text = $"録画を開始できません。TCP {FaceCapture.DefaultReceivePort} を確認してください。\n{ex.Message}";
                    return;
                }
                address.IsEnabled = false;
                dialog.apply.Content = "停止して取り込む";
                dialog.error.Text = "";
                status.Text = "iPhoneからの接続を待機中…";
                timer.Start();
            };
            dialog.Loaded += (s, e) => address.Focus();
            dialog.Closed += (s, e) => { timer.Stop(); capture?.Dispose(); };
            return dialog.ShowDialog() == true ? recorded : null;
        }
        public static OutputSettings Output(Window owner, OutputSettings current)
        {
            var d = new EditorDialog(owner, "送信設定");
            d.Width = 438;
            var formats = d.Row("データ形式", new StackPanel());
            RadioButton Choice(string label, bool selected)
            {
                var button = new RadioButton
                {
                    Content = label, IsChecked = selected, GroupName = "OutputFormat",
                    Foreground = Drawing.Brush("#E8EFED"), Margin = new Thickness(0, 3, 0, 4)
                };
                formats.Children.Add(button);
                return button;
            }
            var standard = Choice("iFacialMocap（標準 v1）", !current.VtsTracking && !current.VtsDirect && !current.Version2);
            var version2 = Choice("iFacialMocap（v2）", !current.VtsTracking && !current.VtsDirect && current.Version2);
            var mobile = Choice("VTube Studio iPhone / VBridger", current.VtsTracking);
            var direct = Choice("VTube Studio（直接 API）", current.VtsDirect);
            var host = d.Row("送信先 IPv4", new TextBox { Text = current.Address.ToString() });
            var port = d.Row("送信先ポート", new TextBox { Text = current.Port.ToString() });
            var vtsPort = d.Row("待受ポート", new TextBox { Text = current.VtsPort.ToString() });
            var apiPort = d.Row("API ポート", new TextBox { Text = current.VtsApiPort.ToString() });
            var raw = d.Row("詳細パラメーター", new CheckBox
            {
                Content = "詳細入力（全66項目）をVTSに登録して送信", IsChecked = current.VtsApiRaw,
                Foreground = Drawing.Brush("#E8EFED"), VerticalAlignment = VerticalAlignment.Center
            });
            var fps = d.Row("送信頻度", new ComboBox { ItemsSource = new[] { "60 fps", "30 fps" }, SelectedIndex = current.Fps == 60 ? 0 : 1 });
            var autoConnect = d.Row("Vpoyo 連携", new CheckBox
            {
                Content = "送信開始時に自動接続", IsChecked = current.AutoConnectVpoyo,
                Foreground = Drawing.Brush("#E8EFED"), VerticalAlignment = VerticalAlignment.Center
            });
            autoConnect.IsEnabled = IPAddress.Loopback.Equals(current.Address);
            host.TextChanged += (s, e) =>
            {
                string address = host.Text.Trim();
                autoConnect.IsEnabled = address.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    || (IPAddress.TryParse(address, out var ip) && IPAddress.Loopback.Equals(ip));
            };
            var hint = new TextBlock
            {
                FontSize = 12, Foreground = Drawing.Brush("#A5B9B4"),
                Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap
            };
            d.fields.Children.Add(hint);
            void RefreshFormat()
            {
                bool vts = mobile.IsChecked == true;
                bool api = direct.IsChecked == true;
                foreach (var input in new Control[] { host, port, autoConnect })
                    ((FrameworkElement)input.Parent).Visibility = vts || api ? Visibility.Collapsed : Visibility.Visible;
                ((FrameworkElement)vtsPort.Parent).Visibility = vts ? Visibility.Visible : Visibility.Collapsed;
                foreach (var input in new Control[] { apiPort, raw })
                    ((FrameworkElement)input.Parent).Visibility = api ? Visibility.Visible : Visibility.Collapsed;
                hint.Text = api ? "同じPCのVTube StudioでプラグインAPIを有効にし、初回はPoseframeを許可します。詳細項目はVTSのモデル設定で割り当てられます。"
                    : vts
                    ? "同じPCのVBridgerで「VTube Studio」を選び、127.0.0.1 に接続します。"
                    : "同じPCで受ける場合は 127.0.0.1 を指定します。";
                d.error.Text = "";
            }
            RefreshFormat();
            foreach (var choice in new[] { standard, version2, mobile, direct })
                choice.Checked += (s, e) => RefreshFormat();
            OutputSettings result = null;
            d.apply.Click += (s, e) =>
            {
                int ParsePort(TextBox box) => int.TryParse(box.Text, out int value) && value >= 1 && value <= 65535 ? value : 0;
                int rate = fps.SelectedIndex == 0 ? 60 : 30;
                if (direct.IsChecked == true)
                {
                    int api = ParsePort(apiPort);
                    if (api == 0) { d.error.Text = "API ポートは 1〜65535 で指定してください。"; return; }
                    result = new OutputSettings(current.Address, current.Port, rate, current.Version2, current.AutoConnectVpoyo,
                        vtsPort: current.VtsPort, vtsDirect: true, vtsApiPort: api, vtsApiRaw: raw.IsChecked == true);
                }
                else if (mobile.IsChecked == true)
                {
                    int listenPort = ParsePort(vtsPort);
                    if (listenPort == 0) { d.error.Text = "待受ポートは 1〜65535 で指定してください。"; return; }
                    result = new OutputSettings(current.Address, current.Port, rate, current.Version2, current.AutoConnectVpoyo, true,
                        listenPort, vtsApiPort: current.VtsApiPort, vtsApiRaw: current.VtsApiRaw);
                }
                else
                {
                    string name = host.Text.Trim();
                    if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase)) name = "127.0.0.1";
                    int targetPort = ParsePort(port);
                    if (name.Split('.').Length != 4 || !IPAddress.TryParse(name, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || targetPort == 0)
                    { d.error.Text = "IPv4 アドレスと 1〜65535 のポートを入力してください。"; return; }
                    result = new OutputSettings(ip, targetPort, rate, version2.IsChecked == true, autoConnect.IsChecked == true,
                        vtsPort: current.VtsPort, vtsApiPort: current.VtsApiPort, vtsApiRaw: current.VtsApiRaw);
                }
                d.DialogResult = true;
            };
            d.Loaded += (s, e) => (current.VtsDirect ? direct : current.VtsTracking ? mobile : current.Version2 ? version2 : standard).Focus();
            return d.ShowDialog() == true ? result : null;
        }
        public static int? Length(Window owner, Clip clip)
        {
            var d = new EditorDialog(owner, "タイムラインの長さ");
            var seconds = d.Row("長さ（秒）", new TextBox { Text = (clip.Length / (double)Poseframe.Clip.Timebase).ToString("0.######", CultureInfo.InvariantCulture) });
            d.fields.Children.Add(new TextBlock { Text = "60 fps  ·  最後のキー " + clip.LastKey + " f", Foreground = Drawing.Brush("#A9BAB6"), Margin = new Thickness(0, 8, 0, 0) });
            int result = clip.Length;
            d.apply.Click += (s, e) =>
            {
                if (!double.TryParse(seconds.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || value <= 0 || value > 3600)
                { d.error.Text = "0 より大きく 3600 以下の秒数を入力してください。"; return; }
                int frames = (int)Math.Round(value * Poseframe.Clip.Timebase, MidpointRounding.AwayFromZero);
                if (frames < Math.Max(1, clip.LastKey)) { d.error.Text = "最後のキーと 1 フレーム以上を含む長さにしてください。"; return; }
                result = frames; d.DialogResult = true;
            };
            d.Loaded += (s, e) => { seconds.Focus(); seconds.SelectAll(); };
            return d.ShowDialog() == true ? (int?)result : null;
        }
    }
    internal static class Preferences
    {
        private static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Poseframe", "udp.txt");
        public static OutputSettings Read()
        {
            try
            {
                var lines = File.ReadAllLines(FileName);
                if (lines.Length == 4 || lines.Length == 5 || lines.Length == 7 || lines.Length == 10)
                    return new OutputSettings(IPAddress.Parse(lines[0]), int.Parse(lines[1]), int.Parse(lines[2]), bool.Parse(lines[3]),
                        lines.Length == 4 || bool.Parse(lines[4]), lines.Length >= 7 && bool.Parse(lines[5]),
                        lines.Length >= 7 ? int.Parse(lines[6]) : OutputSettings.DefaultVtsPort,
                        lines.Length == 10 && bool.Parse(lines[7]), lines.Length == 10 ? int.Parse(lines[8]) : OutputSettings.DefaultVtsApiPort,
                        lines.Length == 10 && bool.Parse(lines[9]));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException || e is OverflowException) { }
            return OutputSettings.Default;
        }
        public static void Write(OutputSettings settings)
        {
            string path = FileName; Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllLines(temp, new[]
                {
                    settings.Address.ToString(), settings.Port.ToString(), settings.Fps.ToString(), settings.Version2.ToString(),
                    settings.AutoConnectVpoyo.ToString(), settings.VtsTracking.ToString(), settings.VtsPort.ToString(),
                    settings.VtsDirect.ToString(), settings.VtsApiPort.ToString(), settings.VtsApiRaw.ToString()
                });
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
