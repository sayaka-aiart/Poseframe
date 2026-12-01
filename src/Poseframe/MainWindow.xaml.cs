using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Threading;
using System.Windows.Threading;

namespace Poseframe
{
    public partial class MainWindow : Window
    {
        private Clip clip = Poseframe.Clip.Greeting(), saved, gestureStart;
        private readonly List<Clip> undo = new List<Clip>(), redo = new List<Clip>();
        private readonly Transport transport;
        private readonly DispatcherTimer timer;
        private UdpOutput output;
        private VtsApiOutput apiOutput;
        private ExternalControlApi externalApi;
        private bool previewHasOverrides;
        private bool OutputActive => output != null || apiOutput != null;
        private OutputSettings settings = Preferences.Read();
        private Track track = Track.Face;
        private readonly string[] groups = { "よく使う", "すべて", "眼球回転" };
        private readonly List<Field> fields = new List<Field>();
        private readonly List<Button> tabs = new List<Button>();
        private readonly List<(Button button, Preset preset)> presetButtons = new List<(Button, Preset)>();
        private int frame = -1;
        private bool playing, looping, displaying, frameDirty;
        private string filePath, untitled = "あいさつ（作例）";
        private CancellationTokenSource vpoyoAttempt;
        private string vpoyoStatus;
        private DateTime lastNetworkUpdate = DateTime.MinValue;
        private static readonly string[] CurveNames = { "なめらか", "直線", "保持" };
        private static readonly string[] Quick = { "jawOpen", "mouthSmile_L", "mouthSmile_R", "eyeBlink_L", "eyeBlink_R", "browInnerUp" };
        private const string FileFilter = "Poseframe プロジェクト (*.poseframe.json)|*.poseframe.json|JSON ファイル (*.json)|*.json";
        private sealed class Field
        {
            public int Index; public Channel Channel; public Slider Slider; public TextBox Box; public bool Dirty;
        }
        public MainWindow()
        {
            InitializeComponent(); WindowTheme.DarkTitle(this);
            var area = SystemParameters.WorkArea;
            MinWidth = Math.Min(MinWidth, area.Width); MinHeight = Math.Min(MinHeight, area.Height);
            Width = Math.Min(Width, area.Width); Height = Math.Min(Height, area.Height);
            saved = clip; transport = new Transport(clip);
            foreach (var t in Channels.Tracks)
            {
                var b = new Button { Content = Channels.TrackNames[(int)t], Margin = new Thickness(0, 0, t == Track.Gaze ? 0 : 4, 0), FontSize = 13 };
                tabs.Add(b); TrackTabs.Children.Add(b); b.Click += (s, e) => SelectTrack(t);
            }
            Timeline.Picked += (t, f) => { transport.Seek(f); if (t != track) SelectTrack(t); else Refresh(true); };
            Timeline.KeyMoved += (t, from, to) => { transport.Seek(to); Apply(clip.Move(t, from, to)); };
            Timeline.ViewChanged += () => ZoomLabel.Text = ZoomText();
            FrameBox.TextChanged += (s, e) => { if (!displaying && FrameBox.IsKeyboardFocusWithin) frameDirty = true; };
            FrameBox.GotKeyboardFocus += (s, e) => FrameBox.SelectAll();
            MakeInspector(); Refresh(true); NetworkDisplay();
            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
            timer.Tick += (s, e) =>
            {
                Refresh();
                if ((DateTime.UtcNow - lastNetworkUpdate).TotalMilliseconds >= 200) NetworkDisplay();
            };
            Loaded += (s, e) =>
            {
                if (!string.IsNullOrEmpty(App.InitialProject))
                {
                    try { LoadFile(App.InitialProject); } catch (Exception ex) { Error(ex); }
                }
                timer.Start(); Timeline.Focus();
            };
            Closed += (s, e) => { timer.Stop(); externalApi?.Dispose(); StopSending(); };
        }
        private static void Active(Button b, bool active, string color = "#81E4C1")
        {
            b.Background = Drawing.Brush(active ? "#2B433D" : "#222D31");
            b.BorderBrush = Drawing.Brush(active ? color : "#394749");
            b.Foreground = Drawing.Brush(active ? color : "#D6E2DE");
        }
        private void SelectTrack(Track selected)
        {
            if (track != selected) { track = selected; MakeInspector(); }
            Refresh(true);
        }
        private void MakeInspector()
        {
            EndGesture(); displaying = true;
            try
            {
                for (int i = 0; i < tabs.Count; i++) Active(tabs[i], (int)track == i, Drawing.Lanes[i]);
                Presets.Children.Clear(); presetButtons.Clear();
                foreach (var preset in Channels.Presets[(int)track])
                {
                    var b = new Button { Content = preset.Name, Padding = new Thickness(9, 2, 9, 2), MinHeight = 25, Margin = new Thickness(0, 1, 4, 3) };
                    b.ToolTip = "現在位置の" + Channels.TrackNames[(int)track] + "に「" + preset.Name + "」を適用";
                    b.Click += (s, e) => SetPose(preset.Values);
                    Presets.Children.Add(b); presetButtons.Add((b, preset));
                }
                Parameters.Children.Clear(); fields.Clear();
                var channels = Channels.All[(int)track]; string group = groups[(int)track];
                var indices = group == "よく使う" ? Quick.Select(id => Channels.At(track, id)) :
                    Enumerable.Range(0, channels.Length).Where(i => group == "すべて" || group == channels[i].Group);
                GroupButton.Content = group + "  ▾";
                foreach (int i in indices) AddField(i, channels[i]);
                ParameterScroll.ScrollToTop();
            }
            finally { displaying = false; }
        }
        private void AddField(int index, Channel c)
        {
            var row = new Grid { Height = 34, ToolTip = c.Id };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(127) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.Children.Add(new TextBlock { Text = c.Label, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            var slider = new Slider { Minimum = c.Min, Maximum = c.Max, TickFrequency = c.Step, SmallChange = c.Step, LargeChange = Math.Max(c.Step, (c.Max - c.Min) * .05), IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 9, 0) };
            Grid.SetColumn(slider, 1); AutomationProperties.SetName(slider, c.Label); row.Children.Add(slider);
            var box = new TextBox { FontFamily = (System.Windows.Media.FontFamily)FindResource("Mono"), FontSize = 12, Height = 24, HorizontalContentAlignment = HorizontalAlignment.Right, ToolTip = c.Id };
            Grid.SetColumn(box, 2); AutomationProperties.SetName(box, c.Label + "の値"); row.Children.Add(box);
            var unit = new TextBlock { Text = c.Unit, FontSize = 10, Foreground = Drawing.Brush("#A3B5B0"), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(unit, 3); row.Children.Add(unit);
            var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Drawing.Brush("#2C383C"), Child = row }; Parameters.Children.Add(border);
            var f = new Field { Index = index, Channel = c, Slider = slider, Box = box }; fields.Add(f);
            slider.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((s, e) => { if (e.ChangedButton == MouseButton.Left) BeginGesture(); }), true);
            slider.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((s, e) => EndGesture()), true);
            slider.LostMouseCapture += (s, e) => EndGesture();
            slider.ValueChanged += (s, e) => { if (!displaying && !playing) SetValue(f, e.NewValue); };
            box.GotKeyboardFocus += (s, e) => box.SelectAll();
            box.TextChanged += (s, e) => { if (!displaying && box.IsKeyboardFocusWithin) f.Dirty = true; };
            box.LostKeyboardFocus += (s, e) => CommitField(f);
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { f.Dirty = false; Timeline.Focus(); Refresh(true); e.Handled = true; }
                else if (e.Key == Key.Enter) { CommitField(f); Timeline.Focus(); e.Handled = true; }
            };
        }
        private void CommitField(Field f)
        {
            if (!f.Dirty || displaying) return;
            f.Dirty = false;
            if (double.TryParse(f.Box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v))
                SetValue(f, v);
            else { Status.Text = "数値を入力してください。"; Refresh(true); }
            displaying = true;
            try { f.Box.Text = f.Channel.Format(clip.Sample(track, frame)[f.Index]); }
            finally { displaying = false; }
        }
        private void SetValue(Field f, double v)
        {
            var values = clip.Sample(track, frame); values[f.Index] = f.Channel.Snap(v); SetPose(values);
        }
        private void SetPose(double[] values)
        {
            if (playing) return;
            var curve = clip.KeyAt(track, frame)?.Curve ?? Curve.Smooth;
            Apply(clip.Put(track, frame, values, curve));
        }
        private void BeginGesture() { if (gestureStart == null) gestureStart = clip; }
        private void EndGesture() { gestureStart = null; }
        private void Apply(Clip next)
        {
            if (ReferenceEquals(clip, next)) { Refresh(true); return; }
            if (gestureStart == null || ReferenceEquals(gestureStart, clip))
            {
                undo.Add(clip); if (undo.Count > 100) undo.RemoveAt(0);
            }
            redo.Clear(); clip = next; transport.SetClip(clip); Refresh(true);
        }
        private void History(List<Clip> from, List<Clip> to)
        {
            CommitText(); EndGesture(); if (from.Count == 0) return;
            transport.Pause(); to.Add(clip); clip = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            transport.SetClip(clip); Refresh(true);
        }
        private static string TimeText(int f) => string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", f / 3600, f / 60 % 60, f % 60);
        private string ZoomText() => Math.Round(Timeline.ZoomLevel * 100).ToString(CultureInfo.InvariantCulture) + "%";
        private string ProjectTitle => filePath == null ? untitled :
            Path.GetFileName(filePath).EndsWith(".poseframe.json", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(filePath).Substring(0, Path.GetFileName(filePath).Length - 15) : Path.GetFileNameWithoutExtension(filePath);
        private void Refresh(bool force = false)
        {
            var s = transport.Read(); int f = (int)Math.Round(s.frame);
            bool hasOverrides = transport.Overrides.HasActive;
            if (!force && f == frame && playing == s.playing)
            {
                if (hasOverrides || previewHasOverrides) DisplayPreview(clip.Sample(f), hasOverrides);
                return;
            }
            frame = f; playing = s.playing; displaying = true;
            try
            {
                var pose = clip.Sample(frame); var values = pose[(int)track]; var key = clip.KeyAt(track, frame);
                DisplayPreview(hasOverrides ? pose.Select(valuesForTrack => (double[])valuesForTrack.Clone()).ToArray() : pose, hasOverrides);
                Timeline.Display(clip, track, frame, true);
                Timecode.Text = TimeText(frame); EndTime.Text = "/ " + TimeText(clip.Length);
                if (!frameDirty) FrameBox.Text = frame.ToString();
                ZoomLabel.Text = ZoomText();
                LengthButton.Content = "長さ  " + (clip.Length / 60.0).ToString("0.###", CultureInfo.InvariantCulture) + " 秒";
                PlayButton.Content = playing ? "Ⅱ 一時停止" : "▶ 再生"; Active(LoopButton, looping);
                AddKeyButton.IsEnabled = !playing && key == null; DeleteKeyButton.IsEnabled = !playing && key != null;
                CurveButton.IsEnabled = !playing && key != null; CurveButton.Content = (key == null ? "—" : CurveNames[(int)key.Curve]) + "  ▾";
                PreviousKey.IsEnabled = clip.Keys(track).Any(k => k.Frame < frame); NextKey.IsEnabled = clip.Keys(track).Any(k => k.Frame > frame);
                Parameters.IsEnabled = !playing; Presets.IsEnabled = !playing;
                foreach (var field in fields)
                {
                    double value = values[field.Index]; field.Slider.Value = field.Channel.Snap(value);
                    if (!field.Dirty) field.Box.Text = field.Channel.Format(value);
                }
                foreach (var b in presetButtons) Active(b.button, values.SequenceEqual(b.preset.Values), Drawing.Lanes[(int)track]);
                UndoButton.IsEnabled = undo.Count != 0; RedoButton.IsEnabled = redo.Count != 0;
                ProjectName.Text = ProjectTitle + (ReferenceEquals(clip, saved) ? "" : "  •");
                Title = ProjectName.Text + "  |  Poseframe";
            }
            finally { displaying = false; }
        }
        private void DisplayPreview(double[][] pose, bool hasOverrides)
        {
            if (hasOverrides) transport.Overrides.Apply(pose);
            Preview.Display(pose);
            HeadReadout.Text = string.Format(CultureInfo.InvariantCulture, "X {0,5:0.0}°    Y {1,5:0.0}°    Z {2,5:0.0}°",
                pose[1][0], pose[1][1], pose[1][2]);
            previewHasOverrides = hasOverrides;
        }
        private void ExternalApiClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (externalApi == null) externalApi = new ExternalControlApi(transport);
                else
                {
                    externalApi.Dispose();
                    externalApi = null;
                }
            }
            catch (Exception ex) { Error(new IOException($"外部APIを起動できません。ポート {ExternalControlApi.DefaultPort} を確認してください。\n" + ex.Message)); }
            NetworkDisplay();
            Refresh(true);
        }
        private void NetworkDisplay()
        {
            lastNetworkUpdate = DateTime.UtcNow;
            if (externalApi?.Error != null)
            {
                string apiError = externalApi.Error;
                externalApi.Dispose();
                externalApi = null;
                Error(new IOException("外部APIが停止しました。\n" + apiError));
            }
            bool externalActive = externalApi != null;
            bool overriding = externalActive && transport.Overrides.HasActive;
            ExternalApiButton.Content = !externalActive ? "外部API OFF" : overriding ? "外部API 適用中" : "外部API ON";
            ExternalApiButton.ToolTip = externalActive ? $"{externalApi.Address}  ·  クリックで停止と上書き解除"
                : $"クリックで同じPCからのHTTP制御を許可  ·  127.0.0.1:{ExternalControlApi.DefaultPort}";
            Active(ExternalApiButton, externalActive);
            string error = apiOutput?.Error ?? output?.Error;
            if (error != null)
            {
                StopSending();
                Status.Text = "送信エラー  " + error;
                Status.ToolTip = Status.Text;
            }
            bool active = OutputActive;
            bool waiting = output != null && settings.VtsTracking && output.Subscribers == 0;
            if (settings.VtsDirect)
                OutputState.Text = apiOutput == null ? "API 待機" : apiOutput.Count == 0 ? "API 接続中" : "API 送信中";
            else
                OutputState.Text = waiting ? "UDP 接続待ち" : active ? "UDP 送信中" : "UDP 待機";
            OutputLamp.Fill = Drawing.Brush(active ? "#81E4C1" : "#80918E");
            Destination.Text = settings.VtsDirect ? $"127.0.0.1:{settings.VtsApiPort}  ·  {settings.Fps} fps  ·  VTS API"
                : settings.VtsTracking
                ? $"127.0.0.1:{settings.VtsPort}  ·  {settings.Fps} fps  ·  VTS iPhone"
                : settings.Address + ":" + settings.Port + "  ·  " + settings.Fps + " fps  ·  " + (settings.Version2 ? "v2" : "v1");
            SendButton.Content = active ? "送信停止" : "送信開始"; Active(SendButton, active);
            SendButton.ToolTip = !active && settings.UsesVpoyoAutoConnect ? "UDPを送信し、同じPCのVpoyoに自動接続" : null;
            SettingsButton.IsEnabled = !active;
            if (apiOutput != null)
            {
                long sent = apiOutput.Count;
                Status.Text = sent == 0 ? apiOutput.Status : $"{apiOutput.Status}  ·  {sent:N0} フレーム送信";
                Status.ToolTip = Status.Text;
            }
            else if (output != null)
            {
                string count = output.Count.ToString("N0") + " パケット送信";
                Status.Text = waiting ? "VBridgerなどからの接続要求を待っています" : vpoyoStatus == null ? count : vpoyoStatus + "  ·  " + count;
                Status.ToolTip = Status.Text;
            }
        }
        private void StopSending()
        {
            if (!OutputActive) return;
            vpoyoAttempt?.Cancel();
            vpoyoAttempt = null;
            vpoyoStatus = null;
            apiOutput?.Dispose();
            apiOutput = null;
            output?.Dispose();
            output = null;
            Status.Text = "送信を停止しました。";
            Status.ToolTip = null;
        }
        private async void SendClick(object sender, RoutedEventArgs e)
        {
            CommitText();
            if (OutputActive)
            {
                StopSending();
                NetworkDisplay();
                return;
            }

            if (settings.VtsDirect)
            {
                apiOutput = new VtsApiOutput(transport, settings);
                NetworkDisplay();
                return;
            }

            output = new UdpOutput(transport, settings);
            if (!settings.UsesVpoyoAutoConnect)
            {
                NetworkDisplay();
                return;
            }

            using (var attempt = new CancellationTokenSource())
            {
                vpoyoAttempt = attempt;
                vpoyoStatus = "Vpoyo 接続確認中";
                NetworkDisplay();
                try
                {
                    string result = await VpoyoConnection.ConnectAsync(settings.Port, attempt.Token);
                    if (vpoyoAttempt == attempt) vpoyoStatus = result;
                }
                catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
                finally
                {
                    if (vpoyoAttempt == attempt)
                    {
                        vpoyoAttempt = null;
                        NetworkDisplay();
                    }
                }
            }
        }
        private void SettingsClick(object sender, RoutedEventArgs e)
        {
            var next = EditorDialog.Output(this, settings);
            if (next == null) return;
            settings = next; NetworkDisplay();
            try { Preferences.Write(next); } catch (Exception ex) { Status.Text = "設定はこの起動中のみ有効です。 " + ex.Message; }
        }
        private void CommitText() { if (Keyboard.FocusedElement is TextBox) Timeline.Focus(); }
        private void TogglePlay()
        {
            CommitText(); EndGesture(); if (transport.Read().playing) transport.Pause(); else transport.Play(); Refresh(true);
        }
        private void PlayClick(object s, RoutedEventArgs e) => TogglePlay();
        private void RewindClick(object s, RoutedEventArgs e) => Seek(0);
        private void Seek(int f) { CommitText(); transport.Seek(f); Refresh(true); }
        private void LoopClick(object s, RoutedEventArgs e) { looping = !looping; transport.SetLoop(looping); Refresh(true); }
        private void AddKeyClick(object s, RoutedEventArgs e) { if (!playing) SetPose(clip.Sample(track, frame)); }
        private void DeleteKeyClick(object s, RoutedEventArgs e) { if (!playing) Apply(clip.Remove(track, frame)); }
        private void UndoClick(object s, RoutedEventArgs e) => History(undo, redo);
        private void RedoClick(object s, RoutedEventArgs e) => History(redo, undo);
        private void ZoomInClick(object s, RoutedEventArgs e) => Timeline.Zoom(2, frame);
        private void ZoomOutClick(object s, RoutedEventArgs e) => Timeline.Zoom(.5, frame);
        private void LengthClick(object s, RoutedEventArgs e)
        {
            transport.Pause(); Refresh(true); var length = EditorDialog.Length(this, clip);
            if (length.HasValue) Apply(clip.Resize(length.Value));
        }
        private void PrevClick(object s, RoutedEventArgs e) { var k = clip.Keys(track).LastOrDefault(v => v.Frame < frame); if (k != null) Seek(k.Frame); }
        private void NextClick(object s, RoutedEventArgs e) { var k = clip.Keys(track).FirstOrDefault(v => v.Frame > frame); if (k != null) Seek(k.Frame); }
        private void FrameBoxKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Escape)
            { if (e.Key == Key.Escape) frameDirty = false; Timeline.Focus(); Refresh(true); e.Handled = true; }
        }
        private void FrameBoxLostFocus(object s, KeyboardFocusChangedEventArgs e)
        {
            if (!frameDirty) return; frameDirty = false;
            if (int.TryParse(FrameBox.Text, out int f)) transport.Seek(f); else Status.Text = "位置にはフレーム番号を入力してください。";
            Refresh(true);
        }
        private static void Menu(Button owner, IEnumerable<(string label, Action act)> choices)
        {
            var menu = new ContextMenu { PlacementTarget = owner, Placement = PlacementMode.Bottom };
            foreach (var choice in choices)
            {
                var item = new MenuItem { Header = choice.label };
                item.Click += (s, e) => choice.act(); menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        private void GroupMenuClick(object s, RoutedEventArgs e)
        {
            var choices = Channels.All[(int)track].Select(c => c.Group).Distinct().Concat(new[] { "すべて" });
            if (track == Track.Face) choices = new[] { "よく使う" }.Concat(choices);
            Menu(GroupButton, choices.Select(g => (g, (Action)(() => { groups[(int)track] = g; MakeInspector(); Refresh(true); }))));
        }
        private void CurveMenuClick(object s, RoutedEventArgs e)
        {
            var key = clip.KeyAt(track, frame); if (key == null) return;
            Menu(CurveButton, Enum.GetValues(typeof(Curve)).Cast<Curve>().Select(c => (CurveNames[(int)c], (Action)(() => Apply(clip.Put(track, frame, key.Values, c))))));
        }
        private void FileMenuClick(object s, RoutedEventArgs e) => Menu((Button)s, new (string, Action)[] {
            ("名前を付けて保存…",()=>Save(true)),("作例「あいさつ」を開く",()=>{if(CanReplace()) Replace(Poseframe.Clip.Greeting(),null,"あいさつ（作例）");}) });
        private void Replace(Clip next, string path, string name, bool isSaved = true)
        {
            StopSending(); transport.Seek(0); clip = next; saved = isSaved ? next : null; filePath = path; untitled = name;
            transport.Overrides.Clear();
            undo.Clear(); redo.Clear(); EndGesture(); frameDirty = false; track = Track.Face;
            transport.SetClip(clip); Timeline.Fit(); MakeInspector(); Status.Text = ""; Refresh(true); NetworkDisplay();
        }
        private bool CanReplace()
        {
            CommitText();
            if (ReferenceEquals(clip, saved)) return true;
            var result = MessageBox.Show(this, "「" + ProjectTitle + "」の変更を保存しますか？", "プロジェクトの変更", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return result == MessageBoxResult.No || (result == MessageBoxResult.Yes && Save(false));
        }
        private void NewClick(object s, RoutedEventArgs e) { if (CanReplace()) Replace(new Clip(), null, "無題"); }
        private void RecordClick(object s, RoutedEventArgs e)
        {
            if (!CanReplace()) return;
            var recorded = EditorDialog.Record(this);
            if (recorded == null) return;
            Replace(recorded, null, "iFacialMocap 録画", isSaved: false);
            Status.Text = "録画を取り込みました。保存でプロジェクトを書き出せます。";
        }
        private void LoadFile(string path) { var loaded = ProjectFile.Load(path); Replace(loaded, Path.GetFullPath(path), null); }
        private void OpenClick(object s, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = FileFilter, Title = "プロジェクトを開く" };
            if (dlg.ShowDialog(this) != true || !CanReplace()) return;
            try { LoadFile(dlg.FileName); } catch (Exception ex) { Error(ex); }
        }
        private bool Save(bool asNew)
        {
            CommitText(); string path = filePath;
            if (asNew || path == null)
            {
                var dlg = new SaveFileDialog
                {
                    Filter = FileFilter,
                    DefaultExt = ".poseframe.json",
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName = (filePath == null && untitled == "あいさつ（作例）" ? "あいさつ" : ProjectTitle) + ".poseframe.json",
                    Title = "プロジェクトを保存"
                };
                if (dlg.ShowDialog(this) != true) return false; path = dlg.FileName;
            }
            try { ProjectFile.Save(path, clip); filePath = path; saved = clip; Status.Text = "保存しました。"; Refresh(true); return true; }
            catch (Exception ex) { Error(ex); return false; }
        }
        private void SaveClick(object s, RoutedEventArgs e) => Save(false);
        private void Error(Exception ex) => MessageBox.Show(this, ex.GetBaseException().Message, "Poseframe", MessageBoxButton.OK, MessageBoxImage.Warning);
        private void WindowClosing(object s, CancelEventArgs e) { if (!CanReplace()) e.Cancel = true; }
        private void WindowKeyDown(object s, KeyEventArgs e)
        {
            if (transport == null) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.S) { Save((Keyboard.Modifiers & ModifierKeys.Shift) != 0); e.Handled = true; return; }
            if (e.OriginalSource is TextBox || Keyboard.FocusedElement is TextBox) return;
            if (ctrl && e.Key == Key.Z) { if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) History(redo, undo); else History(undo, redo); }
            else if (ctrl && e.Key == Key.Y) History(redo, undo);
            else if (ctrl && e.Key == Key.O) OpenClick(s, null);
            else if (ctrl && e.Key == Key.N) NewClick(s, null);
            else if (ctrl) return;
            else if (e.Key == Key.Space && !e.IsRepeat) TogglePlay();
            else if (e.Key == Key.K) AddKeyClick(s, null);
            else if (e.Key == Key.Delete) DeleteKeyClick(s, null);
            else if (e.Key == Key.Home) Seek(0);
            else if (e.Key == Key.End) Seek(clip.Length);
            else if (Keyboard.FocusedElement is Slider) return;
            else if (e.Key == Key.Left) Seek(frame - 1);
            else if (e.Key == Key.Right) Seek(frame + 1);
            else return;
            e.Handled = true;
        }
    }
}
