using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WxxyClient
{
    public class PhysicalAdapterInfo
    {
        public string Id = "";
        public string Name = "";
        public string Description = "";
        public int IfIndex = 0;
        public bool IsWireless = false;
        public IPAddress IpAddress = null;
        public int PrefixLength = 24;
        public string NetworkName = "";
        public bool HasSystemInternet = false;

        public string DisplayNetwork
        {
            get
            {
                if (!string.IsNullOrEmpty(NetworkName)) return NetworkName;
                if (!string.IsNullOrEmpty(Name)) return Name;
                return IpAddress != null ? IpAddress.ToString() : "未知网络";
            }
        }
    }

    public class NetworkSnapshot
    {
        public List<PhysicalAdapterInfo> Adapters = new List<PhysicalAdapterInfo>();
        public bool HasTunAdapter = false;
        public string TunAdapterName = "";

        public bool HasAnyWirelessConnection
        {
            get
            {
                for (int i = 0; i < Adapters.Count; i++)
                {
                    if (Adapters[i].IsWireless) return true;
                }
                return false;
            }
        }

        public PhysicalAdapterInfo PrimaryAdapter
        {
            get
            {
                if (Adapters.Count == 0) return null;
                for (int i = 0; i < Adapters.Count; i++)
                {
                    if (Adapters[i].HasSystemInternet && Adapters[i].IsWireless) return Adapters[i];
                }
                for (int i = 0; i < Adapters.Count; i++)
                {
                    if (Adapters[i].HasSystemInternet) return Adapters[i];
                }
                return Adapters[0];
            }
        }
    }

    public static class Net
    {
        private const int IP_UNICAST_IF = 31;

        private class Probe
        {
            public Socket Sock;
            public IAsyncResult Ar;
        }

        private static readonly object _statLock = new object();
        private static List<NetworkInterface> _ifaces = new List<NetworkInterface>();
        private static DateTime _ifacesAt = DateTime.MinValue;

        public static bool TcpOnce(string endpoint, int timeoutMs)
        {
            string host; int port;
            if (!ParseEndpoint(endpoint, out host, out port)) return false;
            return TcpOnceBound(0, host, port, timeoutMs);
        }

        public static bool TcpOnce(string host, int port, int timeoutMs)
        {
            return TcpOnceBound(0, host, port, timeoutMs);
        }

        public static bool TcpOnceBound(int ifIndex, string endpoint, int timeoutMs)
        {
            string host; int port;
            if (!ParseEndpoint(endpoint, out host, out port)) return false;
            return TcpOnceBound(ifIndex, host, port, timeoutMs);
        }

        public static bool TcpOnceBound(int ifIndex, string host, int port, int timeoutMs)
        {
            Socket s = null;
            try
            {
                s = CreateBoundTcpSocket(ifIndex);
                IAsyncResult ar = s.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return false;
                s.EndConnect(ar);
                return s.Connected;
            }
            catch { return false; }
            finally { CloseQuietly(s); }
        }

        // 多个目标并发探测，任意一个连通立即返回 true。
        public static bool AnyTcp(IEnumerable<string> endpoints, int timeoutMs)
        {
            return AnyTcpBound(0, endpoints, timeoutMs);
        }

        public static bool AnyTcpBound(int ifIndex, IEnumerable<string> endpoints, int timeoutMs)
        {
            List<Probe> probes = new List<Probe>();
            foreach (string ep in endpoints)
            {
                string host; int port;
                if (!ParseEndpoint(ep, out host, out port)) continue;
                Socket s = null;
                try
                {
                    s = CreateBoundTcpSocket(ifIndex);
                    IAsyncResult ar = s.BeginConnect(host, port, null, null);
                    Probe p = new Probe();
                    p.Sock = s;
                    p.Ar = ar;
                    probes.Add(p);
                }
                catch { CloseQuietly(s); }
            }

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            try
            {
                while (probes.Count > 0)
                {
                    int remain = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    if (remain <= 0) return false;

                    WaitHandle[] handles = new WaitHandle[probes.Count];
                    for (int i = 0; i < probes.Count; i++) handles[i] = probes[i].Ar.AsyncWaitHandle;

                    int idx = WaitHandle.WaitAny(handles, Math.Min(remain, 200));
                    if (idx == WaitHandle.WaitTimeout) continue;

                    Probe p = probes[idx];
                    probes.RemoveAt(idx);
                    try
                    {
                        p.Sock.EndConnect(p.Ar);
                        if (p.Sock.Connected) return true;
                    }
                    catch { }
                    finally { CloseQuietly(p.Sock); }
                }
            }
            finally
            {
                foreach (Probe p in probes) CloseQuietly(p.Sock);
            }
            return false;
        }

        // 绑定到指定物理网卡发送 HTTP/1.1 GET 请求，彻底绕过系统代理与 TUN 虚拟网卡。
        public static bool HttpGetBound(int ifIndex, string url, int timeoutMs, string userAgent,
            out int statusCode, out string body, out IPAddress localIp, out string error)
        {
            statusCode = 0;
            body = "";
            localIp = null;
            error = "";

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                error = "无效的 URL";
                return false;
            }
            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            {
                error = "仅支持 HTTP 直连认证";
                return false;
            }

            Socket s = null;
            try
            {
                int port = uri.Port > 0 ? uri.Port : 80;
                s = CreateBoundTcpSocket(ifIndex);
                s.SendTimeout = timeoutMs;
                s.ReceiveTimeout = timeoutMs;

                IAsyncResult ar = s.BeginConnect(uri.Host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false))
                {
                    error = "操作超时";
                    return false;
                }
                s.EndConnect(ar);
                if (!s.Connected)
                {
                    error = "连接失败";
                    return false;
                }

                IPEndPoint lep = s.LocalEndPoint as IPEndPoint;
                if (lep != null && lep.AddressFamily == AddressFamily.InterNetwork)
                    localIp = lep.Address;

                string hostHeader = (port == 80) ? uri.Host : (uri.Host + ":" + port);
                string req = "GET " + uri.PathAndQuery + " HTTP/1.1\r\n" +
                             "Host: " + hostHeader + "\r\n" +
                             "User-Agent: " + (string.IsNullOrEmpty(userAgent) ? "WxxyClient/2.0" : userAgent) + "\r\n" +
                             "Accept: */*\r\n" +
                             "Connection: close\r\n\r\n";

                byte[] reqBytes = Encoding.ASCII.GetBytes(req);
                s.Send(reqBytes);

                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[4096];
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (true)
                    {
                        int remain = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                        if (remain <= 0) throw new TimeoutException("操作超时");
                        s.ReceiveTimeout = Math.Max(200, remain);
                        int n = s.Receive(buf);
                        if (n <= 0) break;
                        ms.Write(buf, 0, n);
                        if (ms.Length > 256 * 1024) break;
                    }

                    byte[] raw = ms.ToArray();
                    ParseHttpResponse(raw, out statusCode, out body);
                    return true;
                }
            }
            catch (TimeoutException ex)
            {
                error = ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                CloseQuietly(s);
            }
        }

        private static void ParseHttpResponse(byte[] raw, out int statusCode, out string body)
        {
            statusCode = 0;
            body = "";
            if (raw == null || raw.Length == 0) return;

            int headerEnd = -1;
            int sepLen = 4;
            for (int i = 0; i <= raw.Length - 4; i++)
            {
                if (raw[i] == 13 && raw[i + 1] == 10 && raw[i + 2] == 13 && raw[i + 3] == 10)
                {
                    headerEnd = i;
                    sepLen = 4;
                    break;
                }
            }
            if (headerEnd < 0)
            {
                for (int i = 0; i <= raw.Length - 2; i++)
                {
                    if (raw[i] == 10 && raw[i + 1] == 10)
                    {
                        headerEnd = i;
                        sepLen = 2;
                        break;
                    }
                }
            }
            if (headerEnd < 0)
            {
                body = Encoding.UTF8.GetString(raw);
                return;
            }

            string headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
            string[] lines = headerText.Replace("\r\n", "\n").Split('\n');
            if (lines.Length > 0)
            {
                string[] parts = lines[0].Split(' ');
                if (parts.Length >= 2)
                {
                    int code;
                    if (int.TryParse(parts[1], out code)) statusCode = code;
                }
            }

            bool chunked = false;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) &&
                    lines[i].IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    chunked = true;
                    break;
                }
            }

            int bodyStart = headerEnd + sepLen;
            int bodyLen = raw.Length - bodyStart;
            if (bodyLen <= 0) return;

            if (chunked)
                body = DecodeChunked(raw, bodyStart, bodyLen);
            else
                body = Encoding.UTF8.GetString(raw, bodyStart, bodyLen);
        }

        private static string DecodeChunked(byte[] raw, int offset, int length)
        {
            try
            {
                using (MemoryStream outMs = new MemoryStream())
                {
                    int pos = offset;
                    int end = offset + length;
                    while (pos < end)
                    {
                        int lineEnd = -1;
                        for (int i = pos; i < end - 1; i++)
                        {
                            if (raw[i] == 13 && raw[i + 1] == 10) { lineEnd = i; break; }
                        }
                        if (lineEnd < 0) break;
                        string sizeLine = Encoding.ASCII.GetString(raw, pos, lineEnd - pos).Trim();
                        int semi = sizeLine.IndexOf(';');
                        if (semi >= 0) sizeLine = sizeLine.Substring(0, semi).Trim();
                        int chunkSize;
                        if (!int.TryParse(sizeLine, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out chunkSize) || chunkSize <= 0)
                            break;
                        pos = lineEnd + 2;
                        if (pos + chunkSize > end) chunkSize = end - pos;
                        outMs.Write(raw, pos, chunkSize);
                        pos += chunkSize + 2;
                    }
                    return Encoding.UTF8.GetString(outMs.ToArray());
                }
            }
            catch
            {
                return Encoding.UTF8.GetString(raw, offset, length);
            }
        }

        private static Socket CreateBoundTcpSocket(int ifIndex)
        {
            Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            if (ifIndex > 0)
            {
                // IP_UNICAST_IF 在 IPv4 上需要网络字节序（大端）的接口索引。
                int beIndex = IPAddress.HostToNetworkOrder(ifIndex);
                s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)IP_UNICAST_IF, beIndex);
            }
            return s;
        }

        private static void CloseQuietly(Socket s)
        {
            if (s == null) return;
            try { s.Close(); } catch { }
        }

        // 获取当前所有活跃物理网卡与代理 TUN 状态，以及 Windows NLM 提供的网络名称（免管理员/免定位权限）。
        public static NetworkSnapshot CaptureNetworkSnapshot()
        {
            NetworkSnapshot snap = new NetworkSnapshot();
            Dictionary<string, string> netNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> netInternet = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            QueryNetworkListManager(netNames, netInternet);

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); } catch { continue; }

                    IPAddress ipv4 = null;
                    int prefix = 24;
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        IPAddress a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = a.GetAddressBytes();
                        if (b[0] == 127 || (b[0] == 169 && b[1] == 254)) continue;
                        ipv4 = a;
                        try { if (ua.PrefixLength > 0 && ua.PrefixLength <= 32) prefix = ua.PrefixLength; } catch { }
                        break;
                    }

                    if (ipv4 == null) continue;

                    if (IsTunAddress(ipv4) || IsTunAdapter(ni))
                    {
                        snap.HasTunAdapter = true;
                        if (string.IsNullOrEmpty(snap.TunAdapterName)) snap.TunAdapterName = ni.Name;
                        continue;
                    }

                    if (IsVirtualAdapter(ni)) continue;

                    IPv4InterfaceProperties v4Props = null;
                    try { v4Props = props.GetIPv4Properties(); } catch { }
                    if (v4Props == null || v4Props.Index <= 0) continue;

                    // 排除没有默认网关的孤立网卡（例如点对点/未联网内网口），除非本身就是 10.x。
                    bool hasGateway = false;
                    try
                    {
                        foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                        {
                            if (gw.Address != null && gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                                !IPAddress.Any.Equals(gw.Address))
                            {
                                hasGateway = true;
                                break;
                            }
                        }
                    }
                    catch { }
                    if (!hasGateway && ipv4.GetAddressBytes()[0] != 10) continue;

                    PhysicalAdapterInfo info = new PhysicalAdapterInfo();
                    info.Id = NormalizeGuid(ni.Id);
                    info.Name = ni.Name ?? "";
                    info.Description = ni.Description ?? "";
                    info.IfIndex = v4Props.Index;
                    info.IsWireless = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    info.IpAddress = ipv4;
                    info.PrefixLength = prefix;

                    string netName;
                    if (netNames.TryGetValue(info.Id, out netName)) info.NetworkName = netName;
                    bool hasNet;
                    if (netInternet.TryGetValue(info.Id, out hasNet)) info.HasSystemInternet = hasNet;

                    snap.Adapters.Add(info);
                }
            }
            catch { }

            return snap;
        }

        // 在真实物理网卡上逐个探测认证服务器；wiredOnly=true 时只探测有线网卡，完全跳过无线/热点。
        public static PhysicalAdapterInfo FindCampusAdapter(NetworkSnapshot snap, string portalHost, int portalPort, int timeoutMs)
        {
            return FindCampusAdapter(snap, portalHost, portalPort, timeoutMs, false, "");
        }

        public static PhysicalAdapterInfo FindCampusAdapter(NetworkSnapshot snap, string portalHost, int portalPort, int timeoutMs, bool wiredOnly, string campusSsid)
        {
            if (snap == null || snap.Adapters.Count == 0) return null;

            IPAddress portalIp = null;
            IPAddress.TryParse(portalHost ?? "", out portalIp);
            byte[] pb = (portalIp != null && portalIp.AddressFamily == AddressFamily.InterNetwork) ? portalIp.GetAddressBytes() : null;

            List<PhysicalAdapterInfo> ordered = new List<PhysicalAdapterInfo>();
            for (int i = 0; i < snap.Adapters.Count; i++)
            {
                PhysicalAdapterInfo a = snap.Adapters[i];
                if (wiredOnly && a.IsWireless) continue;
                ordered.Add(a);
            }
            if (ordered.Count == 0) return null;

            ordered.Sort(delegate(PhysicalAdapterInfo a, PhysicalAdapterInfo b)
            {
                int sa = ScoreCampusCandidate(a, pb);
                int sb = ScoreCampusCandidate(b, pb);
                return sb.CompareTo(sa);
            });

            for (int i = 0; i < ordered.Count; i++)
            {
                PhysicalAdapterInfo a = ordered[i];
                bool isNamedCampus = !string.IsNullOrEmpty(campusSsid) &&
                    !string.IsNullOrEmpty(a.NetworkName) &&
                    a.NetworkName.IndexOf(campusSsid, StringComparison.OrdinalIgnoreCase) >= 0;
                int probeMs = isNamedCampus ? Math.Max(timeoutMs, 1200) : timeoutMs;
                if (TcpOnceBound(a.IfIndex, portalHost, portalPort, probeMs))
                    return a;
                if (isNamedCampus && TcpOnceBound(a.IfIndex, portalHost, portalPort, probeMs))
                    return a;
            }
            return null;
        }

        private static int ScoreCampusCandidate(PhysicalAdapterInfo a, byte[] portalBytes)
        {
            int score = 0;
            if (!a.IsWireless) score += 20;
            if (!string.IsNullOrEmpty(a.NetworkName) && a.NetworkName.IndexOf("wxxy", StringComparison.OrdinalIgnoreCase) >= 0)
                score += 50;
            if (a.IpAddress != null)
            {
                byte[] b = a.IpAddress.GetAddressBytes();
                if (portalBytes != null && b[0] == portalBytes[0] && b[1] == portalBytes[1]) score += 40;
                else if (portalBytes != null && b[0] == portalBytes[0]) score += 10;
            }
            return score;
        }

        public static bool IsTunAddress(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 198 && (b[1] == 18 || b[1] == 19);
        }

        private static bool IsTunAdapter(NetworkInterface ni)
        {
            if (ni == null) return false;
            string text = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            string[] keys = new string[] { "wintun", "meta tunnel", "flclash", "clash", "mihomo", "sing-box", "singbox", "tun " };
            foreach (string k in keys)
            {
                if (text.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        public static bool IsVirtualAdapter(NetworkInterface ni)
        {
            if (ni == null) return true;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) return true;
            string text = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
            string[] keys = new string[] { "tun", "tap-", "tap ", "wintun", "meta tunnel", "wireguard", "flclash", "clash", "mihomo", "sing-box", "singbox", "tailscale", "zerotier", "oray", "vpn", "virtual", "hyper-v", "vmware", "virtualbox", "loopback" };
            foreach (string k in keys)
            {
                if (text.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static string NormalizeGuid(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            Guid g;
            if (Guid.TryParse(id, out g)) return g.ToString("D").ToLowerInvariant();
            return id.Trim().ToLowerInvariant();
        }

        // ---------- Windows NetworkListManager COM（无管理员权限、无定位权限） ----------

        [ComImport]
        [Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
        private class NetworkListManagerClass { }

        [ComImport]
        [Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B")]
        [InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface INetworkListManager
        {
            [return: MarshalAs(UnmanagedType.Interface)]
            object GetNetworks(int Flags);
            [return: MarshalAs(UnmanagedType.Interface)]
            object GetNetwork(Guid gdNetworkId);
            [return: MarshalAs(UnmanagedType.Interface)]
            IEnumNetworkConnections GetNetworkConnections();
            [return: MarshalAs(UnmanagedType.Interface)]
            object GetNetworkConnection(Guid gdNetworkConnectionId);
            bool IsConnectedToInternet { get; }
            bool IsConnected { get; }
            int GetConnectivity();
        }

        [ComImport]
        [Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B")]
        [InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IEnumNetworkConnections
        {
            object _NewEnum { [return: MarshalAs(UnmanagedType.Interface)] get; }
            void Next(uint celt, [Out, MarshalAs(UnmanagedType.Interface)] out INetworkConnection rgelt, out uint pceltFetched);
        }

        [ComImport]
        [Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
        [InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface INetworkConnection
        {
            [return: MarshalAs(UnmanagedType.Interface)]
            INetwork GetNetwork();
            bool IsConnectedToInternet { get; }
            bool IsConnected { get; }
            int GetConnectivity();
            Guid GetConnectionId();
            Guid GetAdapterId();
            int GetDomainType();
        }

        [ComImport]
        [Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
        [InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface INetwork
        {
            [return: MarshalAs(UnmanagedType.BStr)]
            string GetName();
        }

        private static void QueryNetworkListManager(Dictionary<string, string> names, Dictionary<string, bool> internet)
        {
            try
            {
                INetworkListManager mgr = (INetworkListManager)new NetworkListManagerClass();
                IEnumNetworkConnections en = mgr.GetNetworkConnections();
                if (en == null) return;
                while (true)
                {
                    INetworkConnection conn;
                    uint fetched = 0;
                    en.Next(1, out conn, out fetched);
                    if (fetched == 0 || conn == null) break;
                    try
                    {
                        string aid = conn.GetAdapterId().ToString("D").ToLowerInvariant();
                        INetwork net = conn.GetNetwork();
                        string name = net != null ? (net.GetName() ?? "") : "";
                        bool isInternet = false;
                        try { isInternet = conn.IsConnectedToInternet; } catch { }
                        if (!string.IsNullOrEmpty(name)) names[aid] = name;
                        internet[aid] = isInternet;
                    }
                    catch { }
                    finally
                    {
                        try { Marshal.ReleaseComObject(conn); } catch { }
                    }
                }
                try { Marshal.ReleaseComObject(en); } catch { }
                try { Marshal.ReleaseComObject(mgr); } catch { }
            }
            catch { }
        }

        // 本机累计收发字节数；接口列表缓存 60 秒，读取计数器本身很快。
        public static void TrafficTotals(out long received, out long sent)
        {
            received = 0;
            sent = 0;
            DateTime now = DateTime.Now;
            lock (_statLock)
            {
                if (_ifaces.Count == 0 || (now - _ifacesAt).TotalSeconds >= 60)
                {
                    try
                    {
                        _ifaces = new List<NetworkInterface>();
                        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (ni.OperationalStatus != OperationalStatus.Up) continue;
                            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                            _ifaces.Add(ni);
                        }
                    }
                    catch { _ifaces = new List<NetworkInterface>(); }
                    _ifacesAt = now;
                }
            }

            long rx = 0;
            long tx = 0;
            List<NetworkInterface> list;
            lock (_statLock) { list = new List<NetworkInterface>(_ifaces); }
            foreach (NetworkInterface ni in list)
            {
                try
                {
                    IPv4InterfaceStatistics v4 = ni.GetIPv4Statistics();
                    rx += v4.BytesReceived;
                    tx += v4.BytesSent;
                }
                catch { }
            }
            received = rx;
            sent = tx;
        }

        public static double BytesTotal()
        {
            long rx, tx;
            TrafficTotals(out rx, out tx);
            return (double)rx + (double)tx;
        }

        public static bool ParseEndpoint(string endpoint, out string host, out int port)
        {
            host = ""; port = 0;
            if (string.IsNullOrEmpty(endpoint)) return false;
            endpoint = endpoint.Trim();
            int idx = endpoint.LastIndexOf(':');
            if (idx <= 0 || idx >= endpoint.Length - 1) return false;
            host = endpoint.Substring(0, idx).Trim();
            if (host.StartsWith("[") && host.EndsWith("]")) host = host.Substring(1, host.Length - 2);
            return int.TryParse(endpoint.Substring(idx + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;
        }
    }
}
