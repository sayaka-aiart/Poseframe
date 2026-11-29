using System;
using System.Linq;

namespace Poseframe
{
    public sealed class Keyframe
    {
        public int Frame { get; }
        public Curve Curve { get; }
        internal double[] Values { get; }
        public Keyframe(int frame, Curve curve, double[] values)
        { Frame = frame; Curve = curve; Values = (double[])values.Clone(); }
    }

    public sealed class Clip
    {
        public const int Timebase = 60;
        public const int MaxFrames = 3600 * Timebase;
        public int Length { get; }
        private readonly Keyframe[][] lanes;
        public Clip(int length = 6 * Timebase) : this(length, Channels.Tracks.Select(t => Array.Empty<Keyframe>()).ToArray()) { }
        internal Clip(int length, Keyframe[][] tracks)
        {
            if (length < 1 || length > MaxFrames) throw new ArgumentOutOfRangeException(nameof(length));
            Length = length; lanes = tracks;
        }
        internal Keyframe[] Keys(Track track) => lanes[(int)track];
        public int LastKey => lanes.Max(l => l.Length == 0 ? 0 : l[l.Length - 1].Frame);
        internal static int LowerBound(Keyframe[] keys, double frame)
        {
            int lo = 0, hi = keys.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (keys[mid].Frame < frame) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
        public Keyframe KeyAt(Track track, int frame)
        {
            var keys = Keys(track);
            int i = LowerBound(keys, frame);
            return i < keys.Length && keys[i].Frame == frame ? keys[i] : null;
        }
        public double[] Sample(Track track, double frame)
        {
            var keys = Keys(track);
            frame = Math.Max(0, Math.Min(Length, frame));
            int end = LowerBound(keys, frame);
            if (keys.Length == 0) return Channels.Neutral(track);
            if (end == keys.Length || keys[end].Frame == frame)
                return (double[])keys[Math.Min(end, keys.Length - 1)].Values.Clone();
            var previous = end > 0 ? keys[end - 1] : null;
            var next = keys[end];
            var values = previous == null ? Channels.Neutral(track) : (double[])previous.Values.Clone();
            int start = previous?.Frame ?? 0;
            double t = (frame - start) / (next.Frame - start);
            switch (previous?.Curve ?? Curve.Smooth)
            {
                case Curve.Hold: return values;
                case Curve.Smooth: t = t * t * (3 - 2 * t); break;
            }
            for (int i = 0; i < values.Length; i++) values[i] += (next.Values[i] - values[i]) * t;
            return values;
        }
        public double[][] Sample(double frame) => new[] { Sample(Track.Face, frame), Sample(Track.Head, frame), Sample(Track.Gaze, frame) };

        private Clip WithLane(Track track, Keyframe[] keys)
        {
            var tracks = (Keyframe[][])lanes.Clone();
            tracks[(int)track] = keys;
            return new Clip(Length, tracks);
        }
        public Clip Put(Track track, int frame, double[] values, Curve curve)
        {
            if (frame < 0 || frame > Length || !Enum.IsDefined(typeof(Curve), curve)) throw new ArgumentOutOfRangeException();
            var channels = Channels.All[(int)track];
            if (values.Length != channels.Length) throw new ArgumentException("チャンネル数が一致しません。");
            for (int c = 0; c < channels.Length; c++)
                if (double.IsNaN(values[c]) || double.IsInfinity(values[c]) || values[c] < channels[c].Min || values[c] > channels[c].Max)
                    throw new ArgumentOutOfRangeException(channels[c].Id);
            var keys = Keys(track);
            int i = LowerBound(keys, frame);
            bool replace = i < keys.Length && keys[i].Frame == frame;
            if (replace && keys[i].Curve == curve && keys[i].Values.SequenceEqual(values)) return this;
            var updated = new Keyframe[keys.Length + (replace ? 0 : 1)];
            Array.Copy(keys, updated, i);
            updated[i] = new Keyframe(frame, curve, values);
            int tail = i + (replace ? 1 : 0);
            Array.Copy(keys, tail, updated, i + 1, keys.Length - tail);
            return WithLane(track, updated);
        }
        public Clip Remove(Track track, int frame)
        {
            var keys = Keys(track);
            int i = LowerBound(keys, frame);
            if (i == keys.Length || keys[i].Frame != frame) return this;
            var updated = new Keyframe[keys.Length - 1];
            Array.Copy(keys, updated, i);
            Array.Copy(keys, i + 1, updated, i, keys.Length - i - 1);
            return WithLane(track, updated);
        }
        public Clip Move(Track track, int from, int to)
        {
            var key = KeyAt(track, from);
            if (key == null || from == to || to < 0 || to > Length || KeyAt(track, to) != null) return this;
            return Remove(track, from).Put(track, to, key.Values, key.Curve);
        }
        public Clip Resize(int length)
        {
            if (length < LastKey) throw new ArgumentException("最後のキーより短くできません。");
            return length == Length ? this : new Clip(length, lanes);
        }
        public static Clip Greeting()
        {
            var clip = new Clip();
            void Set(Track track, int frame, double[] v) => clip = clip.Put(track, frame, v, Curve.Smooth);
            var smile = Channels.Presets[0][1].Values;
            var blink = (double[])smile.Clone();
            blink[Channels.At(Track.Face, "eyeBlink_L")] = blink[Channels.At(Track.Face, "eyeBlink_R")] = 100;
            Set(Track.Face, 0, Channels.Neutral(Track.Face));
            Set(Track.Face, 56, smile); Set(Track.Face, 115, smile); Set(Track.Face, 122, blink); Set(Track.Face, 131, smile);
            Set(Track.Face, 274, smile); Set(Track.Face, 350, Channels.Neutral(Track.Face));
            Set(Track.Head, 0, Channels.Neutral(Track.Head));
            Set(Track.Head, 54, Channels.Values(Track.Head, ("ry", 12), ("rz", -5)));
            Set(Track.Head, 108, Channels.Values(Track.Head, ("rx", 17), ("ry", 8)));
            Set(Track.Head, 154, Channels.Values(Track.Head, ("rx", -4), ("ry", 8), ("rz", 5)));
            Set(Track.Head, 242, Channels.Values(Track.Head, ("ry", -14), ("rz", 4)));
            Set(Track.Head, 350, Channels.Neutral(Track.Head));
            Set(Track.Gaze, 0, Channels.Neutral(Track.Gaze));
            Set(Track.Gaze, 54, Channels.Presets[2][1].Values);
            Set(Track.Gaze, 133, Channels.Neutral(Track.Gaze));
            Set(Track.Gaze, 242, Channels.Presets[2][2].Values);
            Set(Track.Gaze, 330, Channels.Neutral(Track.Gaze));
            return clip;
        }
    }
}
