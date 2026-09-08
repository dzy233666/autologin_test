# 校园网自动登录脚本 · Windows 版

无锡学院校园网（WiFi `i-wxxy` 与网线口通用）Dr.COM 自动登录，**PowerShell 实现**。
由 Linux 版 `AutoLoginToSchoolWIFI` 移植而来。

- **完整设计与使用说明**：[方案说明.md](./方案说明.md)
- **GitHub 操作指南**（如何提交/推送/沟通）：[GitHub-操作指南.md](./GitHub-操作指南.md)
- 运行环境：Windows 10 / 11 + 自带 PowerShell 5.1（无需额外安装）
- 快速开始：解压后双击 **`install.cmd`** → 选运营商（默认电信）→ 填自己的学号密码 → 注册开机自启

## 特性
- **有线 / 无线通用**：不依赖 SSID，靠「能否连上认证服务器 `10.1.99.100:801`」判定是否在校园网，网线口一样能用
- **断线自动补登**：被 Dr.COM 踢下线后会自动重登
- 开机登录桌面后后台静默运行，登录成功弹系统气泡通知
- 账号密码保存在本机 `config.json`（Windows DPAPI 加密）

> 安全提示：`config.json`（含学号与加密密码）已在 `.gitignore` 中排除，**永远不会上传到本仓库**。请各人运行 `install.cmd` 填入自己的账号。
