<div align="center">

<p align="right"><a href="#zh"><img src="docs/images/lang-zh.svg" alt="中文" height="30"></a></p>

# 🌙 NightGlow

<b>Open-source lighting for Alienware laptops. Every zone, every key, one rhythm.</b><br>
<b>给 Alienware 笔记本的开源灯光软件。每个区域、每个键，同一个节奏。</b>

<img src="docs/media/hero.gif" alt="A rainbow wave flowing left to right across the keyboard, rear ring, logo and touchpad preview" width="100%">

<a href="#download">🚀 Download</a> · <a href="#effects">🎨 Effects</a> · <a href="#features">✨ Features</a> · <a href="#safety">🛡️ Safety</a> · <a href="#credits">🙏 Credits</a> · <a href="#zh">📖 中文</a>

**▶ [Watch the 56-second demo · 观看 56 秒演示视频](docs/media/NightGlow-showcase.mp4)**

</div>

> **Unofficial.** NightGlow is a community project. It is not made, endorsed or supported by Dell or Alienware. Tested only on an **Alienware x16 R2**. Use at your own risk.
>
> **非官方。** NightGlow 是社区项目，不是戴尔或 Alienware 出品，也没有得到它们的认可或支持。目前只在 **Alienware x16 R2** 上实测过，使用风险自负。

<a id="en"></a>

## 🌍 English

NightGlow is a lighting app for Alienware laptops, built on the open-source [alien-tools](https://github.com/T-Troll/alien-tools) SDK (formerly alienfx-tools). It drives the keyboard, the rear light ring, the alien-head logo and the touchpad as one canvas, so a wave that starts on the keys keeps going around the ring at the same speed. It is free, open source, and will never be sold.

<a id="effects"></a>

### 🎨 Effects

Every effect below is recorded from the app's live preview. On the laptop the same frames play on the real lights at about 40 fps, key by key.

<table>
<tr>
<td width="50%" valign="top"><img src="docs/media/rainbow-wave.gif" alt="Rainbow wave, left to right" width="100%"><br><sub><b>🌈 Rainbow wave</b><br>One clock, one coordinate space: keys, ring, logo and touchpad flow together. Eight directions.</sub></td>
<td width="50%" valign="top"><img src="docs/media/orbit.gif" alt="Rainbow orbiting clockwise" width="100%"><br><sub><b>🔄 Orbit</b><br>Colour circles the whole machine, clockwise or counter-clockwise.</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/center-out.gif" alt="Wave spreading from the centre in aurora colours" width="100%"><br><sub><b>🎨 From the centre</b><br>Spread out from the middle or gather in. Seven palettes, plus your own two colours.</sub></td>
<td width="50%" valign="top"><img src="docs/media/ripple.gif" alt="Ripples spreading from clicked points" width="100%"><br><sub><b>💧 Ripples</b><br>Click anywhere on the preview and a ripple spreads from that spot. Or let it rain.</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/nebula.gif" alt="Nebula effect" width="100%"><br><sub><b>🌌 Nebula</b><br>Slow drifting clouds of colour.</sub></td>
<td width="50%" valign="top"><img src="docs/media/aurora.gif" alt="Aurora effect" width="100%"><br><sub><b>🌠 Aurora</b><br>Soft green and violet curtains.</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/laser.gif" alt="Laser scan effect" width="100%"><br><sub><b>⚡ Laser scan</b><br>A bright line sweeps across, leaving a fading trail.</sub></td>
<td width="50%" valign="top"><img src="docs/media/fire.gif" alt="Fire effect" width="100%"><br><sub><b>🔥 Fire</b><br>Flames rise from the bottom row.</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/plasma.gif" alt="Plasma effect" width="100%"><br><sub><b>🔮 Plasma</b><br>Liquid colour that never repeats.</sub></td>
<td width="50%" valign="top"><img src="docs/media/per-key.gif" alt="Per-key effect in sakura colours" width="100%"><br><sub><b>⌨️ Per key, 40 fps</b><br>Each key is its own light. Shown here in the sakura palette.</sub></td>
</tr>
</table>

Also included: ✨ starfield, and the keyboard's built-in effects (static, breathing, single and dual colour wave, pulse, morph, bounce, spectrum, rainbow wave), which keep running after NightGlow closes.

<a id="features"></a>

### ✨ Features

- 🗺️ **Pick zones on a picture.** Click the laptop diagram to choose the keyboard, rear ring, logo or touchpad, then click an effect. Only that area changes; every other area keeps its own effect, so the ring can burn while the keyboard shows a nebula.
- 🧭 **Light-finding wizard.** Lights up one LED at a time; click where you saw it on the laptop picture, or press Space if nothing lit. On the x16 R2 every light is already mapped.
- ⌨️ **Key calibration.** For other per-key keyboards: press the key that is lit, and the keyboard learns its own layout. Keys are read only while the calibration box has focus.
- ▶️ **One-click showcase.** Plays every software effect in turn, the way the demo video was made. Changing anything, or pressing "Apply again", stops it.
- 🔔 **Keeps running in the tray.** Software effects are computed by NightGlow, so closing the window hides it in the notification area and the lights keep moving. The last effect comes back on the next launch, and NightGlow can start with Windows in the tray (Settings, off by default). Right-click the tray icon to quit.
- ⚡ **Performance presets.** Switch between the vendor presets your BIOS reports (Balanced, Performance, Cool, Quiet, Full Speed). Needs administrator rights. Verified on the x16 R2.
- 🎮 **CPU turbo switch.** The CPU and GPU share one power and cooling budget. Turning the CPU turbo off while plugged in (Windows power plan, no admin needed) lets the GPU take its full power: on the x16 R2 the CPU drops from 4.3–4.8 GHz to about 2.2 GHz and the GPU limit rises from about 155–161 W to 175 W. Good for GPU-heavy games, worse for CPU-heavy ones; compare the frame rate in your game.
- 🔲 **Your own zones.** Box-select any lights on the picture (keys, ring LEDs, logo, touchpad, external devices), name the group and give it a color. Each zone runs its own effect, independent of the region around it. (On one keyboard, hardware effects that share it with others are drawn by NightGlow, so they need it running.)
- ⌨️ **MSI Vigor GK30 external keyboard (experimental).** A GK30 plugged into the laptop shows up under "Other lights" and follows NightGlow: static colors, per-zone colors, rainbow, breathing, dim and off. It has 6 zones; the known commands offer 7 colors and switch zone colors without fading, and the keyboard keeps its settings when unplugged. So NightGlow writes to it only when you change something, and software effects run (one at a time for the whole keyboard) the closest moving effect of the keyboard's own (rainbow, or breathing that can change color each time).
- 🌙 **Dark, clean interface.** Five pages: Overview, Lights, Effects, Performance & cooling, Settings.

<a id="download"></a>

### 🚀 Download and run

1. From [Releases](../../releases), download either the single-file `NightGlow-v0.1.3-preview.exe` (just run it; the first start unpacks itself) or `NightGlow-v0.1.3-preview.zip`, and check its SHA256 against the release notes.
2. For the zip: extract it to a short path, such as `C:\NightGlow`, then run `NightGlow.exe`.
3. Lighting works without administrator rights. Performance presets ask for them. The exe is not code-signed, so SmartScreen may ask you to confirm (More info → Run anyway).

AWCC can keep running alongside NightGlow, but it may overwrite your lights. NightGlow only warns you; it never closes or uninstalls AWCC.

Build from source: run `build.ps1` in this folder (needs Visual Studio Build Tools with the C++ workload and the .NET 10 SDK).

<a id="safety"></a>

### 🛡️ Safety

- Only the vendor's own presets. **No manual fan curves, no overclocking, no voltage changes.**
- One LED next to the power button is excluded, because writing to it makes the power button flash.
- No telemetry, no account, no network access. (The About page has one link to the upstream project; it opens in your browser only if you click it.)

### 🧪 Tested

| | Status |
|---|---|
| Alienware x16 R2: per-key keyboard (0D62:2ABE), lights controller (187C:0551: rear ring, logo, touchpad) | ✅ Verified on real lights |
| Alienware 610M mouse | 🔍 Detected; lighting not yet verified |
| MSI Vigor GK30 keyboard (0DB0:0B30) | ✅ Verified: zone order, rainbow, brightness, off. The speed steps are not yet confirmed |
| Performance presets (WMI) | ✅ Switching verified on the x16 R2 |
| Other Alienware models | ❔ Untested; reports welcome |

<a id="credits"></a>

### 🙏 Credits

- [T-Troll/alien-tools](https://github.com/T-Troll/alien-tools) (MIT): the lighting and fan SDKs NightGlow is built on.
- Low-level lighting code in that SDK originates from [Gurjot95/AlienFX-SDK](https://github.com/Gurjot95/AlienFX-SDK). See [THIRD_PARTY_NOTICES](THIRD_PARTY_NOTICES.md).
- [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB): its public USB captures of the MSI GK30 (issue #2490) gave the keyboard's packet format. NightGlow uses the format only, no OpenRGB code.

License: [MIT](LICENSE). Alienware and Dell are trademarks of Dell Inc., and MSI is a trademark of Micro-Star International; NightGlow is not affiliated with them.

---

<a id="zh"></a>

## 🀄 中文

<p align="right"><a href="#en">⬆ English</a></p>

NightGlow 是给 Alienware 笔记本用的灯光软件，基于开源的 [alien-tools](https://github.com/T-Troll/alien-tools) SDK（原名 alienfx-tools）做成。它把键盘、背部灯环、外星人头 Logo 和触控板当成一整块画布来驱动：一道波从键盘出发，会用同样的速度接着绕过灯环。免费、开源，永不商业化。

### 🎨 灯效

下面每一段都录自软件里的实时预览。在笔记本上，同样的画面会逐键、以大约每秒 40 帧的速度播放到真实的灯上。

<table>
<tr>
<td width="50%" valign="top"><img src="docs/media/rainbow-wave.gif" alt="从左到右的彩虹波" width="100%"><br><sub><b>🌈 彩虹波</b><br>同一个时钟、同一套坐标：键盘、灯环、Logo、触控板一起流动。8 个方向可选。</sub></td>
<td width="50%" valign="top"><img src="docs/media/orbit.gif" alt="顺时针环绕的彩虹" width="100%"><br><sub><b>🔄 环绕</b><br>颜色绕着整台机器转，顺时针或逆时针。</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/center-out.gif" alt="极光配色从中心扩散" width="100%"><br><sub><b>🎨 中心扩散</b><br>从中间向外散开，或者向内收拢。7 种配色，也能自定两种颜色。</sub></td>
<td width="50%" valign="top"><img src="docs/media/ripple.gif" alt="从点击处荡开的涟漪" width="100%"><br><sub><b>💧 水滴涟漪</b><br>在预览图上点哪里，波纹就从哪里荡开。也可以打开自动下雨。</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/nebula.gif" alt="星云效果" width="100%"><br><sub><b>🌌 星云</b><br>缓慢飘动的彩色云团。</sub></td>
<td width="50%" valign="top"><img src="docs/media/aurora.gif" alt="极光效果" width="100%"><br><sub><b>🌠 极光</b><br>柔和的绿紫色光幕。</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/laser.gif" alt="激光扫描效果" width="100%"><br><sub><b>⚡ 激光扫描</b><br>一道亮线扫过，身后留下渐隐的尾迹。</sub></td>
<td width="50%" valign="top"><img src="docs/media/fire.gif" alt="火焰效果" width="100%"><br><sub><b>🔥 火焰</b><br>火苗从最下面一排往上蹿。</sub></td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/media/plasma.gif" alt="等离子效果" width="100%"><br><sub><b>🔮 等离子</b><br>像液体一样流动、不会重复的颜色。</sub></td>
<td width="50%" valign="top"><img src="docs/media/per-key.gif" alt="樱花配色的逐键效果" width="100%"><br><sub><b>⌨️ 逐键 40 帧</b><br>每个键都是一盏独立的灯。图中是樱花配色。</sub></td>
</tr>
</table>

另外还有 ✨ 星空，以及键盘固件自带的效果（静态、呼吸、单色波、双色波、脉冲、渐变、弹跳、光谱、彩虹波）。固件效果在关掉 NightGlow 之后也会继续。

### ✨ 功能

- 🗺️ **在图上选区域。** 点笔记本示意图，选键盘、背部灯环、Logo 或触控板，再点灯效。只改选中的区域，其他区域继续跑自己的灯效，比如灯环跑火焰、键盘跑星云。
- 🧭 **灯光识别向导。** 一次点亮一颗灯，你在笔记本示意图上点它亮的位置，没亮就按空格。x16 R2 的每颗灯都已经标好，不用再做。
- ⌨️ **键位标定。** 给其他单键 RGB 键盘用：按下亮着的那个键，键盘就学会自己的布局。只在标定框有焦点时读取按键。
- ▶️ **一键演示。** 依次播放所有软件灯效，演示视频就是这样录的。改任何选项或点“重新应用”就会停止演示。
- 🔔 **托盘常驻。** 软件灯效由 NightGlow 实时计算，所以关闭窗口只是缩到托盘，灯效继续播放。下次打开自动恢复上次的灯效，也可以在设置里打开“开机自动在后台运行”（默认关）。右键托盘图标可以退出。
- ⚡ **性能预设。** 在 BIOS 提供的厂商预设之间切换（平衡、性能、凉爽、安静、全速），需要管理员权限。已在 x16 R2 上验证。
- 🎮 **CPU 睿频开关。** CPU 和显卡共用一份功耗和散热。插电时关掉 CPU 睿频（改 Windows 电源计划，不需要管理员），显卡就能拿满功耗：在 x16 R2 上 CPU 从 4.3–4.8 GHz 降到约 2.2 GHz，显卡功耗上限从约 155–161 W 升到 175 W。吃显卡的游戏受益，吃 CPU 的游戏会变慢，建议在自己的游戏里对比帧数。
- 🔲 **自定义分区。** 在示意图上框选任意灯光（键盘按键、灯环、Logo、触控板、外接设备），起个名字、设个颜色就是一个分区。每个分区跑自己的灯效，不受所在区域影响。（同一块键盘上混用时，硬件灯效由 NightGlow 代为计算，需要它在后台运行。）
- ⌨️ **MSI Vigor GK30 外接键盘（试验）。** 插在笔记本上的 GK30 会出现在“其他灯光”里，跟着 NightGlow 变：静态色、分区颜色、彩虹、呼吸、调暗、关灯。它有 6 个区；已知的指令只有 7 种颜色，分区换色没有渐变，而且拔掉再插键盘还记得设置。所以 NightGlow 只在你改设置时才写它，软件灯效（整块键盘同时只能一种）换成它自带的最接近的动效（彩虹，或每次换色的呼吸）。
- 🌙 **简洁的深色界面。** 五个页面：总览、灯光、灯效、性能与散热、设置。

### 🚀 下载和运行

1. 从 [Releases](../../releases) 下载单文件 `NightGlow-v0.1.3-preview.exe`（直接运行，第一次启动会先自解压），或者 `NightGlow-v0.1.3-preview.zip`，并对照发布说明核对 SHA256。
2. 如果下的是 zip：解压到短路径（比如 `C:\NightGlow`），再运行 `NightGlow.exe`。
3. 灯光功能不需要管理员权限；切换性能预设时会请求。exe 没有代码签名，SmartScreen 可能会要你确认（更多信息 → 仍要运行）。

AWCC 可以和 NightGlow 同时运行，但它可能把你的灯光改回去。NightGlow 只会提示，不会关闭或卸载 AWCC。

从源码编译：在本目录运行 `build.ps1`（需要带 C++ 工作负载的 Visual Studio Build Tools 和 .NET 10 SDK）。

### 🛡️ 安全

- 只用厂商自己的预设。**不提供手动风扇曲线、不超频、不改电压。**
- 电源键旁边的一颗灯被排除了，因为写它会让电源键闪烁。
- 不收集数据，不需要账号，不联网。（"设置与关于"页有一个上游项目的链接，只有你点它时才会在浏览器里打开。）

### 🧪 测试情况

| | 状态 |
|---|---|
| Alienware x16 R2：单键 RGB 键盘（0D62:2ABE）、灯光控制器（187C:0551：背部灯环、Logo、触控板） | ✅ 已在真灯上验证 |
| Alienware 610M 鼠标 | 🔍 能识别，灯光尚未验证 |
| MSI Vigor GK30 键盘（0DB0:0B30） | ✅ 已验证：分区顺序、彩虹、亮度、关灯。速度档位还没确认 |
| 性能预设（WMI） | ✅ 已在 x16 R2 上验证切换 |
| 其他 Alienware 型号 | ❔ 未测试，欢迎反馈 |

### 🙏 致谢

- [T-Troll/alien-tools](https://github.com/T-Troll/alien-tools)（MIT）：NightGlow 所基于的灯光和风扇 SDK。
- 该 SDK 中的底层灯光代码源自 [Gurjot95/AlienFX-SDK](https://github.com/Gurjot95/AlienFX-SDK)，详见 [THIRD_PARTY_NOTICES](THIRD_PARTY_NOTICES.md)。
- [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB)：它公开的 MSI GK30 USB 抓包（issue #2490）提供了这块键盘的指令格式。NightGlow 只用了格式，没有用 OpenRGB 的代码。

许可证：[MIT](LICENSE)。Alienware 和 Dell 是 Dell Inc. 的商标，MSI 是微星科技（Micro-Star International）的商标，NightGlow 与它们无关。
