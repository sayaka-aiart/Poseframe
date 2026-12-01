using System;
using System.Collections.Generic;
using System.Linq;

namespace Poseframe
{
    public enum Track { Face, Head, Gaze }
    public enum Curve { Smooth, Linear, Hold }

    public sealed class Channel
    {
        public readonly string Id, Label, Group, Unit;
        public readonly double Min, Max, Step;
        public Channel(string id, string label, string group, double min = 0, double max = 100, double step = 1, string unit = "%")
        { Id = id; Label = label; Group = group; Min = min; Max = max; Step = step; Unit = unit; }
        public double Snap(double value) => Math.Max(Min, Math.Min(Max, Math.Round(value / Step, MidpointRounding.AwayFromZero) * Step));
        public string Format(double value) => value.ToString(Step < 0.01 ? "0.000" : Step < 1 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture);
    }

    public sealed class Preset
    {
        public readonly string Name;
        public readonly double[] Values;
        public Preset(string name, double[] values) { Name = name; Values = values; }
    }

    public static class Channels
    {
        public static readonly Track[] Tracks = { Track.Face, Track.Head, Track.Gaze };
        public static readonly string[] TrackNames = { "表情", "頭部", "視線" };
        public static readonly Channel[][] All = Build();
        private static readonly Dictionary<string, int>[] Index = All.Select(list => list.Select((ch, i) => new { ch.Id, i }).ToDictionary(c => c.Id, c => c.i)).ToArray();
        internal static readonly int CheekPuff = At(Track.Face, "cheekPuff");
        internal static readonly int CheekPuffLeft = At(Track.Face, "cheekPuff_L");
        internal static readonly int CheekPuffRight = At(Track.Face, "cheekPuff_R");
        internal static readonly int[] StandardFaceIndices = Enumerable.Range(0, All[(int)Track.Face].Length)
            .Where(i => i != CheekPuffLeft && i != CheekPuffRight).ToArray();
        public static readonly Preset[][] Presets = BuildPresets();

        internal static double SideCheekPuff(double[] face, int side) => Math.Max(face[CheekPuff], face[side]);
        internal static double StandardFaceValue(double[] face, int index) => index == CheekPuff
            ? (SideCheekPuff(face, CheekPuffLeft) + SideCheekPuff(face, CheekPuffRight)) / 2
            : face[index];

        public static int At(Track track, string id) => Index[(int)track][id];
        internal static bool TryAt(Track track, string id, out int index) => Index[(int)track].TryGetValue(id, out index);
        public static double[] Neutral(Track track) => new double[All[(int)track].Length];
        public static double[] Values(Track track, params (string id, double value)[] settings)
        {
            var values = Neutral(track);
            foreach (var setting in settings) values[At(track, setting.id)] = setting.value;
            return values;
        }

        private static Channel[][] Build()
        {
            var face = new List<Channel>();
            var head = new List<Channel>();
            var gaze = new List<Channel>();
            void Single(string id, string label, string group) => face.Add(new Channel(id, label, group));
            void Pair(List<Channel> target, string id, string label, string group)
            {
                target.Add(new Channel(id + "_L", label + "・左", group));
                target.Add(new Channel(id + "_R", label + "・右", group));
            }
            Single("jawOpen", "あごを開く", "口・あご");
            Pair(face, "mouthSmile", "口角を上げる", "口・あご");
            Pair(face, "eyeBlink", "まぶたを閉じる", "目・眉");
            Single("browInnerUp", "眉頭を上げる", "目・眉");
            Pair(face, "browDown", "眉を下げる", "目・眉");
            Pair(face, "browOuterUp", "眉尻を上げる", "目・眉");
            Pair(face, "eyeSquint", "目を細める", "目・眉");
            Pair(face, "eyeWide", "目を見開く", "目・眉");
            Single("cheekPuff", "両頬をふくらます", "頬・鼻");
            Pair(face, "cheekPuff", "頬をふくらます", "頬・鼻");
            Pair(face, "cheekSquint", "頬を上げる", "頬・鼻");
            Pair(face, "noseSneer", "鼻にしわを寄せる", "頬・鼻");
            Single("jawForward", "あごを前へ", "口・あご");
            Single("jawLeft", "あごを左へ", "口・あご");
            Single("jawRight", "あごを右へ", "口・あご");
            Single("mouthClose", "唇を閉じる", "口・あご");
            Single("mouthFunnel", "口を丸める", "口・あご");
            Single("mouthPucker", "唇をすぼめる", "口・あご");
            Single("mouthLeft", "口を左へ", "口・あご");
            Single("mouthRight", "口を右へ", "口・あご");
            Pair(face, "mouthFrown", "口角を下げる", "口・あご");
            Pair(face, "mouthDimple", "えくぼを作る", "口・あご");
            Pair(face, "mouthStretch", "口を横に引く", "口・あご");
            Single("mouthRollLower", "下唇を巻き込む", "口・あご");
            Single("mouthRollUpper", "上唇を巻き込む", "口・あご");
            Single("mouthShrugLower", "下唇を持ち上げる", "口・あご");
            Single("mouthShrugUpper", "上唇を持ち上げる", "口・あご");
            Pair(face, "mouthPress", "唇を押し合わせる", "口・あご");
            Pair(face, "mouthLowerDown", "下唇を下げる", "口・あご");
            Pair(face, "mouthUpperUp", "上唇を上げる", "口・あご");
            Single("tongueOut", "舌を出す", "口・あご");

            foreach (var c in new[] { ("rx", "うなずき X"), ("ry", "左右を向く Y"), ("rz", "首をかしげる Z") })
                head.Add(new Channel(c.Item1, c.Item2, "回転", -180, 180, 0.1, "°"));
            foreach (var c in new[] { ("tx", "左右 X"), ("ty", "上下 Y"), ("tz", "前後 Z") })
                head.Add(new Channel(c.Item1, c.Item2, "位置", -1, 1, 0.001, "m"));

            foreach (var side in new[] { ("left", "左目"), ("right", "右目") })
                foreach (var axis in new[] { ("X", "上下 X"), ("Y", "左右 Y"), ("Z", "ひねり Z") })
                    gaze.Add(new Channel(side.Item1 + axis.Item1, side.Item2 + "・" + axis.Item2, "眼球回転", -90, 90, 0.1, "°"));
            foreach (var dir in new[] { ("Up", "上を見る"), ("Down", "下を見る"), ("In", "内側を見る"), ("Out", "外側を見る") })
                Pair(gaze, "eyeLook" + dir.Item1, dir.Item2, "視線シェイプ");
            return new[] { face.ToArray(), head.ToArray(), gaze.ToArray() };
        }

        private static Preset[][] BuildPresets()
        {
            Preset F(string name, params (string, double)[] values) => new Preset(name, Values(Track.Face, values));
            Preset H(string name, params (string, double)[] values) => new Preset(name, Values(Track.Head, values));
            Preset G(string name, params (string, double)[] values) => new Preset(name, Values(Track.Gaze, values));
            return new[] {
                new[] { F("無表情"), F("笑顔", ("mouthSmile_L",85),("mouthSmile_R",85),("cheekSquint_L",36),("cheekSquint_R",36),("eyeSquint_L",20),("eyeSquint_R",20),("jawOpen",14)),
                    F("まばたき", ("eyeBlink_L",100),("eyeBlink_R",100)), F("驚き", ("jawOpen",70),("browInnerUp",85),("browOuterUp_L",65),("browOuterUp_R",65),("eyeWide_L",75),("eyeWide_R",75)),
                    F("怒り", ("browDown_L",80),("browDown_R",80),("mouthFrown_L",50),("mouthFrown_R",50),("noseSneer_L",30),("noseSneer_R",30)), F("ウインク", ("eyeBlink_L",100),("mouthSmile_L",70),("mouthSmile_R",38)) },
                new[] { H("正面"), H("うなずく", ("rx",18)), H("左を向く", ("ry",25)), H("右を向く", ("ry",-25)), H("首をかしげる", ("rz",12)) },
                new[] { G("正面"), G("左を見る", ("leftY",18),("rightY",18),("eyeLookOut_L",55),("eyeLookIn_R",55)), G("右を見る", ("leftY",-18),("rightY",-18),("eyeLookIn_L",55),("eyeLookOut_R",55)),
                    G("上を見る", ("leftX",-14),("rightX",-14),("eyeLookUp_L",55),("eyeLookUp_R",55)), G("下を見る", ("leftX",14),("rightX",14),("eyeLookDown_L",55),("eyeLookDown_R",55)) }
            };
        }
    }
}
