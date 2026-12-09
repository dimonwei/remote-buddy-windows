<p align="center">
  <img src="assets/icon.png" width="104" alt="遥控搭子">
</p>

<h1 align="center">遥控搭子</h1>

<p align="center">把一只谷歌电视遥控器，变成 Windows 上随时可用的听写键</p>

<p align="center">
  <img src="https://img.shields.io/badge/%E8%AE%B8%E5%8F%AF-GPL--3.0--only-2f81f7">
  <img src="https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%7C%2011-0078D6">
  <img src="https://img.shields.io/badge/.NET-10-512BD4">
  <img src="https://img.shields.io/badge/%E8%AF%86%E5%88%AB-%E6%9C%AC%E5%9C%B0%E7%A6%BB%E7%BA%BF-22c55e">
  <img src="https://img.shields.io/badge/%E4%BD%93%E7%A7%AF-78MB-f59e0b">
  <img src="https://img.shields.io/badge/%E6%94%B6%E8%B4%B9-%E5%85%A8%E5%85%8D%E8%B4%B9-ef4444">
</p>

<p align="center">
  <a href="https://gitee.com/dimonwei/remote-buddy-windows/releases">下载安装</a> ·
  <a href="#快速上手">快速上手</a> ·
  <a href="#与原版的差异">与原版的差异</a> ·
  <a href="#从源码构建">从源码构建</a>
</p>

---

按住遥控器上的语音键说话，松开之后文字直接落在光标位置。识别在本机完成，不联网、不上传、不需要虚拟声卡，也不需要驱动。

这是 [**zfdang/remote-buddy-windows**](https://github.com/zfdang/remote-buddy-windows) 的改造版：上游把音频推给输入法或在线工具转写，本版换成了进程内加载的离线识别模型，并收窄到只支持一只遥控器。改动范围见[与原版的差异](#与原版的差异)。

## 界面

<p align="center">
  <img src="assets/shot-01.png" width="820" alt="主界面">
</p>

<p align="center">
  <img src="assets/shot-02.png" width="820" alt="设置页面">
</p>

<details>
<summary>展开更多界面截图</summary>

<p align="center">
  <img src="assets/shot-03.png" width="820" alt="按键映射">
  <img src="assets/shot-04.png" width="820" alt="遥控器连接">
  <img src="assets/shot-05.png" width="820" alt="关于">
</p>

</details>

## 核心特性

- **完全离线**：识别在本机完成，语音不出本机；模型首次运行下好之后，断网照常使用。
- **零外部依赖**：解压即用，不装虚拟声卡、不装驱动、不调用任何在线接口。
- **说完就上屏**：识别完成直接把文字写进当前光标位置，几十毫秒；任何能打字的地方都能用。
- **停顿自动上屏**：开启后可以在一次会话里停顿分段，不必每句话重按语音键。
- **热词增强**：`hotwords.txt` 每行一个词，专有名词与产品名识别更准，界面里可直接编辑并重载。
- **按键映射**：单击、双击、长按三种手势，可发快捷键、媒体键或一段常用文本；支持按前台应用单独覆盖。
- **按键直通**：方向键与 OK 键可配成按住连发，适合视频快进、音量长按。
- **纯本地、无遥测**：不存录音、不存识别历史、不收集统计，日志只留在本机。

## 快速上手

1. **下载**：到 [发行版页面](https://gitee.com/dimonwei/remote-buddy-windows/releases) 取安装包或绿色版，单个文件，直接下。
2. **安装**：安装包一路下一步即可；绿色版解压到固定目录，例如 `D:\Tools\RemoteBuddy`，别只拷 exe —— 它还要同目录的 `hotwords.txt` 与 `licenses\`。
3. **首次运行**：会弹一次 SmartScreen 提示，点「更多信息 → 仍要运行」；随后弹一次 UAC，因为采集遥控器按键需要管理员权限；接着自动下载语音模型（约 167 MB），进度走完自动关窗。
4. **配对**：先在 Windows 蓝牙设置里配对遥控器，再在「遥控器连接」页点连接。
5. **跟着向导走**：首次启动进入设置向导，按提示完成按键实测、收音测试与真实转写验收。

> 首次识别会慢一点，模型要加载进内存，之后稳定在几十毫秒。

## 下载

到 [发行版页面](https://gitee.com/dimonwei/remote-buddy-windows/releases) 取最新一版，两个包任选其一：

| 版本 | 下载 | 大小 | 说明 |
| :--- | :--- | :--- | :--- |
| 安装版 | [直接下载](https://gitee.com/dimonwei/remote-buddy-windows/releases/download/v26.12.09.39/RemoteBuddy-v26.12.09.39-win-x64-setup.exe) | 73 MB | 装到 `Program Files\RemoteBuddy`，带开始菜单与卸载项 |
| 绿色版 | [直接下载](https://gitee.com/dimonwei/remote-buddy-windows/releases/download/v26.12.09.39/RemoteBuddy-v26.12.09.39-win-x64-portable.zip) | 72 MB | 解压即用，不写注册表 |

点上面两个链接就是文件本身，不用进页面找附件，也没有分卷要合并。想看全部历史版本再去 [发行版页面](https://gitee.com/dimonwei/remote-buddy-windows/releases)。

**语音模型不在包里**，首次运行时程序自己下载（约 167 MB，从魔搭直连），界面上有个进度小窗，下完自动关掉。断了就接着下，下次启动也会继续；下不到只影响语音输入，其他功能照常。

安装版与绿色版的程序本体完全一样，卸载安装版会连下载好的模型一起删掉，但保留 `%APPDATA%\RemoteBuddy` 里的配置。

## 支持设备

只支持 **Chromecast with Google TV Voice Remote（G9N9N，VID `18D1` / PID `9450`）**。

<p align="center">
  <img src="assets/remote-g9n9n.png" width="190" alt="Chromecast G9N9N 遥控器">
</p>

不同固件与硬件批次的按键报文有差异（8 字节索引、2/3 字节索引、1 字节短包、`HID 0x011B` Consumer Usage），程序按报文特征自动识别，不需要手动选型号。

语音走 BLE GATT 的 ATVV 协议，普通按键主要靠 BthPort ETW 采集。

## 界面与设置

| 页面 | 内容 |
| :--- | :--- |
| **通用** | 颜色模式、开机自动启动、关闭窗口缩到托盘、按键提示、语音热词、识别后自动回车、停顿自动上屏、单次语音最长时长、详细日志 |
| **权限与驱动** | 管理员权限状态、蓝牙适配器状态与重启入口 |
| **遥控器连接** | 已配对设备、连接与断开、设备详情与电量 |
| **按键映射** | 每只按键的单击 / 双击 / 长按动作，按前台应用覆盖，恢复默认 |
| **常用文本** | 管理可绑定的文本片段 |
| **关于** | 版本信息、打开日志、复制运行状态、按键检测 |

设置即时生效，不需要重启。

## 与原版的差异

| 方向 | 原版 | 本版 |
| :--- | :--- | :--- |
| **语音识别** | 把音频推给输入法或在线工具，由外部完成转写 | 进程内加载 sherpa-onnx 离线模型，本机直接出文字 |
| **音频通路** | ATVV 音频 → WASAPI → VB-CABLE 虚拟声卡 → 输入法采集 | ATVV 音频 → 内存环形缓冲 → 本地识别 → 文本上屏 |
| **语音触发** | 向输入法发送开始 / 结束录音的全局快捷键 | 不需要输入法配合，任何能吃键盘输入的地方都能用 |
| **外部依赖** | 需装 VB-CABLE 驱动；豆包、Chatterfly 还需 USB/IP 虚拟键盘 | 零驱动、零外部软件，解压即用 |
| **遥控器支持** | 小米 RC003 / RC001、Chromecast G9N9N、GY3LE、T1 等 | 只保留 Chromecast G9N9N |
| **界面** | WPF-UI（Fluent 风格） | 自绘控件，macOS 风格窗口与标题栏 |
| **分发体积** | 较小（不含模型） | 约 78MB；模型约 167MB，首次运行时下载 |

删除的功能：虚拟声卡检测与安装、USB/IP 虚拟键盘、输入法联动与快捷键注入、小米与 T1 遥控器协议、Frida 采集方案的实现分支。

## 从源码构建

需要 **Windows 10 / 11** 与 `global.json` 指定的 **.NET 10 SDK**。

**第一步：准备识别模型（可选）**

模型不入库。只有在本地调试、想让程序开箱就有模型时才需要这一步；不做也行，程序运行时会自己去魔搭下。要放就从 [X-ASR](https://github.com/Gilgamesh-J/X-ASR) 获取 `sherpa-onnx-x-asr-zipformer-transducer-zh-en-punct-int8-2026-06-03`，放到仓库根目录的 `models/` 下：

```text
models/
└── sherpa-onnx-x-asr-zipformer-transducer-zh-en-punct-int8-2026-06-03/
    ├── encoder-epoch-99-avg-1.int8.onnx
    ├── decoder-epoch-99-avg-1.onnx
    ├── joiner-epoch-99-avg-1.int8.onnx
    ├── tokens.txt
    └── bpe.model
```

**第二步：编译**

```bash
dotnet build RemoteBuddy.sln -c Release
```

**第三步：发布单文件**

```bash
dotnet publish src/RemoteBuddy.App/RemoteBuddy.App.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:BundleSpeechModel=false -o dist
```

发布后把 `hotwords.txt`、`LICENSE`、`THIRD_PARTY_NOTICES.md` 一并放进输出目录，就是绿色版的内容。`-p:BundleSpeechModel=false` 让出包不带模型，上面那步准备模型只影响本地调试；不加这个参数，本地 `models/` 会被打进包里。

热词表 `hotwords.txt` 参与构建，缺失时发布包会丢掉热词功能，**必须随仓库保留**。`licenses/` 目录也要留着，发布目标依赖其中的 .NET 第三方声明文件。

## 项目概况

| 项目 | 数值 |
| :--- | :--- |
| 语言 | C# / XAML（WPF，.NET 10） |
| 源码规模 | 85 个 C# 文件、18 个 XAML 文件，约 4 万行 |
| 直接依赖 | 2 个：CommunityToolkit.Mvvm、sherpa-onnx |
| 许可 | GPL-3.0-only，永久免费 |
| 本仓库不含 | 识别模型、编译产物、自动化测试工程 |

## 第三方依赖与许可

| 组件 | 版本 | 许可 | 用途 |
| :--- | :--- | :--- | :--- |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | 8.4.0 | MIT | MVVM 源生成与命令绑定 |
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)（`org.k2fsa.sherpa.onnx`） | 2.0.3 | Apache-2.0 | 本机离线语音识别 |
| [X-ASR 模型](https://github.com/Gilgamesh-J/X-ASR) | 2026-06-03 | Apache-2.0 | 中英混输识别模型，首次运行时由程序下载 |
| .NET 10 / Windows Desktop Runtime | 10.0.15 | MIT 与微软条款 | 自包含运行时 |

完整许可全文、版权声明与来源见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

## 开源许可与致谢

本项目以 [**GPL-3.0-only**](LICENSE) 发布，永久免费，可用于任何用途；改动后的版本同样需要以 GPL-3.0 公开。

本仓库不代表原作者，也不是官方发布渠道。原版的完整功能与官方下载请访问[上游仓库](https://github.com/zfdang/remote-buddy-windows)。

致谢：

1. [**remote-buddy**](https://github.com/zfdang/remote-buddy)：Remote Buddy 的 macOS 原创项目，定义了 ATVV 协议状态机、按键映射模型与交互设计。
2. [**remote-buddy-windows**](https://github.com/zfdang/remote-buddy-windows)：本仓库直接派生的上游 Windows 版本。
3. [**sherpa-onnx**](https://github.com/k2-fsa/sherpa-onnx) 与 [**X-ASR**](https://github.com/Gilgamesh-J/X-ASR)：本版使用的离线识别运行时与模型。
4. [**MoteDeck**](https://github.com/HZDavy/MoteDeck) 与 [**windows-remote-mic-app**](https://github.com/BenjmSek/windows-remote-mic-app)：上游在蓝牙遥控器交互与 BthPort ETW 采集方向上的早期探索。
