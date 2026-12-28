// The Windows settings inside MacDock Settings (sidebar section "System"). Rows change the real Windows setting where
// Windows allows it without administrator rights; the rest are "... in Windows Settings" rows. Each page has its own
// switch (dock.txt: syspanel-<page>) that hides these controls.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        const string CdsRoot = @"Software\Microsoft\Windows\CurrentVersion\";
        const string Consent = CdsRoot + @"CapabilityAccessManager\ConsentStore\";
        const string NotifRoot = CdsRoot + @"Notifications\Settings";

        // ----- slow queries run off the UI thread; the page rebuilds when the answer arrives -----

        sealed class Loaded { public object Value; public int At; public bool Busy, Ready; }
        readonly Dictionary<string, Loaded> sysData = new Dictionary<string, Loaded>();

        T Load<T>(string name, Func<T> fetch)
        {
            Loaded d;
            if (!sysData.TryGetValue(name, out d)) sysData[name] = d = new Loaded();
            if (!d.Busy && (!d.Ready || unchecked(Environment.TickCount - d.At) > 8000))
            {
                d.Busy = true;
                string page = current;
                System.Threading.Tasks.Task.Run(() =>
                {
                    object v = null;
                    try { v = fetch(); } catch (Exception ex) { Program.Log(ex); }
                    OnUi(() =>
                    {
                        d.Value = v; d.Ready = true; d.Busy = false; d.At = Environment.TickCount;
                        if (current == page) BuildPage(page);
                    });
                });
            }
            return d.Value is T ? (T)d.Value : default(T);
        }

        // Forgets every cached answer and redraws (after a change).
        void Reload()
        {
            foreach (var d in sysData.Values) d.At = unchecked(Environment.TickCount - 60000);
            if (current.StartsWith("sys-")) BuildPage(current);
        }

        // ----- row helpers -----

        SetCard Group(string title) { Head(title); return NewCard(); }

        void Win(SetCard c, string label, string uri) { Link(c, label, "Windows Settings", () => SetUi.OpenTarget(uri)); }

        // A per-user DWORD switch.
        void RegSwitch(SetCard c, string label, string path, string name, int on, int off, int fallback, string broadcast)
        {
            Toggle(c, label, SysNative.Int(path, name, fallback) == on, v =>
            {
                if (!SysNative.Write(path, name, v ? on : off)) SetStatus("Windows refused the change.");
                if (broadcast != null) SetUi.BroadcastSettingChange(broadcast);
            });
        }

        void Pick(SetCard c, string label, string[] options, int index, Func<int, bool> apply)
        {
            PickerRow(c, label, options, index, apply, "Windows refused the change to \"" + label + "\".");
        }

        void Act(SetCard c, string label, string value, Func<bool> work)
        {
            Link(c, label, value, () => System.Threading.Tasks.Task.Run(() =>
            {
                bool ok = false;
                try { ok = work(); } catch (Exception ex) { Program.Log(ex); }
                OnUi(() => { SetStatus(ok ? "" : "Couldn't do \"" + label + "\"."); Reload(); });
            }));
        }

        void Level(SetCard c, string label, int value, int lo, int hi, Action<int> set)
        {
            int cur = Math.Max(lo, Math.Min(hi, value));
            SliderRow(c, label, (cur - lo) / (double)(hi - lo), value >= 0, f =>
            {
                int v = lo + (int)Math.Round(f * (hi - lo));
                if (v != cur) { cur = v; set(v); }
            });
        }

        // ----- entry -----

        void SysPanel(string key)
        {
            string cfg = "syspanel-" + key.Substring(4);
            bool on = SetCfg.GetBool(cfg, true);
            if (on)
            {
                switch (key)
                {
                    case "sys-network": NetworkPanel(); break;
                    case "sys-display": DisplayPanel(); break;
                    case "sys-power": PowerPanel(); break;
                    case "sys-personal": PersonalPanel(); break;
                    case "sys-notif": FocusPanel(); break;
                    case "sys-input": InputPanel(); break;
                    case "sys-system": SystemPanel(); break;
                    case "sys-apps": AppsPanel(); break;
                    case "sys-time": TimePanel(); break;
                    case "sys-update": UpdatePanel(); break;
                    case "sys-accounts": AccountsPanel(); break;
                    case "sys-privacy": PrivacyPanel(); break;
                    case "sys-access": AccessPanel(); break;
                    case "sys-devices": DevicesPanel(); break;
                }
            }
            SetCard c = Group("MacDock");
            Toggle(c, "Show these controls", on, v => { SetCfg.SetBool(cfg, v); BeginInvoke((Action)(() => BuildPage(key))); });
            if (statusNote == null || statusNote.IsDisposed) statusNote = Note("");
        }

        // ----- sub-pages -----

        void SysSubPage(string key)
        {
            statusNote = null;
            switch (key)
            {
                case "sys-display-sound": SoundPanel(); break;
                case "sys-network-wifi": WifiPanel(); break;
                case "sys-network-bluetooth": BluetoothPanel(); break;
                case "sys-network-advanced": ConnectionPanel(); break;
                case "sys-notif-apps": NotifAppsPanel(); break;
                case "sys-privacy-permissions": PermissionsPanel(); break;
                case "sys-apps-startup": StartupPanel(); break;
                case "sys-apps-installed": InstalledPanel(); break;
            }
            if (statusNote == null || statusNote.IsDisposed) statusNote = Note("");
        }

        void More(params string[] keys) { Head("More settings"); SubPageCard(keys); }

        // ----- network -----

        void NetworkPanel() { More("sys-network-wifi", "sys-network-bluetooth", "sys-network-advanced"); }

        void WifiPanel()
        {
            SetCard c = Group("Wi-Fi networks");
            var nets = Load("wifi", () => Wifi.Scan(false));
            if (nets == null) Info(c, "Searching...", null);
            else
            {
                foreach (WifiNetwork n in nets.Take(10))
                {
                    WifiNetwork net = n;
                    Link(c, Typography.Safe(net.Name), net.Connected ? "Connected" : net.Security + "  " + net.Signal + "%", () =>
                    {
                        if (!net.Connected && net.Enterprise && net.Profile == null) { SetUi.OpenTarget("ms-settings:network-wifi"); return; }
                        if (!net.Connected && net.Secured && net.Profile == null) { WifiPasswordForm.Ask(net, null); return; }
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            string error = net.Connected ? Wifi.Disconnect(net) : Wifi.Connect(net, null);
                            OnUi(() => { SetStatus(error ?? ""); Reload(); });
                        });
                    });
                }
                if (nets.Count == 0) Info(c, Wifi.LocationBlocked ? "Location access is off" : "No networks found", null);
            }
            Act(c, "Scan again", null, () => { Wifi.Scan(true); return true; });

            var saved = Load("wifi-saved", SysNative.SavedWifi);
            if (saved != null && saved.Count > 0)
            {
                c = Group("Saved networks");
                foreach (var s in saved)
                {
                    var p = s;
                    Link(c, Typography.Safe(p.Value), "Forget", Confirm("Forget the network \"" + p.Value + "\"?", () => { SysNative.ForgetWifi(p.Key, p.Value); Reload(); }));
                }
            }

        }

        void BluetoothPanel()
        {
            SetCard c = Group("Bluetooth devices");
            var bt = Load("bt", BtClassic.Paired);
            if (bt == null) Info(c, "Searching...", null);
            else foreach (BtDevice d in bt)
            {
                BtDevice dev = d;
                Act(c, Typography.Safe(dev.Name), dev.Connected ? "Disconnect" : "Connect", () => BtClassic.SetConnected(dev.Address, !dev.Connected));
            }
            var found = BtScan.Devices();
            foreach (string[] f in found)
            {
                string id = f[0];
                Act(c, Typography.Safe(f[1]), f[2], () => BtScan.Pair(id));
            }
            Link(c, "Search for new devices", null, () =>
            {
                int scan = BtScan.Start();
                var timer = new Timer { Interval = 2000 };
                int ticks = 0, seen = -1;
                timer.Tick += (s, e) =>
                {
                    if (++ticks > 15 || current != "sys-network-bluetooth" || IsDisposed) { timer.Dispose(); BtScan.Stop(scan); return; }
                    if (seen != BtScan.Version) { seen = BtScan.Version; BuildPage(current); }
                };
                timer.Start();
                SetStatus("Searching for 30 seconds...");
            });
            Win(c, "Battery levels and pairing codes", "ms-settings:bluetooth");

        }

        void ConnectionPanel()
        {
            SetCard c = Group("Hotspot and VPN");
            ToggleAsync(c, "Mobile hotspot", Load<object>("hotspot", () => SysNative.Hotspot()) as bool?, SysNative.SetHotspot, "Windows couldn't change the hotspot.", Reload);
            Win(c, "Hotspot name and password", "ms-settings:network-mobilehotspot");
            foreach (string v in SysNative.VpnNames())
            {
                string name = v;
                bool up = SysNative.VpnUp(name);
                Act(c, Typography.Safe(name), up ? "Disconnect" : "Connect", () => SysNative.Run("rasdial.exe", "\"" + name + "\"" + (up ? " /disconnect" : "")));
            }
            Win(c, "Add or edit a VPN", "ms-settings:network-vpn");

            c = Group("Connections");
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ip = n.GetIPProperties();
                var v4 = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                if (v4 == null) continue;
                Info(c, Typography.Safe(n.Name), v4.Address.ToString());
                Info(c, "   DNS", string.Join(", ", ip.DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString()).ToArray()));
                var st = n.GetIPv4Statistics();
                Info(c, "   Data since start", "↓ " + Bytes(st.BytesReceived) + "   ↑ " + Bytes(st.BytesSent));
            }
            Win(c, "Change IP or DNS (needs administrator)", "ms-settings:network-status");
            Win(c, "Metered connection", "ms-settings:network-status");
            Win(c, "Data usage by app", "ms-settings:datausage");

            c = Group("Proxy");
            const string inet = CdsRoot + "Internet Settings";
            Toggle(c, "Use a proxy server", SysNative.Int(inet, "ProxyEnable", 0) == 1, v => { SysNative.Write(inet, "ProxyEnable", v ? 1 : 0); SysNative.ProxyChanged(); });
            Field(c, "Address:port", SysNative.Reg(inet, "ProxyServer") as string, null, false, v => { SysNative.Write(inet, "ProxyServer", v); SysNative.ProxyChanged(); });
        }

        static string Bytes(long bytes)
        {
            return bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0") + " GB" : (bytes >> 20) + " MB";
        }

        // ----- display and sound -----

        void DisplayPanel()
        {
            SetCard c = Group("Screen");
            if (NightLight.IsOn().HasValue)
            {
                if (NightLight.NeedsRead) Load<object>("night", () => { NightLight.ReadActual(); return true; });
                Level(c, "Night light strength", NightLight.Strength(), 0, 100, NightLight.SetStrengthLatest);
            }
            Win(c, "Night light schedule", "ms-settings:nightlight");
            object hdr = Load<object>("hdr", () => SysNative.Hdr());
            if (hdr != null) ToggleAsync(c, "HDR", (bool)hdr, SysNative.SetHdr, "Windows couldn't change HDR.", Reload);
            else Win(c, "HDR (not reported by this display)", "ms-settings:display-hdr");
            const string gpu = @"Software\Microsoft\DirectX\UserGpuPreferences";
            string dx = SysNative.Reg(gpu, "DirectXUserGlobalSettings") as string ?? "";
            Toggle(c, "Auto HDR for games", dx.Contains("AutoHDREnable=1"), v =>
            {
                var parts = dx.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("AutoHDREnable=")).ToList();
                parts.Add("AutoHDREnable=" + (v ? "1" : "0"));
                dx = string.Join(";", parts.ToArray()) + ";";
                SysNative.Write(gpu, "DirectXUserGlobalSettings", dx);
            });

            // Listing the modes takes 60 ms and up to seconds just after a monitor was plugged in.
            var known = Load<Tuple<SysNative.DEVMODE, List<SysNative.DEVMODE>>>("modes", () => Tuple.Create(SysNative.CurrentMode(), SysNative.Modes()));
            if (known != null) ModeRows(c, known.Item1, known.Item2);
            Win(c, "Scale", "ms-settings:display");
            Link(c, "Color profile", "Color Management", () => SetUi.OpenTarget("colorcpl.exe"));
            Pick(c, "Adaptive brightness (plugged in and battery)", new[] { "Off", "On" }, SetSys.Index(true, SetSys.SubVideo, "fbd9aa66-9553-4097-ba44-ed6e9d65eab8"), i => SetPower("SUB_VIDEO", "ADAPTBRIGHT", i));
            TimeoutRow(c, "Turn display off - plugged in", SetSys.ScreenOffMinutes(true), m => SetSys.SetScreenOff(true, m));

            c = Group("Multiple displays");
            Act(c, "PC screen only", null, () => SysNative.Topology(1));
            Act(c, "Duplicate", null, () => SysNative.Topology(2));
            Act(c, "Extend", null, () => SysNative.Topology(4));
            Act(c, "Second screen only", null, () => SysNative.Topology(8));

            More("sys-display-sound");
        }

        void ModeRows(SetCard c, SysNative.DEVMODE now, List<SysNative.DEVMODE> modes)
        {
            var sizes = modes.Select(m => m.dmPelsWidth + " × " + m.dmPelsHeight).Distinct().Reverse().ToArray();
            Pick(c, "Resolution (main display)", sizes, Array.IndexOf(sizes, now.dmPelsWidth + " × " + now.dmPelsHeight), i =>
            {
                var best = modes.Where(m => m.dmPelsWidth + " × " + m.dmPelsHeight == sizes[i]).OrderByDescending(m => m.dmDisplayFrequency).First();
                best.dmDisplayOrientation = now.dmDisplayOrientation;
                return TryMode(best);
            });
            var rates = modes.Where(m => m.dmPelsWidth == now.dmPelsWidth && m.dmPelsHeight == now.dmPelsHeight).Select(m => m.dmDisplayFrequency).Distinct().OrderBy(r => r).ToList();
            Pick(c, "Refresh rate", rates.Select(r => r + " Hz").ToArray(), rates.IndexOf(now.dmDisplayFrequency), i =>
            {
                var m = SysNative.CurrentMode(); m.dmDisplayFrequency = rates[i]; return TryMode(m);
            });
            Pick(c, "Orientation", new[] { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" }, now.dmDisplayOrientation, i =>
            {
                var m = SysNative.CurrentMode();
                if (((m.dmDisplayOrientation ^ i) & 1) != 0) { int w = m.dmPelsWidth; m.dmPelsWidth = m.dmPelsHeight; m.dmPelsHeight = w; }
                m.dmDisplayOrientation = i;
                return TryMode(m);
            });
        }

        void SoundPanel()
        {
            SetCard c = Group("Sound devices");
            string outId = null, inId = null;
            var outs = Audio.Outputs(out outId);
            if (outs.Count > 0) Pick(c, "Output", outs.Select(o => Typography.Safe(o.Value)).ToArray(), outs.FindIndex(o => o.Key == outId), i => { Audio.SetDefault(outs[i].Key); return true; });
            var ins = SysNative.Inputs(out inId);
            if (ins.Count > 0) Pick(c, "Input", ins.Select(o => Typography.Safe(o.Value)).ToArray(), ins.FindIndex(o => o.Key == inId), i => { Audio.SetDefault(ins[i].Key); return true; });
            float mic = SysNative.MicLevel;
            Level(c, "Input volume", mic < 0 ? -1 : (int)Math.Round(mic * 100), 0, 100, v => SysNative.SetMicLevel(v / 100f));

            var apps = AppVolume.List();
            if (apps.Count > 0)
            {
                c = Group("App volume");
                foreach (AppSession s in apps)
                {
                    AppSession app = s;
                    Level(c, Typography.Safe(app.Name), (int)Math.Round(app.Level * 100), 0, 100, v => app.Set(v / 100f));
                }
            }

            c = Group("Sound options");
            const string audio = @"Software\Microsoft\Multimedia\Audio";
            RegSwitch(c, "Mono audio", audio, "AccessibilityMonoMixState", 1, 0, 0, "Audio");
            Win(c, "Spatial sound, effects and enhancements", "ms-settings:sound-defaultoutputproperties");
            Link(c, "Alert and startup sounds", "Sound panel", () => SysNative.Run("control.exe", "mmsys.cpl,,2", 0));
        }

        // Applies a display mode and puts the old one back after 15 s unless it is confirmed.
        bool TryMode(SysNative.DEVMODE mode)
        {
            var before = SysNative.CurrentMode();
            if (!SysNative.Apply(mode)) return false;
            OnUi(() =>
            {
                bool done = false;
                var timer = new Timer { Interval = 15000 };
                timer.Tick += (s, e) => { timer.Stop(); if (!done) { done = true; SysNative.Apply(before); } };
                timer.Start();
                bool keep = MacBox.Show("Keep this display setting? It reverts in 15 seconds.", "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                timer.Dispose();
                if (!done && !keep) SysNative.Apply(before);
                done = true;
                Reload();
            });
            return true;
        }

        static bool SetPower(string sub, string setting, int value)
        {
            return SetSys.Powercfg("/setacvalueindex SCHEME_CURRENT " + sub + " " + setting + " " + value)
                && SetSys.Powercfg("/setdcvalueindex SCHEME_CURRENT " + sub + " " + setting + " " + value)
                && SetSys.Powercfg("/setactive SCHEME_CURRENT");
        }

        // ----- power -----

        void PowerPanel()
        {
            SetCard c = Group("Buttons and lid (plugged in and battery)");
            string[] what = { "Do nothing", "Sleep", "Hibernate", "Shut down" };
            Pick(c, "When I close the lid", what, SetSys.Index(true, SetSys.SubButtons, "5ca83367-6e45-459f-a27b-476b1d01c936"), i => SetPower("SUB_BUTTONS", "LIDACTION", i));
            Pick(c, "When I press the power button", what, SetSys.Index(true, SetSys.SubButtons, "7648efa3-dd9c-4e3e-b566-50f929386280"), i => SetPower("SUB_BUTTONS", "PBUTTONACTION", i));
            Link(c, "Hibernate", null, () => { if (!Application.SetSuspendState(PowerState.Hibernate, false, false)) SetStatus("Hibernate is turned off on this PC."); });
        }

        // ----- personalization -----

        void PersonalPanel()
        {
            SetCard c = Group("Taskbar and desktop");
            Toggle(c, "Automatically hide the taskbar", SysNative.TaskbarAutoHide, v => SysNative.TaskbarAutoHide = v);
            Pick(c, "Taskbar alignment", new[] { "Left", "Center" }, SysNative.Int(Advanced, "TaskbarAl", 1), i => { bool ok = SysNative.Write(Advanced, "TaskbarAl", i); SetUi.BroadcastSettingChange("TraySettings"); return ok; });
            RegSwitch(c, "Hide desktop icons (after Explorer restarts)", Advanced, "HideIcons", 1, 0, 0, "ShellState");
            RegSwitch(c, "Show file name extensions", Advanced, "HideFileExt", 0, 1, 1, "ShellState");
            RegSwitch(c, "Show hidden files", Advanced, "Hidden", 1, 2, 2, "ShellState");

            c = Group("Look");
            Win(c, "Accent color", "ms-settings:colors");
            Win(c, "Themes", "ms-settings:themes");
            Win(c, "Lock screen", "ms-settings:lockscreen");
            Win(c, "Start menu folders", "ms-settings:personalization-start-places");
            Win(c, "Fonts", "ms-settings:fonts");
            Win(c, "Text size", "ms-settings:easeofaccess-display");
            Win(c, "Mouse pointer size and color", "ms-settings:easeofaccess-mousepointer");
        }

        // ----- focus and notifications -----

        void FocusPanel()
        {
            SetCard c = Group("Focus");
            Toggle(c, "Do Not Disturb", DoNotDisturb.IsOn(), on => CcFocus.Switch(on, null, null));
            Win(c, "Focus sessions and automatic rules", "ms-settings:quiethours");

            c = Group("Notifications");
            RegSwitch(c, "Notifications", CdsRoot + "PushNotifications", "ToastEnabled", 1, 0, 1, null);
            RegSwitch(c, "Notification sounds", NotifRoot, "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND", 1, 0, 1, null);
            RegSwitch(c, "Show on the lock screen", NotifRoot, "NOC_GLOBAL_SETTING_ALLOW_TOASTS_ABOVE_LOCK", 1, 0, 1, null);

            More("sys-notif-apps");
        }

        void NotifAppsPanel()
        {
            SetCard c = Group("Apps");
            using (var k = Registry.CurrentUser.OpenSubKey(NotifRoot))
                if (k != null)
                    foreach (string id in k.GetSubKeyNames().OrderBy(AppName))
                        RegSwitch(c, AppName(id), NotifRoot + "\\" + id, "Enabled", 1, 0, 1, null);
        }

        // "Microsoft.WindowsStore_8wekyb3d8bbwe!App" -> "WindowsStore"; a desktop path -> its file name.
        static string AppName(string id)
        {
            string s = id;
            if (s.Contains("#")) s = Path.GetFileNameWithoutExtension(s.Substring(s.LastIndexOf('#') + 1));
            else
            {
                int cut = s.IndexOfAny(new[] { '_', '!' });
                if (cut > 0) s = s.Substring(0, cut);
                if (s.Contains(".") && !s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(s.LastIndexOf('.') + 1);
            }
            return Typography.Safe(s);
        }

        // ----- input -----

        void InputPanel()
        {
            SetCard c = Group("Keyboard");
            foreach (InputLanguage l in InputLanguage.InstalledInputLanguages)
                Info(c, Typography.Safe(l.Culture.EnglishName), Typography.Safe(l.LayoutName));
            Win(c, "Add or change layouts and languages", "ms-settings:regionlanguage");
            Level(c, "Key repeat rate", SysNative.SpiGet(0x0A), 0, 31, v => SysNative.SpiParam(0x0B, v));
            Pick(c, "Delay until repeat", new[] { "Short", "Medium", "Long", "Longest" }, SysNative.SpiGet(0x16), i => SysNative.SpiParam(0x17, i));
            Link(c, "On-screen keyboard", null, () => SetUi.OpenTarget("osk.exe"));
            Link(c, "Emoji panel", "Win + .", () => SysNative.WinChord(false, 0xBE));
            Link(c, "Voice typing", "Win + H", () => SysNative.WinChord(false, 0x48));

            c = Group("Mouse");
            Level(c, "Pointer speed", SysNative.SpiGet(0x70), 1, 20, v => SysNative.SpiValue(0x71, v));
            Pick(c, "Primary button", new[] { "Left", "Right" }, SysNative.GetSystemMetrics(23) != 0 ? 1 : 0, i => { SysNative.SwapMouseButton(i == 1); SysNative.Write(@"Control Panel\Mouse", "SwapMouseButtons", i.ToString()); return true; });
            Toggle(c, "Enhance pointer precision", SysNative.Precision(), v => SysNative.SetPrecision(v));
            Level(c, "Lines to scroll", SysNative.SpiGet(0x68), 1, 20, v => SysNative.SpiParam(0x69, v));
            Toggle(c, "Pointer trails", SysNative.SpiGet(0x5E) > 1, v => SysNative.SpiParam(0x5D, v ? 7 : 0));

            const string pad = CdsRoot + "PrecisionTouchPad";
            c = Group("Touchpad (applies after sign-out)");
            RegSwitch(c, "Touchpad", pad + @"\Status", "Enabled", 1, 0, 1, null);
            Level(c, "Touchpad speed", SysNative.Int(pad, "CursorSpeed", 10), 1, 20, v => SysNative.Write(pad, "CursorSpeed", v));
            RegSwitch(c, "Tap to click", pad, "TapsEnabled", 1, 0, 1, null);
            RegSwitch(c, "Two-finger scroll", pad, "PanEnabled", 1, 0, 1, null);
            RegSwitch(c, "Natural scrolling", pad, "ScrollDirection", 0, -1, 0, null);
            RegSwitch(c, "Pinch to zoom", pad, "ZoomEnabled", 1, 0, 1, null);
            Win(c, "Touchpad gestures", "ms-settings:devices-touchpad");
            Link(c, "MacDock gestures", null, () => GoTo("touchpad", true));

            c = Group("Pen and touch");
            Win(c, "Pen and Windows Ink", "ms-settings:pen");
            Win(c, "Touch", "ms-settings:devices-touch");
        }

        // ----- system -----

        void SystemPanel()
        {
            SetCard c = Group("Storage");
            var drives = Load("drives", () => DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new[] { d.Name, Bytes(d.AvailableFreeSpace) + " free of " + Bytes(d.TotalSize) }).ToList());
            if (drives != null) foreach (string[] d in drives) Info(c, d[0], d[1]);
            RegSwitch(c, "Storage Sense", CdsRoot + @"StorageSense\Parameters\StoragePolicy", "01", 1, 0, 0, null);
            Link(c, "Clean temporary files", "PC Manager", () => PCManagerApp.OpenWindow());
            Link(c, "Empty Recycle Bin...", null, Confirm("Permanently delete everything in the Recycle Bin?", () => System.Threading.Tasks.Task.Run((Action)SysNative.EmptyBin)));

            c = Group("Clipboard and sharing");
            RegSwitch(c, "Clipboard history", @"Software\Microsoft\Clipboard", "EnableClipboardHistory", 1, 0, 0, null);
            Win(c, "Nearby sharing", "ms-settings:crossdevice");
            Win(c, "Remote Desktop (needs administrator)", "ms-settings:remotedesktop");

            c = Group("Gaming");
            const string bar = @"Software\Microsoft\GameBar";
            RegSwitch(c, "Game Mode", bar, "AutoGameModeEnabled", 1, 0, 1, null);
            RegSwitch(c, "Open Game Bar with the controller button", bar, "UseNexusForGameBarEnabled", 1, 0, 1, null);
            Win(c, "Game Bar", "ms-settings:gaming-gamebar");

            c = Group("Windows and multitasking");
            Toggle(c, "Snap windows", SysNative.SpiGet(0x82) != 0, v => SysNative.SpiParam(0x83, v ? 1 : 0));
            RegSwitch(c, "Snap layouts on the maximize button", Advanced, "EnableSnapAssistFlyout", 1, 0, 1, "TraySettings");
            RegSwitch(c, "Suggest what to snap next", Advanced, "SnapAssist", 1, 0, 1, null);
            Pick(c, "Alt + Tab shows", new[] { "Windows and all tabs", "Windows and 5 tabs", "Windows and 3 tabs", "Windows only" }, SysNative.Int(Advanced, "MultiTaskingAltTabFilter", 2),
                i => SysNative.Write(Advanced, "MultiTaskingAltTabFilter", i));
            Link(c, "Virtual desktops", "Win + Tab", () => SysNative.WinChord(false, 0x09));

            c = Group("This PC");
            Info(c, "Name", Environment.MachineName);
            Info(c, "Windows build", Environment.OSVersion.Version.ToString());
            Info(c, "Processor", Typography.Safe((SysNative.Reg(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", Registry.LocalMachine) as string ?? "").Trim()));
            Info(c, "Running for", (int)TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount)).TotalHours + " hours");
            Win(c, "Rename this PC (needs administrator)", "ms-settings:about");
        }

        // ----- apps -----

        void AppsPanel()
        {
            SetCard c = Group("Defaults and background");
            Win(c, "Default apps", "ms-settings:defaultapps");
            Win(c, "Background activity", "ms-settings:appsfeatures");

            More("sys-apps-startup", "sys-apps-installed");
        }

        void StartupPanel()
        {
            const string run = CdsRoot + "Run", approved = CdsRoot + @"Explorer\StartupApproved\Run";
            SetCard c = Group("Start with Windows");
            using (var k = Registry.CurrentUser.OpenSubKey(run))
                if (k != null)
                    foreach (string n in k.GetValueNames())
                    {
                        string name = n;
                        if (name == "MacDock") continue; // MacDock's own switch is under General
                        var state = SysNative.Reg(approved, name) as byte[];
                        Toggle(c, Typography.Safe(name), state == null || (state[0] & 1) == 0, v =>
                        {
                            var data = new byte[12]; data[0] = (byte)(v ? 2 : 3);
                            SysNative.Write(approved, name, data);
                        });
                    }
            Win(c, "All startup apps", "ms-settings:startupapps");

        }

        void InstalledPanel()
        {
            SetCard c = Group("Installed apps (click to uninstall)");
            var apps = Load("apps", InstalledApps);
            if (apps == null) Info(c, "Loading...", null);
            else foreach (string[] a in apps)
            {
                string name = a[0], command = a[1];
                Link(c, Typography.Safe(name), null, Confirm("Uninstall " + name + "? Its own uninstaller will open.", () =>
                {
                    try
                    {
                        string exe, args;
                        Uninstaller.ParseCommand(command, out exe, out args);
                        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
                    }
                    catch (Exception ex) { Program.Log(ex); SetStatus("Couldn't start the uninstaller."); }
                }));
            }
        }

        static List<string[]> InstalledApps()
        {
            var found = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
            const string key = CdsRoot + "Uninstall";
            foreach (var root in new[] { Registry.CurrentUser.OpenSubKey(key), Registry.LocalMachine.OpenSubKey(key), Registry.LocalMachine.OpenSubKey(@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall") })
            {
                if (root == null) continue;
                using (root)
                    foreach (string sub in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(sub))
                        {
                            string name = k.GetValue("DisplayName") as string, cmd = k.GetValue("UninstallString") as string;
                            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cmd) && !1.Equals(k.GetValue("SystemComponent"))) found[name] = cmd;
                        }
            }
            return found.Select(p => new[] { p.Key, p.Value }).ToList();
        }

        // ----- time, update, accounts -----

        void TimePanel()
        {
            SetCard c = Group("Date and time");
            Info(c, "Now", DateTime.Now.ToString("f"));
            Info(c, "Time zone", Typography.Safe(TimeZoneInfo.Local.DisplayName));
            Toggle(c, "24-hour clock", (SysNative.Reg(@"Control Panel\International", "sShortTime") as string ?? "").Contains("H"), v => { SysNative.SetClock(v); SetUi.BroadcastSettingChange("intl"); });
            Info(c, "Region", System.Globalization.RegionInfo.CurrentRegion.EnglishName);
            Info(c, "Language", System.Globalization.CultureInfo.CurrentUICulture.EnglishName);
            Win(c, "Set date, time or zone", "ms-settings:dateandtime");
            Win(c, "Change region or language", "ms-settings:regionlanguage");
        }

        void UpdatePanel()
        {
            SetCard c = Group("Updates");
            var last = SysNative.Reg(@"Software\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesExpiryTime", Registry.LocalMachine) as string;
            DateTime until;
            Info(c, "Status", last != null && DateTime.TryParse(last, out until) && until > DateTime.Now ? "Paused until " + until.ToString("d") : "Not paused");
            Win(c, "Check for updates", "ms-settings:windowsupdate-action");
            Win(c, "Pause updates (needs administrator)", "ms-settings:windowsupdate");
        }

        void AccountsPanel()
        {
            SetCard c = Group("Sign-in");
            RegSwitch(c, "Dynamic lock (needs a paired phone)", @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "EnableGoodbye", 1, 0, 0, null);
            Win(c, "Sign-in options", "ms-settings:signinoptions");
            Win(c, "Lock after inactivity", "ms-settings:signinoptions");
        }

        // ----- privacy and security -----

        void PermissionsPanel()
        {
            foreach (string[] cap in new[] { new[] { "webcam", "Camera" }, new[] { "microphone", "Microphone" }, new[] { "location", "Location" } })
            {
                SetCard c = Group(cap[1]);
                string root = Consent + cap[0];
                AllowSwitch(c, cap[1] + " access", root);
                using (var k = Registry.CurrentUser.OpenSubKey(root))
                    if (k != null)
                        foreach (string id in k.GetSubKeyNames())
                            AllowSwitch(c, id == "NonPackaged" ? "Desktop apps" : AppName(id), root + "\\" + id);
            }

        }

        void PrivacyPanel()
        {
            More("sys-privacy-permissions");
            SetCard s = Group("Security");
            const string fw = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\";
            bool wall = new[] { "StandardProfile", "PublicProfile", "DomainProfile" }.All(p => 1.Equals(SysNative.Reg(fw + p, "EnableFirewall", Registry.LocalMachine)));
            Info(s, "Firewall", wall ? "On" : "Off for at least one network type");
            Win(s, "Firewall settings", "windowsdefender://network");
            string mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
            Link(s, "Defender quick scan", null, () =>
            {
                SetStatus(SysNative.Run(mp, "-Scan -ScanType 1", 0) ? "Quick scan started; results appear in Windows Security." : "Couldn't start the scan.");
            });
            Win(s, "Virus and threat protection", "windowsdefender://threat");
            Win(s, "SmartScreen", "windowsdefender://appbrowser");
            Win(s, "Clear activity history", "ms-settings:privacy-activityhistory");
        }

        void AllowSwitch(SetCard c, string label, string path)
        {
            Toggle(c, label, !"Deny".Equals(SysNative.Reg(path, "Value")), v => { if (!SysNative.Write(path, "Value", v ? "Allow" : "Deny")) SetStatus("Windows refused the change."); });
        }

        // ----- accessibility -----

        void AccessPanel()
        {
            SetCard c = Group("Seeing and hearing");
            ProgramSwitch(c, "Magnifier", "magnify");
            ProgramSwitch(c, "Narrator", "narrator");
            Link(c, "Live captions", "Win + Ctrl + L", () => SysNative.WinChord(true, 0x4C));
            RegSwitch(c, "Mono audio", @"Software\Microsoft\Multimedia\Audio", "AccessibilityMonoMixState", 1, 0, 0, "Audio");
            Toggle(c, "Visual alerts for sounds", SysNative.AccessOn(0x40, (IntPtr.Size == 8 ? 56 : 48)), v => SysNative.SetAccess(0x40, 0x41, (IntPtr.Size == 8 ? 56 : 48), v));
            Win(c, "Color filters", "ms-settings:easeofaccess-colorfilter");
            Win(c, "Contrast themes", "ms-settings:easeofaccess-highcontrast");
            Win(c, "Text size", "ms-settings:easeofaccess-display");
            Win(c, "Pointer size and color", "ms-settings:easeofaccess-mousepointer");
            Win(c, "Caption style", "ms-settings:easeofaccess-closedcaptioning");

            c = Group("Keyboard");
            Toggle(c, "Sticky keys", SysNative.AccessOn(0x3A, 8), v => SysNative.SetAccess(0x3A, 0x3B, 8, v));
            Toggle(c, "Filter keys", SysNative.AccessOn(0x32, 24), v => SysNative.SetAccess(0x32, 0x33, 24, v));
        }

        void ProgramSwitch(SetCard c, string label, string process)
        {
            Toggle(c, label, Process.GetProcessesByName(process).Length > 0, v =>
            {
                try
                {
                    if (v) SetUi.OpenTarget(process + ".exe");
                    else foreach (Process p in Process.GetProcessesByName(process)) p.Kill();
                }
                catch (Exception ex) { Program.Log(ex); SetStatus("Windows didn't let MacDock close " + label + "."); }
            });
        }

        // ----- devices -----

        void DevicesPanel()
        {
            SetCard c = Group("Printers and scanners");
            var printers = Load("printers", () => PrinterSettings.InstalledPrinters.Cast<string>().ToList());
            if (printers != null) foreach (string p in printers) Info(c, Typography.Safe(p), null);
            Win(c, "Add or manage printers", "ms-settings:printers");

            var usb = Load("usb", () => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).Select(d => d.Name.Substring(0, 2)).ToList());
            if (usb != null && usb.Count > 0)
            {
                c = Group("USB drives");
                foreach (string u in usb)
                {
                    string letter = u;
                    Link(c, letter, "Eject", () => Eject(letter));
                }
            }

            c = Group("Connected devices");
            Win(c, "All devices", "ms-settings:connecteddevices");
            Link(c, "Phone Link", null, () => SetUi.OpenTarget("ms-phone:"));
            Win(c, "Cameras", "ms-settings:camera");
            const string autoplay = CdsRoot + @"Explorer\AutoplayHandlers";
            RegSwitch(c, "AutoPlay", autoplay, "DisableAutoplay", 0, 1, 0, null);
        }

        // The same Eject as File Explorer's right-click menu.
        void Eject(string letter)
        {
            try
            {
                const System.Reflection.BindingFlags call = System.Reflection.BindingFlags.InvokeMethod;
                object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                object folder = shell.GetType().InvokeMember("NameSpace", call, null, shell, new object[] { 17 });
                object item = folder.GetType().InvokeMember("ParseName", call, null, folder, new object[] { letter + "\\" });
                item.GetType().InvokeMember("InvokeVerb", call, null, item, new object[] { "Eject" });
            }
            catch (Exception ex) { Program.Log("Eject " + letter + ": " + ex.Message); SetStatus("Couldn't eject " + letter); }
        }
    }
}
