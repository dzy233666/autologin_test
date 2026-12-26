using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace WxxyClient
{
    public class MonitorStatus
    {
        public string State = "Idle";
        public string Detail = "等待启动";
        public string Ip = "";
        public DateTime LastCheck = DateTime.MinValue;
        public DateTime LastLogin = DateTime.MinValue;
        public double LastLoginSeconds = 0;

        public MonitorStatus Clone()
        {
            MonitorStatus c = new MonitorStatus();
            c.State = State;
            c.Detail = Detail;
            c.Ip = Ip;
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

        private Thread _thread;
        private volatile bool _stop;
        private volatile bool _paused;
        private int _manualBusy;

        private MonitorStatus _status = new MonitorStatus();
        private int _failStreak;
        private DateTime _lastAttempt = DateTime.MinValue;
        private DateTime _boostUntil = DateTime.MinValue;
        private DateTime _nextFullProbe = DateTime.MinValue;
        private double _lastBytes = -1;
        private DateTime _lastWifiTry = DateTime.MinValue;
        private string _lastNotify = "";
        private string _lastLoggedState = "";

        public AppMonitor(AppConfig cfg, Logger log, ConcurrentQueue<Notice> notices)
        {
            _cfg = cfg;
            _log = log;
            _notices = notices;
            _addrHandler = new NetworkAddressChangedEventHandler(OnNetworkChanged);
            _availHandler = new NetworkAvailabilityChangedEventHandler(OnNetworkAvailabilityChanged);
            NetworkChange.NetworkAddressChanged += _addrHandler;
            NetworkChange.NetworkAvailabilityChanged += _availHandler;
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
            try { _wake.Set(); } catch { }
        }

        public void RequestLogin()
        {
            if (Interlocked.CompareExchange(ref _manualBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool wasOnline = Snapshot().State == "Online";
                    LoginAndVerify(true, wasOnline);
                }
                catch (Exception ex)
                {
                    _log.Write("MONITOR", "手动登录异常：" + ex.Message);
                    SetStatus("NeedLogin", "手动登录异常：" + ex.Message, true);
                }
                finally
                {
                    Interlocked.Exchange(ref _manualBusy, 0);
                    try { _wake.Set(); } catch { }
                }
            });
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            try { _wake.Set(); } catch { }
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            try { _wake.Set(); } catch { }
        }

        private void Run()
        {
            _log.Write("MONITOR", "客户端监视器启动。portal=" + _cfg.PortalHost + ":" + _cfg.PortalPort +
                "  学号=" + _cfg.AccountId + _cfg.OperatorSuffix +
                "  轮询=" + _cfg.PollSeconds + "s(在线)/" + _cfg.FastPollSeconds + "s(待接入)" +
                "  在线心跳=流量感知(阈值" + _cfg.TrafficKbThreshold + "KB，兜底" + _cfg.OnlineProbeMaxSeconds + "s)");
            try
            {
                while (!_stop)
                {
                    if (_paused)
                    {
                        _wake.WaitOne(1000);
                        continue;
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
                        WaitSeconds(2);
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
            bool needProbe = (!wasOnline) || boosting ||
                             (trafficKb >= _cfg.TrafficKbThreshold) ||
                             (DateTime.Now >= _nextFullProbe);

            bool portalUp = false;
            bool online = false;

            if (wasOnline && !needProbe)
            {
                portalUp = true;
                online = true;
                SetStatus("Online", "外网可用，无需登录", true);
                _failStreak = 0;
                return _cfg.PollSeconds;
            }

            _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);
            string portalEndpoint = _cfg.PortalHost + ":" + _cfg.PortalPort;

            if (wasOnline)
            {
                online = Net.AnyTcp(_cfg.OnlineProbes, _cfg.ProbeTimeoutMs);
                if (online)
                {
                    portalUp = true;
                }
                else
                {
                    portalUp = Net.TcpOnce(portalEndpoint, _cfg.PortalTimeoutMs);
                }
            }
            else
            {
                portalUp = Net.TcpOnce(portalEndpoint, _cfg.PortalTimeoutMs);
                if (portalUp) online = Net.AnyTcp(_cfg.OnlineProbes, _cfg.ProbeTimeoutMs);
            }

            if (portalUp)
            {
                IPAddress ip = Net.GetSourceIp(_cfg.PortalHost, _cfg.PortalPort, Math.Max(500, _cfg.PortalTimeoutMs));
                if (ip != null) SetIp(ip.ToString());
            }

            if (!portalUp)
            {
                SetStatus("Idle", "不在校园网，等待接入...", true);
                _failStreak = 0;
                _lastAttempt = DateTime.MinValue;
                if (_cfg.AutoConnectWifi == true) TryWifi();
                return _cfg.FastPollSeconds;
            }

            if (online)
            {
                SetStatus("Online", "外网可用，无需登录", true);
                _failStreak = 0;
                return _cfg.PollSeconds;
            }

            SetStatus("NeedLogin", "在校园网但外网不通，尝试登录...", true);

            int cooldown = (int)(_cfg.RetryBaseSeconds * Math.Pow(2, Math.Min(_failStreak, 6)));
            if (cooldown > _cfg.RetryMaxSeconds) cooldown = _cfg.RetryMaxSeconds;
            if (cooldown < 1) cooldown = 1;

            if (_lastAttempt == DateTime.MinValue || (DateTime.Now - _lastAttempt).TotalSeconds >= cooldown)
            {
                _lastAttempt = DateTime.Now;
                _log.Write("MONITOR", "第 " + (_failStreak + 1) + " 次尝试登录...");
                LoginAndVerify(false, false);
                return _cfg.FastPollSeconds;
            }

            double remain = cooldown - (DateTime.Now - _lastAttempt).TotalSeconds;
            if (remain < 1) remain = 1;
            if (remain > 15) remain = 15;
            return (int)remain;
        }

        private void LoginAndVerify(bool manual, bool wasOnline)
        {
            lock (_loginLock)
            {
                if (_stop) return;
                DateTime started = DateTime.Now;
                SetStatus("LoggingIn", manual ? "正在手动登录..." : "正在登录...", true);

                LoginResult res;
                try { res = new PortalClient(_cfg).Login(); }
                catch (Exception ex)
                {
                    res = new LoginResult();
                    res.Status = "error";
                    res.Message = "执行出错：" + ex.Message;
                }

                if (!string.IsNullOrEmpty(res.SourceIp)) SetIp(res.SourceIp);
                _log.Write("LOGIN", "status=" + res.Status + "  ip=" + res.SourceIp + "  http=" + res.Http + "  msg=" + res.Message);
                if (res.Status == "fail" || res.Status == "error")
                {
                    if (!string.IsNullOrEmpty(res.Sample)) _log.Write("LOGIN", "响应片段：" + res.Sample);
                }

                bool confirmed = false;
                if (res.Status == "ok" || res.Status == "online")
                {
                    if (res.Status == "online") confirmed = true;
                    else confirmed = WaitOnline(_cfg.VerifyTimeoutSeconds);
                }

                if (confirmed)
                {
                    double cost = Math.Round((DateTime.Now - started).TotalSeconds, 1);
                    SetStatus("Online", "外网可用，无需登录", true);
                    lock (_statusLock)
                    {
                        _status.LastLogin = DateTime.Now;
                        _status.LastLoginSeconds = cost;
                    }
                    _log.Write("MONITOR", "登录已确认，校园网就绪（本次耗时 " + cost + " 秒）。");
                    _failStreak = 0;
                    _boostUntil = DateTime.Now.AddSeconds(_cfg.PostLoginBoostSeconds);
                    _nextFullProbe = DateTime.Now.AddSeconds(_cfg.OnlineProbeMaxSeconds);
                    if (!wasOnline && _lastNotify != "ok")
                    {
                        Notify("i-wxxy 校园网", "登录成功，校园网已就绪！", ToolTipIcon.Info);
                        _lastNotify = "ok";
                    }
                }
                else
                {
                    _failStreak++;
                    SetStatus("NeedLogin", res.Message, true);
                    if (_lastNotify != "fail")
                    {
                        string text = (res.Status == "error" || res.Status == "fail")
                            ? ("登录失败：" + res.Message)
                            : "已发起登录但暂未连通，请稍候或查看日志。";
                        Notify("i-wxxy 校园网", text, res.Status == "error" || res.Status == "fail" ? ToolTipIcon.Error : ToolTipIcon.Warning);
                        _lastNotify = "fail";
                    }
                }
            }
        }

        private bool WaitOnline(int timeoutSeconds)
        {
            DateTime deadline = DateTime.Now.AddSeconds(timeoutSeconds);
            int probeTimeout = Math.Min(_cfg.ProbeTimeoutMs, 800);
            while (!_stop)
            {
                if (Net.AnyTcp(_cfg.OnlineProbes, probeTimeout)) return true;
                if (DateTime.Now >= deadline) return false;
                Thread.Sleep(350);
            }
            return false;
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

        private void SetStatus(string state, string detail, bool updateCheckTime)
        {
            bool changed;
            lock (_statusLock)
            {
                changed = _status.State != state;
                _status.State = state;
                _status.Detail = detail;
                if (updateCheckTime) _status.LastCheck = DateTime.Now;
            }
            if (changed && state != "LoggingIn" && _lastLoggedState != state)
            {
                _lastLoggedState = state;
                _log.Write("MONITOR", "状态 -> " + state + "：" + detail);
            }
        }

        private void SetIp(string ip)
        {
            lock (_statusLock) { _status.Ip = ip; }
        }

        private void Notify(string title, string text, ToolTipIcon icon)
        {
            if (_cfg.Notify != true) return;
            _notices.Enqueue(new Notice(title, text, icon));
        }

        private void TryWifi()
        {
            if (string.IsNullOrEmpty(_cfg.Ssid)) return;
            if ((DateTime.Now - _lastWifiTry).TotalSeconds < 30) return;
            _lastWifiTry = DateTime.Now;
            try
            {
                string text = RunHidden("netsh.exe", "wlan show interfaces", 4000);
                if (string.IsNullOrEmpty(text)) return;
                if (!Regex.IsMatch(text, @"(?im)^\s*(State|状态)\s*:\s*(disconnected|已断开连接|断开连接|断开)\s*$"))
                    return;

                string profiles = RunHidden("netsh.exe", "wlan show profiles", 5000);
                if (string.IsNullOrEmpty(profiles)) return;
                if (profiles.IndexOf(_cfg.Ssid, StringComparison.OrdinalIgnoreCase) < 0) return;

                RunHidden("netsh.exe", "wlan connect name=\"" + _cfg.Ssid + "\"", 5000);
                _log.Write("MONITOR", "无线网卡处于断开状态，已请求连接 WiFi：" + _cfg.Ssid);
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
