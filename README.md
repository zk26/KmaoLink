<p align="center">
  <img src="logo.png" width="120" alt="KmaoLink Logo" />
</p>

<h1 align="center">KmaoLink</h1>

<p align="center">
  轻量级 Windows 蓝牙管理悬浮窗工具<br/>
  一键开关蓝牙 · 快速切换设备 · 开机自启
</p>

<p align="center">
  <a href="https://github.com/zk26/KmaoLink/releases/latest"><img src="https://img.shields.io/github/v/release/zk26/KmaoLink?style=flat-square&logo=github" alt="Release" /></a>
  <img src="https://img.shields.io/badge/.NET-8.0-purple?style=flat-square&logo=dotnet" alt=".NET 8.0" />
  <img src="https://img.shields.io/badge/Platform-Windows-blue?style=flat-square&logo=windows" alt="Windows" />
  <a href="LICENSE"><img src="https://img.shields.io/github/license/zk26/KmaoLink?style=flat-square" alt="License" /></a>
</p>

---

## 下载

> **[点击下载最新版 KmaoLink.exe](https://github.com/zk26/KmaoLink/releases/latest)** — 无需安装，双击即运行（需 [.NET 8.0 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)）

## 预览

<!-- 替换成你的截图 -->
<p align="center">
  <img src="screenshot.png" width="380" alt="KmaoLink 截图" />
</p>

## 功能

| 功能 | 说明 |
|------|------|
| 蓝牙开关 | 一键开启/关闭蓝牙 |
| 设备管理 | 显示已配对设备，快速连接/断开 |
| 悬浮窗 | 始终置顶，窗口位置自动记忆 |
| 开机自启 | 右键托盘图标即可设置 |
| 状态指示 | 蓝牙开启时图标彩色，关闭时灰色 |
| 多版本兼容 | Windows 10/11 原生 API，Windows 7/8 命令行工具 |

## 使用

1. 双击运行 `KmaoLink.exe`
2. 屏幕右下角出现蓝牙悬浮窗
3. 点击 **「开启」** 按钮打开蓝牙
4. 在设备列表中点击 **「连接」/「断开」** 管理设备
5. 右键系统托盘图标可设置开机自启

## 编译

```bash
git clone https://github.com/zk26/KmaoLink.git
cd KmaoLink
dotnet publish -c Release -r win-x64 --self-contained false
```

产物：`bin/Release/net8.0-windows10.0.19041.0/win-x64/publish/KmaoLink.exe`

## 兼容性

| 系统 | 方式 | 说明 |
|------|------|------|
| Windows 10 1809+ / 11 | 原生 WinRT Radio + DeviceInformation | 功能完整 |
| 无法访问 Radio API 时 | PowerShell PnP / CfgMgr32 P/Invoke | 自动回退，开关与连接仍可用 |

> 目标框架为 `net8.0-windows10.0.19041.0`，需要 Windows 10 1809 及以上。

## 配置

设置保存在 `%AppData%/KmaoLink/settings.json`

```json
{
  "WindowX": 1860,
  "WindowY": 1020,
  "WindowWidth": 380,
  "WindowHeight": 0,
  "AutoStart": true,
  "StartToTray": false,
  "RefreshInterval": 5000,
  "LastDevice": "WH-1000XM5",
  "AlwaysOnTop": true
}
```

| 字段 | 说明 |
|------|------|
| `WindowWidth` / `WindowHeight` | 记住的窗口尺寸；`WindowHeight` 只有手动拖过高度才会生效 |
| `StartToTray` | 启动后只驻留托盘，不弹出窗口 |
| `RefreshInterval` | 状态轮询间隔（毫秒），实际会被限制在 2000 ~ 60000 |
| `LastDevice` | 最近操作过的设备，显示在「最近连接」栏 |

## 注意

1. 部分功能需要 **管理员权限** 才能控制蓝牙硬件
2. 首次运行如被 Windows Defender 拦截，选择「仍要运行」
3. 权限问题：右键 exe → 属性 → 勾选「以管理员身份运行」

## 项目结构

```
KmaoLink/
├── .github/workflows/build.yml   # CI/CD 自动编译发布
├── KmaoLink.csproj               # 项目配置
├── Program.cs                    # 入口：单实例、DPI、全局异常处理
├── MainForm.cs                   # 主窗体：布局、蓝牙交互、托盘
├── BluetoothManager.cs           # 蓝牙核心（WinRT + CfgMgr32 + PowerShell 回退）
├── Controls.cs                   # 自绘控件：圆角按钮、设备卡片、滚动面板
├── SingleInstance.cs             # 单实例互斥 + 跨进程唤起已有窗口
├── SettingsManager.cs            # 设置读写（加锁 + 原子落盘）
├── AutoStartManager.cs           # 开机自启
├── Logger.cs                     # 日志输出到 %AppData%/KmaoLink/
├── Theme.cs                      # 主题样式与尺寸常量
├── logo.png                      # README / 宣传用图
└── logo.ico                      # exe 图标 + 内嵌托盘图标
```

## 权限与日志

程序默认以**普通权限**启动，不再每次弹 UAC；只有点击「连接 / 断开」这类需要管理员的操作时，
才会询问是否以管理员身份重启。

- `%AppData%/KmaoLink/debug.log` — 蓝牙操作与各回退方案的执行记录
- `%AppData%/KmaoLink/crash.log` — 未捕获异常

## License

[MIT](LICENSE)
