# 架构与实现细节

## 三层结构

```
LuminaTray.Core   ← 没有一行 UI 代码，可被 CLI 直接驱动
   ├─ Interop/NativeMethods.cs   dxva2 / user32 的 P/Invoke 声明
   ├─ Interop/PhysicalMonitor.cs 物理显示器句柄的托管包装（亮度/对比度/VCP 读写）
   ├─ Services/MonitorService.cs 枚举、能力判定、读写调度、句柄生命周期
   ├─ Services/FeatureWriter.cs  写入合并队列（最新值优先）
   ├─ Services/CapabilityStore.cs 能力缓存持久化
   ├─ Services/WmiBrightness.cs  内置屏 WMI 通道
   └─ Services/SettingsStore.cs  设置读写（防抖 + 原子替换）

LuminaTray.App    ← WinUI 3 外壳
   ├─ Services/ShellHost.cs      专用消息线程：托盘图标 + 全局热键 + 系统事件
   ├─ Services/AppHost.cs        编排层（线程边界都在这里切）
   ├─ Views/BrightnessPanel.cs   亮度面板
   ├─ Views/SettingsWindow.cs    设置窗口
   └─ WindowFx.cs                无边框窗口的尺寸/定位/置顶

LuminaTray.Cli    ← 诊断工具，用来在没有 UI 的情况下验证真实硬件
```

## 线程模型

```
UI 线程（WinUI）
  ├─ 控件、窗口、XAML 树
  ├─ 只读 MonitorService.GetSnapshots()（快照，加锁但无 I/O）
  └─ 需要结果时 PostMessage 到消息线程 / Task.Run 到后台

消息线程（ShellHost，STA）
  ├─ 隐藏的顶层窗口
  ├─ 接收 WM_HOTKEY / 托盘回调 / WM_DISPLAYCHANGE / WM_POWERBROADCAST
  ├─ RegisterHotKey / Shell_NotifyIcon
  └─ 阻塞在 GetMessage，空闲 0 CPU

后台 DDC 线程（FeatureWriter，BelowNormal）
  └─ 阻塞在 Channel.WaitToReadAsync，被唤醒后合并写入

线程池（Task.Run）
  └─ 首次枚举、面板打开时重读值、显示器变化后的重新枚举
```

三条规则：

1. **UI 线程永远不调用 DDC**。DDC 一次往返 10–300 ms，放 UI 线程就是卡顿。
2. **Core 发事件时不知道调用方在哪个线程**。所以 App 侧每个订阅者都必须自己 `DispatcherQueue.TryEnqueue`（开发时就踩过：后台线程直接改 `TextBlock.Text` 触发 `RPC_E_WRONG_THREAD`）。
3. **所有 DDC 读写串行化**在 `_ddcGate` 里，句柄的打开/销毁也在同一把锁内，避免「一边写一边被销毁」。

## 显示器枚举

```
EnumDisplayMonitors                → HMONITOR 列表
  GetMonitorInfo(WM)               → \\.\DISPLAY1、主屏标志、坐标
  EnumDisplayDevices(NULL, i)      → 按名字匹配到适配器
  EnumDisplayDevices(adapter, 0)   → "MONITOR\DELA1C4\{guid}\0002"
  GetPhysicalMonitorsFromHMONITOR  → 物理面板句柄（DDC 用）
```

硬件 ID 取 `MONITOR\` 后那段（如 `DELA1C4`），与 Twinkle Tray 的 `monitor-rules.json` 约定一致。同一型号双屏 ID 相同，会追加 `#2` 保证设置/缓存键唯一。

踩过的坑：传 `EDD_GET_DEVICE_INTERFACE_NAME` 得到的是 `\\?\DISPLAY#DELA1C4#5&...#{guid}` 形式，按 `\` 切分会拿到空串。正确做法是 flags=0 取 `MONITOR\` 形式，并对两种格式都做兼容解析。

## 能力探测与缓存

- 启动时只做 1 次 DDC 往返／台：读亮度当前值与量程。
- 对比度、音量属于「扩展能力」，只在**面板打开时**探测，避免冷启动变慢。
- 探测结果按硬件 ID 写进 `capabilities.json`，下次启动直接命中，不再探测。
- 读取失败会**重试一次**（显示器正在处理上一条写入时很常见）。若该显示器此前成功过（`EverWorked`），失败时保留上次数值而不是把能力降级为「不支持」——否则面板会闪出「DDC 不可用」。

## 写入合并器

```csharp
Enqueue(id, kind, value) → 覆盖槽位（id+kind 为键）→ 唤醒后台线程
后台：等到静默 40 ms → 取每台显示器的最新值 → 逐个写 DDC
```

语义是「最新值优先」而不是队列：拖动滑块时中间值全部被覆盖，只写最后落点。代价是写入有 40 ms 延迟，观感上无差别（人眼对 DDC 亮度变化的感知远慢于此）。

退出时会把未落盘的最后一帧补写一次，避免「拖完立刻退出」丢失设置。

## 句柄生命周期

- 懒打开：第一次需要读写时才 `GetPhysicalMonitorsFromHMONITOR`。
- 面板关闭 → `ReleaseIdleHandles()`：如果没有待写请求，销毁全部句柄。
- 显示器拓扑变化 → 先销毁全部句柄再重新枚举（旧 HMONITOR 已失效）。

这样待机状态下的进程**不持有任何显示器硬件资源**，也避免了某些显示器在句柄长期占用下的异常。

## 窗口尺寸自适应（两个真实的坑）

面板高度要贴合内容，这件事在 WinUI 里比想象中麻烦：

1. **不能测量窗口根元素**。根元素能拿到的可用高度已经被当前窗口尺寸约束，`Measure` 只会返回「现在的窗口有多高」，永远长不大。必须直接测量内部内容容器。
2. **`ScrollViewer` 会把视口高度当作内容高度回传**。把内容放进 ScrollViewer 再测量，得到的是被裁切后的尺寸，最后一行会被切掉。面板本来也不需要滚动，直接去掉即可。
3. **窗口隐藏时 XAML 树没实例化**，此刻测量也不可信。正确顺序是：先给近似尺寸 → `Show()` → `UpdateLayout()` → 再精确贴合。

定位同理：`AppWindow.ResizeClient()` 之后立刻读 `AppWindow.Size` 可能还是旧值，贴右下角时要使用**刚刚算出来的目标尺寸**，否则窗口会被推到任务栏后面。

## 托盘与热键

不使用第三方托盘库。`ShellHost` 起一条 STA 线程，注册窗口类、创建隐藏顶层窗口：

- `Shell_NotifyIcon` 挂图标，回调消息 `WM_APP+1`；
- `RegisterHotKey` 注册热键，回调 `WM_HOTKEY`；
- 监听 `TaskbarCreated` 注册消息，资源管理器重启后自动补挂图标；
- `WM_DISPLAYCHANGE` / `WM_POWERBROADCAST(resume)` 触发重新枚举（这就是「零轮询」的来源）。

右键菜单没有用 `MenuFlyout`：Flyout 需要一个可视宿主元素，而托盘没有宿主窗口。改用一个贴光标的小窗口，样式与面板统一，失焦自动隐藏。

## 设置窗口

六个分区（通用 / 显示器设置 / DDC-功能 / 定时调整 / 快捷键 / 更新）共用一套控件工厂 `Views/Settings/SettingsUi.cs`：每行是一张独立卡片（`#F9F9F9` 底、4px 圆角、1px 描边），左侧标题+说明、右侧控件，可展开项把子行挂在外框下方。

- **侧栏**默认折叠成 56px 图标栏（构造末尾 `SetCollapsed(true)`），可展开到 264px。选中项的蓝色小条是**单独一个元素**，用 12ms 的指数缓动滑到目标行，而不是每项各画一条再切换显隐。
- **背景材质**（云母 / 亚克力）由 `WindowFx.ApplyBackdrop` 设置 `Window.SystemBackdrop`。开了材质时窗口根元素与侧栏必须保持**透明**，否则材质被自己的纯色底挡住，看起来就不像 WinUI 3。
- **换外观必须就地更新**（`SettingsWindow.ApplyAppearance`），不能「关掉旧窗口再开新窗口」：WinUI 3 在最后一个窗口关闭时会直接结束应用，实测这样切换背景会让进程无日志消失。

显示器列表用 `MonitorSignature()`（Id + 扩展探测状态 + 三项能力）做脏检查，只在拓扑/能力真的变了才重建页面；页面内重建会保留滚动位置（延后一帧 `ChangeView` 还原）。

## 定时调整与闲置检测

`ScheduleService` 是唯一带定时器的后台服务：20 秒一次，只读一次本地时间，目标值没变就完全不碰硬件。

- 时间点有两种来源：固定时间，或太阳位置（`SunCalculator` 用 NOAA 简化公式算黎明/日出/太阳正午/黄金时刻/日落开始/日落/黄昏/夜晚，支持分钟偏移）。极昼/极夜返回 null，该时间点自动跳过。
- 平滑过渡按「20 步」而不是按毫秒密集写入，速度从「非常慢」60 秒到「立刻」0 秒可选；新的目标会取消上一个过渡。
- 闲置检测用 `GetLastInputInfo`，进入闲置把亮度压到设定值，恢复输入后回到时间点亮度。
- 会话锁定（`WM_WTSSESSION_CHANGE`）会把服务暂停并断开显示器访问。

## 已知问题

- **置顶**：面板通过 `OverlappedPresenter.IsAlwaysOnTop` + `SetWindowPos(HWND_TOPMOST)` 双保险，但若前景窗口本身也是置顶窗口（例如某些 IDE 的预览浮窗），仍可能被压住。
- **`--settings` 与首次启动**：首次启动即带 `--settings` 会同时创建托盘与设置窗口，属正常行为。
- **WMI 通道未在笔记本实测**：逻辑已实现，台式机上 WMI 类不存在会一次性短路并记日志。
