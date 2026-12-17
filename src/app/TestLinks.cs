// Stand-ins for Bluetooth in the test modes. Nothing here touches Bluetooth: the scanner invents three radios and every
// "real" connection fails at once with a clear message.
using System;
using System.Threading;

namespace MeshDos
{
    sealed class TestLinkFactory : ILinkFactory
    {
        public ILink CreateDemo() { return new DemoLink(); }
        public bool BleAvailable { get { return true; } }
        public ILink CreateBle(ulong address, string name) { return new OffLink(name); }
        public IScanner CreateScanner() { return new FakeScanner(); }
    }

    /// <summary>A "Bluetooth" link that cannot connect: used to show the error state.</summary>
    sealed class OffLink : ILink
    {
        readonly string name;
        public OffLink(string name) { this.name = string.IsNullOrEmpty(name) ? "Test radio" : name; }
        public string Name { get { return name; } }
        public bool IsDemo { get { return false; } }
        public event Action<byte[]> FrameReceived;
        public event Action<LinkState, string> StateChanged;
        public void Open()
        {
            Action<LinkState, string> h = StateChanged;
            if (h != null) h(LinkState.Failed, "Bluetooth is not used in test mode. Try the demo instead.");
        }
        public void Send(byte[] frame) { }
        public void Close() { }
        public void Dispose() { }
    }

    /// <summary>Finds three invented radios again and again with changing signal strength, from a timer thread.</summary>
    sealed class FakeScanner : IScanner
    {
        public event Action<DeviceHit> Found;
        public event Action<string> Error;
        Timer timer;
        int n;
        bool stopped;

        public void Start()
        {
            lock (this)
            {
                if (timer != null || stopped) return;
                timer = new Timer(delegate { Tick(); }, null, 100, 500);
            }
        }

        void Tick()
        {
            Action<DeviceHit> h = Found;
            if (h == null || stopped) return;
            n++;
            h(new DeviceHit { Address = 0xA1B2C3D4E5F6UL, Name = "MeshCore-Pocket", Rssi = -48 - (n % 5), Paired = true, IsMeshCore = true });
            h(new DeviceHit { Address = 0x112233445566UL, Name = "MeshCore-Tower", Rssi = -71 + (n % 3), Paired = false, IsMeshCore = true });
            h(new DeviceHit { Address = 0xAABBCCDDEEFFUL, Name = "Headphones", Rssi = -80, Paired = true, IsMeshCore = false });
        }

        public void Stop()
        {
            lock (this) { stopped = true; if (timer != null) { timer.Dispose(); timer = null; } }
        }

        public void Dispose() { Stop(); }
    }
}
