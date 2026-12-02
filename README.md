# PowerMonitor

Windows 10/11 x64 的副屏无线外设电量面板。下载便携 ZIP，完整解压后双击 **PowerMonitor.exe**，保留同目录的 `DeviceReader`。日常运行使用普通用户权限，默认不开机启动。[下载 Windows 便携版](https://github.com/fsysean/powerMonitor/releases/latest)

面板默认位于副屏工作区右下角。拖动任意一行即可调整位置。右键托盘图标可显示、隐藏或退出，双击可切换显示。没有副屏时驻留托盘，恢复扩展桌面后自动回到副屏。手动隐藏的面板会保留隐藏状态。

### 电量与提醒

- 约每 10 秒重新读取一次，硬件响应时间另计。蓝牙使用 Windows 设备属性和 WinRT 连接状态；USB 接收器使用 Halo 的 HID 协议读取。
- **无法读取**表示本轮没有有效百分比或无法确认连接。**离线**表示 Windows 明确报告蓝牙断开，或对应的无线接收器已从系统移除。休眠、超时和厂商程序占用都可能导致无法读取。
- 低于 20% 的设备整行标红，每次低电量过程只请求一次 Windows 通知。成功读到至少 20% 后重新允许提醒。Windows 的免打扰设置可以隐藏通知。
- 私有状态保存在当前用户的 `%LOCALAPPDATA%\PowerMonitor\state.json`，包含设备名称、本地匹配键、位置和提醒状态。每次启动都重新取电量。程序不扫描附近的陌生设备，也不上传设备数据。

### 实测范围与限制

| 测试 | 结果 |
| --- | --- |
| 2.4 GHz 无线鼠标、Bolt 鼠标与键盘 | 实机通过，与两家厂商软件显示的百分比一致 |
| 蓝牙耳机 | 实机通过，与 Windows 连接状态及电量属性一致。断开时正确忽略残留属性 |
| 副屏任务栏避让、拖动、进程重启、重复启动 | 实机通过 |
| 从扩展桌面切至单屏并恢复扩展 | 在真实 Windows 显示拓扑上通过。手动拔线的一轮未采到拓扑变化 |
| 低电量阈值、恢复后再提醒、跨重启去重、真实 0% 与读失败 | 使用虚构读数模拟通过 |
| 其他仅配对的设备、更多显示器排列 | 在线电量或实机表现仍待验证 |

公开记录只列测试覆盖范围。每台设备的型号、当次读数和独立对照结果保留在本机交付说明中。Windows 只提供主机看到的蓝牙电量，部分耳机不会上报。DualSense 使用 Halo 的被动读取，部分蓝牙模式需要游戏或 Steam 已经启用完整报告。显示适配器保持虚拟屏幕在线时，系统可能无法感知拔线。

### 来源与构建

设备读取代码取自 **Halo Battery v1.18.0**，MIT 许可证和原版权声明见 `LICENSE`。保留了蓝牙、Razer、Logitech、PlayStation 读取器及其直接依赖。改动包括限制 HID 查询的型号范围、依据实时连接状态筛选电量，以及新增单托盘图标、Windows Forms 面板和测试。协议来源见各模块头部注释。[固定的上游提交](https://github.com/HeyOkay/HaloBattery/tree/3c2a07260ee0946879dbf4851939506ee20ef72f)

在装有 Python 3.12 x64 和 .NET Framework 4.8 的 Windows 上，从项目目录运行：

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1 -Python .\.venv\Scripts\python.exe
```

便携包在 `dist\PowerMonitor-windows-x64.zip`。只运行测试可给构建脚本添加 `-TestOnly`。
