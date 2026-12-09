// The network adapters, listed once and kept until Windows reports a network change (or 30 s pass).
// Listing them (NetworkInterface.GetAllNetworkInterfaces) asks the DNS client service about every adapter over RPC:
// ~28 ms of CPU and ~70 ms here, more with many virtual adapters. The Activity widget and the Island glance listed them
// every second and the menu bar three times every 5 s, only to add up byte counters; reading the counters from the kept
// adapters (GetIPv4Statistics) costs ~0.3 ms. The speed readouts are as live as before.
// Listing again runs on a worker while callers keep getting the last list, so a caller on the UI thread (the System
// Monitor tile) never waits for it; only the very first listing is waited for.

using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading;

namespace MacDock
{
    static class NetAdapters
    {
        public sealed class Adapter
        {
            public NetworkInterface Ni;
            public bool Gateway; // has a default gateway (read once, when listed)
            public NetworkInterfaceType Type { get { return Ni.NetworkInterfaceType; } }
        }

        // The list is kept ShortAgeMs instead of MaxAgeMs while a wired or wireless adapter that is up has no default
        // gateway: the gateway is read when listing, and Windows reports a new address but not a new route (DHCP adds the
        // router a moment after the address).
        const int MaxAgeMs = 30000, ShortAgeMs = 5000, MinGapMs = 2000;
        static readonly object gate = new object();
        static volatile Adapter[] up = new Adapter[0];
        static volatile bool listed, changed, gapless;
        static bool hooked;
        static int readAt, listing;

        // The adapters that are up, loopback excluded.
        public static Adapter[] Up()
        {
            if (!listed) { lock (gate) if (!listed) List(); return up; }
            int age = unchecked(Environment.TickCount - readAt);
            if ((age >= (gapless ? ShortAgeMs : MaxAgeMs) || (changed && age >= MinGapMs)) && Interlocked.CompareExchange(ref listing, 1, 0) == 0)
                ThreadPool.QueueUserWorkItem(_ => { try { lock (gate) List(); } finally { listing = 0; } });
            return up;
        }

        // Under "gate".
        static void List()
        {
            if (!hooked)
            {
                hooked = true;
                try { NetworkChange.NetworkAddressChanged += (s, e) => changed = true; }
                catch (Exception ex) { DockLog.Swallowed(ex); } // no events: the 30 s refresh still applies
            }
            changed = false; readAt = Environment.TickCount;
            var list = new List<Adapter>();
            try
            {
                NetworkInterface[] all = null;
                Perf.Bg("net.list", () => all = NetworkInterface.GetAllNetworkInterfaces());
                foreach (NetworkInterface ni in all)
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool gw = false;
                    try { gw = ni.GetIPProperties().GatewayAddresses.Count > 0; } catch (Exception ex) { DockLog.Swallowed(ex); }
                    list.Add(new Adapter { Ni = ni, Gateway = gw });
                }
            }
            catch (Exception ex)
            {
                // An adapter went away mid-listing (a VPN or dock unplugged): keep the last list, try again in 2 s.
                // An empty list would read as "no network" and make every speed readout jump when it came back.
                DockLog.Swallowed(ex); changed = true; listed = true;
                return;
            }
            gapless = list.Exists(a => !a.Gateway && (a.Type == NetworkInterfaceType.Ethernet || a.Type == NetworkInterfaceType.Wireless80211));
            up = list.ToArray();
            listed = true;
        }

        // Bytes received and sent so far by the adapters "keep" accepts (all that are up when null).
        public static void Totals(Func<Adapter, bool> keep, out long rx, out long tx)
        {
            rx = 0; tx = 0;
            foreach (Adapter a in Up())
            {
                if (keep != null && !keep(a)) continue;
                try { IPv4InterfaceStatistics st = a.Ni.GetIPv4Statistics(); rx += st.BytesReceived; tx += st.BytesSent; }
                catch (Exception ex) { DockLog.Swallowed(ex); changed = true; } // the adapter went away: list again
            }
        }
    }
}
