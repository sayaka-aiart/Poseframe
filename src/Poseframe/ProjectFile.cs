using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Poseframe
{
    public static class ProjectFile
    {
        private const int MaxFileSize = 32 * 1024 * 1024;
        [DataContract]
        private sealed class Document
        {
            [DataMember(Name = "version", Order = 0, IsRequired = true)] public int Version;
            [DataMember(Name = "lengthFrames", Order = 1, IsRequired = true)] public int Length;
            [DataMember(Name = "keys", Order = 2, IsRequired = true)] public List<Entry> Keys;
        }
        [DataContract]
        private sealed class Entry
        {
            [DataMember(Name = "track", Order = 0, IsRequired = true)] public string Track;
            [DataMember(Name = "frame", Order = 1, IsRequired = true)] public int Frame;
            [DataMember(Name = "curve", Order = 2, IsRequired = true)] public string Curve;
            [DataMember(Name = "values", Order = 3, IsRequired = true)] public Dictionary<string, double> Values;
        }
        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(Document),
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true, MaxItemsInObjectGraph = 4000000 });
        public static void Save(string path, Clip clip)
        {
            var doc = new Document { Version = 1, Length = clip.Length, Keys = new List<Entry>() };
            foreach (var track in Channels.Tracks)
                foreach (var key in clip.Keys(track))
                {
                    var values = new Dictionary<string, double>();
                    var channels = Channels.All[(int)track];
                    for (int c = 0; c < channels.Length; c++)
                        if (key.Values[c] != 0) values[channels[c].Id] = key.Values[c];
                    doc.Keys.Add(new Entry { Track = track.ToString(), Frame = key.Frame, Curve = key.Curve.ToString(), Values = values });
                }
            path = Path.GetFullPath(path);
            string temp = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var json = JsonReaderWriterFactory.CreateJsonWriter(file, Encoding.UTF8, false, true, "  "))
                        Serializer().WriteObject(json, doc);
                    if (file.Length > MaxFileSize) throw new InvalidDataException("プロジェクトが保存上限の 32 MB を超えています。");
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static Clip Load(string path)
        {
            Document doc;
            using (var file = File.OpenRead(path))
            {
                if (file.Length > MaxFileSize) throw new InvalidDataException("ファイルが大きすぎます。");
                doc = (Document)Serializer().ReadObject(file);
            }
            if (doc == null || doc.Version != 1 || doc.Keys == null) throw new InvalidDataException("対応していないプロジェクト形式です。");
            if (doc.Length < 1 || doc.Length > Clip.MaxFrames) throw new InvalidDataException("タイムラインの長さが範囲外です。");
            var seen = new HashSet<(Track, int)>();
            var lanes = Channels.Tracks.Select(t => new List<Keyframe>()).ToArray();
            foreach (var entry in doc.Keys)
            {
                if (entry == null || !Enum.TryParse(entry.Track, out Track track) || !Enum.IsDefined(typeof(Track), track)
                    || !Enum.TryParse(entry.Curve, out Curve curve) || !Enum.IsDefined(typeof(Curve), curve) || entry.Values == null
                    || entry.Frame < 0 || entry.Frame > doc.Length || !seen.Add((track, entry.Frame)))
                    throw new InvalidDataException("キーのトラック・位置・補間が不正です。");
                var values = Channels.Neutral(track);
                var channels = Channels.All[(int)track];
                foreach (var pair in entry.Values)
                {
                    int c = Array.FindIndex(channels, ch => ch.Id == pair.Key);
                    if (c < 0 || double.IsNaN(pair.Value) || double.IsInfinity(pair.Value) || pair.Value < channels[c].Min || pair.Value > channels[c].Max)
                        throw new InvalidDataException("チャンネルの値が不正です: " + pair.Key);
                    values[c] = pair.Value;
                }
                lanes[(int)track].Add(new Keyframe(entry.Frame, curve, values));
            }
            return new Clip(doc.Length, lanes.Select(l => l.OrderBy(k => k.Frame).ToArray()).ToArray());
        }
    }
}
