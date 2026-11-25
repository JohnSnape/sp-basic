// SP Basic runtime: SOUND, PLAY, PLAY(n) and BEEP.
// The PLAY (MML) parser follows the structure of QB64-PE's MMLPlayer::Play
// (internal/c/parts/audio/audio.cpp, MIT licence, see THIRD-PARTY-NOTICES.md),
// reduced to the QB 4.5 command set and QB 4.5's range rules.
// Output is a PC-speaker-style square wave, 44.1 kHz 16-bit mono, through winmm waveOut.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpBasic.Runtime
{
    public static partial class Qb
    {
        /// <summary>SOUND frequency, duration: frequency 37-32767 Hz, duration in clock ticks
        /// (18.2 per second, 0-65535). Duration 0 stops whatever is sounding and empties the queue.
        /// Obeys the MF/MB mode last set by PLAY.</summary>
        public static void Sound(double frequency, double duration)
        {
            if (double.IsNaN(duration) || duration < 0 || duration > 65535) throw new QbError(5);
            if (duration == 0) { QbSound.Stop(); return; }
            if (double.IsNaN(frequency) || frequency < 37 || frequency > 32767) throw new QbError(5);
            long samples = QbSound.Samples(duration / 18.2);
            if (samples <= 0) samples = 1;
            QbSound.Submit(new List<QbSound.Note> { new QbSound.Note(frequency, samples, samples) }, QbSound.Mml.Background);
        }

        /// <summary>PLAY commands$: QB 4.5 music macro language.</summary>
        public static void Play(string commands) => QbSound.Mml.Play(commands ?? "");

        /// <summary>BEEP: 800 Hz for a quarter second, waits until it has sounded.</summary>
        public static void BeepSound()
        {
            QbSound.Submit(new List<QbSound.Note> { new QbSound.Note(800, QbSound.Samples(0.25), QbSound.Samples(0.25)) }, false);
        }

        /// <summary>PLAY(n): notes still in the background music queue (n is ignored).</summary>
        public static short PlayCount(double n) => (short)QbSound.Count();
    }

    /// <summary>The note queue, the MML interpreter and the audio device.</summary>
    internal static class QbSound
    {
        internal const int Rate = 44100;
        const int QueueLimit = 32;           // QB's background music queue holds 32 notes
        const int BufSamples = 1024;         // ~23 ms per device buffer
        const int BufCount = 4;              // ~93 ms rendered ahead
        const short Amplitude = 6000;

        internal static readonly bool Silent = Environment.GetEnvironmentVariable("SPBASIC_NO_SOUND") != null;

        internal static long Samples(double seconds) => (long)Math.Round(seconds * Rate);

        /// <summary>One queued sound: Freq 0 = rest. SoundSamples of tone, then silence up to TotalSamples.</summary>
        internal sealed class Note
        {
            public readonly double Freq;
            public readonly long SoundSamples, TotalSamples;
            public long EndSample = -1;      // absolute stream position of the note's last sample, once rendered
            public Note(double freq, long sound, long total) { Freq = freq; SoundSamples = sound; TotalSamples = total; }
        }

        // ---------- queue (all fields guarded by Gate) ----------
        static readonly object Gate = new object();
        static readonly Queue<Note> pending = new Queue<Note>();   // not yet rendered
        static readonly List<Note> active = new List<Note>();      // queued or sounding, not finished
        static Note current;                                       // being rendered
        static long currentPos;                                    // samples of current already rendered
        static double phase;
        static long rendered;                                      // absolute samples handed to the device
        static long played;                                        // absolute samples the device has finished
        static int virtualCount;                                   // SPBASIC_NO_SOUND: notes "in the queue"
        static Thread feeder;
        static IDevice device;

        /// <summary>Queue a batch; background = return at once (blocking only while the queue is full),
        /// otherwise wait until everything queued so far has finished, as QB's MF does.</summary>
        internal static void Submit(List<Note> notes, bool background)
        {
            if (Silent)
            {
                lock (Gate)
                {
                    if (background) virtualCount = Math.Min(QueueLimit, virtualCount + notes.Count);
                    else virtualCount = 0;
                }
                return;
            }
            lock (Gate)
            {
                EnsureFeeder();
                foreach (var n in notes)
                {
                    while (background && active.Count >= QueueLimit) Monitor.Wait(Gate);
                    pending.Enqueue(n);
                    active.Add(n);
                    Monitor.PulseAll(Gate);
                }
                if (!background)
                    while (active.Count > 0) Monitor.Wait(Gate);
            }
        }

        /// <summary>Wait until every queued note has finished (MF after MB).</summary>
        internal static void Drain()
        {
            if (Silent) { lock (Gate) virtualCount = 0; return; }
            lock (Gate) while (active.Count > 0) Monitor.Wait(Gate);
        }

        /// <summary>SOUND x, 0: drop the queue and silence the current note.</summary>
        internal static void Stop()
        {
            lock (Gate)
            {
                virtualCount = 0;
                pending.Clear();
                active.Clear();
                current = null;
                Monitor.PulseAll(Gate);
            }
        }

        internal static int Count()
        {
            lock (Gate)
            {
                if (Silent)
                {
                    // No real time passes in test mode: each poll lets one note "finish",
                    // so loops like DO WHILE PLAY(0) > 0 still end.
                    int c = virtualCount;
                    if (virtualCount > 0) virtualCount--;
                    return c;
                }
                return active.Count;
            }
        }

        // ---------- feeder thread ----------
        static void EnsureFeeder()
        {
            if (feeder != null) return;
            device = WaveOutDevice.TryOpen() ?? (IDevice)new NullDevice();
            feeder = new Thread(FeederLoop) { IsBackground = true, Name = "SP Basic sound" };
            feeder.Start();
        }

        sealed class Buffer
        {
            public readonly short[] Data = new short[BufSamples];
            public long EndPos;              // absolute stream position after this buffer
            public object Tag;               // device bookkeeping
        }

        static void FeederLoop()
        {
            var free = new Stack<Buffer>();
            for (int i = 0; i < BufCount; i++) free.Push(new Buffer());
            var inflight = new Queue<Buffer>();
            while (true)
            {
                lock (Gate)
                {
                    while (current == null && pending.Count == 0 && inflight.Count == 0) Monitor.Wait(Gate);
                    while (free.Count > 0 && (current != null || pending.Count > 0))
                    {
                        var b = free.Pop();
                        Render(b);
                        if (!device.Submit(b))
                        {
                            device = new NullDevice();          // device lost: keep the timing
                            device.Submit(b);
                        }
                        inflight.Enqueue(b);
                    }
                }
                device.WaitSome(inflight.Count > 0 ? inflight.Peek() : null);
                lock (Gate)
                {
                    bool changed = false;
                    while (inflight.Count > 0 && device.IsDone(inflight.Peek()))
                    {
                        var b = inflight.Dequeue();
                        device.Release(b);
                        played = b.EndPos;
                        free.Push(b);
                        changed = true;
                    }
                    if (changed)
                    {
                        active.RemoveAll(n => n.EndSample >= 0 && n.EndSample <= played);
                        Monitor.PulseAll(Gate);
                    }
                }
            }
        }

        /// <summary>Fill one buffer from the note queue (caller holds Gate); pads with silence.</summary>
        static void Render(Buffer b)
        {
            int i = 0;
            while (i < BufSamples)
            {
                if (current == null)
                {
                    if (pending.Count == 0) break;
                    current = pending.Dequeue();
                    currentPos = 0;
                    phase = 0;
                }
                long left = current.TotalSamples - currentPos;
                int take = (int)Math.Min(left, BufSamples - i);
                double f = current.Freq;
                bool audible = f > 0 && f < Rate / 2.0;
                double step = audible ? f / Rate : 0;
                for (int k = 0; k < take; k++)
                {
                    short s = 0;
                    if (audible && currentPos + k < current.SoundSamples)
                    {
                        s = phase < 0.5 ? Amplitude : (short)-Amplitude;
                        phase += step;
                        if (phase >= 1) phase -= Math.Floor(phase);
                    }
                    b.Data[i + k] = s;
                }
                i += take;
                currentPos += take;
                if (currentPos >= current.TotalSamples)
                {
                    current.EndSample = rendered + i;
                    current = null;
                }
            }
            if (i < BufSamples) Array.Clear(b.Data, i, BufSamples - i);
            rendered += BufSamples;
            b.EndPos = rendered;
        }

        // ---------- devices ----------
        interface IDevice
        {
            bool Submit(Buffer b);
            void WaitSome(Buffer oldest);
            bool IsDone(Buffer b);
            void Release(Buffer b);
        }

        /// <summary>No audio: buffers "play" against the wall clock so timing stays right.</summary>
        sealed class NullDevice : IDevice
        {
            readonly Stopwatch clock = Stopwatch.StartNew();
            double streamEnd;                // seconds on clock when the last submitted buffer ends

            public bool Submit(Buffer b)
            {
                double now = clock.Elapsed.TotalSeconds;
                if (streamEnd < now) streamEnd = now;
                streamEnd += (double)BufSamples / Rate;
                b.Tag = streamEnd;
                return true;
            }
            public void WaitSome(Buffer oldest)
            {
                if (oldest == null) return;
                double wait = (double)oldest.Tag - clock.Elapsed.TotalSeconds;
                if (wait > 0) Thread.Sleep(Math.Max(1, (int)Math.Ceiling(wait * 1000)));
            }
            public bool IsDone(Buffer b) => clock.Elapsed.TotalSeconds >= (double)b.Tag;
            public void Release(Buffer b) { }
        }

        /// <summary>winmm waveOut with one event signalled per finished buffer.</summary>
        sealed class WaveOutDevice : IDevice
        {
            [StructLayout(LayoutKind.Sequential)]
            struct WAVEFORMATEX
            {
                public ushort wFormatTag, nChannels;
                public uint nSamplesPerSec, nAvgBytesPerSec;
                public ushort nBlockAlign, wBitsPerSample, cbSize;
            }

            [StructLayout(LayoutKind.Sequential)]
            struct WAVEHDR
            {
                public IntPtr lpData;
                public uint dwBufferLength, dwBytesRecorded;
                public IntPtr dwUser;
                public uint dwFlags, dwLoops;
                public IntPtr lpNext, reserved;
            }

            const uint WAVE_MAPPER = 0xFFFFFFFF;
            const uint CALLBACK_EVENT = 0x00050000;
            const uint WHDR_DONE = 1;

            [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr hwo, uint deviceId, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, uint flags);
            [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
            [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
            [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr hwo, IntPtr hdr, int size);

            static readonly int HdrSize = Marshal.SizeOf<WAVEHDR>();
            static readonly int FlagsOffset = (int)Marshal.OffsetOf<WAVEHDR>("dwFlags");

            readonly IntPtr handle;
            readonly AutoResetEvent Event;    // signalled by winmm each time a buffer finishes
            readonly Dictionary<Buffer, (IntPtr hdr, IntPtr data)> mem = new Dictionary<Buffer, (IntPtr, IntPtr)>();

            WaveOutDevice(IntPtr h, AutoResetEvent ev) { handle = h; Event = ev; }

            public static IDevice TryOpen()
            {
                if (!OperatingSystem.IsWindows()) return null;
                var ev = new AutoResetEvent(false);
                try
                {
                    var fmt = new WAVEFORMATEX
                    {
                        wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate,
                        nAvgBytesPerSec = Rate * 2, nBlockAlign = 2, wBitsPerSample = 16, cbSize = 0
                    };
                    IntPtr evh = ev.SafeWaitHandle.DangerousGetHandle();
                    if (waveOutOpen(out IntPtr h, WAVE_MAPPER, ref fmt, evh, IntPtr.Zero, CALLBACK_EVENT) == 0)
                        return new WaveOutDevice(h, ev);
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                ev.Dispose();
                return null;
            }

            public bool Submit(Buffer b)
            {
                if (!mem.TryGetValue(b, out var m))
                {
                    m = (Marshal.AllocHGlobal(HdrSize), Marshal.AllocHGlobal(BufSamples * 2));
                    mem[b] = m;
                }
                Marshal.Copy(b.Data, 0, m.data, BufSamples);
                var hdr = new WAVEHDR { lpData = m.data, dwBufferLength = BufSamples * 2 };
                Marshal.StructureToPtr(hdr, m.hdr, false);
                if (waveOutPrepareHeader(handle, m.hdr, HdrSize) != 0) return false;
                if (waveOutWrite(handle, m.hdr, HdrSize) != 0)
                {
                    waveOutUnprepareHeader(handle, m.hdr, HdrSize);
                    return false;
                }
                b.Tag = m.hdr;
                return true;
            }

            public void WaitSome(Buffer oldest)
            {
                if (oldest == null) return;
                if (!IsDone(oldest)) Event.WaitOne(30);
            }

            public bool IsDone(Buffer b)
            {
                if (!(b.Tag is IntPtr hdr)) return true;    // submitted to the null device after a failure
                return ((uint)Marshal.ReadInt32(hdr, FlagsOffset) & WHDR_DONE) != 0;
            }

            public void Release(Buffer b)
            {
                if (b.Tag is IntPtr hdr) waveOutUnprepareHeader(handle, hdr, HdrSize);
                b.Tag = null;
            }
        }

        // ---------- PLAY: the music macro language ----------
        internal static class Mml
        {
            // State persists from one PLAY to the next, as in QB.
            static int octave = 4, tempo = 120, length = 4;
            static double articulation = 7.0 / 8.0;     // MN; ML = 1, MS = 3/4
            internal static bool Background;            // MB / MF (also used by SOUND)

            // Semitone offsets of C D E F G A B within an octave.
            static readonly int[] Steps = { 9, 11, 0, 2, 4, 5, 7 };   // indexed by letter - 'A'

            /// <summary>Frequency of semitone n counted from C in octave 0 (O2 A = 440 Hz,
            /// O3 C = 523.25 Hz: QB's "middle C", as QB 4.5 and QB64 actually sound).</summary>
            internal static double Frequency(int semitone) => 440.0 * Math.Pow(2.0, (semitone - 33) / 12.0);

            /// <summary>Seconds for a note of length 1/len at the current tempo, with dots.</summary>
            static double Seconds(int len, int dots)
            {
                double d = 60.0 / tempo * 4.0 / len;
                for (int i = 0; i < dots; i++) d *= 1.5;
                return d;
            }

            internal static void Play(string s)
            {
                var batch = new List<Note>();
                int i = 0;
                while (i < s.Length)
                {
                    char c = char.ToUpperInvariant(s[i++]);
                    if (c == ' ' || c == '\t' || c == ';') continue;
                    switch (c)
                    {
                        case 'A': case 'B': case 'C': case 'D': case 'E': case 'F': case 'G':
                        {
                            int semi = octave * 12 + Steps[c - 'A'];
                            SkipBlanks(s, ref i);
                            if (i < s.Length && (s[i] == '#' || s[i] == '+')) { semi++; i++; }
                            else if (i < s.Length && s[i] == '-') { semi--; i++; }
                            int len = Number(s, ref i, out bool has);
                            if (has && (len < 0 || len > 64)) throw new QbError(5);
                            if (!has || len == 0) len = length;
                            int dots = Dots(s, ref i);
                            batch.Add(MakeNote(Frequency(semi), Seconds(len, dots)));
                            break;
                        }
                        case 'N':
                        {
                            int n = Number(s, ref i, out bool has);
                            if (!has || n < 0 || n > 84) throw new QbError(5);
                            int dots = Dots(s, ref i);
                            double sec = Seconds(length, dots);
                            // N n is the n-th note counting from O0 C = N1, the same scale as the letters
                            batch.Add(n == 0 ? Rest(sec) : MakeNote(Frequency(n - 1), sec));
                            break;
                        }
                        case 'P':
                        {
                            int n = Number(s, ref i, out bool has);
                            if (!has || n < 1 || n > 64) throw new QbError(5);
                            int dots = Dots(s, ref i);
                            batch.Add(Rest(Seconds(n, dots)));
                            break;
                        }
                        case 'O':
                        {
                            int n = Number(s, ref i, out bool has);
                            if (!has || n < 0 || n > 6) throw new QbError(5);
                            octave = n;
                            break;
                        }
                        case '<': if (octave > 0) octave--; break;
                        case '>': if (octave < 6) octave++; break;
                        case 'L':
                        {
                            int n = Number(s, ref i, out bool has);
                            if (!has || n < 1 || n > 64) throw new QbError(5);
                            length = n;
                            break;
                        }
                        case 'T':
                        {
                            int n = Number(s, ref i, out bool has);
                            if (!has || n < 32 || n > 255) throw new QbError(5);
                            tempo = n;
                            break;
                        }
                        case 'M':
                        {
                            SkipBlanks(s, ref i);
                            char m = i < s.Length ? char.ToUpperInvariant(s[i++]) : '\0';
                            switch (m)
                            {
                                case 'N': articulation = 7.0 / 8.0; break;
                                case 'L': articulation = 1.0; break;
                                case 'S': articulation = 3.0 / 4.0; break;
                                case 'F':
                                case 'B':
                                    // a mode switch first plays what came before it in the old mode
                                    Flush(batch);
                                    Background = m == 'B';
                                    break;
                                default: throw new QbError(5);
                            }
                            break;
                        }
                        default:
                            // includes X and = (VARPTR$ substrings/numbers), which compiled code cannot supply
                            throw new QbError(5);
                    }
                }
                Flush(batch);
            }

            static void Flush(List<Note> batch)
            {
                if (batch.Count == 0) return;
                if (captured != null) { captured.AddRange(batch); batch.Clear(); return; }
                Submit(new List<Note>(batch), Background);
                batch.Clear();
            }

            static Note MakeNote(double freq, double seconds)
            {
                long total = Samples(seconds);
                return new Note(freq, (long)Math.Round(total * articulation), total);
            }

            static Note Rest(double seconds) => new Note(0, 0, Samples(seconds));

            static void SkipBlanks(string s, ref int i) { while (i < s.Length && s[i] == ' ') i++; }

            static int Number(string s, ref int i, out bool has)
            {
                SkipBlanks(s, ref i);
                long n = 0;
                has = false;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    n = n * 10 + (s[i++] - '0');
                    if (n > 32767) n = 32767;            // anything this big is out of range anyway
                    has = true;
                }
                return (int)n;
            }

            static int Dots(string s, ref int i)
            {
                int d = 0;
                while (i < s.Length && (s[i] == '.' || s[i] == ' '))
                {
                    if (s[i] == '.') d++;
                    i++;
                }
                return d;
            }

            // ---- test hook (reached by reflection): parse from the default state without playing ----
            internal static List<Note> ParseOnly(string s)
            {
                var saved = (octave, tempo, length, articulation, Background);
                (octave, tempo, length, articulation, Background) = (4, 120, 4, 7.0 / 8.0, false);
                var list = new List<Note>();
                captured = list;
                try { Play(s); }
                finally { captured = null; (octave, tempo, length, articulation, Background) = saved; }
                return list;
            }
            [ThreadStatic] static List<Note> captured;
        }
    }
}
