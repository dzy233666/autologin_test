using System;
using System.Net;
using System.Text.RegularExpressions;

namespace WxxyClient
{
    public class LoginResult
    {
        public string Status = "error";
        public string SourceIp = "";
        public int Http = 0;
        public string Message = "";
        public string Sample = "";
        public string RetCode = "";
        public bool IsAuthReject = false;
    }

    public class PortalClient
    {
        private readonly AppConfig _cfg;

        public PortalClient(AppConfig cfg)
        {
            _cfg = cfg;
        }

        public LoginResult Login()
        {
            NetworkSnapshot snap = Net.CaptureNetworkSnapshot();
            bool wiredOnly = _cfg.WiredOnly == true;
            PhysicalAdapterInfo campus = Net.FindCampusAdapter(snap, _cfg.PortalHost, _cfg.PortalPort, 2000, wiredOnly, _cfg.Ssid);
            if (campus == null)
            {
                LoginResult res = new LoginResult();
                res.Status = "unreachable";
                res.Message = wiredOnly
                    ? "当前为仅限有线模式，未检测到可连接认证服务器的有线网卡（已跳过无线/热点）。"
                    : ("物理网卡无法连接认证服务器 " + _cfg.PortalHost + ":" + _cfg.PortalPort + "（当前可能不在校园网内，如手机热点/家里 Wi-Fi）。");
                return res;
            }
            return Login(campus);
        }

        // 显式绑定到已确认可达认证服务器的物理网卡发请求，彻底绕过系统代理与 TUN 虚拟网卡。
        public LoginResult Login(PhysicalAdapterInfo adapter)
        {
            LoginResult result = new LoginResult();
            string password = _cfg.GetPassword();
            if (string.IsNullOrEmpty(_cfg.AccountId))
            {
                result.Message = "缺少学号：请在设置里填写。";
                return result;
            }
            if (string.IsNullOrEmpty(password))
            {
                result.Message = "缺少密码：请在设置里填写。";
                return result;
            }
            if (adapter == null || adapter.IfIndex <= 0 || adapter.IpAddress == null)
            {
                result.Status = "unreachable";
                result.Message = "未找到可用的校园网物理网卡。";
                return result;
            }

            result.SourceIp = adapter.IpAddress.ToString();

            string account = ",0," + _cfg.AccountId + _cfg.OperatorSuffix;
            string url = "http://" + _cfg.PortalHost + ":" + _cfg.PortalPort + "/eportal/portal/login" +
                         "?callback=dr1003&login_method=1" +
                         "&user_account=" + Uri.EscapeDataString(account) +
                         "&user_password=" + Uri.EscapeDataString(password) +
                         "&wlan_user_ip=" + Uri.EscapeDataString(result.SourceIp) +
                         "&wlan_user_ipv6=&wlan_user_mac=000000000000&wlan_ac_ip=&wlan_ac_name=" +
                         "&jsVersion=4.1.3&terminal_type=1&lang=zh-cn&v=" +
                         DateTimeOffset.Now.ToUnixTimeSeconds() + "&lang=zh";

            int httpStatus;
            string body;
            IPAddress localIp;
            string error;
            bool ok = Net.HttpGetBound(
                adapter.IfIndex,
                url,
                8000,
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36",
                out httpStatus,
                out body,
                out localIp,
                out error);

            if (localIp != null) result.SourceIp = localIp.ToString();
            result.Http = httpStatus;

            if (!ok)
            {
                result.Status = "error";
                result.Message = "执行出错：" + error;
                return result;
            }

            result.Sample = body.Length > 200 ? body.Substring(0, 200) : body;
            string retCode;
            string rawMsg;
            ExtractJsonFields(body, out retCode, out rawMsg);
            result.RetCode = retCode;

            string kind = Classify(body, retCode, rawMsg);
            if (kind == "fail")
            {
                result.Status = "fail";
                result.IsAuthReject = (retCode == "1") ||
                    (rawMsg.IndexOf("Authentication fail", StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (body.IndexOf("Authentication fail", StringComparison.OrdinalIgnoreCase) >= 0);
                result.Message = result.IsAuthReject
                    ? "认证被拒绝（可能是夜间断网或账号/密码/运营商有误）。"
                    : "登录被拒绝，请核对账号/密码/运营商。";
            }
            else if (kind == "online")
            {
                result.Status = "online";
                result.Message = "服务器提示该账号已在线（视为成功）。";
            }
            else
            {
                result.Status = "ok";
                result.Message = "登录成功。";
            }
            return result;
        }

        private static void ExtractJsonFields(string body, out string retCode, out string msg)
        {
            retCode = "";
            msg = "";
            if (string.IsNullOrEmpty(body)) return;
            Match mRet = Regex.Match(body, "\"ret_code\"\\s*:\\s*\"?([^\",}\\s]+)\"?", RegexOptions.IgnoreCase);
            if (mRet.Success) retCode = mRet.Groups[1].Value;
            Match mMsg = Regex.Match(body, "\"msg\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (mMsg.Success) msg = mMsg.Groups[1].Value;
        }

        private static string Classify(string body, string retCode, string rawMsg)
        {
            if (string.IsNullOrEmpty(body)) return "ok";
            if (Regex.IsMatch(body, "\"result\"\\s*:\\s*0\\b", RegexOptions.IgnoreCase))
            {
                if (Regex.IsMatch(rawMsg + " " + body, "在线|重复|already", RegexOptions.IgnoreCase))
                    return "online";
                return "fail";
            }
            if (Regex.IsMatch(body, "fail|wrong|invalid|错误|密码错误|账号或密码|不存在|未开通|欠费|到期|余额不足|限制", RegexOptions.IgnoreCase))
                return "fail";
            if (Regex.IsMatch(body, "在线|重复|already", RegexOptions.IgnoreCase))
                return "online";
            return "ok";
        }
    }
}
