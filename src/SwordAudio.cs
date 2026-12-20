using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SwordImmortal
{
    internal static class SwordAudio
    {
        private static readonly string[] Steps =
        {
            "step01", "step02", "step03", "step04", "step05", "step06",
            "step07", "step08", "step09", "step10", "step11", "step12"
        };

        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static readonly AudioSource[] Voices = new AudioSource[14];
        private static GameObject _root;
        private static bool _reported;
        private static int _lastStep = -1;
        private static double _nextHit, _nextFreeze, _nextWall;

        public static void PlayMount() { Play("mount", .24f); }
        public static void PlayUnmount() { Play("unmount", .19f); }
        public static void PlayQiNormal() { PlayQiNormal(0); }
        public static void PlayQiNormal(int stage)
        {
            if (stage == 1) Play("qiv5_1", .29f);
            else if (stage == 2) Play("qiv5_2", .34f);
            else Play("qiv5_0", .26f);
        }

        public static void PlayQi() { PlayQiNormal(); }
        public static void PlayQiHit() { PlayLimited("hit", .19f, .055, ref _nextHit); }
        public static void PlayChargeFull() { Play("full", .30f); }
        public static void PlayHeaven() { Play("heaven", .48f, true); }
        public static void PlayUltimateBuild()
        {
            Play("ult_build3", .39f, true);
            // 提前缓存，避免首次划天和坠剑时同步读盘推迟落点。
            GetClip("ult_cut3");
            GetClip("ult_drop3");
        }

        public static void PlayUltimateCut() { Play("ult_cut3", .43f, true); }
        public static void PlayUltimateDrop() { Play("ult_drop3", .51f, true); }
        public static void PlayWallCrush() { PlayLimited("wall", .26f, .14, ref _nextWall); }
        public static void PlayFreeze() { PlayLimited("freeze", .066f, .16, ref _nextFreeze); }

        public static void PlayChargeStart()
        {
            _lastStep = -1;
            Play("charge", .17f);
        }

        public static void PlayChargeStep(float progress)
        {
            int step = Mathf.Clamp(Mathf.FloorToInt(progress * Steps.Length), 0, Steps.Length - 1);
            if (step <= _lastStep) return;
            _lastStep = step;
            Play(Steps[step], .073f + step * .003f);
        }

        // 同一击波及多只怪物时合并反馈，不随游戏慢动作拉长冷却。
        private static void PlayLimited(string name, float level, double interval, ref double next)
        {
            double now = AudioSettings.dspTime;
            if (now < next && next - now <= interval) return;
            next = now + interval;
            Play(name, level);
        }

        private static void Play(string name, float level, bool heaven = false)
        {
            try
            {
                AudioClip clip = GetClip(name);
                if (clip == null) return;
                if (_root == null)
                {
                    _root = new GameObject("SwordImmortal_Audio");
                    UnityEngine.Object.DontDestroyOnLoad(_root);
                }

                // 前两路预留给天门斩；只用空闲声源，绝不截断已有尾音。
                int first = heaven ? 0 : 2;
                int end = heaven ? 2 : Voices.Length;
                int slot = -1;
                float used = 0f;
                for (int i = 0; i < Voices.Length; i++)
                {
                    AudioSource active = Voices[i];
                    if (active == null || !active.isPlaying)
                    {
                        if (slot < 0 && i >= first && i < end) slot = i;
                        continue;
                    }
                    // 坠剑从 4.75 秒起播，2.25 秒后落地；片内 4 秒、4.5 秒后峰值低于 50%、25%。
                    // 仅释放混音预算，不动正在播放的声源。
                    float gain = active.volume;
                    if (i < 2 && active.clip != null && active.clip.name == "ult_drop3")
                    {
                        float elapsed = active.time;
                        if (elapsed >= 4.5f) gain *= .25f;
                        else if (elapsed >= 4f) gain *= .5f;
                    }
                    used += gain;
                }

                // 划天的后半段与坠剑重叠，普通反馈不能占用坠剑的峰值余量。
                if (slot < 0) return;
                level = Mathf.Min(level, (heaven ? 1.08f : .60f) - used);
                if (level < .015f) return;

                AudioSource voice = Voices[slot];
                if (voice == null)
                {
                    voice = _root.AddComponent<AudioSource>();
                    voice.playOnAwake = false;
                    voice.spatialBlend = 0f;
                    voice.loop = false;
                    Voices[slot] = voice;
                }
                voice.volume = level;
                voice.clip = clip;
                voice.Play();
            }
            catch (Exception e)
            {
                if (_reported) return;
                _reported = true;
                Debug.LogWarning("[SwordImmortal] 音效播放失败：" + e.Message);
            }
        }

        private static AudioClip GetClip(string name)
        {
            // 缺失或损坏也缓存为 null，只报一次；Unity 回收的有效资源则允许重载。
            AudioClip clip;
            if (Clips.TryGetValue(name, out clip) && (ReferenceEquals(clip, null) || clip != null))
                return clip;

            try
            {
                string dir = Path.GetDirectoryName(typeof(SwordAudio).Assembly.Location);
                string path = Path.Combine(dir, "SwordImmortalAssets", "audio", name + ".wav");
                clip = LoadWave(path, name);
            }
            catch (Exception e)
            {
                clip = null;
                Debug.LogWarning("[SwordImmortal] 跳过音效 " + name + "：" + e.Message);
            }
            Clips[name] = clip;
            return clip;
        }

        private static AudioClip LoadWave(string path, string name)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 44 || stream.Length > 8 * 1024 * 1024 ||
                    reader.ReadUInt32() != 0x46464952) throw new InvalidDataException("RIFF");
                long end = 8L + reader.ReadUInt32();
                if (end > stream.Length || reader.ReadUInt32() != 0x45564157)
                    throw new InvalidDataException("WAVE");

                // 遍历 RIFF 子块，跳过元数据及奇数字节填充，不假设固定 44 字节头。
                int channels = 0, rate = 0, size = 0;
                long start = 0;
                while (stream.Position + 8 <= end)
                {
                    uint id = reader.ReadUInt32();
                    int length = reader.ReadInt32();
                    long next = stream.Position + length + (length & 1);
                    if (length < 0 || next > end) throw new InvalidDataException("chunk");
                    if (id == 0x20746D66) // fmt
                    {
                        if (length < 16 || reader.ReadUInt16() != 1) throw new InvalidDataException("PCM");
                        channels = reader.ReadUInt16();
                        rate = reader.ReadInt32();
                        if ((channels != 1 && channels != 2) || (rate != 44100 && rate != 48000) ||
                            reader.ReadInt32() != rate * channels * 2 ||
                            reader.ReadUInt16() != channels * 2 || reader.ReadUInt16() != 16)
                            throw new InvalidDataException("PCM16");
                    }
                    else if (id == 0x61746164) // data
                    {
                        start = stream.Position;
                        size = length;
                    }
                    stream.Position = next;
                }
                if (channels == 0 || size == 0 || size % (channels * 2) != 0)
                    throw new InvalidDataException("data");

                stream.Position = start;
                byte[] raw = reader.ReadBytes(size);
                if (raw.Length != size) throw new EndOfStreamException();
                float[] samples = new float[size / 2];
                for (int i = 0, j = 0; i < samples.Length; i++, j += 2)
                    samples[i] = unchecked((short)(raw[j] | (raw[j + 1] << 8))) / 32768f;

                AudioClip clip = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
                try
                {
                    if (clip == null || !clip.SetData(samples, 0)) throw new InvalidDataException("SetData");
                    return clip;
                }
                catch
                {
                    if (clip != null) UnityEngine.Object.Destroy(clip);
                    throw;
                }
            }
        }
    }
}
