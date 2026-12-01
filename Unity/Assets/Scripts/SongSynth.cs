using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

[Serializable]
public sealed class ChartNote
{
    /// <summary>Beat number from the start of the audio (quarter notes, may be fractional).</summary>
    public float beat;
    /// <summary>Where the enemy arrives: 0 = upper left, 1 = upper right, 2 = lower left, 3 = lower right.</summary>
    public int pos;
}

[Serializable]
public sealed class Chart
{
    public string title = "Untitled";
    public string artist = "";
    public string audio = "song.wav";
    public float bpm = 120f;
    /// <summary>Seconds from the start of the audio to beat 0.</summary>
    public float offset;
    public ChartNote[] notes = new ChartNote[0];

    [NonSerialized] public AudioClip clip;
    [NonSerialized] public string folder;
}

/// <summary>
/// Synthesizes the soundtrack from code (no audio assets) and builds a matching chart.
/// A song is a string with one letter per bar: i = intro, b = build, A = main, k = break,
/// B = peak, o = outro.
/// </summary>
public static class SongSynth
{
    public const int Rate = 44100;

    static readonly int[][] ProgressionA = { new[] { 0, 3, 7 }, new[] { -4, 0, 3 }, new[] { 3, 7, 10 }, new[] { -2, 2, 5 } };
    static readonly int[][] ProgressionB = { new[] { 5, 8, 12 }, new[] { -4, 0, 3 }, new[] { 0, 3, 7 }, new[] { -2, 2, 5 } };
    static readonly int[] MinorPentatonic = { 0, 3, 5, 7, 10, 12, 15, 17 };

    public static AudioClip ToClip(string name, float[] samples)
    {
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    public static float[] Render(string sections, float bpm, int rootMidi, int seed, float tailSeconds)
    {
        int bars = sections.Length;
        int beatLength = (int)Math.Round(60.0 / bpm * Rate);
        int barLength = beatLength * 4;
        int total = bars * barLength + (int)(tailSeconds * Rate);
        float[] drums = new float[total], music = new float[total], echo = new float[total];
        var random = new System.Random(seed);
        uint noise = (uint)(seed * 7919 + 12345);
        int leadStep = 3;

        for (int bar = 0; bar < bars; bar++)
        {
            char s = sections[bar];
            int[] chord = (s == 'B' ? ProgressionB : ProgressionA)[(bar / 2) % 4];
            int at = bar * barLength;
            bool kick = s == 'b' || s == 'A' || s == 'B';
            bool snare = s == 'A' || s == 'B';
            bool bass = s == 'A' || s == 'B';

            foreach (int tone in chord)
                Pad(music, at, barLength + beatLength / 2, Frequency(rootMidi + 12 + tone), s == 'o' || s == 'i' ? 0.05f : 0.038f);

            for (int beat = 0; beat < 4; beat++)
            {
                int beatAt = at + beat * beatLength;
                if (kick) Kick(drums, beatAt, 0.85f);
                if (snare && (beat == 1 || beat == 3)) Snare(drums, beatAt, 0.5f, ref noise);
                if (s == 'b' || s == 'A') Hat(drums, beatAt + beatLength / 2, 0.16f, 0.05f, ref noise);
                if (s == 'B')
                    for (int q = 0; q < 4; q++)
                        Hat(drums, beatAt + q * beatLength / 4, q == 2 ? 0.17f : 0.09f, q == 2 ? 0.08f : 0.03f, ref noise);
            }
            // Snare roll into whatever follows a break.
            if (s == 'k' && bar + 1 < bars && sections[bar + 1] != 'k')
                for (int q = 0; q < 16; q++) Snare(drums, at + q * beatLength / 4, 0.12f + q * 0.022f, ref noise);

            if (bass)
                for (int e = 0; e < 8; e++)
                {
                    int octave = s == 'B' && e % 2 == 1 ? 12 : 0;
                    Bass(music, at + e * beatLength / 2, (int)(beatLength * 0.46f), Frequency(rootMidi - 12 + chord[0] + octave), 0.3f);
                }

            if (s != 'o')
            {
                float level = s == 'i' || s == 'k' ? 0.05f : 0.075f;
                for (int q = 0; q < 16; q++)
                {
                    int step = q % 8;
                    int tone = step == 0 ? chord[0] : step == 1 ? chord[1] : step == 2 ? chord[2] : step == 3 ? chord[0] + 12
                             : step == 4 ? chord[2] : step == 5 ? chord[1] : step == 6 ? chord[0] + 12 : chord[1];
                    if ((s == 'i' || s == 'k') && q % 2 == 1) continue;
                    Pluck(echo, at + q * beatLength / 4, (int)(beatLength * 0.5f), Frequency(rootMidi + 12 + tone), level);
                }
            }

            if (s == 'B')
                for (int e = 0; e < 8; e++)
                {
                    if (random.NextDouble() < 0.25) continue;
                    leadStep = Mathf.Clamp(leadStep + random.Next(-2, 3), 0, MinorPentatonic.Length - 1);
                    int length = random.NextDouble() < 0.3 ? beatLength : beatLength / 2;
                    Lead(echo, at + e * beatLength / 2, length, Frequency(rootMidi + 24 + MinorPentatonic[leadStep]), 0.085f);
                }

            // Side-chain: duck the music under each kick.
            if (kick)
                for (int beat = 0; beat < 4; beat++)
                {
                    int beatAt = at + beat * beatLength;
                    for (int i = 0; i < beatLength && beatAt + i < total; i++)
                    {
                        float gain = 1f - 0.55f * (float)Math.Exp(-i / (double)Rate * 9.0);
                        music[beatAt + i] *= gain;
                    }
                }
        }

        // Dotted-eighth feedback delay on the plucks and lead.
        int delay = (int)(beatLength * 0.75f);
        for (int i = delay; i < total; i++) echo[i] += echo[i - delay] * 0.4f;

        float[] output = new float[total];
        float peak = 0.0001f;
        for (int i = 0; i < total; i++)
        {
            float v = (float)Math.Tanh((drums[i] + music[i] + echo[i]) * 1.25);
            output[i] = v;
            if (Math.Abs(v) > peak) peak = Math.Abs(v);
        }
        float normalize = 0.9f / peak;
        for (int i = 0; i < total; i++) output[i] *= normalize;
        return output;
    }

    static double Frequency(int midi) { return 440.0 * Math.Pow(2.0, (midi - 69) / 12.0); }

    static float Noise(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xFFFFFF) / 8388608f - 1f;
    }

    static void Kick(float[] buffer, int at, float amp)
    {
        int n = (int)(0.3f * Rate);
        double phase = 0;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            double t = i / (double)Rate;
            phase += (44.0 + 115.0 * Math.Exp(-t * 30.0)) / Rate;
            buffer[at + i] += (float)(Math.Sin(phase * 2 * Math.PI) * Math.Exp(-t * 9.0)) * amp;
        }
    }

    static void Snare(float[] buffer, int at, float amp, ref uint noise)
    {
        int n = (int)(0.18f * Rate);
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            double t = i / (double)Rate;
            float body = (float)(Math.Sin(t * 2 * Math.PI * 190.0) * Math.Exp(-t * 32.0)) * 0.6f;
            buffer[at + i] += (Noise(ref noise) * (float)Math.Exp(-t * 24.0) * 0.7f + body) * amp;
        }
    }

    static void Hat(float[] buffer, int at, float amp, float length, ref uint noise)
    {
        int n = (int)(length * Rate);
        float previous = 0f;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            float r = Noise(ref noise);
            buffer[at + i] += (r - previous) * 0.5f * (1f - i / (float)n) * amp;
            previous = r;
        }
    }

    static void Bass(float[] buffer, int at, int n, double frequency, float amp)
    {
        double phase = 0, step = frequency / Rate;
        float low = 0f;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            float t = i / (float)Rate;
            phase += step;
            float saw = (float)(phase - Math.Floor(phase)) * 2f - 1f;
            low += (saw - low) * (0.05f + 0.3f * (float)Math.Exp(-t * 16.0));
            float envelope = Math.Min(1f, i / 120f) * Math.Min(1f, (n - i) / 400f);
            buffer[at + i] += low * envelope * amp;
        }
    }

    static void Pluck(float[] buffer, int at, int n, double frequency, float amp)
    {
        double phase = 0, step = frequency / Rate;
        float low = 0f;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            float t = i / (float)Rate;
            phase += step;
            float f = (float)(phase - Math.Floor(phase));
            float wave = (f < 0.3f ? 1f : -1f) * 0.5f + (f * 2f - 1f) * 0.5f;
            low += (wave - low) * 0.4f;
            buffer[at + i] += low * (float)Math.Exp(-t * 9.0) * Math.Min(1f, i / 60f) * amp;
        }
    }

    static void Pad(float[] buffer, int at, int n, double frequency, float amp)
    {
        double p1 = 0, p2 = 0.33, p3 = 0.66;
        double s1 = frequency / Rate, s2 = frequency * 1.005 / Rate, s3 = frequency * 0.995 / Rate;
        float low = 0f;
        float attack = Rate * 0.25f, release = Rate * 0.4f;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            p1 += s1; p2 += s2; p3 += s3;
            float saw = (float)((p1 - Math.Floor(p1)) + (p2 - Math.Floor(p2)) + (p3 - Math.Floor(p3))) * 0.667f - 1f;
            low += (saw - low) * 0.07f;
            float envelope = Math.Min(1f, i / attack) * Math.Min(1f, (n - i) / release);
            buffer[at + i] += low * envelope * amp;
        }
    }

    static void Lead(float[] buffer, int at, int n, double frequency, float amp)
    {
        double phase = 0;
        for (int i = 0; i < n && at + i < buffer.Length; i++)
        {
            float t = i / (float)Rate;
            double vibrato = 1.0 + 0.006 * Math.Sin(t * 2 * Math.PI * 5.5);
            phase += frequency * vibrato / Rate;
            float f = (float)(phase - Math.Floor(phase));
            float wave = (float)Math.Sin(phase * 2 * Math.PI) * 0.7f + (f * 2f - 1f) * 0.3f;
            float envelope = Math.Min(1f, i / 200f) * Math.Min(1f, (n - i) / 900f) * (0.6f + 0.4f * (float)Math.Exp(-t * 5.0));
            buffer[at + i] += wave * envelope * amp;
        }
    }

    // ---- charts ----

    /// <summary>
    /// Builds a chart for the four strike points (0 = upper left, 1 = upper right,
    /// 2 = lower left, 3 = lower right). It mostly alternates sides so swings flow, and on
    /// accents sends a pair down one side for a single vertical slash.
    /// </summary>
    public static Chart BuildChart(string sections, float bpm, int seed, string title)
    {
        var random = new System.Random(seed);
        var notes = new List<ChartNote>();
        int last = 1;
        float lastBeat = -10f;
        for (int bar = 0; bar < sections.Length; bar++)
        {
            char s = sections[bar];
            float[] beats;
            if (s == 'i') beats = bar >= 2 ? new[] { 0f } : new float[0];
            else if (s == 'b') beats = new[] { 0f, 2f };
            else if (s == 'A') beats = bar % 4 == 3 ? new[] { 0f, 1f, 2f, 3f, 3.5f } : new[] { 0f, 1f, 2f, 3f };
            else if (s == 'k') beats = new[] { 0f, 2f };
            else if (s == 'B') beats = bar % 2 == 1 ? new[] { 0f, 1f, 1.5f, 2f, 3f, 3.5f } : new[] { 0f, 1f, 2f, 3f };
            else beats = new float[0];

            foreach (float b in beats)
            {
                float beat = bar * 4 + b;
                // Thin the chart to about 70%: every bar keeps its downbeat, the rest are
                // dropped at random.
                if (b != 0f && random.NextDouble() < 0.4) continue;
                bool pair = s == 'k' || (s == 'B' && b == 0f && bar % 2 == 0);
                bool quick = beat - lastBeat <= 0.5f;
                int side = last % 2, row = last / 2;
                if (pair)
                {
                    // Upper and lower on the same side: one vertical slash takes both.
                    side = 1 - side;
                    notes.Add(new ChartNote { beat = beat, pos = side });
                    notes.Add(new ChartNote { beat = beat, pos = side + 2 });
                    last = side + 2;
                }
                else
                {
                    // Quick follow-ups stay at the same height on the other side (a straight
                    // sweep across). Otherwise usually switch sides, sometimes only height.
                    if (quick) side = 1 - side;
                    else if (random.NextDouble() < 0.75) { side = 1 - side; if (random.NextDouble() < 0.5) row = 1 - row; }
                    else row = 1 - row;
                    // Ease in: the intro only uses the two upper points.
                    if (s == 'i') row = 0;
                    last = row * 2 + side;
                    notes.Add(new ChartNote { beat = beat, pos = last });
                }
                lastBeat = beat;
            }
        }
        return new Chart { title = title, artist = "LINK SYNTH", bpm = bpm, offset = 0f, notes = notes.ToArray() };
    }

    /// <summary>
    /// Makes a chart playable with a swung phone: keeps at most one hit (a single note, or a
    /// same-beat pair) every <paramref name="gap"/> beats, and alternates sides between close
    /// single notes so each swing returns the blade toward the next target. A gap of 0
    /// returns the chart unchanged.
    /// </summary>
    public static ChartNote[] Thin(ChartNote[] notes, float gap)
    {
        var sorted = new List<ChartNote>(notes ?? new ChartNote[0]);
        sorted.Sort((a, b) => a.beat.CompareTo(b.beat));
        if (gap <= 0f) return sorted.ToArray();
        var kept = new List<ChartNote>();
        float last = float.NegativeInfinity;
        int lastSide = -1;
        for (int i = 0; i < sorted.Count;)
        {
            float beat = sorted[i].beat;
            int j = i;
            while (j < sorted.Count && Mathf.Abs(sorted[j].beat - beat) < 0.01f) j++;
            if (beat - last >= gap - 0.01f)
            {
                if (j - i == 1)
                {
                    int pos = ((sorted[i].pos % 4) + 4) % 4;
                    if (pos % 2 == lastSide && beat - last <= gap * 1.5f) pos ^= 1;
                    kept.Add(new ChartNote { beat = beat, pos = pos });
                    lastSide = pos % 2;
                }
                else
                {
                    for (int k = i; k < j; k++) kept.Add(sorted[k]);
                    lastSide = -1;
                }
                last = beat;
            }
            i = j;
        }
        return kept.ToArray();
    }

    /// <summary>Folder next to the game where players drop their own songs.</summary>
    public static string ChartsRoot
    {
        get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Charts")); }
    }

    /// <summary>Writes the built-in song as an editable example (copy it; edits to _template itself are overwritten).</summary>
    public static void WriteTemplate(Chart chart, float[] audio)
    {
        try
        {
            string folder = Path.Combine(ChartsRoot, "_template");
            Directory.CreateDirectory(folder);
            // The built-in example is always refreshed so it matches the current game.
            File.WriteAllText(Path.Combine(folder, "chart.json"), ToJson(chart), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(ChartsRoot, "README.txt"), TemplateReadme, new UTF8Encoding(true));
            if (!File.Exists(Path.Combine(folder, "song.wav"))) WriteWav(Path.Combine(folder, "song.wav"), audio);
        }
        catch (Exception e) { Debug.LogWarning("Could not write the chart template: " + e.Message); }
    }

    const string TemplateReadme =
        "PHASE BLADE の自作譜面\r\n" +
        "====================\r\n\r\n" +
        "このフォルダーに「曲名のフォルダー」を作り、wav と chart.json を入れると、\r\n" +
        "PHASE BLADE の開始画面で曲を切り替えて遊べます（スマホの「SONG」ボタン / PC の Tab キー）。\r\n" +
        "_template は内蔵曲の書き出しです（起動のたびに上書きされます）。コピーして名前を変え、編集してください。\r\n" +
        "「_」で始まるフォルダーは読み込まれません。\r\n\r\n" +
        "chart.json の項目\r\n" +
        "  title, artist : 表示名\r\n" +
        "  audio         : 同じフォルダーにある wav ファイル名（PCM 16bit 推奨）\r\n" +
        "  bpm           : テンポ\r\n" +
        "  offset        : 音声の先頭から 0 拍目までの秒数\r\n" +
        "  notes         : 敵が到達するタイミングの配列\r\n" +
        "    beat  : 何拍目か（4分音符単位。0.5 = 8分、0.25 = 16分）\r\n" +
        "    pos   : 到達する位置。0 = 左上、1 = 右上、2 = 左下、3 = 右下\r\n\r\n" +
        "コツ: 同じ beat に同じ側の上下（0 と 2、または 1 と 3）を置くと、縦の一振りで両断できます。\r\n" +
        "難易度: HARD は書いたとおり。NORMAL は2拍、EASY は4拍より詰まったノーツを間引きます。\r\n";

    static string ToJson(Chart chart)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"title\": ").Append(Quote(chart.title)).Append(",\n");
        sb.Append("  \"artist\": ").Append(Quote(chart.artist)).Append(",\n");
        sb.Append("  \"audio\": ").Append(Quote(chart.audio)).Append(",\n");
        sb.Append("  \"bpm\": ").Append(chart.bpm.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("  \"offset\": ").Append(chart.offset.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        sb.Append("  \"notes\": [\n");
        for (int i = 0; i < chart.notes.Length; i++)
        {
            ChartNote n = chart.notes[i];
            sb.Append("    {\"beat\": ").Append(n.beat.ToString(CultureInfo.InvariantCulture))
              .Append(", \"pos\": ").Append(n.pos).Append(i + 1 < chart.notes.Length ? "},\n" : "}\n");
        }
        sb.Append("  ]\n}\n");
        return sb.ToString();
    }

    static string Quote(string text)
    {
        return "\"" + (text ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    static void WriteWav(string path, float[] samples)
    {
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            int dataBytes = samples.Length * 2;
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);          // PCM
            writer.Write((short)1);          // mono
            writer.Write(Rate);
            writer.Write(Rate * 2);          // byte rate
            writer.Write((short)2);          // block align
            writer.Write((short)16);         // bits per sample
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
            foreach (float sample in samples) writer.Write((short)(Mathf.Clamp(sample, -1f, 1f) * 32767f));
        }
    }

    /// <summary>Player-made charts: every sub-folder of Charts (not starting with "_") holding a chart.json.</summary>
    public static List<Chart> FindCharts()
    {
        var charts = new List<Chart>();
        try
        {
            if (!Directory.Exists(ChartsRoot)) return charts;
            foreach (string folder in Directory.GetDirectories(ChartsRoot))
            {
                if (Path.GetFileName(folder).StartsWith("_")) continue;
                string file = Path.Combine(folder, "chart.json");
                if (!File.Exists(file)) continue;
                try
                {
                    Chart chart = JsonUtility.FromJson<Chart>(File.ReadAllText(file));
                    if (chart == null || chart.notes == null || chart.bpm <= 0f) continue;
                    chart.folder = folder;
                    charts.Add(chart);
                }
                catch (Exception e) { Debug.LogWarning("Skipping chart " + file + ": " + e.Message); }
            }
        }
        catch (Exception e) { Debug.LogWarning("Could not scan charts: " + e.Message); }
        return charts;
    }
}
