using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Poseframe
{
    internal readonly struct OverrideChannel
    {
        public readonly Track Track;
        public readonly int Index;
        public readonly double Value;

        public OverrideChannel(Track track, int index, double value)
        {
            Track = track;
            Index = index;
            Value = value;
        }
    }

    internal sealed class PoseOverrides
    {
        private sealed class Cue
        {
            public string Id;
            public int Priority, FadeIn, FadeOut;
            public double Started, ReleaseAt, StartWeight, ReleaseWeight;
            public OverrideChannel[] Channels;

            public double Weight(double now)
            {
                if (now >= ReleaseAt)
                    return FadeOut == 0 ? 0 : ReleaseWeight * Smooth(1 - (now - ReleaseAt) / FadeOut);
                if (FadeIn == 0) return 1;
                return StartWeight + (1 - StartWeight) * Smooth((now - Started) / FadeIn);
            }

            private static double Smooth(double value)
            {
                double amount = Math.Max(0, Math.Min(1, value));
                return amount * amount * (3 - 2 * amount);
            }
        }

        private const int MaxCues = 32;
        private readonly object gate = new object();
        private readonly List<Cue> cues = new List<Cue>();
        private readonly Func<double> milliseconds;

        public PoseOverrides(Func<double> milliseconds = null)
        {
            var clock = Stopwatch.StartNew();
            this.milliseconds = milliseconds ?? (() => clock.Elapsed.TotalMilliseconds);
        }

        public bool Put(string id, int priority, int duration, int fadeIn, int fadeOut, OverrideChannel[] channels)
        {
            lock (gate)
            {
                double now = milliseconds();
                RemoveExpired(now);
                int previousIndex = cues.FindIndex(c => c.Id == id);
                if (previousIndex == -1 && cues.Count == MaxCues) return false;
                double weight = 0;
                if (previousIndex >= 0)
                {
                    weight = cues[previousIndex].Weight(now);
                    cues.RemoveAt(previousIndex);
                }
                var cue = new Cue
                {
                    Id = id, Priority = priority, FadeIn = fadeIn, FadeOut = fadeOut,
                    Started = now, ReleaseAt = now + duration, StartWeight = weight, ReleaseWeight = 1,
                    Channels = channels
                };
                int next = cues.FindIndex(c => c.Priority > priority);
                if (next < 0) cues.Add(cue);
                else cues.Insert(next, cue);
                return true;
            }
        }

        public bool Release(string id)
        {
            lock (gate)
            {
                double now = milliseconds();
                RemoveExpired(now);
                int index = cues.FindIndex(c => c.Id == id);
                if (index < 0) return false;
                var cue = cues[index];
                if (now < cue.ReleaseAt)
                {
                    cue.ReleaseWeight = cue.Weight(now);
                    cue.ReleaseAt = now;
                    if (cue.FadeOut == 0 || cue.ReleaseWeight == 0) cues.RemoveAt(index);
                }
                return true;
            }
        }

        public void Clear()
        {
            lock (gate) cues.Clear();
        }

        public bool HasActive
        {
            get
            {
                lock (gate)
                {
                    RemoveExpired(milliseconds());
                    return cues.Count > 0;
                }
            }
        }

        public object[] Status()
        {
            lock (gate)
            {
                double now = milliseconds();
                RemoveExpired(now);
                return cues.Select(c => (object)new
                {
                    id = c.Id, priority = c.Priority, channels = c.Channels.Length,
                    remainingMs = Math.Max(0, (int)Math.Ceiling(c.ReleaseAt + c.FadeOut - now))
                }).ToArray();
            }
        }

        public void Apply(double[][] pose)
        {
            lock (gate)
            {
                double now = milliseconds();
                RemoveExpired(now);
                foreach (var cue in cues)
                {
                    double weight = cue.Weight(now);
                    foreach (var channel in cue.Channels)
                    {
                        var values = pose[(int)channel.Track];
                        values[channel.Index] += (channel.Value - values[channel.Index]) * weight;
                    }
                }
            }
        }

        private void RemoveExpired(double now) => cues.RemoveAll(c => now >= c.ReleaseAt + c.FadeOut);
    }
}
