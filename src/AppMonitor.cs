using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WxxyClient
{
    public class MonitorStatus
    {
        public string State = "Idle";
        public string Detail = "等待启动";
        public string Ip = "";
        public string NetworkName = "";
        public bool TunBypassed = false;
        public DateTime LastCheck = DateTime.MinValue;
        public DateTime LastLogin = DateTime.MinValue;
        public double LastLoginSeconds = 0;

        public MonitorStatus Clone()
        {
            MonitorStatus c = new MonitorStatus();
            c.State = State;
            c.Detail = Detail;
            c.Ip = Ip;
            c.NetworkName = NetworkName;
            c.TunBypassed = TunBypassed;
            c.LastCheck = LastCheck;
            c.LastLogin = LastLogin;
            c.LastLoginSeconds = LastLoginSeconds;
            return c;
        }
    }

    public class Notice
    {
        public string Title;
        public string Text;
        public ToolTipIcon Icon;
        public Notice(string title, string text, ToolTipIcon icon)
        {
            Title = title; Text = text; Icon = icon;
        }
    }

    public class AppMonitor : IDisposable
    {
        private readonly AppConfig _cfg;
        private readonly Logger _log;
        private readonly ConcurrentQueue<Notice> _notices;
        private readonly object _statusLock = new object();
        private readonly object _loginLock = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly NetworkAddressChangedEventHandler _addrHandler;
        private readonly NetworkAvailabilityChangedEventHandler _availHandler;
        private readonly PowerModeChangedEventHandler _powerHandler;
        private readonly SessionSwitchEventHandler _sessionHandler;

        private Thread _thread;
        private volatile bool _stop;
        private volatile bool _paused;
        private int _manualBusy;

        private MonitorStatus _status = new MonitorStatus();
        private int _failStreak;
        private DateTime _lastAttempt = DateTime.MinValue;
        private DateTime _boostUntil = DateTime.MinValue;
        private DateTime _nextFullProbe = DateTime.MinValue;
        private DateTime _curfewUntil = DateTime.MinValue;
        private double _lastBytes = -1;
        private DateTime _lastWifiTry = DateTime.MinValue;
        private string _lastNotify = "";
        private string _lastLoggedKey = "";
        private string _lastNetworkKey = "";
        private string _tunLoggedName = "";

        // 已确认当前物理网络不是校园网（热点/家里 Wi-Fi/拔网线）后，不再每 30s 盲探 10.1.99.100，仅靠系统事件 + 5 分钟兜底。
        private string _confirmedNonCampusKey = "";
        private DateTime _nextNonCampusRecheck = DateTime.MinValue;

        // 事件驱动：网络变化 / 睡眠唤醒 / 解锁 / 手动操作时置位，下一次检查强制真正探测。
        private int _forceProbe;
        private long _debounceUntilTicks;
        private int _offlineStreak;
        private int _idleLevel;

        private static readonly int[] IdleBackoffSeconds = new int[] { 2, 5, 10, 30 };
        private static readonly int[] ExternalBackoffSeconds = new int[] { 10, 30 };
        private const int NonCampusFallbackSeconds = 300;
        private const int DebounceMs = 700;

        public AppMonitor(AppConfig cfg, Logger log, ConcurrentQueue<Notice> notices)
        {
            _cfg = cfg;
            _log = log;
            _notices = notices;
            _addrHandler = new NetworkAddressChangedEventHandler(OnNetworkChanged);
            _availHandler = new NetworkAvailabilityChangedEventHandler(OnNetworkAvailabilityChanged);
            NetworkChange.NetworkAddressChanged += _addrHandler;
            NetworkChange.NetworkAvailabilityChanged += _availHandler;
            _powerHandler = new PowerModeChangedEventHandler(OnPowerModeChanged);
            _sessionHandler = new SessionSwitchEventHandler(OnSessionSwitch);
            try { SystemEvents.PowerModeChanged += _powerHandler; } catch { }
            try { SystemEvents.SessionSwitch += _sessionHandler; } catch { }
        }

        public bool Paused { get { return _paused; } }

        public void Start()
        {
            _stop = false;
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = "WxxyMonitor";
            _thread.Start();
        }

        public void Stop()
        {
            _stop = true;
            try { _wake.Set(); } catch { }
            if (_thread != null)
            {
                try { _thread.Join(3000); } catch { }
                _thread = null;
            }
        }

        public void Dispose()
        {
            Stop();
            try
            {
                NetworkChange.NetworkAddressChanged -= _addrHandler;
                NetworkChange.NetworkAvailabilityChanged -= _availHandler;
            }
            catch { }
            try { SystemEvents.PowerModeChanged -= _powerHandler; } catch { }
            try { SystemEvents.SessionSwitch -= _sessionHandler; } catch { }
        }

        public MonitorStatus Snapshot()
        {
            lock (_statusLock) { return _status.Clone(); }
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused) SetStatus("Paused", "已暂停自动登录", true);
            else SetStatus("Idle", "已恢复自动登录", true);
            Interlocked.Exchange(ref _forceProbe, 1);
            _idleLevel = 0;
            _curfewUntil = DateTime.MinValue;
            _confirmedNonCampusKey = "";
            try { _wake.Set(); } catch { }
        }

        public void RequestLogin()
        {
            if (Interlocked.CompareExchange(ref _manualBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    _curfewUntil = DateTime.MinValue;
                    _failStreak = 0;
                    _lastAttempt = DateTime.MinValue;
                    _confirmedNonCampusKey = "";
                    NetworkSnapshot netSnap = Net.CaptureNetworkSnapshot();
                    bool wiredOnly = _cfg.WiredOnly == true;
                    PhysicalAdapterInfo campus = Net.FindCampusAdapter(netSnap, _cfg.PortalHost, _cfg.PortalPort, 2000, wiredOnly, _cfg.Ssid);
                    if (campus == null)
                    {
                        PhysicalAdapterInfo primary = netSnap.PrimaryAdapter;
                        string tip;
                        if (wiredOnly)
                        {
                            tip = primary != null
                                ? ("仅限有线模式：网线未插，当前为无线「" + primary.DisplayNetwork + "」，已跳过登录")
                                : "仅限有线模式：未检测到可连校园网的有线网卡，已跳过登录";
                        }
                        else
                        {
                            tip = primary != null
                                ? ("当前网络「" + primary.DisplayNetwork + "」不是校园网，已跳过登录")
                                : "物理网卡无法连接认证服务器，当前可能不在校园网";
                        }
                        _log.Write("MONITOR", "手动登录跳过：" + tip);
                        SetNetworkMeta(primary != null ? primary.DisplayNetwork : "", primary != null && primary.IpAddress != null ? primary.IpAddress.ToString() : "", netSnap.HasTunAdapter);
                        SetStatus(primary != null && primary.HasSystemInternet ? "External" : "Idle", tip, true);
                        Notify("校园网助手", tip, ToolTipIcon.Info);
                        return;
                    }
                    bool wasOnline = Snapshot().State == "Online";
                    LoginAndVerify(campus, true, wasOnline, netSnap.HasTunAdapter);
                }
                catch (Exception ex)
                {
                    _log.Write("MONITOR", "手动登录异常：" + ex.Message);
                    SetStatus("Error", "手动登录异常：" + ex.Message, true);
                }
                finally
                {
                    Interlocked.Exchange(ref _manualBusy, 0);
                    Interlocked.Exchange(ref _forceProbe, 1);
                    try { _wake.Set(); } catch { }
                }
            });
        }

        private void SignalEvent(bool debounce)
        {
            Interlocked.Exchange(ref _forceProbe, 1);
            _failStreak = 0;
            _offlineStreak = 0;
            _idleLevel = 0;
            _lastAttempt = DateTime.MinValue;
            if (debounce)
                Interlocked.Exchange(ref _debounceUntilTicks, DateTime.Now.AddMilliseconds(DebounceMs).Ticks);
            try { _wake.Set(); } catch { }
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            SignalEvent(true);
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            SignalEvent(true);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) SignalEvent(true);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock) SignalEvent(false);
        }

        private void Run()
        {
            bool wiredOnly = _cfg.WiredOnly == true;
            _log.Write("MONITOR", "监视器启动：portal=" + _cfg.PortalHost + ":" + _cfg.PortalPort +
                "  账号=" + AppConfig.MaskAccount(_cfg.AccountId) + _cfg.OperatorSuffix +
                "  模式=" + (wiredOnly ? "仅限有线（不碰无线/i-wxxy）" : "有线+无线") +
                "  物理网卡直连=已启用" +
                "  夜间静默=" + (_cfg.QuietHoursEnabled == true ? (_cfg.QuietStart + "-" + _cfg.QuietEnd) : "关"));
            try
            {
                while (!_stop)
                {
                    if (_paused)
                    {
                        _wake.WaitOne(1000);
                        continue;
                    }
                    long debounceTicks = Interlocked.Read(ref _debounceUntilTicks);
                    if (debounceTicks > 0)
                    {
                        double waitMs = (new DateTime(debounceTicks) - DateTime.Now).TotalMilliseconds;
                        if (waitMs > 0)
                        {
                            _wake.WaitOne((int)Math.Min(waitMs, DebounceMs));
                            continue;
                        }
                        Interlocked.Exchange(ref _debounceUntilTicks, 0);
                    }
                    try
                    {
                        int interval = CheckOnce();
                        WaitSeconds(interval);
                    }
                    catch (Exception ex)
                    {
                        _log.Write("MONITOR", "主循环异常：" + ex.Message);
                        SetStatus("Error", "主循环异常：" + ex.Message, true);
                        WaitSeconds(3);
                    }
                }
            }
            finally
            {
                _log.Write("MONITOR", "监视器已停止。");
            }
        }

        private int CheckOnce()
        {
            double trafficKb = SampleTraffic();
            MonitorStatus snap = Snapshot();
            bool wasOnline = snap.State == "Online";
            bool boosting = DateTime.Now < _boostUntil;
            bool forced = Interlocked.Exchange(ref _forceProbe, 0) == 1;
            bool wiredOnly = _cfg.WiredOnly == true;

            NetworkSnapshot netSnap = Net.CaptureNetworkSnapshot();
            string curNetKey = BuildNetworkKey(netSnap);
            bool networkChanged = !string.Equals(curNetKey, _lastNetworkKey, StringComparison.Ordinal);
            if (networkChanged)
            {
                _lastNetworkKey = curNetKey;
                _confirmedNonCampusKey = "";
                _idleLevel = 0;
                _offlineStreak = 0;
                _failStreak = 0;
                _lastAttempt = DateTime.MinValue;
                _curfewUntil = DateTime.MinValue;
                forced = true;
            }

            // 代理/TUN 提示同一进程只记一次（除非名称变化），避免开关 FlClash 刷日志。
            if (netSnap.HasTunAdapter && !string.Equals(_tunLoggedName, netSnap.TunAdapterName, StringComparison.OrdinalIgnoreCase))
            {
                _tunLoggedName = netSnap.TunAdapterName ?? "TUN";
                _log.Write("MONITOR", "检测到代理/TUN 虚拟网卡（" + _tunLoggedName + "），探测与登录将强制走物理网卡直连。");
            }

            // 1. 没有任何活跃物理网卡（拔网线且无 Wi-Fi / 飞行模式）
            if (netSnap.Adapters.Count == 0)
            {
                SetNetworkMeta("", "", netSnap.HasTunAdapter);
                SetStatus("Idle", wiredOnly ? "仅限有线：网线未插，等待接入..." : "未检测到活跃网络，等待接入...", true);
                _failStreak = 0;
                _offlineStreak = 0;
                if (!wiredOnly && _cfg.AutoConnectWifi == true) TryWifi(netSnap);
                return NextIdleWait();
            }

            // 2. 已确认是非校园网（热点/家里 Wi-Fi/仅限有线且未插网线）且物理网络未变化 -> 不发 10.1.99.100 探测，静默待命
            if (!forced && !networkChanged &&
                !string.IsNullOrEmpty(_confirmedNonCampusKey) &&
                string.Equals(curNetKey, _confirmedNonCampusKey, StringComparison.Ordinal) &&
                DateTime.Now < _nextNonCampusRecheck &&
                (snap.State == "External" || snap.State == "Ignored"))
            {
                PhysicalAdapterInfo pCached = netSnap.PrimaryAdapter;
                SetNetworkMeta(
                    pCached != null ? pCached.DisplayNetwork : snap.NetworkName,
                    (pCached != null && pCached.IpAddress != null) ? pCached.IpAddress.ToString() : snap.Ip,
                    netSnap.HasTunAdapter);
                TouchCheckTime();
                return NextExternalWait();
            }

            // 3. 校园网在线且流量低于阈值、未到兜底时间、物理网络未变化 -> 跳过主动探测
            bool needProbe = forced || _offlineStreak > 0 || (!wasOnline) || boosting ||
                             (trafficKb >= _cfg.TrafficKbThreshold) ||
                             (DateTime.Now >= _nextFullProbe);

            if (wasOnline && !needProbe)
            {
                UpdateTunFlag(netSnap.HasTunAdapter);
                TouchCheckTime();
                return _cfg.PollSeconds;
            }

            _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);

            // 4. 仅限有线模式：如果当前没有任何有线物理网卡（拔掉网线用热点/家里 Wi-Fi），直接静默，不发任何认证探测！
            if (wiredOnly)
            {
                bool hasWired = false;
                for (int i = 0; i < netSnap.Adapters.Count; i++)
                {
                    if (!netSnap.Adapters[i].IsWireless) { hasWired = true; break; }
                }
                if (!hasWired)
                {
                    PhysicalAdapterInfo primaryWifi = netSnap.PrimaryAdapter;
                    string wifiName = primaryWifi != null ? primaryWifi.DisplayNetwork : "";
                    string wifiIp = (primaryWifi != null && primaryWifi.IpAddress != null) ? primaryWifi.IpAddress.ToString() : "";
                    bool isIgn = _cfg.IsIgnoredNetwork(wifiName);
                    bool wifiOnline = primaryWifi != null && (primaryWifi.HasSystemInternet || Net.AnyTcpBound(primaryWifi.IfIndex, _cfg.OnlineProbes, _cfg.ProbeTimeoutMs));

                    SetNetworkMeta(wifiName, wifiIp, netSnap.HasTunAdapter);
                    _failStreak = 0;
                    _offlineStreak = 0;
                    _lastNotify = "";

                    if (isIgn)
                    {
                        SetStatus("Ignored", "已忽略无线网络：" + wifiName, true);
                        _confirmedNonCampusKey = curNetKey;
                        _nextNonCampusRecheck = DateTime.Now.AddSeconds(NonCampusFallbackSeconds);
                        return NextExternalWait();
                    }
                    if (wifiOnline)
                    {
                        SetStatus("External", "网线未插，当前无线：" + wifiName, true);
                        _confirmedNonCampusKey = curNetKey;
                        _nextNonCampusRecheck = DateTime.Now.AddSeconds(NonCampusFallbackSeconds);
                        return NextExternalWait();
                    }

                    SetStatus("Idle", string.IsNullOrEmpty(wifiName) ? "仅限有线：网线未插，等待接入..." : ("网线未插（当前无线：" + wifiName + "）"), true);
                    return NextIdleWait();
                }
            }

            // 5. 过滤用户显式忽略的网络（如家里 Wi-Fi、手机热点）
            NetworkSnapshot candidateSnap = new NetworkSnapshot();
            candidateSnap.HasTunAdapter = netSnap.HasTunAdapter;
            candidateSnap.TunAdapterName = netSnap.TunAdapterName;
            for (int i = 0; i < netSnap.Adapters.Count; i++)
            {
                PhysicalAdapterInfo a = netSnap.Adapters[i];
                if (wiredOnly && a.IsWireless) continue;
                if (!_cfg.IsIgnoredNetwork(a.NetworkName) && !_cfg.IsIgnoredNetwork(a.Name))
                    candidateSnap.Adapters.Add(a);
            }

            if (candidateSnap.Adapters.Count == 0)
            {
                PhysicalAdapterInfo primaryIgn = netSnap.PrimaryAdapter;
                string ignName = primaryIgn != null ? primaryIgn.DisplayNetwork : "未知网络";
                string ignIp = (primaryIgn != null && primaryIgn.IpAddress != null) ? primaryIgn.IpAddress.ToString() : "";
                SetNetworkMeta(ignName, ignIp, netSnap.HasTunAdapter);
                SetStatus("Ignored", "已忽略网络：" + ignName, true);
                _confirmedNonCampusKey = curNetKey;
                _nextNonCampusRecheck = DateTime.Now.AddSeconds(NonCampusFallbackSeconds);
                _failStreak = 0;
                _offlineStreak = 0;
                _lastNotify = "";
                return NextExternalWait();
            }

            // 6. 在真实物理网卡上直连探测校园网认证服务器（完全绕过 FlClash TUN！）
            PhysicalAdapterInfo campus = Net.FindCampusAdapter(candidateSnap, _cfg.PortalHost, _cfg.PortalPort, _cfg.PortalTimeoutMs, wiredOnly, _cfg.Ssid);

            if (campus == null)
            {
                // 从校园网在线切到非校园网/离线时，先防抖复核 1 次（1 秒后重测），避免 600ms 抖动误报 External。
                if (wasOnline && _offlineStreak < 1)
                {
                    _offlineStreak++;
                    return 1;
                }
                _offlineStreak = 0;
                _failStreak = 0;

                PhysicalAdapterInfo primary = netSnap.PrimaryAdapter;
                string netName = primary != null ? primary.DisplayNetwork : "";
                string netIp = (primary != null && primary.IpAddress != null) ? primary.IpAddress.ToString() : "";
                bool isCampusSsid = !wiredOnly && !string.IsNullOrEmpty(_cfg.Ssid) &&
                    !string.IsNullOrEmpty(netName) &&
                    netName.IndexOf(_cfg.Ssid, StringComparison.OrdinalIgnoreCase) >= 0;
                bool extOnline = !isCampusSsid && primary != null &&
                    (primary.HasSystemInternet || Net.AnyTcpBound(primary.IfIndex, _cfg.OnlineProbes, _cfg.ProbeTimeoutMs));

                SetNetworkMeta(netName, netIp, netSnap.HasTunAdapter);

                if (extOnline)
                {
                    SetStatus("External", "非校园网：" + netName, true);
                    _confirmedNonCampusKey = curNetKey;
                    _nextNonCampusRecheck = DateTime.Now.AddSeconds(NonCampusFallbackSeconds);
                    _lastNotify = "";
                    return NextExternalWait();
                }

                string idleDetail = isCampusSsid
                    ? ("已连 " + netName + "，等待认证服务器响应...")
                    : (string.IsNullOrEmpty(netName) ? "未接入校园网，等待接入..." : ("非校园网且暂未联网：" + netName));
                SetStatus("Idle", idleDetail, true);
                if (!wiredOnly && _cfg.AutoConnectWifi == true && !netSnap.HasAnyWirelessConnection) TryWifi(netSnap);
                return NextIdleWait();
            }

            // 7. 已物理接入校园网（campus 可达认证服务器）
            _idleLevel = 0;
            _confirmedNonCampusKey = "";
            string campusName = campus.DisplayNetwork;
            string campusIp = campus.IpAddress != null ? campus.IpAddress.ToString() : "";
            SetNetworkMeta(campusName, campusIp, netSnap.HasTunAdapter);

            bool online = Net.AnyTcpBound(campus.IfIndex, _cfg.OnlineProbes, _cfg.ProbeTimeoutMs);
            if (online)
            {
                _offlineStreak = 0;
                _failStreak = 0;
                _curfewUntil = DateTime.MinValue;
                SetStatus("Online", "校园网已在线（" + campus.Name + "）", true);
                return _cfg.PollSeconds;
            }

            if (wasOnline && _offlineStreak < 1)
            {
                _offlineStreak++;
                return 1;
            }
            _offlineStreak = 0;

            // 8. 夜间断网静默期内已确认被拒绝，不再每分钟刷登录日志
            if (_curfewUntil > DateTime.Now && _cfg.IsInQuietHours(DateTime.Now))
            {
                SetStatus("Curfew", "夜间断网静默至 " + _curfewUntil.ToString("HH:mm"), true);
                double remainCurfew = (_curfewUntil - DateTime.Now).TotalSeconds;
                return (int)Math.Max(15, Math.Min(60, remainCurfew));
            }
            if (_curfewUntil != DateTime.MinValue && DateTime.Now >= _curfewUntil)
            {
                _curfewUntil = DateTime.MinValue;
                _failStreak = 0;
            }

            SetStatus("NeedLogin", "在校园网但外网不通，尝试登录...", true);

            int cooldown = (int)(_cfg.RetryBaseSeconds * Math.Pow(2, Math.Min(_failStreak, 6)));
            if (cooldown > _cfg.RetryMaxSeconds) cooldown = _cfg.RetryMaxSeconds;
            if (cooldown < 1) cooldown = 1;

            if (_lastAttempt == DateTime.MinValue || (DateTime.Now - _lastAttempt).TotalSeconds >= cooldown)
            {
                _lastAttempt = DateTime.Now;
                _log.Write("MONITOR", "第 " + (_failStreak + 1) + " 次尝试登录（网卡=" + campus.Name + ", IP=" + campusIp + "）...");
                LoginAndVerify(campus, false, false, netSnap.HasTunAdapter);
                return _cfg.FastPollSeconds;
            }

            double remain = cooldown - (DateTime.Now - _lastAttempt).TotalSeconds;
            if (remain < 1) remain = 1;
            if (remain > 15) remain = 15;
            return (int)remain;
        }

        private void LoginAndVerify(PhysicalAdapterInfo adapter, bool manual, bool wasOnline, bool hasTun)
        {
            lock (_loginLock)
            {
                if (_stop) return;
                DateTime started = DateTime.Now;
                SetStatus("LoggingIn", manual ? "正在手动登录..." : "正在登录...", true);

                LoginResult res;
                try { res = new PortalClient(_cfg).Login(adapter); }
                catch (Exception ex)
                {
                    res = new LoginResult();
                    res.Status = "error";
                    res.Message = "执行出错：" + ex.Message;
                }

                if (!string.IsNullOrEmpty(res.SourceIp))
                    SetNetworkMeta(adapter != null ? adapter.DisplayNetwork : "", res.SourceIp, hasTun);

                _log.Write("LOGIN", "status=" + res.Status + "  ip=" + res.SourceIp + "  http=" + res.Http +
                    (string.IsNullOrEmpty(res.RetCode) ? "" : ("  ret=" + res.RetCode)) + "  msg=" + res.Message);
                if ((res.Status == "fail" || res.Status == "error") && !string.IsNullOrEmpty(res.Sample))
                    _log.Write("LOGIN", "响应片段：" + res.Sample);

                if (!manual && res.Status == "fail" && res.IsAuthReject && _cfg.IsInQuietHours(DateTime.Now))
                {
                    _curfewUntil = _cfg.GetNextQuietEnd(DateTime.Now);
                    _failStreak = 0;
                    string curfewMsg = "夜间断网静默至 " + _curfewUntil.ToString("HH:mm");
                    SetStatus("Curfew", curfewMsg, true);
                    _log.Write("MONITOR", "检测到夜间断网拒绝认证，已进入静默模式（" + curfewMsg + "，切换网络或点击立即登录可提前恢复）。");
                    if (_lastNotify != "curfew")
                    {
                        Notify("校园网助手", "校园网已进入夜间断网时段，自动暂停重试至 " + _curfewUntil.ToString("HH:mm"), ToolTipIcon.Info);
                        _lastNotify = "curfew";
                    }
                    return;
                }

                bool confirmed = false;
                if (res.Status == "ok" || res.Status == "online")
                {
                    if (res.Status == "online") confirmed = true;
                    else confirmed = WaitOnline(adapter, _cfg.VerifyTimeoutSeconds);
                }

                if (confirmed)
                {
                    double cost = Math.Round((DateTime.Now - started).TotalSeconds, 1);
                    string nicName = adapter != null ? adapter.Name : "";
                    SetStatus("Online", string.IsNullOrEmpty(nicName) ? "校园网已在线" : ("校园网已在线（" + nicName + "）"), true);
                    lock (_statusLock)
                    {
                        _status.LastLogin = DateTime.Now;
                        _status.LastLoginSeconds = cost;
                    }
                    _log.Write("MONITOR", "登录已确认，校园网就绪（本次耗时 " + cost + " 秒）。");
                    _failStreak = 0;
                    _curfewUntil = DateTime.MinValue;
                    _boostUntil = DateTime.Now.AddSeconds(_cfg.PostLoginBoostSeconds);
                    _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);
                    if (!wasOnline && _lastNotify != "ok")
                    {
                        Notify("校园网助手", "登录成功，校园网已就绪！", ToolTipIcon.Info);
                        _lastNotify = "ok";
                    }
                }
                else
                {
                    _failStreak++;
                    SetStatus(res.Status == "fail" ? "Error" : "NeedLogin", res.Message, true);
                    if (_lastNotify != "fail")
                    {
                        string text = (res.Status == "error" || res.Status == "fail")
                            ? ("登录失败：" + res.Message)
                            : "已发起登录但暂未连通，请稍候或查看日志。";
                        Notify("校园网助手", text, res.Status == "error" || res.Status == "fail" ? ToolTipIcon.Error : ToolTipIcon.Warning);
                        _lastNotify = "fail";
                    }
                }
            }
        }

        private bool WaitOnline(PhysicalAdapterInfo adapter, int timeoutSeconds)
        {
            DateTime deadline = DateTime.Now.AddSeconds(timeoutSeconds);
            int probeTimeout = Math.Min(_cfg.ProbeTimeoutMs, 800);
            int ifIndex = adapter != null ? adapter.IfIndex : 0;
            while (!_stop)
            {
                if (Net.AnyTcpBound(ifIndex, _cfg.OnlineProbes, probeTimeout)) return true;
                if (DateTime.Now >= deadline) return false;
                Thread.Sleep(350);
            }
            return false;
        }

        private int NextIdleWait()
        {
            int wait = IdleBackoffSeconds[Math.Min(_idleLevel, IdleBackoffSeconds.Length - 1)];
            if (_idleLevel < IdleBackoffSeconds.Length - 1) _idleLevel++;
            if (wait < _cfg.FastPollSeconds) wait = _cfg.FastPollSeconds;
            return wait;
        }

        private int NextExternalWait()
        {
            int wait = ExternalBackoffSeconds[Math.Min(_idleLevel, ExternalBackoffSeconds.Length - 1)];
            if (_idleLevel < ExternalBackoffSeconds.Length - 1) _idleLevel++;
            return wait;
        }

        // 只记录真实物理网卡的拓扑，不包含 TUN 开关状态，避免 FlClash 开关导致重复刷新日志。
        private static string BuildNetworkKey(NetworkSnapshot snap)
        {
            if (snap == null || snap.Adapters.Count == 0) return "NONE";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < snap.Adapters.Count; i++)
            {
                PhysicalAdapterInfo a = snap.Adapters[i];
                sb.Append(a.IfIndex).Append(':')
                  .Append(a.IsWireless ? 'W' : 'E').Append(':')
                  .Append(a.NetworkName).Append(':')
                  .Append(a.IpAddress).Append(';');
            }
            return sb.ToString();
        }

        private double SampleTraffic()
        {
            double now = Net.BytesTotal();
            double kb = 0;
            if (_lastBytes >= 0 && now >= _lastBytes) kb = (now - _lastBytes) / 1024.0;
            _lastBytes = now;
            return kb;
        }

        private void WaitSeconds(int seconds)
        {
            if (seconds < 1) seconds = 1;
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (!_stop)
            {
                double remain = (end - DateTime.Now).TotalMilliseconds;
                if (remain <= 0) return;
                _wake.WaitOne((int)Math.Min(remain, 250));
            }
        }

        private void SetNetworkMeta(string networkName, string ip, bool tunBypassed)
        {
            lock (_statusLock)
            {
                _status.NetworkName = networkName ?? "";
                _status.Ip = ip ?? "";
                _status.TunBypassed = tunBypassed;
            }
        }

        private void UpdateTunFlag(bool tunBypassed)
        {
            lock (_statusLock) { _status.TunBypassed = tunBypassed; }
        }

        private void TouchCheckTime()
        {
            lock (_statusLock) { _status.LastCheck = DateTime.Now; }
        }

        private void SetStatus(string state, string detail, bool updateCheckTime)
        {
            string key = state + "|" + detail;
            lock (_statusLock)
            {
                _status.State = state;
                _status.Detail = detail;
                if (updateCheckTime) _status.LastCheck = DateTime.Now;
            }
            if (state != "LoggingIn" && _lastLoggedKey != key)
            {
                _lastLoggedKey = key;
                _log.Write("MONITOR", "状态 -> " + state + "：" + detail);
            }
        }

        private void Notify(string title, string text, ToolTipIcon icon)
        {
            if (_cfg.Notify != true) return;
            _notices.Enqueue(new Notice(title, text, icon));
        }

        private void TryWifi(NetworkSnapshot snap)
        {
            if (_cfg.WiredOnly == true) return;
            if (string.IsNullOrEmpty(_cfg.Ssid)) return;
            if (snap != null && snap.HasAnyWirelessConnection) return;
            int wifiGap = Math.Min(120, 30 * (1 + _idleLevel));
            if ((DateTime.Now - _lastWifiTry).TotalSeconds < wifiGap) return;
            _lastWifiTry = DateTime.Now;
            try
            {
                string profiles = RunHidden("netsh.exe", "wlan show profiles", 5000);
                if (string.IsNullOrEmpty(profiles)) return;
                if (profiles.IndexOf(_cfg.Ssid, StringComparison.OrdinalIgnoreCase) < 0) return;

                string text = RunHidden("netsh.exe", "wlan show interfaces", 4000);
                if (!string.IsNullOrEmpty(text) && text.IndexOf("error 5", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    if (!Regex.IsMatch(text, @"(?im)^\s*(State|状态)\s*:\s*(disconnected|已断开连接|断开连接|断开)\s*$"))
                        return;
                }

                RunHidden("netsh.exe", "wlan connect name=\"" + _cfg.Ssid + "\"", 5000);
                _log.Write("MONITOR", "无线网卡未连接任何网络，已请求连接 WiFi：" + _cfg.Ssid);
            }
            catch { }
        }

        private static string RunHidden(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
                catch { }
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                    return output;
                }
            }
            catch { return null; }
        }
    }
}
