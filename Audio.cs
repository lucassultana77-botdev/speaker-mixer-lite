using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

internal static partial class SpeakerRouting
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint mask, out IDeviceCollection collection);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        void OpenPropertyStore(uint mode, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeter
    {
        void GetPeakValue(out float peak);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr callback);
        void UnregisterControlChangeNotify(IntPtr callback);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float level, IntPtr context);
        void SetMasterVolumeLevelScalar(float level, IntPtr context);
        void GetMasterVolumeLevel(out float level);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        void GetChannelVolumeLevel(uint channel, out float level);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        internal Guid Format;
        internal uint Id;
    }

    [StructLayout(LayoutKind.Explicit, Size=24)]
    private struct PropVariant
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal IntPtr Text;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant variant);

    private static IDeviceEnumerator Enumerator()
    {
        var cls = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
        return (IDeviceEnumerator)Activator.CreateInstance(cls);
    }

    private static void Release(object value)
    {
        if (value != null) Marshal.ReleaseComObject(value);
    }

    public sealed class Endpoint
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Adapter { get; private set; }
        public string Transport { get; private set; }

        internal Endpoint(string id, string name, string adapter, string transport)
        {
            Id = id;
            Name = name;
            Adapter = adapter;
            Transport = transport;
        }

        public override string ToString()
        {
            return String.IsNullOrEmpty(Transport) ? Name : Name + "  [" + Transport + "]";
        }
    }

    public static List<Endpoint> ConnectedSpeakers()
    {
        var result = new List<Endpoint>();
        IDeviceEnumerator owner = Enumerator();
        IDeviceCollection collection = null;
        try
        {
            owner.EnumAudioEndpoints(0, 1, out collection);
            uint count;
            collection.GetCount(out count);
            var deviceKeys = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
            var interfaceKeys = new Guid("026E516E-B814-414B-83CD-856D6FEF4822");
            var routingKeys = new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC");
            for (uint index = 0; index < count; index++)
            {
                IDevice device = null;
                IPropertyStore store = null;
                try
                {
                    collection.Item(index, out device);
                    device.OpenPropertyStore(0, out store);
                    string id;
                    device.GetId(out id);
                    string name = ReadText(store, deviceKeys, 14);
                    string adapter = ReadText(store, interfaceKeys, 2) ?? ReadText(store, routingKeys, 6);
                    if (String.IsNullOrWhiteSpace(name))
                    {
                        name = ReadText(store, deviceKeys, 2) ?? "Audio output";
                        if (!String.IsNullOrWhiteSpace(adapter)) name += " (" + adapter + ")";
                    }
                    string transport = TransportName(ReadText(store, deviceKeys, 24)) ?? TransportName(ReadText(store, routingKeys, 2));
                    result.Add(new Endpoint(id, name, adapter, transport));
                }
                catch (COMException) { } // An endpoint can disappear while Windows enumerates it.
                finally
                {
                    Release(store);
                    Release(device);
                }
            }
        }
        finally
        {
            Release(collection);
            Release(owner);
        }
        result.Sort((first, second) => StringComparer.CurrentCultureIgnoreCase.Compare(first.Name, second.Name));
        return result;
    }

    private static string ReadText(IPropertyStore store, Guid format, uint id)
    {
        var key = new PropertyKey { Format = format, Id = id };
        PropVariant value;
        store.GetValue(ref key, out value);
        try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : null; }
        finally { PropVariantClear(ref value); }
    }

    private static string TransportName(string bus)
    {
        if (String.IsNullOrEmpty(bus)) return null;
        bus = bus.ToUpperInvariant();
        if (bus.Contains("BTH")) return "Bluetooth";
        if (bus == "USB" || bus.Contains("USB\\")) return "USB";
        if (bus.Contains("HDAUDIO") || bus.Contains("INTELAUDIO")) return "Built-in or wired";
        return null;
    }

    public sealed class LevelMeter : IDisposable
    {
        private IAudioMeter meter;
        private IEndpointVolume volume;

        public LevelMeter(string id)
        {
            IDeviceEnumerator owner = Enumerator();
            IDevice endpoint = null;
            try
            {
                owner.GetDevice(id, out endpoint);
                var iid = typeof(IAudioMeter).GUID;
                object service;
                endpoint.Activate(ref iid, 23, IntPtr.Zero, out service);
                meter = (IAudioMeter)service;
                iid = typeof(IEndpointVolume).GUID;
                endpoint.Activate(ref iid, 23, IntPtr.Zero, out service);
                volume = (IEndpointVolume)service;
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                Release(endpoint);
                Release(owner);
            }
        }

        public float Peak()
        {
            float value;
            meter.GetPeakValue(out value);
            return value;
        }

        public void Dispose()
        {
            Release(meter);
            meter = null;
            Release(volume);
            volume = null;
        }

        public int Volume()
        {
            bool muted;
            volume.GetMute(out muted);
            if (muted) return 0;
            float value;
            volume.GetMasterVolumeLevelScalar(out value);
            return (int)Math.Round(value * 100);
        }

        public void SetVolume(int level)
        {
            if (level == 0) volume.SetMute(true, IntPtr.Zero);
            else
            {
                volume.SetMasterVolumeLevelScalar(level / 100f, IntPtr.Zero);
                volume.SetMute(false, IntPtr.Zero);
            }
        }

        public float AudibleScale()
        {
            bool muted;
            volume.GetMute(out muted);
            if (muted) return 0;
            float scalar;
            volume.GetMasterVolumeLevelScalar(out scalar);
            if (scalar <= 0) return 0;
            float decibels;
            volume.GetMasterVolumeLevel(out decibels);
            return (float)Math.Pow(10, Math.Min(0, decibels) / 20);
        }

    }

    public static string GetDefaultOutput(int role)
    {
        var enumerator = Enumerator();
        IDevice endpoint = null;
        try
        {
            enumerator.GetDefaultAudioEndpoint(0, role, out endpoint);
            string id;
            endpoint.GetId(out id);
            return id;
        }
        catch (COMException error)
        {
            if (error.ErrorCode != unchecked((int)0x80070490)) throw;
            return null;
        }
        finally
        {
            Release(endpoint);
            Release(enumerator);
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int share, uint flags, long duration, long periodicity, IntPtr format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int share, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long normal, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICapture
    {
        void GetBuffer(out IntPtr buffer, out uint frames, out uint flags, out ulong position, out ulong clock);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IRender
    {
        void GetBuffer(uint frames, out IntPtr buffer);
        void ReleaseBuffer(uint frames, uint flags);
    }

    public sealed class Mirror : IDisposable
    {
        private readonly Thread worker;
        private volatile bool stopping;
        private volatile string status = "Connecting";
        public string Status { get { return status; } }

        public Mirror(string sourceId, string targetId)
        {
            worker = new Thread(() =>
            {
                while (!stopping)
                {
                    try { Relay(sourceId, targetId); }
                    catch (Exception error)
                    {
                        status = error.Message;
                        for (int attempt = 0; attempt < 20 && !stopping; attempt++) Thread.Sleep(50);
                    }
                }
            });
            worker.IsBackground = true;
            worker.Name = "Speaker mirroring";
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        public void Dispose()
        {
            stopping = true;
            worker.Join(2500);
        }

        private void Relay(string sourceId, string targetId)
        {
            var enumerator = Enumerator();
            IDevice source = null, target = null;
            IAudioClient captureClient = null, renderClient = null;
            ICapture capture = null;
            IRender render = null;
            IntPtr format = IntPtr.Zero;
            bool captureStarted = false, renderStarted = false;

            try
            {
                enumerator.GetDevice(sourceId, out source);
                enumerator.GetDevice(targetId, out target);
                captureClient = OpenClient(source);
                renderClient = OpenClient(target);
                captureClient.GetMixFormat(out format);
                int rate = Marshal.ReadInt32(format, 4);
                int alignment = Marshal.ReadInt16(format, 12);
                bool unsignedPcm = Marshal.ReadInt16(format, 14) == 8;
                captureClient.Initialize(0, 0x00020000, 1000000, 0, format, IntPtr.Zero);
                renderClient.Initialize(0, 0x88000000, 1000000, 0, format, IntPtr.Zero);
                uint renderCapacity;
                renderClient.GetBufferSize(out renderCapacity);
                var queue = new FrameQueue(rate / 4 * alignment);
                byte[] transfer = new byte[queue.Capacity];

                capture = (ICapture)GetService(captureClient, typeof(ICapture).GUID);
                render = (IRender)GetService(renderClient, typeof(IRender).GUID);
                renderClient.Start();
                renderStarted = true;
                captureClient.Start();
                captureStarted = true;
                status = "Mirroring";

                uint packet;
                uint targetPadding = Math.Min(renderCapacity, (uint)(rate * 45 / 1000));
                while (!stopping)
                {
                    capture.GetNextPacketSize(out packet);
                    while (packet != 0 && !stopping)
                    {
                        IntPtr input;
                        uint frames, flags;
                        ulong position, clock;
                        capture.GetBuffer(out input, out frames, out flags, out position, out clock);
                        try
                        {
                            int bytes = checked((int)frames * alignment);
                            int kept = Math.Min(bytes, queue.Capacity);
                            if ((flags & 2) != 0)
                            {
                                if (unsignedPcm)
                                    for (int i = 0; i < kept; i++) transfer[i] = 128;
                                else Array.Clear(transfer, 0, kept);
                            }
                            else
                                Marshal.Copy(IntPtr.Add(input, bytes - kept), transfer, 0, kept);
                            queue.Add(transfer, kept);
                        }
                        finally
                        {
                            capture.ReleaseBuffer(frames);
                        }
                        capture.GetNextPacketSize(out packet);
                    }

                    queue.Trim(rate * 80 / 1000 * alignment);
                    uint ready = (uint)(queue.Count / alignment);
                    uint padding;
                    renderClient.GetCurrentPadding(out padding);
                    uint room = padding < targetPadding ? targetPadding - padding : 0;
                    uint toRender = Math.Min(room, ready);
                    if (toRender != 0)
                    {
                        IntPtr output;
                        render.GetBuffer(toRender, out output);
                        int bytes = (int)toRender * alignment;
                        queue.Read(transfer, bytes);
                        Marshal.Copy(transfer, 0, output, bytes);
                        render.ReleaseBuffer(toRender, 0);
                    }

                    Thread.Sleep(4);
                }
            }
            finally
            {
                if (captureStarted) TryStop(captureClient);
                if (renderStarted) TryStop(renderClient);
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(capture);
                Release(render);
                Release(captureClient);
                Release(renderClient);
                Release(source);
                Release(target);
                Release(enumerator);
            }
        }

        private static IAudioClient OpenClient(IDevice device)
        {
            var type = typeof(IAudioClient).GUID;
            object client;
            device.Activate(ref type, 23, IntPtr.Zero, out client);
            return (IAudioClient)client;
        }

        private static object GetService(IAudioClient client, Guid type)
        {
            object service;
            client.GetService(ref type, out service);
            return service;
        }

        private static void TryStop(IAudioClient client)
        {
            try { client.Stop(); }
            catch (COMException) { }
        }

        private sealed class FrameQueue
        {
            private readonly byte[] data;
            private int start;
            internal int Capacity { get { return data.Length; } }
            internal int Count { get; private set; }

            internal FrameQueue(int capacity)
            {
                data = new byte[capacity];
            }

            internal void Trim(int limit)
            {
                int discarded = Math.Max(0, Count - limit);
                start = (start + discarded) % Capacity;
                Count -= discarded;
            }

            internal void Add(byte[] source, int bytes)
            {
                Trim(Capacity - bytes);
                int end = (start + Count) % Capacity;
                int first = Math.Min(bytes, Capacity - end);
                Buffer.BlockCopy(source, 0, data, end, first);
                Buffer.BlockCopy(source, first, data, 0, bytes - first);
                Count += bytes;
            }

            internal void Read(byte[] destination, int bytes)
            {
                int first = Math.Min(bytes, Capacity - start);
                Buffer.BlockCopy(data, start, destination, 0, first);
                Buffer.BlockCopy(data, 0, destination, first, bytes - first);
                Trim(Count - bytes);
            }
        }
    }
}
