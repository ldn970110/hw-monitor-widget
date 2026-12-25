# Hardware Monitor Widget

**English** | [繁體中文](README.zh-TW.md)

A small always-on-top Windows desktop panel for CPU, RAM, GPU, temperature, fans, network, power and battery. Works on laptops and desktops.
Written in C# / WPF as a single executable. No .NET SDK or extra driver needed.

| Laptop | Desktop |
| --- | --- |
| <img src="docs/en.png" width="312" alt="Laptop layout"> | <img src="docs/desktop.png" width="312" alt="Desktop layout"> |

(Screenshots use sample data.)

## Features

- P-core and E-core load and clock shown separately, plus time spent in the C3 sleep state
- RAM usage with a 60-second history
- GPU usage with a 60-second history, plus video memory in use
- CPU and GPU temperature, and fan speed where available
- Link speed, IP address and live download / upload rate
- VPN name while connected: green when all traffic uses the VPN, amber when only some does
- CPU and GPU power draw, also while plugged in
- Battery charge / discharge power, time remaining and a 5-minute history
- Interface in English, Traditional Chinese, Japanese and Korean

Sections adapt to the hardware: no battery hides the battery section, wired network is used when Wi-Fi is not connected, and CPUs without P/E cores get a single column.

## Download

Get `HwMonitor.exe` from the [latest release](https://github.com/ldn970110/hw-monitor-widget/releases/latest), put it in a folder of its own (settings are saved next to it) and run it. Requires 64-bit Windows 10 or 11.

The file is not code-signed, so Windows SmartScreen may warn about an unknown publisher. If you prefer, build it yourself:

## Build

Download the source and run this in its folder. It uses the C# compiler that ships with Windows and creates `HwMonitor.exe`:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## Use

- **Move**: drag anywhere on the panel; the position is remembered
- **Right-click**: always on top, hardware models, size, language, start with Windows, export diagnostics, hide to tray, exit
- **Tray icon**: left-click to show or hide

## Known limits

- **Testing**: run on two Windows 11 PCs: an Acer Nitro AN515-58 laptop and a desktop with a Ryzen 7 9800X3D and RTX 5080, the latter with LibreHardwareMonitor. Acer fan speed and "Start with Windows as administrator" are not fully verified yet.
- **CPU temperature** comes from the motherboard's ACPI thermal zone, not the CPU cores. Some desktops do not report it, or report a fixed value; see the next section.
- **GPU usage** comes from the driver on NVIDIA. Other brands use the busiest engine, the same method as Task Manager, but this has not been tested on an AMD or Intel graphics card.
- **Temperature colours**: both turn amber at 80°C; the CPU turns red at 90°C and the GPU at 85°C. To change this, edit `WarmAt`, `CpuHotAt` and `GpuHotAt` in `src/Panel.cs`.
- **Fan speed** has no universal interface. Acer Nitro / Predator needs administrator rights; other PCs only show the GPU fan if the driver reports it.
- **Start with Windows as administrator** copies the program to `C:\Program Files\HwMonitor` and creates a scheduled task named `HwMonitorWidget`. Unticking it removes the task.
- **Missing readings**: right-click and choose "Export diagnostics" to write `diagnostics.<computer name>.txt` next to the program. It lists sensor results and leaves out network names and IP addresses.
- **LibreHardwareMonitor** is only contacted on this PC (`127.0.0.1:8085`), and only while it is running.
- **VPN** detection covers VPNs that create a network interface. Browser-extension VPNs and system proxies are not detected.
- **CPU power** needs Windows 11. **GPU power** supports NVIDIA only. Together they do not include the screen or motherboard; whole-system power is only known on battery.
- On laptops with both integrated and discrete graphics active, GPU readings pause on battery so the discrete GPU can sleep.

## CPU temperature and CPU fan on desktops

Windows has no general way to read these; it takes a kernel driver, which this program does not include. It can read them from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) instead:

1. Run LibreHardwareMonitor and accept the prompt to install the PawnIO driver.
2. Turn on **Options > Remote Web Server > Run**. Keep the default port 8085, and leave authentication off.
3. To start it with Windows, also tick **Run On Windows Startup**, **Start Minimized** and **Minimize To Tray**.

The values appear within about 15 seconds, marked `LHM`. The fan is only picked up if its name starts with "CPU"; if yours is listed as "Fan #1", rename it in LibreHardwareMonitor to "CPU Fan". The web server can also be reached from your local network if your firewall allows it.

## Credits

The layout was inspired by a screenshot seen on social media; I could not find its author or a public project. The code was written independently. If you are the author, please open an issue and I will add credit or make changes as you prefer.

## License

[MIT](LICENSE)
