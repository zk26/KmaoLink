using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WinBt = Windows.Devices.Bluetooth;
using WinEnum = Windows.Devices.Enumeration;
using WinRadio = Windows.Devices.Radios;

namespace KmaoLink
{
    /// <summary>
    /// 蓝牙设备信息
    /// </summary>
    public class BluetoothDevice
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty; // 存 DeviceId
        public bool IsConnected { get; set; }
        public bool IsPaired { get; set; }
        public string DeviceType { get; set; } = string.Empty;
    }

    /// <summary>
    /// 设备操作结果。带上失败原因，便于直接显示给用户 / 写日志，
    /// 避免只能笼统提示「操作失败」。
    /// </summary>
    public sealed class DeviceOperationResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = "";
        public string Detail { get; init; } = "";

        /// <summary>失败原因是权限不足，界面据此提示用户以管理员身份重启</summary>
        public bool NeedAdmin { get; init; }

        public static DeviceOperationResult Ok(string detail = "") =>
            new() { Success = true, Detail = detail };

        public static DeviceOperationResult Fail(string message, string detail = "") =>
            new() { Success = false, Message = message, Detail = detail };

        public static DeviceOperationResult Admin(string message, string detail = "") =>
            new() { Success = false, NeedAdmin = true, Message = message, Detail = detail };
    }

    /// <summary>
    /// 蓝牙管理器
    /// 开关: WinRT Radio API (真正的系统蓝牙开关)
    /// 列表: WinRT DeviceInformation
    /// 删除: WinRT UnpairAsync
    /// 连接/断开: CfgMgr32 P/Invoke (通过设备实例 ID 精确控制)
    /// </summary>
    public sealed class BluetoothManager : IDisposable
    {
        private const int ProcessTimeoutMs = 15_000;

        /// <summary>
        /// 蓝牙设备的 PnP 启用/禁用在设备未连接时可能阻塞较久（驱动要等一次连接尝试完成），
        /// 单独放宽超时，避免明明能成功却被判成超时。
        /// </summary>
        private const int PnpTimeoutMs = 30_000;

        private WinRadio.Radio? _btRadio;
        private bool? _radioAvailable;

        // PowerShell 回退很慢（每次冷启动一个进程），短时间内的重复回退直接复用上次结果
        private bool _adapterFallbackState;
        private long _adapterFallbackTicks = long.MinValue;
        private const long AdapterFallbackCacheMs = 15_000;

        /// <summary>系统蓝牙开关状态发生变化（可能在非 UI 线程触发）</summary>
        public event Action<bool>? RadioStateChanged;

        public bool IsAdmin
        {
            get
            {
                try
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// 获取蓝牙 Radio 对象（带缓存）。
        /// 缓存后状态读取是纯属性访问，不再每次都走一次 GetRadiosAsync。
        /// </summary>
        private async Task<WinRadio.Radio?> GetBtRadioAsync(bool force = false)
        {
            if (!force && _btRadio != null) return _btRadio;

            try
            {
                if (_radioAvailable != false)
                {
                    var access = await WinRadio.Radio.RequestAccessAsync();
                    _radioAvailable = access == WinRadio.RadioAccessStatus.Allowed;
                }

                if (_radioAvailable != true) return null;

                var radios = await WinRadio.Radio.GetRadiosAsync();
                var bt = radios.FirstOrDefault(r => r.Kind == WinRadio.RadioKind.Bluetooth);
                if (bt == null) return null;

                if (!ReferenceEquals(_btRadio, bt))
                {
                    if (_btRadio != null) _btRadio.StateChanged -= OnRadioStateChanged;
                    _btRadio = bt;
                    bt.StateChanged += OnRadioStateChanged;
                }
                return _btRadio;
            }
            catch (Exception ex)
            {
                Logger.Write($"获取蓝牙 Radio 失败: {ex.Message}");
                return null;
            }
        }

        private void OnRadioStateChanged(WinRadio.Radio sender, object args)
        {
            try
            {
                RadioStateChanged?.Invoke(sender.State == WinRadio.RadioState.On);
            }
            catch (Exception ex)
            {
                Logger.Write($"处理 Radio 状态变化失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 获取蓝牙开关状态
        /// </summary>
        public async Task<bool> IsBluetoothEnabledAsync()
        {
            try
            {
                var radio = await GetBtRadioAsync();
                if (radio != null) return radio.State == WinRadio.RadioState.On;
            }
            catch { /* 落到适配器回退 */ }

            return await IsAdapterEnabledWithCacheAsync();
        }

        /// <summary>
        /// 开关蓝牙（真正控制系统蓝牙）
        /// </summary>
        public async Task<bool> SetBluetoothStateAsync(bool enable)
        {
            // 方案1: WinRT Radio API
            try
            {
                var radio = await GetBtRadioAsync(force: true);
                if (radio != null)
                {
                    await radio.SetStateAsync(enable ? WinRadio.RadioState.On : WinRadio.RadioState.Off);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Logger.Write($"Radio 设置蓝牙状态失败: {ex.Message}");
            }

            // 方案2: PnP 禁用/启用适配器（需管理员）
            var ok = await SetAdapterEnabledAsync(enable);
            if (ok) _adapterFallbackTicks = long.MinValue; // 失效缓存
            return ok;
        }

        /// <summary>
        /// 获取已配对设备列表（并发查询每个设备的连接状态）
        /// </summary>
        public async Task<List<BluetoothDevice>> GetPairedDevicesAsync()
        {
            var list = new List<BluetoothDevice>();
            try
            {
                var devices = await WinEnum.DeviceInformation.FindAllAsync(
                    WinBt.BluetoothDevice.GetDeviceSelectorFromPairingState(true));

                if (devices == null || devices.Count == 0) return list;

                var results = new BluetoothDevice[devices.Count];
                using var gate = new SemaphoreSlim(6);

                var tasks = new Task[devices.Count];
                for (int i = 0; i < devices.Count; i++)
                {
                    var info = devices[i];
                    int index = i;
                    tasks[i] = Task.Run(async () =>
                    {
                        await gate.WaitAsync();
                        try { results[index] = await BuildDeviceAsync(info); }
                        finally { gate.Release(); }
                    });
                }

                await Task.WhenAll(tasks);
                list.AddRange(results.Where(d => d != null));
            }
            catch (Exception ex)
            {
                Logger.Write($"枚举已配对设备失败: {ex.Message}");
            }

            // 已连接的排前面，其余按名称稳定排序（避免顺序抖动导致列表重排）
            return list
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static async Task<BluetoothDevice> BuildDeviceAsync(WinEnum.DeviceInformation info)
        {
            bool connected = false;
            string typeName = "";
            try
            {
                var bt = await WinBt.BluetoothDevice.FromIdAsync(info.Id);
                if (bt != null)
                {
                    connected = bt.ConnectionStatus == WinBt.BluetoothConnectionStatus.Connected;
                    typeName = bt.ClassOfDevice?.MajorClass.ToString() ?? "";
                }
            }
            catch { /* 单个设备查询失败不影响整体 */ }

            return new BluetoothDevice
            {
                Name = string.IsNullOrEmpty(info.Name) ? "未知设备" : info.Name,
                Address = info.Id,
                IsPaired = true,
                IsConnected = connected,
                DeviceType = typeName
            };
        }

        /// <summary>查询单个设备的连接状态；查不到时返回 null</summary>
        public async Task<bool?> GetConnectionStateAsync(string deviceId)
        {
            try
            {
                var bt = await WinBt.BluetoothDevice.FromIdAsync(deviceId);
                return bt?.ConnectionStatus == WinBt.BluetoothConnectionStatus.Connected;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 等待设备连接状态翻转到期望值（替代原来固定 sleep 800ms 的做法）
        /// </summary>
        public async Task<bool> WaitForConnectionStateAsync(string deviceId, bool expected, int timeoutMs)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                await Task.Delay(250);
                var state = await GetConnectionStateAsync(deviceId);
                if (state.HasValue && state.Value == expected) return true;
            }
            return false;
        }

        /// <summary>
        /// 把「WinRT 看到的设备」和「系统 PnP 里的蓝牙设备」两份清单都写进日志。
        /// 连接失败时用它比对两边，可以直接定位实例 ID 是推导错了还是根本没匹配上。
        /// </summary>
        public async Task DumpDiagnosticsAsync()
        {
            Logger.Write("========== 诊断开始 ==========");
            Logger.Write($"IsAdmin={IsAdmin}   OS={Environment.OSVersion}");

            var devices = await GetPairedDevicesAsync();
            Logger.Write($"已配对设备数量: {devices.Count}");
            foreach (var d in devices)
            {
                var cands = CandidateInstanceIds(d.Address);
                Logger.Write($"  [WinRT] 名称={d.Name}  已连接={d.IsConnected}");
                Logger.Write($"          DeviceId = {d.Address}");
                Logger.Write($"          提取MAC = {ExtractMacAddress(d.Address) ?? "(未识别)"}");
                Logger.Write($"          候选实例ID = {(cands.Count > 0 ? string.Join("  |  ", cands) : "(无，改用 MAC 精确匹配)")}");
            }

            const string script = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Get-PnpDevice -ErrorAction SilentlyContinue |
  Where-Object { $_.InstanceId -like 'BTHENUM*' -or $_.InstanceId -like 'BTHLE*' -or $_.Class -eq 'Bluetooth' } |
  ForEach-Object { $_.FriendlyName + '  ||  ' + $_.InstanceId + '  ||  ' + $_.Status }";

            var (ok, output) = RunPowerShell(script);
            Logger.Write($"系统 PnP 蓝牙设备 (exit0={ok}):");
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                Logger.Write($"  [PnP] {line}");

            Logger.Write("========== 诊断结束 ==========");
        }

        /// <summary>
        /// 删除（取消配对）设备
        /// </summary>
        public async Task<bool> UnpairDeviceAsync(string deviceId)
        {
            try
            {
                var bt = await WinBt.BluetoothDevice.FromIdAsync(deviceId);
                if (bt == null) return false;

                var result = await bt.DeviceInformation.Pairing.UnpairAsync();
                return result.Status == WinEnum.DeviceUnpairingResultStatus.Unpaired ||
                       result.Status == WinEnum.DeviceUnpairingResultStatus.AlreadyUnpaired;
            }
            catch (Exception ex)
            {
                Logger.Write($"取消配对失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 连接时的尝试顺序。
        ///
        /// 实测结论（本机日志 + 社区验证）：
        ///   · 对一个「已启用」的节点直接 Enable-PnpDevice 不会有任何效果：
        ///     驱动已经在运行，蓝牙栈不会重新建链，只会返回「常规故障」；
        ///   · 必须先禁用、再启用，让驱动重启，蓝牙栈才会重新发起一次连接；
        ///   · 不同节点触发建链的能力不同（A2DP 与 Avrcp Transport 都可能有效），
        ///     所以按顺序逐个试，谁先连上就停止。
        /// </summary>
        private static readonly (string Label, string Filter)[] ConnectStrategies =
        {
            ("A2DP 音频节点", "$_.InstanceId -like '*{0000110B-*'"),
            ("Avrcp Transport 节点", "($_.InstanceId -like '*{0000110C-*' -or $_.InstanceId -like '*{0000110E-*')"),
        };

        /// <summary>
        /// 断开时禁用的服务节点：A2DP / Avrcp / 免提。
        /// 刻意不动 DEV_ 设备节点 —— 把设备节点禁掉会让设备从「已配对设备」里消失，
        /// 界面上连「连接」按钮都没得点，只能去设备管理器手动恢复。
        /// </summary>
        private const string DisconnectFilter =
            "($_.InstanceId -like '*{0000110B-*' -or $_.InstanceId -like '*{0000110C-*' " +
            "-or $_.InstanceId -like '*{0000110E-*' -or $_.InstanceId -like '*{0000111E-*')";

        /// <summary>单个 PnP 策略执行完后等待建链的时间</summary>
        private const int StrategyWaitMs = 3_000;

        /// <summary>
        /// WinRT 强制 SDP 查询的重试次数。
        /// 实测它确实能建链（日志里 1 秒就成功过），但不是每次都灵 ——
        /// 设备刚断开或被手机占用时查询会返回 0 个服务，此时重试通常就成功了。
        /// </summary>
        private const int SdpAttempts = 3;

        /// <summary>
        /// 连接设备：逐个策略重启该设备的 PnP 节点，谁先建立连接就返回成功。
        /// </summary>
        public async Task<DeviceOperationResult> ConnectDeviceAsync(string deviceId, string? deviceName = null)
        {
            Logger.Write($"[Connect] {deviceName ?? "(未知)"}  DeviceId={deviceId}");

            // ── 策略 0：WinRT 非缓存 SDP 查询 ──
            // 查询远端设备上的服务，蓝牙栈必须先把 ACL 链路建起来，
            // 所以这个调用本身就会促使系统去连设备。
            // 好处：不需要管理员权限，而且能顺便判断设备到底可不可达
            // （设备没开机 / 不在范围内时，查询会卡住直到超时）。
            if (await GetConnectionStateAsync(deviceId) == true)
                return DeviceOperationResult.Ok("原本就是已连接状态");

            Logger.Write("[Connect] 策略「WinRT 强制 SDP 查询」（免管理员）");
            for (int attempt = 1; attempt <= SdpAttempts; attempt++)
            {
                if (await TryForceConnectViaWinRtAsync(deviceId, 3_000, 1_500))
                {
                    Logger.Write($"[Connect] 「WinRT 强制 SDP 查询」第 {attempt} 次尝试成功建立连接");
                    return DeviceOperationResult.Ok("WinRT SDP");
                }

                Logger.Write($"[Connect] 第 {attempt}/{SdpAttempts} 次 SDP 查询未建立连接");
                if (attempt < SdpAttempts) await Task.Delay(1_500);
            }
            Logger.Write("[Connect] SDP 查询多次未生效，改用 PnP 方案（需要管理员权限）");

            string? mac = ExtractMacAddress(deviceId);
            if (mac == null)
            {
                Logger.Write($"[Connect] 未能解析 MAC，改用兜底方案  DeviceId={deviceId}");
                return await Task.Run(() => SetDeviceEnabled(deviceId, deviceName, true));
            }

            if (!IsAdmin)
            {
                Logger.Write("[Connect] PnP 方案需要管理员权限");
                return DeviceOperationResult.Admin("需要管理员权限");
            }

            DeviceOperationResult last = DeviceOperationResult.Fail("未找到设备节点", "no strategy ran");
            foreach (var (label, filter) in ConnectStrategies)
            {
                var (result, connected) = await RunPnpStrategyAsync(deviceId, mac, label, filter, enable: true);
                if (connected)
                {
                    Logger.Write($"[Connect] 「{label}」成功建立连接");
                    return DeviceOperationResult.Ok(label);
                }

                last = result.Success
                    ? DeviceOperationResult.Fail("设备未响应", $"「{label}」已执行但未建立连接")
                    : result;
                Logger.Write($"[Connect] 「{label}」未生效，继续尝试下一个策略");
            }
            return last;
        }

        /// <summary>
        /// 断开设备：禁用该设备的音频 / 遥控服务节点（保留 DEV_ 设备节点）。
        /// </summary>
        public async Task<DeviceOperationResult> DisconnectDeviceAsync(string deviceId, string? deviceName = null)
        {
            string? mac = ExtractMacAddress(deviceId);
            if (mac == null)
            {
                Logger.Write($"[Disconnect] 未能解析 MAC，改用兜底方案  DeviceId={deviceId}");
                return await Task.Run(() => SetDeviceEnabled(deviceId, deviceName, false));
            }

            if (!IsAdmin)
            {
                Logger.Write("[Disconnect] 需要管理员权限才能禁用设备节点");
                return DeviceOperationResult.Admin("需要管理员权限");
            }

            Logger.Write($"[Disconnect] {deviceName ?? "(未知)"}  MAC={mac}");

            var (result, disconnected) =
                await RunPnpStrategyAsync(deviceId, mac, "服务节点", DisconnectFilter, enable: false);

            if (disconnected)
            {
                Logger.Write("[Disconnect] 已断开");
                return DeviceOperationResult.Ok("服务节点");
            }

            return result.Success
                ? DeviceOperationResult.Fail("仍未断开", "已禁用服务节点，但设备仍处于连接状态")
                : result;
        }

        /// <summary>
        /// 执行一次 PnP 策略：跑 PowerShell 脚本，再等待连接状态翻转到期望值。
        /// reached 表示状态确实切换成功。
        /// </summary>
        private async Task<(DeviceOperationResult result, bool reached)> RunPnpStrategyAsync(
            string deviceId, string mac, string label, string filter, bool enable)
        {
            string tag = enable ? "Connect" : "Disconnect";

            var result = await Task.Run(() =>
            {
                try
                {
                    string script = enable
                        ? BuildPnpToggleScript(mac, filter)
                        : BuildPnpDisableScript(mac, filter);
                    var (_, output) = RunPowerShell(script, PnpTimeoutMs);
                    return ParsePnpOutput(enable ? "Enable" : "Disable", label, output);
                }
                catch (Exception ex)
                {
                    Logger.Write($"[{tag}/{label}] 异常: {ex.Message}");
                    return DeviceOperationResult.Fail("执行 PowerShell 失败", ex.Message);
                }
            });

            if (!result.Success) return (result, false);

            bool reached = await WaitForConnectionStateAsync(deviceId, enable, StrategyWaitMs);
            Logger.Write($"[{tag}/{label}] 命令已执行，等待 {StrategyWaitMs}ms 后连接状态{(reached ? "已切换" : "未变化")}");
            return (result, reached);
        }

        /// <summary>
        /// 用 WinRT 的「非缓存 SDP 查询」强制建链。
        ///
        /// 原理：要查询远端设备上提供哪些 RFCOMM 服务，蓝牙栈必须先把 ACL 链路
        /// 建起来，所以这个调用本身就会促使系统去连接设备。
        /// 它同时是个很好的探针 —— 设备没开机 / 不在范围内 / 被别的设备占用时，
        /// 查询会一直卡到超时，而不是静默失败。
        /// </summary>
        private async Task<bool> TryForceConnectViaWinRtAsync(string deviceId, int sdpWaitMs, int statusWaitMs)
        {
            try
            {
                var bt = await WinBt.BluetoothDevice.FromIdAsync(deviceId);
                if (bt == null)
                {
                    Logger.Write("[Connect/WinRT] FromIdAsync 返回 null，跳过");
                    return false;
                }

                if (bt.ConnectionStatus == WinBt.BluetoothConnectionStatus.Connected) return true;

                // Uncached = 强制走一次空口查询，这正是触发建链的关键
                var op = bt.GetRfcommServicesAsync(WinBt.BluetoothCacheMode.Uncached);
                var probe = Task.Run(async () =>
                {
                    try
                    {
                        var r = await op;
                        Logger.Write($"[Connect/WinRT] SDP 查询返回：错误={r.Error}，服务数={r.Services.Count}");
                    }
                    catch (Exception ex)
                    {
                        Logger.Write($"[Connect/WinRT] SDP 查询异常: {ex.Message}");
                    }
                });

                if (await Task.WhenAny(probe, Task.Delay(sdpWaitMs)) != probe)
                {
                    Logger.Write($"[Connect/WinRT] SDP 查询 {sdpWaitMs}ms 内未返回 —— " +
                                 "设备很可能没开机、不在范围内，或正被手机等其它主机占用");
                }
            }
            catch (Exception ex)
            {
                Logger.Write($"[Connect/WinRT] 异常: {ex.Message}");
            }

            return await WaitForConnectionStateAsync(deviceId, true, statusWaitMs);
        }

        #region 设备连接控制

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint CM_Disable_DevNode(IntPtr dnDevNode, uint ulFlags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint CM_Enable_DevNode(IntPtr dnDevNode, uint ulFlags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint CM_Locate_DevNode(out IntPtr pdnDevNode, string pDeviceID, uint ulFlags);

        private const uint CR_SUCCESS = 0;
        private const uint CM_LOCATE_DEVNODE_NORMAL = 0;

        /// <summary>
        /// 启用/禁用设备节点。
        /// 主方案：PowerShell PnP（等效于设备管理器里的「启用/禁用设备」）。
        ///   - 能解析出设备 MAC 时，按 MAC 精确命中该设备的全部蓝牙枚举节点；
        ///   - 否则退回候选实例 ID + 设备名匹配（兼容旧式接口路径 ID）。
        /// 兜底：仅当能推导出真实 PnP 实例 ID 时才尝试 pnputil → CfgMgr32 → devcon。
        /// </summary>
        private DeviceOperationResult SetDeviceEnabled(string deviceId, string? deviceName, bool enable)
        {
            string action = enable ? "Enable" : "Disable";
            string? mac = ExtractMacAddress(deviceId);
            var candidates = CandidateInstanceIds(deviceId);

            Logger.Write($"[{action}] DeviceId={deviceId}");
            Logger.Write($"[{action}] 设备名={deviceName ?? "(空)"}  MAC={mac ?? "(未识别)"}");
            if (mac == null)
                Logger.Write($"[{action}] 未解析出 MAC，退回候选实例ID匹配: {string.Join("  |  ", candidates)}");

            DeviceOperationResult? firstFailure = null;

            // 方案1: PowerShell PnP（无 MAC 时才走名称匹配）
            try
            {
                string script = mac != null
                    ? BuildPnpScriptByMac(action, mac)
                    : BuildPnpScriptByName(action, candidates, deviceName);

                var (_, output) = RunPowerShell(script, PnpTimeoutMs);
                var parsed = ParsePnpOutput(action, "PowerShell", output);
                if (parsed.Success)
                {
                    _adapterFallbackTicks = long.MinValue;
                    return parsed;
                }
                firstFailure = parsed;
            }
            catch (Exception ex)
            {
                Logger.Write($"[{action}] PowerShell 异常: {ex.Message}");
                firstFailure ??= DeviceOperationResult.Fail("执行 PowerShell 失败", ex.Message);
            }

            // 方案2~4 只能按 PnP 实例 ID 操作。WinRT 的 Bluetooth#Bluetooth<a>-<b>
            // 推导不出实例 ID（candidates 为空），此时跳过，避免误伤别的设备。
            if (candidates.Count == 0)
            {
                Logger.Write($"[{action}] 无可用 PnP 实例 ID，跳过 pnputil/CfgMgr32/devcon");
                return firstFailure ?? DeviceOperationResult.Fail("未找到设备节点", "no candidates");
            }

            // 方案2: pnputil（Win10 1809+ 自带，比 devcon 更容易存在）
            foreach (var id in candidates)
            {
                try
                {
                    var (ok, output) = RunProcess("pnputil", $"/{action.ToLower()}-device \"{id}\"");
                    Logger.Write($"[{action}] pnputil '{id}': exit0={ok}, output={output.Trim()}");

                    // 成功时 pnputil 会回显实例 ID；只打出帮助信息时 exitCode 也可能是 0，
                    // 所以额外要求输出里包含该 ID，避免误判成功。
                    if (ok && output.Contains(id, StringComparison.OrdinalIgnoreCase))
                    {
                        _adapterFallbackTicks = long.MinValue;
                        return DeviceOperationResult.Ok($"pnputil {id}");
                    }
                }
                catch (Exception ex) { Logger.Write($"[{action}] pnputil 异常: {ex.Message}"); }
            }

            // 方案3: CfgMgr32 P/Invoke（逐个候选 ID 试）
            foreach (var id in candidates)
            {
                try
                {
                    uint cr = CM_Locate_DevNode(out IntPtr devNode, id, CM_LOCATE_DEVNODE_NORMAL);
                    if (cr != CR_SUCCESS)
                    {
                        Logger.Write($"[{action}] CfgMgr32 定位失败 '{id}', code={cr}");
                        continue;
                    }

                    cr = enable ? CM_Enable_DevNode(devNode, 0) : CM_Disable_DevNode(devNode, 0);
                    Logger.Write($"[{action}] CfgMgr32 '{id}' -> CM_{action}={cr}");
                    if (cr == CR_SUCCESS)
                    {
                        _adapterFallbackTicks = long.MinValue;
                        return DeviceOperationResult.Ok($"CfgMgr32 {id}");
                    }
                }
                catch (Exception ex) { Logger.Write($"[{action}] CfgMgr32 异常: {ex.Message}"); }
            }

            // 方案4: devcon.exe（Windows SDK）
            foreach (var id in candidates)
            {
                try
                {
                    foreach (var devconPath in DevconCandidates())
                    {
                        if (!File.Exists(devconPath)) continue;
                        var (ok, output) = RunProcess(devconPath, $"{action.ToLower()} \"@{id}\"");
                        Logger.Write($"[{action}] devcon '{id}': exit0={ok}, output={output.Trim()}");
                        if (ok && (output.Contains("disabled", StringComparison.OrdinalIgnoreCase) ||
                                   output.Contains("enabled", StringComparison.OrdinalIgnoreCase)))
                            return DeviceOperationResult.Ok($"devcon {id}");
                    }
                }
                catch (Exception ex) { Logger.Write($"[{action}] devcon 异常: {ex.Message}"); }
            }

            Logger.Write($"[{action}] 全部方案均失败");
            return firstFailure ?? DeviceOperationResult.Fail("所有方案均未生效", "无可用输出");
        }

        /// <summary>
        /// 解析 PnP 脚本输出。
        /// 注意只依据输出内容判断，不看进程退出码 —— PowerShell 即使报错退出码也常常是 0，
        /// 反过来模块加载慢等情况下脚本成功但退出码非 0 也有可能。
        /// </summary>
        private DeviceOperationResult ParsePnpOutput(string action, string source, string output)
        {
            string text = output.Trim();
            Logger.Write($"[{action}] {source} 原始输出: {text}");

            if (text.Contains("RESULT:OK"))
                return DeviceOperationResult.Ok($"{source}: OK");

            if (text.Contains("RESULT:NOT_FOUND"))
                return DeviceOperationResult.Fail("未找到设备节点", $"{source}: {text}");

            int errIdx = text.IndexOf("RESULT:ERR:", StringComparison.Ordinal);
            if (errIdx >= 0)
            {
                string raw = text[(errIdx + 11)..].Trim();
                return DeviceOperationResult.Fail(HumanizeError(raw), $"{source}: {raw}");
            }

            if (text.Contains("TIMEOUT"))
                return DeviceOperationResult.Fail("操作超时", $"{source}: {text}");

            if (string.IsNullOrEmpty(text))
                return DeviceOperationResult.Fail("PowerShell 无输出", $"{source}: 空输出");

            return DeviceOperationResult.Fail("命令未生效", $"{source}: {text}");
        }

        /// <summary>把英文系统错误翻译成用户能看懂的短句</summary>
        private static string HumanizeError(string raw)
        {
            if (raw.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("拒绝访问"))
                return "访问被拒绝，需管理员";
            if (raw.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("找不到"))
                return "未找到设备节点";
            if (raw.Contains("timeout", StringComparison.OrdinalIgnoreCase))
                return "操作超时";
            if (raw.Contains("is not recognized", StringComparison.OrdinalIgnoreCase))
                return "命令不可用";
            // 中文 Windows 下 PnP 操作被设备拒绝时最常见的就是这个提示。
            // 对蓝牙设备而言，它通常意味着设备没响应（没开机 / 不在范围内 / 未连接）。
            if (raw.Contains("常规故障") ||
                raw.Contains("General failure", StringComparison.OrdinalIgnoreCase))
                return "设备未响应";
            if (raw.Contains("device is in use", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("正在使用"))
                return "设备正被占用";

            // 原样返回但截断，避免界面被长文本撑破
            raw = raw.Replace("\r", " ").Replace("\n", " ");
            return raw.Length <= 24 ? raw : raw[..24] + "…";
        }

        /// <summary>
        /// PnP 脚本骨架。用占位符替换而不是 C# 插值字符串，
        /// 避免 PowerShell 里的花括号 / 引号被 C# 转义规则搞乱。
        /// __MATCH__ 定义定位条件，__COLLECT__ 取出目标节点，__ACTION__ 是启用/禁用逻辑。
        /// </summary>
        private const string PnpScriptTemplate = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ProgressPreference = 'SilentlyContinue'
__MATCH__

$devs = @(__COLLECT__)
'NODE_COUNT: ' + $devs.Count
foreach ($d in $devs) { 'NODE_TARGET: ' + $d.InstanceId + '  ||  ' + $d.FriendlyName + '  ||  ' + $d.Status }
if ($devs.Count -eq 0) {
    'RESULT:NOT_FOUND'
} else {
    $okCount = 0
    $lastErr = ''
    $sw = [Diagnostics.Stopwatch]::StartNew()
__ACTION__
    if ($okCount -gt 0) {
        'RESULT:OK (nodes=' + $okCount + '/' + $devs.Count + ')'
    } else {
        'RESULT:ERR:' + $lastErr
    }
}";

        /// <summary>
        /// 启用逻辑（放进 PnP 脚本的 __ACTION__ 位置）。
        /// 蓝牙设备通常有多个 PnP 节点（主设备 / A2DP / 免提 / 遥控 …），
        /// 必须逐个处理：某个节点失败不影响其它节点。
        /// </summary>
        private const string PnpEnableBlock = @"
    $stopped = @($devs | Where-Object { $_.Status -ne 'OK' })

    # 1) 上次「断开」会把节点禁用掉，这里直接恢复即可
    foreach ($d in $stopped) {
        $sw.Restart()
        try {
            $d | Enable-PnpDevice -Confirm:$false -ErrorAction Stop
            $okCount++
            'NODE_OK: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)'
        } catch {
            $lastErr = $_.Exception.Message
            'NODE_ERR: ' + $d.InstanceId + '  >>  ' + $lastErr
        }
    }

    # 2) 节点都还在运行 —— 说明只是无线链路断了。这种情况下单独 Enable 没有任何效果：
    #    驱动已经在运行，蓝牙栈不会重新建链，只会返回「常规故障」。
    #    必须先把关键节点禁用、再启用，驱动重启时蓝牙栈才会重新发起一次连接。
    #    只挑音频 / 设备节点：每个节点的启用都可能要等一次连接尝试，全量操作会拖到超时。
    if ($stopped.Count -eq 0) {
        $targets = @($devs | Where-Object {
            $_.InstanceId -like '*{0000110B-*' -or
            $_.InstanceId -like '*{0000111E-*' -or
            $_.InstanceId -like '*\DEV_*'
        })
        if ($targets.Count -eq 0) { $targets = @($devs | Select-Object -First 3) }

        foreach ($d in $targets) {
            try { $d | Disable-PnpDevice -Confirm:$false -ErrorAction Stop; 'CYCLE_OFF: ' + $d.InstanceId }
            catch { 'CYCLE_OFF_ERR: ' + $d.InstanceId }
        }
        Start-Sleep -Milliseconds 800

        foreach ($d in $targets) {
            $sw.Restart()
            try {
                $d | Enable-PnpDevice -Confirm:$false -ErrorAction Stop
                $okCount++
                'NODE_OK: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)'
            } catch {
                $lastErr = $_.Exception.Message
                'NODE_ERR: ' + $d.InstanceId + '  >>  ' + $lastErr
            }
        }
    }
";

        /// <summary>禁用逻辑（放进 PnP 脚本的 __ACTION__ 位置）</summary>
        private const string PnpDisableBlock = @"
    # 只禁用服务节点（A2DP / 免提 / 遥控 …），保留 DEV_ 设备节点本身。
    # 连 DEV_ 一起禁掉会让设备从「已配对设备」里消失，界面上连「连接」按钮都没得点，
    # 只能去设备管理器手动恢复 —— 这是上一版把设备「弄丢」的原因。
    $targets = @($devs | Where-Object { $_.InstanceId -notlike '*\DEV_*' })
    if ($targets.Count -eq 0) { $targets = $devs }

    foreach ($d in $targets) {
        $sw.Restart()
        try {
            $d | Disable-PnpDevice -Confirm:$false -ErrorAction Stop
            $okCount++
            'NODE_OK: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)'
        } catch {
            $lastErr = $_.Exception.Message
            'NODE_ERR: ' + $d.InstanceId + '  >>  ' + $lastErr
        }
    }
";

        /// <summary>
        /// 构造按 MAC 精确匹配的 PnP 启用/禁用脚本。
        ///
        /// 蓝牙枚举节点的实例 ID 里一定含有设备 MAC（BTHENUM\...\7&amp;xxx&amp;0&amp;&lt;MAC&gt;_C00000000
        /// 或 BTHENUM\DEV_&lt;MAC&gt;\... / BTHLE\DEV_&lt;MAC&gt;\...），
        /// 所以按 MAC 过滤既精确又不会误伤名字相近的其它设备。
        /// </summary>
        private static string BuildPnpScriptByMac(string action, string mac)
        {
            string macLiteral = mac.Replace("'", "''");
            string actionBlock = action == "Enable" ? PnpEnableBlock : PnpDisableBlock;

            string match = "$mac = '" + macLiteral + "'";
            string collect =
                "Get-PnpDevice -ErrorAction SilentlyContinue | " +
                "Where-Object { ($_.InstanceId -like 'BTHENUM*' -or $_.InstanceId -like 'BTHLE*') " +
                "-and $_.InstanceId -like \"*$mac*\" }";

            return PnpScriptTemplate
                .Replace("__MATCH__", match)
                .Replace("__COLLECT__", collect)
                .Replace("__ACTION__", actionBlock);
        }

        /// <summary>
        /// 退化路径：拿不到 MAC 时，用候选实例 ID + 设备名匹配。
        /// 仅用于兼容旧式「设备接口路径」形态的 DeviceId。
        /// </summary>
        private static string BuildPnpScriptByName(string action, List<string> candidates, string? deviceName)
        {
            string idsLiteral = string.Join(",",
                candidates.Select(id => "'" + id.Replace("'", "''") + "'"));
            string nameLiteral = string.IsNullOrWhiteSpace(deviceName)
                ? string.Empty
                : deviceName.Replace("'", "''");
            string actionBlock = action == "Enable" ? PnpEnableBlock : PnpDisableBlock;

            return $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ProgressPreference = 'SilentlyContinue'
$candidates = @({idsLiteral})
$name = '{nameLiteral}'

$map = @{{}}
foreach ($id in $candidates) {{
    if (-not $id) {{ continue }}
    foreach ($x in @(Get-PnpDevice -InstanceId $id -ErrorAction SilentlyContinue)) {{
        if ($x.InstanceId) {{ $map[$x.InstanceId] = $x }}
    }}
}}
if ($name) {{
    Get-PnpDevice -ErrorAction SilentlyContinue |
      Where-Object {{ ($_.InstanceId -like 'BTHENUM*' -or $_.InstanceId -like 'BTHLE*') -and ($_.FriendlyName -like ""*$name*"") }} |
      ForEach-Object {{ if ($_.InstanceId) {{ $map[$_.InstanceId] = $_ }} }}
}}
$devs = @($map.Values)
'NODE_COUNT: ' + $devs.Count
foreach ($d in $devs) {{ 'NODE_TARGET: ' + $d.InstanceId + '  ||  ' + $d.FriendlyName + '  ||  ' + $d.Status }}
if ($devs.Count -eq 0) {{
    'RESULT:NOT_FOUND'
}} else {{
    $okCount = 0
    $lastErr = ''
{actionBlock}
    if ($okCount -gt 0) {{
        'RESULT:OK (nodes=' + $okCount + '/' + $devs.Count + ')'
    }} else {{
        'RESULT:ERR:' + $lastErr
    }}
}}";
        }

        /// <summary>
        /// 按 MAC + 节点过滤条件操作 PnP 节点的脚本骨架。
        /// __MAC__ / __FILTER__ / __BODY__ 三个占位符在 C# 侧替换，
        /// 避免 PowerShell 的花括号和引号被 C# 插值转义规则搞乱。
        /// </summary>
        private const string PnpMacScriptTemplate = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ProgressPreference = 'SilentlyContinue'
$mac = '__MAC__'

# 蓝牙枚举节点的实例 ID 里一定含设备 MAC；__FILTER__ 再从中挑出本次要操作的那几个节点。
$devs = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object {
    ($_.InstanceId -like 'BTHENUM*' -or $_.InstanceId -like 'BTHLE*') -and
    $_.InstanceId -like ""*$mac*"" -and
    (__FILTER__)
})
'NODE_COUNT: ' + $devs.Count
foreach ($d in $devs) { 'NODE_TARGET: ' + $d.InstanceId + '  ||  ' + $d.FriendlyName + '  ||  ' + $d.Status }
if ($devs.Count -eq 0) {
    'RESULT:NOT_FOUND'
} else {
    $okCount = 0
    $lastErr = ''
    $sw = [Diagnostics.Stopwatch]::StartNew()
__BODY__
    if ($okCount -gt 0) {
        'RESULT:OK (nodes=' + $okCount + '/' + $devs.Count + ')'
    } else {
        'RESULT:ERR:' + $lastErr
    }
}";

        /// <summary>
        /// 先禁用、再启用（放进 __BODY__）。
        /// 这是让蓝牙栈重新建链的关键：单独 Enable 一个已启用的节点没有任何作用。
        /// </summary>
        private const string PnpToggleBody = @"
    foreach ($d in $devs) {
        $sw.Restart()
        try { $d | Disable-PnpDevice -Confirm:$false -ErrorAction Stop; 'OFF: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)' }
        catch { 'OFF_ERR: ' + $d.InstanceId + '  >>  ' + $_.Exception.Message }
    }
    Start-Sleep -Milliseconds 1200
    foreach ($d in $devs) {
        $sw.Restart()
        try {
            $d | Enable-PnpDevice -Confirm:$false -ErrorAction Stop
            $okCount++
            'ON: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)'
        } catch {
            $lastErr = $_.Exception.Message
            'ON_ERR: ' + $d.InstanceId + '  >>  ' + $lastErr
        }
    }
";

        /// <summary>只禁用（放进 __BODY__）</summary>
        private const string PnpDisableOnlyBody = @"
    foreach ($d in $devs) {
        $sw.Restart()
        try {
            $d | Disable-PnpDevice -Confirm:$false -ErrorAction Stop
            $okCount++
            'OFF: ' + $d.InstanceId + '  (' + $sw.ElapsedMilliseconds + ' ms)'
        } catch {
            $lastErr = $_.Exception.Message
            'OFF_ERR: ' + $d.InstanceId + '  >>  ' + $lastErr
        }
    }
";

        private static string BuildPnpToggleScript(string mac, string filter) =>
            PnpMacScriptTemplate
                .Replace("__MAC__", mac.Replace("'", "''"))
                .Replace("__FILTER__", filter)
                .Replace("__BODY__", PnpToggleBody);

        private static string BuildPnpDisableScript(string mac, string filter) =>
            PnpMacScriptTemplate
                .Replace("__MAC__", mac.Replace("'", "''"))
                .Replace("__FILTER__", filter)
                .Replace("__BODY__", PnpDisableOnlyBody);

        private static IEnumerable<string> DevconCandidates()
        {
            yield return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                @"Windows Kits\10\Tools\x64\devcon.exe");
            yield return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Windows Kits\10\Tools\x64\devcon.exe");
        }

        /// <summary>
        /// 由 WinRT DeviceInformation.Id 推导出所有可能的 PnP 设备实例 ID。
        ///
        /// WinRT 给的是「设备接口 ID」：
        ///   BTHENUM\{service-guid}_VID&amp;xxxx_PID&amp;yyyy#7&amp;abc&amp;0&amp;MAC#{interface-guid}
        /// PnP 认的是「设备实例 ID」：
        ///   BTHENUM\{service-guid}_VID&amp;xxxx_PID&amp;yyyy\7&amp;abc&amp;0&amp;MAC
        /// 即：丢掉最后的接口 GUID 段，并把剩下分隔用的 '#' 还原成 '\'。
        /// 旧实现只取第一个 '#' 之前的部分，丢掉了 7&amp;abc&amp;0&amp;MAC 这段实例后缀，
        /// 导致 Get-PnpDevice -InstanceId 永远匹配不到，连接/断开全部失败。
        /// </summary>
        private static List<string> CandidateInstanceIds(string deviceId)
        {
            var list = new List<string>();

            void Add(string? id)
            {
                if (!string.IsNullOrWhiteSpace(id) && !list.Contains(id)) list.Add(id);
            }

            if (string.IsNullOrWhiteSpace(deviceId)) return list;

            // WinRT 给的是 AEP 设备 ID，形如 Bluetooth#Bluetooth<适配器MAC>-<设备MAC>。
            // 它既不是设备接口路径，也不是设备实例 ID，推导不出任何 PnP 实例 ID。
            // 旧实现会把第一个 '#' 之前的 "Bluetooth" 当成实例 ID，于是跑去启用一个
            // 名叫 "Bluetooth" 的节点 —— 这是连接/断开全部失败的直接原因。
            if (deviceId.Contains("#Bluetooth", StringComparison.OrdinalIgnoreCase))
                return list;

            // 少数情况下 DeviceId 本身就是实例 ID
            Add(deviceId);

            int lastHash = deviceId.LastIndexOf('#');
            if (lastHash > 0)
            {
                string withoutInterface = deviceId.Substring(0, lastHash);

                // 去掉接口 GUID 段后，把剩余 '#' 还原成 '\' —— 标准正确形式
                Add(withoutInterface.Replace('#', '\\'));
                Add(withoutInterface);

                // 只保留前两段（设备 ID + 实例后缀）
                var parts = withoutInterface.Split('#');
                if (parts.Length >= 2) Add(parts[0] + "\\" + parts[1]);
            }

            // 兼容旧逻辑，作为最后的兜底
            int firstHash = deviceId.IndexOf('#');
            if (firstHash > 0) Add(deviceId.Substring(0, firstHash));

            return list;
        }

        /// <summary>从设备 ID 中提取 12 位 MAC 十六进制串，用于 PnP 精确匹配</summary>
        private static string? ExtractMacAddress(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return null;

            // WinRT 设备 ID：
            //   Bluetooth#Bluetooth<适配器MAC>-<设备MAC>       （经典蓝牙）
            //   BluetoothLE#BluetoothLE<适配器MAC>-<设备MAC>   （蓝牙 LE）
            // 取最后一个 '-' 之后的部分，即设备 MAC；去掉分隔符后应恰好是 12 位十六进制。
            if (deviceId.Contains("#Bluetooth", StringComparison.OrdinalIgnoreCase))
            {
                int dash = deviceId.LastIndexOf('-');
                if (dash <= 0 || dash >= deviceId.Length - 1) return null;

                string hex = new string(deviceId[(dash + 1)..].Where(Uri.IsHexDigit).ToArray());
                return hex.Length == 12 ? hex.ToUpperInvariant() : null;
            }

            // 设备实例 ID 形式：...\7&xxxx&0&001122334455_C00000000
            var m = Regex.Match(deviceId, @"&0&([0-9A-Fa-f]{12})");
            if (m.Success) return m.Groups[1].Value.ToUpperInvariant();

            // 蓝牙 LE 常见形式：DEV_XXXXXXXXXXXX
            m = Regex.Match(deviceId, @"DEV_([0-9A-Fa-f]{12})", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value.ToUpperInvariant();

            return null;
        }

        #endregion

        #region PowerShell 后备方案（蓝牙适配器开关）

        private Task<bool> IsAdapterEnabledWithCacheAsync()
        {
            long now = Environment.TickCount64;
            if (_adapterFallbackTicks != long.MinValue &&
                now - _adapterFallbackTicks < AdapterFallbackCacheMs)
            {
                return Task.FromResult(_adapterFallbackState);
            }
            return IsAdapterEnabledAsync();
        }

        private async Task<bool> IsAdapterEnabledAsync()
        {
            bool result = await Task.Run(() =>
            {
                try
                {
                    var (_, output) = RunPowerShell(
                        "Get-PnpDevice -Class Bluetooth | Where-Object { $_.FriendlyName -like '*Bluetooth*' -or $_.Class -eq 'Bluetooth' } | Select-Object -First 1 -ExpandProperty Status");
                    return output.Contains("OK");
                }
                catch { return false; }
            });

            _adapterFallbackState = result;
            _adapterFallbackTicks = Environment.TickCount64;
            return result;
        }

        private async Task<bool> SetAdapterEnabledAsync(bool enable)
        {
            bool result = await Task.Run(() =>
            {
                try
                {
                    string action = enable ? "Enable" : "Disable";
                    string script = $@"
                        $adapter = Get-PnpDevice | Where-Object {{ $_.Class -eq 'Bluetooth' }} | Select-Object -First 1
                        if ($adapter) {{
                            {action}-PnpDevice -InstanceId $adapter.InstanceId -Confirm:$false -ErrorAction SilentlyContinue
                            'OK'
                        }}";
                    var (_, output) = RunPowerShell(script);
                    return output.Contains("OK");
                }
                catch { return false; }
            });

            _adapterFallbackState = result;
            _adapterFallbackTicks = Environment.TickCount64;
            return result;
        }

        /// <summary>
        /// 执行 PowerShell。使用 -EncodedCommand 传递脚本，
        /// 避免命令行引号/换行转义问题（设备实例 ID 含特殊字符时尤其重要）。
        /// </summary>
        private static (bool success, string output) RunPowerShell(string script, int timeoutMs = ProcessTimeoutMs)
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return RunProcess("powershell",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs);
        }

        /// <summary>
        /// 启动外部进程并读取输出。
        /// 关键点：先发起异步读取再等待退出 —— 同步 ReadToEnd() 会在子进程输出填满
        /// 管道缓冲区（约 4KB）时与子进程互相阻塞，造成死锁。
        /// </summary>
        private static (bool success, string output) RunProcess(string fileName, string arguments, int timeoutMs = ProcessTimeoutMs)
        {
            try
            {
                using var p = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = fileName,
                        Arguments = arguments,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };

                p.Start();

                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();

                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(entireProcessTree: true); } catch { /* 已退出 */ }
                    p.WaitForExit(2000);
                    return (false, "TIMEOUT");
                }

                // 等待异步读取收尾，但不能无限等
                try { Task.WaitAll(new Task[] { stdout, stderr }, 5000); } catch { /* ignore */ }

                string output = (SafeResult(stdout) ?? "") + (SafeResult(stderr) ?? "");
                return (p.ExitCode == 0, output);
            }
            catch (Exception ex)
            {
                Logger.Write($"RunProcess({fileName}) 异常: {ex.Message}");
                return (false, "");
            }
        }

        private static string? SafeResult(Task<string> task) =>
            task.Status == TaskStatus.RanToCompletion ? task.Result : null;

        #endregion

        public void Dispose()
        {
            if (_btRadio != null)
            {
                try { _btRadio.StateChanged -= OnRadioStateChanged; } catch { /* ignore */ }
                _btRadio = null;
            }
        }
    }
}
