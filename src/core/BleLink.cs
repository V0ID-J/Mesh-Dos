using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Storage.Streams;

namespace MeshDos
{
    static class BleUtil
    {
        public static readonly Guid Service = new Guid("6E400001-B5A3-F393-E0A9-E50E24DCCA9E");
        public static readonly Guid TxChar = new Guid("6E400002-B5A3-F393-E0A9-E50E24DCCA9E");   // app writes here
        public static readonly Guid RxChar = new Guid("6E400003-B5A3-F393-E0A9-E50E24DCCA9E");   // notifications from the device
        public const int MaxFrame = 176;

        public const string MsgNoAdapter = "This computer has no Bluetooth LE adapter. Plug in a Bluetooth 4.0 (or newer) USB adapter and try again.";
        public const string MsgOff = "Bluetooth is switched off. Switch it on in Windows Settings > Bluetooth & devices, then try again.";
        public const string MsgNotFound = "The radio was not found. Switch it on, move closer and try again.";
        public const string MsgNotPaired = "This radio is not paired with Windows yet. Open Windows Settings > Bluetooth & devices, add the radio and type the radio's PIN, shown on its screen (if it has no screen, see its manual). Then connect again.";
        public const string MsgAccess = "Windows refused the secure link. Remove the radio in Windows Settings > Bluetooth & devices, pair it again with the radio's PIN, shown on its screen (if it has no screen, see its manual), then try again.";
        public const string MsgService = "This does not look like a MeshCore radio, or Windows remembers an old version of it. Remove it in Windows Settings > Bluetooth & devices, pair it again and retry.";
        public const string MsgBusy = "The radio is out of reach or busy. Close any phone app that is connected to it, move closer and try again. If it keeps failing, remove the radio in Windows Settings > Bluetooth & devices and pair it again.";
        public const string MsgSmall = "This PC's Bluetooth adapter or driver does not allow long enough messages for MeshCore. Update the Bluetooth driver or use another Bluetooth adapter, then try again.";
        public const string MsgTimeout = "Connecting took too long. Check that the radio is on and close by, and that no phone app is connected to it.";
        public const string MsgLost = "The radio went out of range or was switched off. Move closer, check that it is on, then connect again.";
        public const string MsgWrite = "Sending to the radio failed, so the link was closed. Connect again; if it keeps failing, switch the radio off and on.";
        public const string MsgGeneric = "Could not connect to the radio. Check that it is on and close by, then try again.";

        public static Task<T> W<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, s) =>
            {
                try
                {
                    if (s == Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (s == Windows.Foundation.AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode);
                }
                catch (Exception e) { tcs.TrySetException(e); }
            };
            return tcs.Task;
        }

        /// <summary>Waits for a task for at most ms; false on timeout. Exceptions of the task are swallowed.</summary>
        public static async Task<bool> Within(Task t, int ms)
        {
            Task first = await Task.WhenAny(t, Task.Delay(ms)).ConfigureAwait(false);
            if (first != t) return false;
            try { await t.ConfigureAwait(false); } catch (Exception) { }
            return true;
        }

        public static string ExplainHResult(int hr)
        {
            uint u = unchecked((uint)hr);
            switch (u)
            {
                case 0x80070005: return MsgAccess;                      // access denied
                case 0x8007139F: case 0x800710DF: case 0x8007048F: case 0x80070490: return MsgBusy;
                case 0x8000000E: return MsgBusy;
                case 0x800705B4: return MsgTimeout;
                default: return MsgGeneric;
            }
        }

        public static string ExplainStatus(GattCommunicationStatus s, byte? protocolError)
        {
            switch (s)
            {
                case GattCommunicationStatus.AccessDenied: return MsgAccess;
                case GattCommunicationStatus.Unreachable: return MsgBusy;
                case GattCommunicationStatus.ProtocolError:
                    // 0x05 insufficient authentication, 0x08 authorisation, 0x0F encryption, 0x0C key size, 0x0E unlikely
                    if (protocolError.HasValue && (protocolError.Value == 0x05 || protocolError.Value == 0x08 || protocolError.Value == 0x0F || protocolError.Value == 0x0C))
                        return MsgAccess;
                    return MsgGeneric;
                default: return MsgGeneric;
            }
        }

        /// <summary>Address from a device id such as "BluetoothLE#BluetoothLE00:11:22:33:44:55-aa:bb:cc:dd:ee:ff". 0 when not found.</summary>
        public static ulong AddressFromId(string id)
        {
            if (id == null) return 0;
            int i = id.LastIndexOf('-');
            string s = i >= 0 ? id.Substring(i + 1) : id;
            s = s.Replace(":", "");
            ulong v;
            if (s.Length != 12 || !ulong.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v)) return 0;
            return v;
        }

        public static bool LooksMeshCore(string name)
        {
            return name != null && name.StartsWith("MeshCore-", StringComparison.OrdinalIgnoreCase);
        }

        public static byte[] ReadAll(IBuffer buf)
        {
            if (buf == null) return new byte[0];
            var r = DataReader.FromBuffer(buf);
            var b = new byte[r.UnconsumedBufferLength];
            r.ReadBytes(b);
            return b;
        }
    }

    public sealed class BleLink : ILink
    {
        sealed class Ev { public byte[] Frame; public LinkState State; public string Text; }

        readonly ulong address;
        readonly string name;
        readonly object gate = new object();
        readonly Queue<Ev> events = new Queue<Ev>();
        readonly Queue<byte[]> sendQ = new Queue<byte[]>();
        bool skipCccd;
        bool draining, final, opened, openStarted, writing, notifying, withResponse;
        BluetoothLEDevice dev; GattSession sess; GattDeviceService svc; GattCharacteristic rx, tx;
        TypedEventHandlerHolder handlers = new TypedEventHandlerHolder();
        Task cleanupTask;

        sealed class TypedEventHandlerHolder
        {
            public Windows.Foundation.TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs> Value;
            public Windows.Foundation.TypedEventHandler<BluetoothLEDevice, object> Status;
        }

        public BleLink(ulong address, string name)
        {
            this.address = address;
            this.name = name ?? "";
        }

        public string Name { get { return name; } }
        public bool IsDemo { get { return false; } }
        public event Action<byte[]> FrameReceived;
        public event Action<LinkState, string> StateChanged;

        // ---- ordered event delivery: queued under the lock, raised outside it, one drainer at a time

        void Post(Ev e, bool terminal)
        {
            lock (gate)
            {
                if (final) return;
                if (terminal) final = true;
                events.Enqueue(e);
                if (draining) return;
                draining = true;
            }
            Drain();
        }

        void Drain()
        {
            while (true)
            {
                Ev e;
                lock (gate)
                {
                    if (events.Count == 0) { draining = false; return; }
                    e = events.Dequeue();
                }
                try
                {
                    if (e.Frame != null) { var h = FrameReceived; if (h != null) h(e.Frame); }
                    else { var h = StateChanged; if (h != null) h(e.State, e.Text); }
                }
                catch (Exception) { }
            }
        }

        void Report(LinkState s, string text) { var e = new Ev(); e.State = s; e.Text = text; Post(e, s == LinkState.Closed || s == LinkState.Failed); }

        // Ends the link once: tells the owner, then releases Windows resources.
        void Finish(LinkState s, string text)
        {
            bool first;
            lock (gate) { first = !final; if (s == LinkState.Failed) skipCccd = true; }
            if (first) Report(s, text);
            StartCleanup();
        }

        void StartCleanup()
        {
            BluetoothLEDevice d; GattSession se; GattDeviceService sv; GattCharacteristic r; bool wasNotifying;
            lock (gate)
            {
                final = true;
                sendQ.Clear();
                if (dev == null && sess == null && svc == null && rx == null && tx == null) return;
                d = dev; se = sess; sv = svc; r = rx; wasNotifying = notifying && !skipCccd;
                dev = null; sess = null; svc = null; rx = null; tx = null; notifying = false;
            }
            var hv = handlers.Value; var hs = handlers.Status;
            handlers.Value = null; handlers.Status = null;
            Task t = Task.Run(async () =>
            {
                try
                {
                    if (r != null)
                    {
                        if (hv != null) { try { r.ValueChanged -= hv; } catch (Exception) { } }
                        if (wasNotifying)
                        {
                            try { await BleUtil.Within(BleUtil.W(r.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None)), 2000).ConfigureAwait(false); }
                            catch (Exception) { }
                        }
                    }
                    if (d != null && hs != null) { try { d.ConnectionStatusChanged -= hs; } catch (Exception) { } }
                    if (se != null) { try { se.MaintainConnection = false; } catch (Exception) { } }
                    if (sv != null) { try { sv.Dispose(); } catch (Exception) { } }
                    if (se != null) { try { se.Dispose(); } catch (Exception) { } }
                    if (d != null) { try { d.Dispose(); } catch (Exception) { } }
                }
                catch (Exception) { }
                // Drop every reference to the WinRT objects and let the finalizers run, so Windows
                // really lets go of the radio (the phone app can then connect to it).
                d = null; se = null; sv = null; r = null; hv = null; hs = null;
                ReleaseWinRt();
            });
            lock (gate) { cleanupTask = t; }
        }

        static void ReleaseWinRt()
        {
            try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            catch (Exception) { }
        }

        // Keeps a freshly created object only while the link is still wanted.
        bool Adopt<T>(T o, Action<T> set) where T : class
        {
            if (o == null) return false;
            lock (gate) { if (!final) { set(o); return true; } }
            try { var disp = o as IDisposable; if (disp != null) disp.Dispose(); } catch (Exception) { }
            return false;
        }

        // Disposes every service of a result except the one at index keep (-1: all of them).
        static void DisposeServices(GattDeviceServicesResult res, int keep)
        {
            try
            {
                if (res == null || res.Services == null) return;
                for (int i = 0; i < res.Services.Count; i++)
                    if (i != keep) { try { res.Services[i].Dispose(); } catch (Exception) { } }
            }
            catch (Exception) { }
        }

        static bool Connected(BluetoothLEDevice d)
        {
            try { return d != null && d.ConnectionStatus == BluetoothConnectionStatus.Connected; }
            catch (Exception) { return false; }
        }

        bool Wanted { get { lock (gate) { return !final; } } }

        // ---- ILink

        public void Open()
        {
            lock (gate)
            {
                if (openStarted || final) return;
                openStarted = true;
            }
            Report(LinkState.Opening, "Checking Bluetooth...");
            try
            {
                Task.Run(async () =>
                {
                    try
                    {
                        Task work = OpenAsync();
                        bool done = await BleUtil.Within(work, 25000).ConfigureAwait(false);
                        if (!done) Finish(LinkState.Failed, BleUtil.MsgTimeout);
                        else if (!Wanted) ReleaseWinRt();
                    }
                    catch (Exception) { Finish(LinkState.Failed, BleUtil.MsgGeneric); }
                });
            }
            catch (Exception) { Finish(LinkState.Failed, BleUtil.MsgGeneric); }
        }

        async Task OpenAsync()
        {
            try
            {
                string fail = await OpenSteps().ConfigureAwait(false);
                if (fail != null) Finish(LinkState.Failed, fail);
            }
            catch (Exception e)
            {
                int hr = e.GetBaseException().HResult;
                Finish(LinkState.Failed, BleUtil.ExplainHResult(hr));
            }
        }

        static bool Paired(BluetoothLEDevice d)
        {
            try { return d != null && d.DeviceInformation != null && d.DeviceInformation.Pairing != null && d.DeviceInformation.Pairing.IsPaired; }
            catch (Exception) { return false; }
        }

        // nRF52 radios use a random address. The lookup without an address type can miss those or return an
        // unpaired stand-in, so the typed lookups are tried too and a paired result wins.
        async Task<BluetoothLEDevice> FindDevice()
        {
            BluetoothLEDevice best = null;
            for (int i = 0; i < 3 && Wanted; i++)
            {
                BluetoothLEDevice d = null;
                try
                {
                    if (i == 0) d = await BleUtil.W(BluetoothLEDevice.FromBluetoothAddressAsync(address)).ConfigureAwait(false);
                    else d = await BleUtil.W(BluetoothLEDevice.FromBluetoothAddressAsync(address, i == 1 ? BluetoothAddressType.Random : BluetoothAddressType.Public)).ConfigureAwait(false);
                }
                catch (Exception) { }
                if (d == null) continue;
                if (Paired(d)) { if (best != null) best.Dispose(); return d; }
                if (best == null) best = d; else d.Dispose();
            }
            return best;
        }

        // Returns a plain failure sentence, or null when the link is open (or was closed meanwhile).
        async Task<string> OpenSteps()
        {
            var adapter = await BleUtil.W(BluetoothAdapter.GetDefaultAsync()).ConfigureAwait(false);
            if (!Wanted) return null;
            if (adapter == null || !adapter.IsLowEnergySupported || !adapter.IsCentralRoleSupported) return BleUtil.MsgNoAdapter;
            try
            {
                var radio = await BleUtil.W(adapter.GetRadioAsync()).ConfigureAwait(false);
                if (!Wanted) return null;
                if (radio != null && radio.State != RadioState.On) return BleUtil.MsgOff;
            }
            catch (Exception) { }

            Report(LinkState.Opening, "Looking for the radio...");
            var d = await FindDevice().ConfigureAwait(false);
            if (!Adopt(d, delegate(BluetoothLEDevice x) { dev = x; })) return Wanted ? BleUtil.MsgNotFound : null;
            if (!Paired(d)) return BleUtil.MsgNotPaired;

            Report(LinkState.Opening, "Connecting...");
            var s = await BleUtil.W(GattSession.FromDeviceIdAsync(d.BluetoothDeviceId)).ConfigureAwait(false);
            if (!Adopt(s, delegate(GattSession x) { sess = x; })) return Wanted ? BleUtil.MsgBusy : null;
            try { s.MaintainConnection = true; } catch (Exception) { }

            var hs = new Windows.Foundation.TypedEventHandler<BluetoothLEDevice, object>(OnStatus);
            handlers.Status = hs;
            d.ConnectionStatusChanged += hs;

            Report(LinkState.Opening, "Opening the radio's service...");
            GattDeviceService sv = null;
            string err = null;
            for (int pass = 0; pass < 2 && sv == null; pass++)
            {
                var mode = pass == 0 ? BluetoothCacheMode.Uncached : BluetoothCacheMode.Cached;
                var res = await BleUtil.W(d.GetGattServicesForUuidAsync(BleUtil.Service, mode)).ConfigureAwait(false);
                if (!Wanted) { DisposeServices(res, -1); return null; }
                if (res.Status == GattCommunicationStatus.Success)
                {
                    if (res.Services.Count > 0) { sv = res.Services[0]; DisposeServices(res, 0); }
                    else { err = BleUtil.MsgService; break; }
                }
                else
                {
                    err = BleUtil.ExplainStatus(res.Status, res.ProtocolError);
                    if (res.Status == GattCommunicationStatus.AccessDenied) break;
                }
            }
            if (sv == null) return err ?? BleUtil.MsgBusy;
            if (!Adopt(sv, delegate(GattDeviceService x) { svc = x; })) return null;

            GattCharacteristic ctx = null, crx = null;
            for (int pass = 0; pass < 2 && (ctx == null || crx == null); pass++)
            {
                var mode = pass == 0 ? BluetoothCacheMode.Uncached : BluetoothCacheMode.Cached;
                var rt = await BleUtil.W(sv.GetCharacteristicsForUuidAsync(BleUtil.TxChar, mode)).ConfigureAwait(false);
                var rr = await BleUtil.W(sv.GetCharacteristicsForUuidAsync(BleUtil.RxChar, mode)).ConfigureAwait(false);
                if (!Wanted) return null;
                if (rt.Status == GattCommunicationStatus.Success && rt.Characteristics.Count > 0) ctx = rt.Characteristics[0];
                if (rr.Status == GattCommunicationStatus.Success && rr.Characteristics.Count > 0) crx = rr.Characteristics[0];
                if (ctx == null || crx == null)
                {
                    if (rt.Status == GattCommunicationStatus.AccessDenied || rr.Status == GattCommunicationStatus.AccessDenied) return BleUtil.MsgAccess;
                    if (rt.Status == GattCommunicationStatus.Success && rr.Status == GattCommunicationStatus.Success) err = BleUtil.MsgService;
                    else err = BleUtil.ExplainStatus(rt.Status != GattCommunicationStatus.Success ? rt.Status : rr.Status,
                        rt.Status != GattCommunicationStatus.Success ? rt.ProtocolError : rr.ProtocolError);
                }
            }
            if (ctx == null || crx == null) return err ?? BleUtil.MsgService;

            var txProps = ctx.CharacteristicProperties;
            bool canWrite = (txProps & GattCharacteristicProperties.Write) != 0;
            bool canWriteNoResp = (txProps & GattCharacteristicProperties.WriteWithoutResponse) != 0;
            var rxProps = crx.CharacteristicProperties;
            bool canNotify = (rxProps & GattCharacteristicProperties.Notify) != 0;
            bool canIndicate = (rxProps & GattCharacteristicProperties.Indicate) != 0;
            if ((!canWrite && !canWriteNoResp) || (!canNotify && !canIndicate)) return BleUtil.MsgService;
            lock (gate) { if (final) return null; tx = ctx; rx = crx; withResponse = canWrite; }

            // The frame size must fit one write: ATT payload is MaxPduSize - 3. Windows negotiates it just after connecting.
            Report(LinkState.Opening, "Preparing the link...");
            int waited = 0;
            while (s.MaxPduSize - 3 < BleUtil.MaxFrame && waited < 4000)
            {
                await Task.Delay(200).ConfigureAwait(false);
                waited += 200;
                if (!Wanted) return null;       // "not connected" here may only mean Windows has not linked up yet
            }
            if (s.MaxPduSize - 3 < BleUtil.MaxFrame) return Connected(d) ? BleUtil.MsgSmall : BleUtil.MsgLost;

            var hv = new Windows.Foundation.TypedEventHandler<GattCharacteristic, GattValueChangedEventArgs>(OnValue);
            handlers.Value = hv;
            crx.ValueChanged += hv;
            var mode2 = canNotify ? GattClientCharacteristicConfigurationDescriptorValue.Notify : GattClientCharacteristicConfigurationDescriptorValue.Indicate;
            lock (gate) { notifying = true; }
            var wr = await BleUtil.W(crx.WriteClientCharacteristicConfigurationDescriptorWithResultAsync(mode2)).ConfigureAwait(false);
            if (!Wanted) return null;
            if (wr.Status != GattCommunicationStatus.Success) return BleUtil.ExplainStatus(wr.Status, wr.ProtocolError);

            // The device accepts frames only once its side of the secure link is up.
            await Task.Delay(300).ConfigureAwait(false);
            for (int i = 0; i < 5 && Wanted && !Connected(d); i++) await Task.Delay(200).ConfigureAwait(false);
            lock (gate)
            {
                if (final) return null;
                if (!Connected(d)) return BleUtil.MsgLost;
                opened = true;
            }
            Report(LinkState.Open, "Connected.");
            return null;
        }

        void OnValue(GattCharacteristic c, GattValueChangedEventArgs a)
        {
            try
            {
                byte[] b = BleUtil.ReadAll(a.CharacteristicValue);
                if (b.Length == 0) return;
                var e = new Ev(); e.Frame = b;
                Post(e, false);
            }
            catch (Exception) { }
        }

        void OnStatus(BluetoothLEDevice d, object o)
        {
            try
            {
                bool lost;
                lock (gate) { lost = opened && !final; }
                if (lost && d.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Finish(LinkState.Failed, BleUtil.MsgLost);
            }
            catch (Exception) { }
        }

        public void Send(byte[] frame)
        {
            if (frame == null || frame.Length == 0) return;
            bool start = false;
            lock (gate)
            {
                if (final || !opened) return;
                sendQ.Enqueue((byte[])frame.Clone());
                if (!writing) { writing = true; start = true; }
            }
            if (start)
            {
                try { Task.Run(() => PumpAsync()); }
                catch (Exception) { Finish(LinkState.Failed, BleUtil.MsgWrite); }
            }
        }

        async Task PumpAsync()
        {
            try
            {
                while (true)
                {
                    byte[] f; GattCharacteristic c; GattSession s; BluetoothLEDevice dv; bool resp;
                    lock (gate)
                    {
                        if (final || sendQ.Count == 0) { writing = false; return; }
                        f = sendQ.Dequeue(); c = tx; s = sess; dv = dev; resp = withResponse;
                    }
                    if (c == null || s == null || f.Length > BleUtil.MaxFrame || f.Length > s.MaxPduSize - 3)
                    {
                        Finish(LinkState.Failed, BleUtil.MsgSmall);
                        lock (gate) { writing = false; }
                        return;
                    }
                    var w = new DataWriter();
                    w.WriteBytes(f);
                    var opt = resp ? GattWriteOption.WriteWithResponse : GattWriteOption.WriteWithoutResponse;
                    Task<GattWriteResult> wt = BleUtil.W(c.WriteValueWithResultAsync(w.DetachBuffer(), opt));
                    bool done = await BleUtil.Within(wt, 10000).ConfigureAwait(false);
                    bool ok = done && wt.Status == TaskStatus.RanToCompletion && wt.Result.Status == GattCommunicationStatus.Success;
                    if (!ok)
                    {
                        if (Wanted) Finish(LinkState.Failed, Connected(dv) ? BleUtil.MsgWrite : BleUtil.MsgLost);
                        lock (gate) { writing = false; }
                        return;
                    }
                }
            }
            catch (Exception)
            {
                lock (gate) { writing = false; }
                Finish(LinkState.Failed, BleUtil.MsgWrite);
            }
        }

        public void Close()
        {
            try { Finish(LinkState.Closed, "Disconnected."); } catch (Exception) { }
        }

        public void Dispose()
        {
            Close();
            Task t;
            lock (gate) { t = cleanupTask; }
            if (t != null) { try { t.Wait(300); } catch (Exception) { } }
        }
    }

    public sealed class BleScanner : IScanner
    {
        sealed class Info { public string Name; public bool Service; public int Rssi = -127; public long Last; public bool Paired; public bool Reported; public bool ReportedMesh; public bool ReportedPaired; }

        readonly object gate = new object();
        readonly Dictionary<ulong, Info> seen = new Dictionary<ulong, Info>();
        readonly HashSet<ulong> pairedSet = new HashSet<ulong>();
        BluetoothLEAdvertisementWatcher watcher;
        Timer timer;
        bool started, stopped, disposed;
        int startToken;

        public event Action<DeviceHit> Found;
        public event Action<string> Error;

        void RaiseFound(DeviceHit h) { try { var e = Found; if (e != null) e(h); } catch (Exception) { } }
        void RaiseError(string s) { try { var e = Error; if (e != null) e(s); } catch (Exception) { } }

        public void Start()
        {
            int token;
            lock (gate)
            {
                if (started || disposed) return;
                started = true; stopped = false;
                token = ++startToken;
            }
            try { Task.Run(() => StartAsync(token)); }
            catch (Exception) { RaiseError("Bluetooth is not available on this computer."); }
        }

        bool Current(int token) { lock (gate) { return !stopped && !disposed && token == startToken; } }

        async Task StartAsync(int token)
        {
            try
            {
                var adapter = await BleUtil.W(BluetoothAdapter.GetDefaultAsync()).ConfigureAwait(false);
                if (!Current(token)) return;
                if (adapter == null || !adapter.IsLowEnergySupported)
                {
                    RaiseError("This computer has no Bluetooth LE adapter.");
                    return;
                }
                try
                {
                    var radio = await BleUtil.W(adapter.GetRadioAsync()).ConfigureAwait(false);
                    if (!Current(token)) return;
                    if (radio != null && radio.State != RadioState.On)
                    {
                        RaiseError("Bluetooth is switched off. Switch it on in Windows Settings > Bluetooth & devices.");
                        return;
                    }
                }
                catch (Exception) { }

                var w = new BluetoothLEAdvertisementWatcher();
                w.ScanningMode = BluetoothLEScanningMode.Active;
                w.Received += OnReceived;
                w.Stopped += OnStopped;
                lock (gate)
                {
                    if (stopped || disposed || token != startToken) { w.Received -= OnReceived; w.Stopped -= OnStopped; return; }
                    watcher = w;
                }
                w.Start();
                await RefreshPaired().ConfigureAwait(false);
                lock (gate)
                {
                    if (!stopped && !disposed && token == startToken) timer = new Timer(OnTimer, null, 8000, 8000);
                }
            }
            catch (Exception)
            {
                if (Current(token)) RaiseError("Bluetooth could not be started. Check that it is switched on.");
            }
        }

        void OnStopped(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementWatcherStoppedEventArgs a)
        {
            try
            {
                bool mine;
                lock (gate) { mine = !stopped && !disposed && w == watcher; }
                if (mine && a.Error != BluetoothError.Success)
                    RaiseError("Bluetooth stopped searching. Check that it is switched on.");
            }
            catch (Exception) { }
        }

        void OnTimer(object o)
        {
            try { var t = RefreshPaired(); }
            catch (Exception) { }
        }

        async Task RefreshPaired()
        {
            try
            {
                var infos = await BleUtil.W(DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true))).ConfigureAwait(false);
                var hits = new List<DeviceHit>();
                lock (gate)
                {
                    if (stopped || disposed) return;
                    foreach (DeviceInformation di in infos)
                    {
                        ulong a = BleUtil.AddressFromId(di.Id);
                        if (a == 0) continue;
                        pairedSet.Add(a);
                        Info inf;
                        bool isNew = !seen.TryGetValue(a, out inf);
                        if (isNew) { inf = new Info(); seen[a] = inf; }
                        inf.Paired = true;
                        if (string.IsNullOrEmpty(inf.Name)) inf.Name = di.Name;
                        if (BleUtil.LooksMeshCore(inf.Name) && (isNew || !inf.ReportedPaired))
                        {
                            inf.Reported = true; inf.ReportedMesh = true; inf.ReportedPaired = true;
                            inf.Last = Environment.TickCount;
                            var h = new DeviceHit(); h.Address = a; h.Name = inf.Name; h.Rssi = inf.Rssi; h.Paired = true; h.IsMeshCore = true;
                            hits.Add(h);
                        }
                    }
                }
                foreach (var h in hits) RaiseFound(h);
            }
            catch (Exception) { }
        }

        void OnReceived(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            try
            {
                DeviceHit hit = null;
                lock (gate)
                {
                    if (stopped || disposed) return;
                    ulong a = e.BluetoothAddress;
                    Info inf;
                    if (!seen.TryGetValue(a, out inf)) { inf = new Info(); seen[a] = inf; inf.Paired = pairedSet.Contains(a); }
                    string n = e.Advertisement.LocalName;
                    if (!string.IsNullOrEmpty(n)) inf.Name = n;
                    if (e.Advertisement.ServiceUuids.Contains(BleUtil.Service)) inf.Service = true;
                    inf.Rssi = e.RawSignalStrengthInDBm;
                    bool mesh = inf.Service || BleUtil.LooksMeshCore(inf.Name);
                    if (!mesh) return;
                    long now = Environment.TickCount;
                    bool changed = !inf.Reported || mesh != inf.ReportedMesh || inf.Paired != inf.ReportedPaired;
                    if (!changed && unchecked(now - inf.Last) < 1000) return;
                    inf.Last = now; inf.Reported = true; inf.ReportedMesh = mesh; inf.ReportedPaired = inf.Paired;
                    hit = new DeviceHit(); hit.Address = a; hit.Name = inf.Name ?? ""; hit.Rssi = inf.Rssi; hit.Paired = inf.Paired; hit.IsMeshCore = true;
                }
                RaiseFound(hit);
            }
            catch (Exception) { }
        }

        public void Stop()
        {
            BluetoothLEAdvertisementWatcher w; Timer t;
            lock (gate)
            {
                stopped = true; started = false;
                w = watcher; t = timer; watcher = null; timer = null;
                seen.Clear();
            }
            if (t != null) { try { t.Dispose(); } catch (Exception) { } }
            if (w != null)
            {
                try { w.Received -= OnReceived; w.Stopped -= OnStopped; } catch (Exception) { }
                try { w.Stop(); } catch (Exception) { }
            }
        }

        public void Dispose()
        {
            lock (gate) { disposed = true; }
            Stop();
        }
    }
}
