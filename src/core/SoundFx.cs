using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;

namespace MeshDos
{
    /// <summary>PC-speaker style square-wave jingles, synthesised once into memory and played without blocking.</summary>
    public sealed class SoundFx : ISound
    {
        const int Rate = 22050;
        const double Volume = 0.16;            // fraction of full scale
        const double EdgeMs = 4;               // soft attack and release of every note

        readonly Settings settings;
        readonly Dictionary<Sfx, SoundPlayer> players = new Dictionary<Sfx, SoundPlayer>();
        readonly List<MemoryStream> streams = new List<MemoryStream>();   // SoundPlayer keeps reading them
        readonly Dictionary<Sfx, int> lengthMs = new Dictionary<Sfx, int>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        long busyUntil;
        bool broken;

        public SoundFx(Settings s)
        {
            settings = s;
            try
            {
                foreach (Sfx id in Enum.GetValues(typeof(Sfx)))
                {
                    int ms;
                    byte[] wav = Wav(Notes(id), id == Sfx.Key ? 0.25 : 1.0, out ms);
                    if (wav == null) continue;
                    MemoryStream ms2 = new MemoryStream(wav, 0, wav.Length, false, true);
                    streams.Add(ms2);
                    SoundPlayer p = new SoundPlayer(ms2);
                    try { p.Load(); } catch (Exception) { }
                    players[id] = p;
                    lengthMs[id] = ms;
                }
            }
            catch (Exception) { broken = true; }
        }

        public bool Muted
        {
            get { return !settings.Sound; }
            set { settings.Sound = !value; }
        }

        public void Play(Sfx s)
        {
            try
            {
                if (broken || !settings.Sound) return;
                if (s == Sfx.Message && !settings.MessageBeep) return;
                SoundPlayer p;
                if (!players.TryGetValue(s, out p)) return;
                long now = clock.ElapsedMilliseconds;
                if (s == Sfx.Key && now < busyUntil) return;        // a key tick never cuts a jingle short
                p.Play();                                           // asynchronous; a new sound replaces the old one
                busyUntil = now + lengthMs[s];
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ jingles: frequency in Hz (0 = rest), length in ms

        static int[] Notes(Sfx s)
        {
            switch (s)
            {
                case Sfx.Key: return new[] { 2400, 4 };
                case Sfx.Open: return new[] { 659, 40, 880, 55 };
                case Sfx.Close: return new[] { 880, 40, 659, 55 };
                case Sfx.Error: return new[] { 220, 110, 0, 20, 165, 190 };
                case Sfx.Message: return new[] { 1047, 70, 1319, 70, 1568, 150 };
                case Sfx.Sent: return new[] { 523, 28, 659, 28, 784, 40 };
                case Sfx.Delivered: return new[] { 1319, 55, 0, 25, 1760, 95 };
                case Sfx.Connect: return new[] { 523, 65, 659, 65, 784, 65, 1047, 130 };
                case Sfx.Disconnect: return new[] { 784, 70, 659, 70, 523, 70, 392, 150 };
                case Sfx.Boot: return new[] { 784, 60, 988, 60, 1319, 60, 1568, 170 };
                case Sfx.GameEat: return new[] { 1319, 30, 1760, 40 };
                case Sfx.GameOver: return new[] { 392, 130, 330, 130, 262, 130, 196, 320 };
            }
            return null;
        }

        static byte[] Wav(int[] notes, double gain, out int totalMs)
        {
            totalMs = 0;
            if (notes == null) return null;
            for (int i = 1; i < notes.Length; i += 2) totalMs += notes[i];
            int total = Rate * totalMs / 1000 + Rate / 50;                   // 20 ms of silence at the end
            short[] pcm = new short[total];
            int pos = 0;
            double smooth = 0;
            for (int n = 0; n + 1 < notes.Length; n += 2)
            {
                int hz = notes[n], len = Rate * notes[n + 1] / 1000;
                int edge = Math.Max(1, Math.Min(len / 2, (int)(Rate * EdgeMs / 1000)));
                double phase = 0, step = hz / (double)Rate;
                for (int i = 0; i < len && pos < total; i++, pos++)
                {
                    double v = 0;
                    if (hz > 0)
                    {
                        v = phase < 0.5 ? 1 : -1;
                        phase += step; if (phase >= 1) phase -= 1;
                        double env = 1;
                        if (i < edge) env = i / (double)edge;
                        else if (len - i <= edge) env = (len - i) / (double)edge;
                        v *= env;
                    }
                    smooth = smooth * 0.4 + v * 0.6;                        // takes the buzz off the corners
                    pcm[pos] = (short)(smooth * Volume * gain * 32767);
                }
            }
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                int bytes = pcm.Length * 2;
                w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                w.Write(36 + bytes);
                w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                w.Write(bytes);
                for (int i = 0; i < pcm.Length; i++) w.Write(pcm[i]);
                w.Flush();
                return m.ToArray();
            }
        }

        /// <summary>Test hook: the WAV bytes of one jingle.</summary>
        internal static byte[] WavOf(Sfx s) { int ms; return Wav(Notes(s), s == Sfx.Key ? 0.25 : 1.0, out ms); }
    }
}
