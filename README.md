# 原神下载加速器 · Genshin Download Accelerator

面向 **PC 国际版（Genshin Impact / HoYoPlay Global）** 的 Windows 下载线路优化工具。在游戏内资源更新速度异常缓慢时，自动测速官方 CDN，临时将资源域名解析到更快的可用节点。下载完成后，一键恢复原始设置。

An open-source Windows utility for the global PC edition of Genshin Impact. It benchmarks official resource CDN endpoints and temporarily selects a faster verified direct route for in-game downloads.

## 下载与使用

1. 在 [Releases](../../releases/latest) 下载 `GenshinDownloadAccelerator-Windows.zip`。
2. 解压到任意可写目录（例如 `D:\application\GenshinDownloadAccelerator`），保留 EXE 和 `probe-url.txt` 在同一目录。
3. 双击 `GenshinDownloadAccelerator.exe`，同意 Windows 管理员权限提示。
4. 点击 **开启加速**，等待官方 CDN 测速。工具在发现明显更快的线路时才会添加临时规则。
5. 如果原神已经在运行，可以按提示重启游戏。重新进入游戏后继续下载资源。
6. 下载完成后点击 **关闭加速**，或退出程序，恢复原来的域名解析。

程序支持任务栏窗口、系统托盘、再次启动唤回现有窗口，以及重启游戏提示和最小化到托盘的设置。

## 适用条件

| 条件 | 说明 |
| --- | --- |
| 游戏版本 | PC 国际版《原神》（HoYoPlay Global / Genshin Impact） |
| 适用域名 | `autopatchhk.yuanshen.com`，公共国际版资源 CDN 域名之一 |
| 系统 | Windows 10 / 11，系统需要 .NET Framework 及自带的 `curl.exe`、`nslookup.exe`、`ipconfig.exe` |
| 权限 | 需要管理员权限，以临时修改 Windows hosts 文件并刷新 DNS 缓存 |
| 网络 | 能够直连至少一个提供官方资源文件的有效 CDN；测速文件须仍然可用 |

国服、其他游戏、移动端、主机以及使用其他资源域名的国际版环境暂未适配。工具主要用于游戏内资源下载，无法保证提升启动器下载、登录速度、游戏延迟或其他网络服务的速度。候选节点会随地区、运营商、版本和时间变化，因此实际效果因网络环境而异。

建议仅在自己有权管理的 Windows 电脑上使用，遵守游戏的适用服务条款及所在地规定。该项目为独立的社区工具，与 HoYoverse、米哈游及《原神》官方无关联。

## 工作原理

1. 从本机《原神》日志及随附的公开测试资源链接寻找 `autopatchhk.yuanshen.com` 的有效测速文件。
2. 从系统 DNS、公共 DNS（223.5.5.5 和 119.29.29.29）及已知候选 IP 收集地址，不改变电脑的 DNS 服务器设置。
3. 分别对当前直连线路和候选节点发起 HTTPS Range 请求，每次最多尝试获取 2 MiB，验证 TLS 证书和官方资源响应后比较实际下载速度。
4. 仅当候选线路明显更快时，在 Windows hosts 文件中添加带有 `GenshinCDN-Accelerator` 标记的一条临时域名映射，并刷新 DNS 缓存。
5. 原神重新建立连接后即可使用新解析结果。关闭加速时只移除工具自己的规则，保留原本的 hosts 文件内容。

这个方法优化的是**资源下载 CDN 的选择**，无需 Clash、VPN、TUN 虚拟网卡或代理转发。程序不注入游戏进程、不修改游戏文件、不绕过反作弊机制，也不向项目开发者传输游戏日志、账号或密码。测速会连接官方 CDN 和上述 DNS 解析服务。

一次实际测试中，原线路只有约 57–291 KB/s，合适的 CDN 直连可达到约 20–24 MB/s（200 Mbps 宽带）。这个结果是特定网络环境下的实测示例，并非速度承诺。

## 常见问题

**为什么要求管理员权限？** Windows 的 `C:\Windows\System32\drivers\etc\hosts` 需要管理员权限才能写入。程序只维护自己的 `GenshinCDN-Accelerator` 规则，并拒绝覆盖同域名的其他现有规则。

**为什么开启后找不到可用线路？** 候选 IP 和旧版本测速文件可能失效。请先进入游戏资源下载页面，等待游戏日志产生新的下载链接，再重试。也可以把目录内 `probe-url.txt` 替换为来自自己游戏日志的有效官方 HTTPS 资源 URL。支持的地址必须属于上述域名且不包含查询参数或身份信息。

**为什么重启后仍然慢？** 游戏可能在使用其他下载域名、缓存旧解析结果，或网络存在其他瓶颈。检查当前域名是否属于支持范围。测速通过也无法保证不同文件或不同时间段的速度一致。

**如果程序异常退出怎么办？** 重新打开工具并点击关闭加速。必要时可使用管理员权限编辑 hosts 文件，删除包含 `# GenshinCDN-Accelerator` 的工具规则，然后执行 `ipconfig /flushdns`。不要删除其他 hosts 条目。

**可以同时打开 Clash 吗？** 可以。工具本身不会更改代理设置。若已使用 TUN 或其他程序接管直连流量，测速和下载行为可能与预期不同。

## 从源代码构建

使用 Windows PowerShell（系统内置的 .NET Framework C# 编译器即可，无 NuGet 依赖）：

```powershell
git clone https://github.com/OwenAjitama/genshin-download-accelerator.git
cd genshin-download-accelerator
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建脚本会编译图形界面程序与测试版本，运行临时 hosts 文件的字节级添加/还原和已有规则保护自检，并生成 `dist/GenshinDownloadAccelerator-Windows.zip`。

## 许可证

[MIT](LICENSE)。欢迎提交 Issue 或 Pull Request，报告问题时请注明 Windows 版本、国际版资源域名、测速结果与可复现步骤，注意不要上传含有登录凭据或其他个人信息的完整游戏日志。
