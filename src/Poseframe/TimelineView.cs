using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using static Poseframe.Drawing;

namespace Poseframe
{
    public sealed class TimelineView : FrameworkElement
    {
        private const double Left = 105, Right = 28, Ruler = 23;
        private Clip clip;
        private Track selected;
        private int frame, viewStart, span, dragFrom = -1, dragTo;
        private Track dragTrack;
        private bool pan, scrub;
        private Point origin;
        private int panStart;
        public event Action<Track, int> Picked;
        public event Action<Track, int, int> KeyMoved;
        public event Action ViewChanged;
        public double ZoomLevel => clip == null || span == 0 ? 1 : clip.Length / (double)span;
        private double PlotWidth => Math.Max(1, ActualWidth - Left - Right);
        private double LaneHeight => Math.Max(1, (ActualHeight - Ruler) / 3);
        public TimelineView()
        {
            ToolTip = "クリックで移動、◆をドラッグで移動。Ctrl＋ホイールで拡大、拡大中はホイールで横移動。";
            Cursor = Cursors.Cross;
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
        public void Display(Clip next, Track track, int current, bool follow)
        {
            bool changed = clip != next || selected != track || frame != current;
            if (clip == null || clip.Length != next.Length)
            { viewStart = 0; span = next.Length; changed = true; }
            clip = next; selected = track; frame = current;
            if (follow && (frame < viewStart || frame > viewStart + span))
            { viewStart = Clamp(frame - span / 6, 0, clip.Length - span); changed = true; }
            if (changed) InvalidateVisual();
        }
        public void Fit()
        {
            if (clip == null) return;
            span = clip.Length; viewStart = 0; InvalidateVisual(); ViewChanged?.Invoke();
        }
        public void Zoom(double factor, int at)
        {
            if (clip == null) return;
            at = Clamp(at, viewStart, viewStart + span);
            double fraction = (at - viewStart) / (double)span;
            span = Clamp((int)Math.Round(span / factor), Math.Min(12, clip.Length), clip.Length);
            viewStart = Clamp(at - (int)Math.Round(span * fraction), 0, clip.Length - span);
            InvalidateVisual(); ViewChanged?.Invoke();
        }
        private static int Clamp(int v, int a, int b) => Math.Max(a, Math.Min(b, v));
        private double X(double f) => Left + (f - viewStart) * PlotWidth / Math.Max(1, span);
        private int FrameAt(double x) => Clamp((int)Math.Round(viewStart + (x - Left) * span / PlotWidth), viewStart, viewStart + span);
        private Track LaneAt(double y) => (Track)Clamp((int)((y - Ruler) / LaneHeight), 0, 2);
        private double LaneY(Track t) => Ruler + ((int)t + .5) * LaneHeight;
        private int HitKey(Track track, Point p)
        {
            if (Math.Abs(p.Y - LaneY(track)) > 11) return -1;
            var keys = clip.Keys(track);
            int i = Poseframe.Clip.LowerBound(keys, FrameAt(p.X));
            double best = 8; int hit = -1;
            for (int k = Math.Max(0, i - 1); k <= Math.Min(keys.Length - 1, i + 1); k++)
            {
                double d = Math.Abs(p.X - X(keys[k].Frame));
                if (d < best) { hit = keys[k].Frame; best = d; }
            }
            return hit;
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (w < Left + Right || h < Ruler || clip == null) return;
            dc.DrawRectangle(Brush("#141C20"), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(Brush("#1E282C"), null, new Rect(0, 0, w, Ruler));
            Label(dc, "トラック", 14, 3, 11, "#A6B6B5", dpi);
            foreach (var t in Channels.Tracks)
            {
                double top = Ruler + (int)t * LaneHeight, y = LaneY(t);
                if (t == selected) dc.DrawRectangle(Brush("#1B2E2C"), null, new Rect(0, top, w, LaneHeight));
                dc.DrawLine(Pen("#2E3B3D"), new Point(0, top), new Point(w, top));
                dc.DrawRoundedRectangle(Brush(Lanes[(int)t]), null, new Rect(13, y - 6, 3, 12), 1, 1);
                Label(dc, Channels.TrackNames[(int)t], 24, y - 9, 13, "#D8E5E1", dpi);
                Label(dc, clip.Keys(t).Length.ToString(), 75, y - 6, 10, "#A6B3B3", dpi, true);
            }
            dc.DrawLine(Pen("#364344"), new Point(Left - 9, 0), new Point(Left - 9, h));
            int[] intervals = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 18000, 36000, 72000 };
            int major = intervals[intervals.Length - 1];
            foreach (int n in intervals) if (n * PlotWidth / span >= 64) { major = n; break; }
            int minor = major >= 5 && major % 5 == 0 ? major / 5 : major % 2 == 0 ? major / 2 : major;
            for (int f = ((viewStart + minor - 1) / minor) * minor; f <= viewStart + span; f += minor)
            {
                double x = X(f);
                bool main = f % major == 0;
                dc.DrawLine(Pen(main ? "#354445" : "#293539"), new Point(x, main ? Ruler - 6 : Ruler - 3), new Point(x, main ? h : Ruler));
                if (main)
                {
                    string time = major >= 15 ? (f / 60.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "s" : f.ToString() + "f";
                    Label(dc, time, Math.Min(x + 3, w - 29), 2, 10, "#A9BAB7", dpi, true);
                }
            }
            foreach (var t in Channels.Tracks)
            {
                var keys = clip.Keys(t); double y = LaneY(t);
                if (keys.Length > 1)
                {
                    double a = Math.Max(Left, X(keys[0].Frame)), b = Math.Min(w - Right, X(keys[keys.Length - 1].Frame));
                    if (b > a) { dc.PushOpacity(.37); dc.DrawLine(Pen(Lanes[(int)t], 1.3), new Point(a, y), new Point(b, y)); dc.Pop(); }
                }
                int start = Poseframe.Clip.LowerBound(keys, viewStart);
                for (int k = start; k < keys.Length && keys[k].Frame <= viewStart + span; k++)
                {
                    int f = keys[k].Frame;
                    if (dragFrom == f && dragTrack == t && dragTo != f) dc.PushOpacity(.3);
                    Diamond(dc, X(f), y, t, t == selected && frame == f);
                    if (dragFrom == f && dragTrack == t && dragTo != f) dc.Pop();
                }
            }
            if (dragFrom >= 0 && dragTo != dragFrom) Diamond(dc, X(dragTo), LaneY(dragTrack), dragTrack, true);
            if (frame >= viewStart && frame <= viewStart + span)
            {
                double x = X(frame);
                dc.DrawLine(Pen("#C1F8E4", 1.25), new Point(x, Ruler - 3), new Point(x, h));
                dc.DrawGeometry(Brush("#B3F1D7"), null, Path(new[] { new Point(x - 4, Ruler - 8), new Point(x + 4, Ruler - 8), new Point(x + 4, Ruler - 3), new Point(x, Ruler + 1), new Point(x - 4, Ruler - 3) }));
            }
        }
        private static void Diamond(DrawingContext dc, double x, double y, Track t, bool active)
        {
            double r = active ? 6 : 4.5;
            dc.DrawGeometry(Brush(Lanes[(int)t]), Pen(active ? "#F4FFF9" : "#132122", active ? 1.5 : 1),
                Path(new[] { new Point(x, y - r), new Point(x + r, y), new Point(x, y + r), new Point(x - r, y) }));
        }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e); if (clip == null) return;
            origin = e.GetPosition(this); Focus();
            if (e.ChangedButton == MouseButton.Middle)
            { pan = true; panStart = viewStart; CaptureMouse(); e.Handled = true; return; }
            if (e.ChangedButton != MouseButton.Left) return;
            var t = origin.Y < Ruler ? selected : LaneAt(origin.Y);
            if (origin.X < Left - 9) { Picked?.Invoke(t, frame); return; }
            dragTrack = t;
            dragFrom = origin.Y >= Ruler ? HitKey(t, origin) : -1;
            dragTo = dragFrom; scrub = dragFrom < 0;
            CaptureMouse();
            Picked?.Invoke(t, dragFrom >= 0 ? dragFrom : FrameAt(origin.X));
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (!IsMouseCaptured || clip == null) return;
            var p = e.GetPosition(this);
            if (pan)
            { viewStart = Clamp(panStart - (int)Math.Round((p.X - origin.X) * span / PlotWidth), 0, clip.Length - span); InvalidateVisual(); return; }
            if (dragFrom >= 0)
            {
                int f = FrameAt(p.X);
                if (f == dragFrom || clip.KeyAt(dragTrack, f) == null) dragTo = f;
                InvalidateVisual();
            }
            else if (scrub) Picked?.Invoke(dragTrack, FrameAt(p.X));
        }
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e); if (!IsMouseCaptured) return;
            int from = dragFrom, to = dragTo; var track = dragTrack;
            ReleaseMouseCapture();
            if (from >= 0 && to != from) KeyMoved?.Invoke(track, from, to);
            e.Handled = true;
        }
        protected override void OnLostMouseCapture(MouseEventArgs e)
        { base.OnLostMouseCapture(e); dragFrom = -1; pan = scrub = false; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e); if (clip == null) return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Zoom(e.Delta > 0 ? 2 : .5, FrameAt(e.GetPosition(this).X));
            else viewStart = Clamp(viewStart - Math.Sign(e.Delta) * Math.Max(1, span / 7), 0, clip.Length - span);
            InvalidateVisual(); e.Handled = true;
        }
    }
}
