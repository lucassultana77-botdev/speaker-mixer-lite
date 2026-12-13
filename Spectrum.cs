using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static partial class SpeakerRouting
{
    public sealed class SpectrumMonitor : IDisposable
    {
        private readonly Thread worker;
        private readonly ManualResetEvent stopping = new ManualResetEvent(false);
        private volatile float[] bands = new float[5];
        public float[] Bands { get { return bands; } }

        public SpectrumMonitor(string sourceId)
        {
            worker = new Thread(() =>
            {
                do
                {
                    try { Listen(sourceId); }
                    catch (COMException) { ClearLevels(); }
                    catch (UnauthorizedAccessException) { ClearLevels(); }
                    catch (NotSupportedException) { ClearLevels(); }
                } while (!stopping.WaitOne(900));
            });
            worker.IsBackground = true;
            worker.Name = "Frequency analyzer";
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        public void Dispose()
        {
            stopping.Set();
            if (worker.Join(1100)) stopping.Dispose();
        }

        private void ClearLevels()
        {
            bands = new float[5];
        }

        private void Listen(string id)
        {
            var enumerator = Enumerator();
            IDevice source = null;
            IAudioClient audio = null;
            ICapture capture = null;
            IntPtr format = IntPtr.Zero;
            bool started = false;
            try
            {
                enumerator.GetDevice(id, out source);
                var iid = typeof(IAudioClient).GUID;
                object service;
                source.Activate(ref iid, 23, IntPtr.Zero, out service);
                audio = (IAudioClient)service;
                audio.GetMixFormat(out format);
                var analyzer = new Analyzer(format);
                audio.Initialize(0, 0x00020000, 1000000, 0, format, IntPtr.Zero);
                iid = typeof(ICapture).GUID;
                audio.GetService(ref iid, out service);
                capture = (ICapture)service;
                audio.Start();
                started = true;

                var idle = Stopwatch.StartNew();
                byte[] samples = null;
                bool clear = false;
                while (!stopping.WaitOne(8))
                {
                    uint packet;
                    capture.GetNextPacketSize(out packet);
                    if (packet == 0 && !clear && idle.ElapsedMilliseconds > 200)
                    {
                        ClearLevels();
                        analyzer.Reset();
                        clear = true;
                    }
                    while (packet != 0 && !stopping.WaitOne(0))
                    {
                        IntPtr input;
                        uint frames, flags;
                        ulong position, clock;
                        capture.GetBuffer(out input, out frames, out flags, out position, out clock);
                        try
                        {
                            int bytes = checked((int)frames * analyzer.FrameSize);
                            if (samples == null || samples.Length < bytes) samples = new byte[bytes];
                            bool silent = (flags & 2) != 0;
                            if (!silent) Marshal.Copy(input, samples, 0, bytes);
                            if (analyzer.Add(samples, (int)frames, silent)) bands = analyzer.Calculate();
                        }
                        finally { capture.ReleaseBuffer(frames); }
                        idle.Restart();
                        clear = false;
                        capture.GetNextPacketSize(out packet);
                    }
                }
            }
            finally
            {
                if (started)
                {
                    try { audio.Stop(); }
                    catch (COMException) { }
                }
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(capture);
                Release(audio);
                Release(source);
                Release(enumerator);
            }
        }

        private sealed class Analyzer
        {
            private const int Size = 4096;
            private const int Hop = Size / 2;
            private static readonly int[] Boundaries = { 20, 125, 500, 2000, 6000, 20000 };
            private readonly float[][] frames;
            private readonly bool floating;
            private readonly int bytes;
            private readonly double[] real = new double[Size];
            private readonly double[] imaginary = new double[Size];
            private readonly double[] window = new double[Size];
            private readonly int[] reversed = new int[Size];
            private readonly double[] cos = new double[Size / 2];
            private readonly double[] sin = new double[Size / 2];
            private readonly int[] ranges = new int[Size / 2];
            private readonly double scale;
            private int cursor, pending, total;

            public int FrameSize { get; private set; }

            public Analyzer(IntPtr format)
            {
                int tag = (ushort)Marshal.ReadInt16(format, 0);
                int channels = (ushort)Marshal.ReadInt16(format, 2);
                int sampleRate = Marshal.ReadInt32(format, 4);
                FrameSize = (ushort)Marshal.ReadInt16(format, 12);
                int bits = (ushort)Marshal.ReadInt16(format, 14);
                int encoding = tag == 0xfffe ? Marshal.ReadInt32(format, 24) : tag;
                floating = encoding == 3;
                bytes = bits / 8;
                if (channels <= 0 || channels > 32 || sampleRate <= 0 || FrameSize < channels * bytes ||
                    (floating ? bytes != 4 : encoding != 1 || bytes < 1 || bytes > 4))
                    throw new NotSupportedException("The selected audio format cannot be analyzed.");

                frames = new float[channels][];
                for (int channel = 0; channel < channels; channel++) frames[channel] = new float[Size];
                double weight = 0;
                for (int i = 0; i < Size; i++)
                {
                    window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size);
                    weight += window[i] * window[i];
                    for (int bit = 1; bit < Size; bit <<= 1)
                        reversed[i] = (reversed[i] << 1) | ((i & bit) == 0 ? 0 : 1);
                }
                scale = 2.0 / (Size * weight * channels);
                for (int bin = 0, band = 0; bin < Size / 2; bin++)
                {
                    double angle = -2 * Math.PI * bin / Size;
                    cos[bin] = Math.Cos(angle);
                    sin[bin] = Math.Sin(angle);
                    double hertz = (double)bin * sampleRate / Size;
                    while (band < 5 && hertz >= Boundaries[band + 1]) band++;
                    ranges[bin] = band < 5 && hertz >= Boundaries[0] ? band : -1;
                }
            }

            public void Reset()
            {
                cursor = pending = total = 0;
                foreach (var channel in frames) Array.Clear(channel, 0, channel.Length);
            }

            public bool Add(byte[] samples, int length, bool silent)
            {
                for (int frame = 0; frame < length; frame++)
                {
                    int offset = frame * FrameSize;
                    foreach (var channel in frames)
                    {
                        channel[cursor] = silent ? 0 : Decode(samples, offset);
                        offset += bytes;
                    }
                    cursor = (cursor + 1) & (Size - 1);
                }
                pending += length;
                total = Math.Min(Size, total + length);
                return total == Size && pending >= Hop;
            }

            public float[] Calculate()
            {
                pending %= Hop;
                var power = new double[5];
                foreach (var channel in frames)
                {
                    for (int i = 0; i < Size; i++)
                    {
                        real[reversed[i]] = channel[(cursor + i) & (Size - 1)] * window[i];
                        imaginary[reversed[i]] = 0;
                    }
                    for (int span = 2; span <= Size; span <<= 1)
                    {
                        int half = span / 2;
                        int stride = Size / span;
                        for (int start = 0; start < Size; start += span)
                        {
                            for (int j = 0; j < half; j++)
                            {
                                int first = start + j, second = first + half, angle = j * stride;
                                double x = real[second] * cos[angle] - imaginary[second] * sin[angle];
                                double y = real[second] * sin[angle] + imaginary[second] * cos[angle];
                                real[second] = real[first] - x;
                                imaginary[second] = imaginary[first] - y;
                                real[first] += x;
                                imaginary[first] += y;
                            }
                        }
                    }
                    for (int bin = 1; bin < Size / 2; bin++)
                    {
                        int band = ranges[bin];
                        if (band >= 0) power[band] += real[bin] * real[bin] + imaginary[bin] * imaginary[bin];
                    }
                }
                var result = new float[5];
                for (int band = 0; band < result.Length; band++) result[band] = (float)Math.Sqrt(power[band] * scale);
                return result;
            }

            private float Decode(byte[] source, int index)
            {
                if (floating) return BitConverter.ToSingle(source, index);
                switch (bytes)
                {
                    case 1: return (source[index] - 128) / 128f;
                    case 2: return BitConverter.ToInt16(source, index) / 32768f;
                    case 3:
                        int sample = (source[index] << 8) | (source[index + 1] << 16) | (source[index + 2] << 24);
                        return sample / 2147483648f;
                    default: return BitConverter.ToInt32(source, index) / 2147483648f;
                }
            }
        }
    }
}
