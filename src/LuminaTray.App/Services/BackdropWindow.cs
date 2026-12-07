using LuminaTray.Core.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LuminaTray.App.Services;

/// <summary>
/// 一次背景应用的全部输入（照 PiezzaKey 的 BackdropOptions）。
/// </summary>
internal readonly record struct BackdropOptions
{
    /// <summary>材质：<see cref="BackdropMaterial.Mica"/> / <see cref="BackdropMaterial.Acrylic"/> / <see cref="BackdropMaterial.None"/>。</summary>
    public string Material { get; init; }

    /// <summary>true = 自定义背景值（叠遮罩 + 亮度层取参数）；false = 完全使用系统材质。</summary>
    public bool Custom { get; init; }

    /// <summary>背景不透明度，0~1，0 = 只剩材质（不叠遮罩）。落到根元素遮罩上。</summary>
    public float BackgroundOpacity { get; init; }

    /// <summary>亮度不透明度（LuminosityOpacity），仅自定义档生效。</summary>
    public float LuminosityOpacity { get; init; }

    /// <summary>窗口当前是否处于激活状态。</summary>
    public bool IsActive { get; init; }

    /// <summary>当前是否浅色主题。</summary>
    public bool IsLight { get; init; }
}

/// <summary>
/// 窗口背景材质门面，逐条复刻 PiezzaKey 的 BackdropService（见其《窗口背景材质规范》）。
///
/// 分三层，各管一件事：
/// <list type="bullet">
/// <item>系统材质层：自建 MicaController / DesktopAcrylicController，配置里 IsInputActive 钉死 true；
/// 着色不透明度激活时取系统原生值、失焦时 100%（灰化）。</item>
/// <item>亮度层：LuminosityOpacity，系统默认档用主题表值。</item>
/// <item>根元素遮罩：只有「自定义背景值」开着才叠（背景不透明度），与激活状态无关。</item>
/// </list>
/// </summary>
internal static class BackdropMaterial
{
    public const string Mica = "mica";
    public const string Acrylic = "acrylic";
    /// <summary>不用材质，铺实色底（LuminaTray 独有，PiezzaKey 只有云母/亚克力）。</summary>
    public const string None = "none";

    /// <summary>背景不透明度默认值：30%。</summary>
    public const int DefaultBackgroundOpacity = 30;

    /// <summary>亮度不透明度默认值：85%。</summary>
    public const int DefaultLuminosityOpacity = 85;

    private const int ActivationFadeMs = 380;

    public static bool IsAcrylic(string id) => id == Acrylic;

    /// <summary>归一材质名；空值/未知值回到云母。</summary>
    public static string Normalize(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        Acrylic => Acrylic,
        None => None,
        _ => Mica,
    };

    /// <summary>背景材质是否生效：只有明确选「无」时关闭。</summary>
    public static bool IsEnabled(string? mode) => Normalize(mode) != None;

    /// <summary>主题底色：深 #202020 / 浅 #F3F3F3（= SolidBackgroundFillColorBase）。</summary>
    public static Color ThemeTint(bool light) => light
        ? Color.FromArgb(255, 0xF3, 0xF3, 0xF3)
        : Color.FromArgb(255, 0x20, 0x20, 0x20);

    /// <summary>
    /// 激活态着色不透明度的唯一算式，云母/亚克力共用：
    /// 激活（blend = 0）取自定义档 0% / 默认档系统原生值，失焦（blend = 1）永远 100%。
    /// </summary>
    public static float ActivationTintFor(bool custom, float defaultTintOpacity, double blend)
    {
        float activeTint = custom ? 0f : defaultTintOpacity;
        return (float)(activeTint + (1f - activeTint) * Math.Clamp(blend, 0, 1));
    }

    /// <summary>
    /// 把设置翻译成一次背景应用的全部输入。
    /// 关着「自定义背景值」= 系统默认档：不叠遮罩（背景不透明度按 0），控制器停在主题表的原生值。
    /// </summary>
    public static BackdropOptions FromSettings(Core.Services.Settings settings, bool light, bool active)
    {
        bool custom = settings.BackgroundCustom;
        return new BackdropOptions
        {
            Material = Normalize(settings.BackgroundMode),
            Custom = custom,
            BackgroundOpacity = custom ? Math.Clamp(settings.BackgroundOpacity, 0, 100) / 100f : 0f,
            LuminosityOpacity = Math.Clamp(settings.BackgroundLuminosity, 0, 100) / 100f,
            IsActive = active,
            IsLight = light,
        };
    }

    /// <summary>
    /// 弹窗只挂材质、不铺根元素遮罩（弹窗自己画底板）。
    /// 不用内置 <c>DesktopAcrylicBackdrop</c>：它按**应用级**主题取色，深色主题下仍是浅色兜底，
    /// 表现为无边框窗口四周一圈白边。
    /// </summary>
    public static void ApplyChrome(Window window)
    {
        try
        {
            if (window.SystemBackdrop is TunableBackdrop host)
            {
                host.Configure(true, false, DefaultLuminosityOpacity / 100f);
                return;
            }
            window.SystemBackdrop = new TunableBackdrop(true, false, DefaultLuminosityOpacity / 100f);
        }
        catch (Exception ex)
        {
            Log.Write($"弹窗材质不可用: {ex.Message}");
        }
    }

    /// <summary>
    /// 把一组背景参数应用到窗口：先铺根元素遮罩，再选/更新材质实例，最后同步激活态着色。
    /// 只在构造期 / 设置回调里调用（窗口生命周期回调里不能回读 Window）。
    /// </summary>
    public static void Apply(Window window, BackdropOptions o)
    {
        try
        {
            bool acrylic = IsAcrylic(o.Material);
            var root = window.Content as FrameworkElement;

            // 过渡中改参数：沿本窗口当前帧的 blend 继续，不把进行中的渐变打回端点。
            double blend = BlendFor(root, o.IsActive);

            if (root is not null)
            {
                var state = StateFor(root);
                state.OverlayAlpha = o.Material == None ? 1 : Math.Clamp(o.BackgroundOpacity, 0, 1);
                ApplyOverlay(root, o.IsLight, state.OverlayAlpha);
            }

            if (o.Material == None)
            {
                if (window.SystemBackdrop is not null) window.SystemBackdrop = null;
                return;
            }

            // 宿主一辈子只挂一次：之后换家族 / 换档都在宿主内部原地换，替换宿主会白闪一帧。
            if (window.SystemBackdrop is TunableBackdrop host)
                host.Configure(acrylic, o.Custom, o.LuminosityOpacity);
            else
                window.SystemBackdrop = new TunableBackdrop(acrylic, o.Custom, o.LuminosityOpacity);

            if (window.SystemBackdrop is TunableBackdrop current)
                current.SetActivation(o.IsActive, blend);
        }
        catch (Exception ex)
        {
            Log.Write($"背景材质不可用: {ex.Message}");
        }
    }

    /// <summary>
    /// 根元素遮罩：主题底色 + 背景不透明度，位于内容之下、系统材质之上。
    /// 以根元素自己的主题为准（调用方给的 light 可能差一帧，差一帧就是「浅色窗口盖深色遮罩」）。
    /// </summary>
    internal static void ApplyOverlay(FrameworkElement root, bool light, double backgroundOpacity)
    {
        var actual = root.ActualTheme;
        if (actual != ElementTheme.Default) light = actual == ElementTheme.Light;

        var color = ThemeTint(light);
        var alpha = Math.Clamp(backgroundOpacity, 0, 1);

        // 遮罩画刷每窗口一支、复用：只改 Color / Opacity，不重建呈现树。
        if (root is Border { Background: SolidColorBrush brush })
        {
            brush.Color = color;
            brush.Opacity = alpha;
            return;
        }

        var next = new SolidColorBrush(color) { Opacity = alpha };
        if (root is Border border) border.Background = next;
        else if (root is Panel panel) panel.Background = next;
    }

    /// <summary>激活状态变化 / 主题变化：重刷遮罩的主题色，并启动一次材质着色过渡。</summary>
    public static void RefreshOverlay(FrameworkElement root, bool active)
    {
        var theme = BackdropConfigs.ThemeOfPanel(root);
        BroadcastTheme(root, theme);

        var state = StateFor(root);
        ApplyOverlay(root, theme == SystemBackdropTheme.Light, state.OverlayAlpha);
        AnimateActivation(root, active);
    }

    /// <summary>窗口关闭：停掉本窗口的过渡并移除状态。</summary>
    public static void ReleaseWindow(FrameworkElement root)
    {
        if (!FadeStates.Remove(root, out var state)) return;
        state.Timer?.Stop();
        state.Timer = null;
    }

    // ---- 激活态过渡：只驱动材质 TintOpacity（激活值 ↔ 100%），380ms 二次缓入缓出 ----

    /// <summary>单个窗口的过渡状态。</summary>
    private sealed class FadeState
    {
        public readonly WeakReference<FrameworkElement> Owner;
        public DispatcherQueueTimer? Timer;
        public long Start;
        public double From;
        /// <summary>0 = 全激活 / 1 = 全非激活。</summary>
        public double Blend;
        public bool Known;
        public bool TargetActive = true;
        /// <summary>本窗口上次 Apply 铺下的遮罩浓度。</summary>
        public double OverlayAlpha;

        public FadeState(FrameworkElement root) => Owner = new(root);
    }

    private static readonly Dictionary<FrameworkElement, FadeState> FadeStates = new();

    private static FadeState StateFor(FrameworkElement root)
    {
        if (!FadeStates.TryGetValue(root, out var state))
        {
            state = new FadeState(root);
            FadeStates.Add(root, state);
        }
        return state;
    }

    /// <summary>当前应该用的过渡值：动画中且方向一致就给中间帧，否则给该状态的端点。</summary>
    private static double BlendFor(FrameworkElement? root, bool active)
    {
        if (root is not null)
        {
            var state = StateFor(root);
            if (state.Timer is { IsRunning: true } && active == state.TargetActive) return state.Blend;
        }
        return active ? 0 : 1;
    }

    private static void AnimateActivation(FrameworkElement root, bool active)
    {
        var state = StateFor(root);
        double target = active ? 0 : 1;

        // 首次调用（窗口刚起来）直接落端点，不播动画。
        if (!state.Known || Math.Abs(state.Blend - target) < 0.001)
        {
            state.Known = true;
            state.TargetActive = active;
            state.Blend = target;
            BroadcastActivation(root, state);
            return;
        }

        state.TargetActive = active;
        state.From = state.Blend;
        state.Start = Environment.TickCount64;

        if (!EnsureFadeTimer(state))
        {
            state.Blend = target;
            BroadcastActivation(root, state);
        }
    }

    private static bool EnsureFadeTimer(FadeState state)
    {
        if (state.Timer is null)
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            if (queue is null) return false;

            state.Timer = queue.CreateTimer();
            state.Timer.Interval = TimeSpan.FromMilliseconds(16);
            state.Timer.IsRepeating = true;
            // 只捕获 state（state 弱引用持有 root），避免 timer 把已关闭窗口钉住。
            state.Timer.Tick += (_, _) => FadeTick(state);
        }

        if (!state.Timer.IsRunning) state.Timer.Start();
        return true;
    }

    private static void FadeTick(FadeState state)
    {
        double target = state.TargetActive ? 0 : 1;
        double t = Math.Clamp((Environment.TickCount64 - state.Start) / (double)ActivationFadeMs, 0, 1);
        bool done = t >= 1;

        state.Blend = done ? target : state.From + (target - state.From) * EaseInOut(t);
        if (done) state.Timer?.Stop();

        if (state.Owner.TryGetTarget(out var root)) BroadcastActivation(root, state);
    }

    /// <summary>二次缓入缓出：起步即可见变化、整体铺开（三次曲线会把变化压进两三帧，观感是跳变）。</summary>
    private static double EaseInOut(double t) => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;

    // ---- 材质实例登记表：激活 / 主题广播只发给登记在本窗口根元素下的实例 ----

    private static readonly List<(IActivationTint Tint, FrameworkElement? Owner)> Tints = new();

    internal static void Register(IActivationTint tint, FrameworkElement? owner)
    {
        foreach (var (registered, _) in Tints)
            if (ReferenceEquals(registered, tint)) return;
        Tints.Add((tint, owner));
    }

    internal static void Unregister(IActivationTint tint)
    {
        for (var i = Tints.Count - 1; i >= 0; i--)
            if (ReferenceEquals(Tints[i].Tint, tint)) Tints.RemoveAt(i);
    }

    private static void BroadcastActivation(FrameworkElement root, FadeState state)
    {
        var snapshot = Tints.ToArray();
        if (snapshot.Length == 0) return;

        // 没有任何实例认领这个根元素时退化成全广播，不让激活过渡整体失效。
        bool anyOwner = false;
        foreach (var (_, owner) in snapshot)
            if (ReferenceEquals(owner, root)) { anyOwner = true; break; }

        foreach (var (tint, owner) in snapshot)
        {
            if (anyOwner && owner is not null && !ReferenceEquals(owner, root)) continue;
            try { tint.SetActivation(state.TargetActive, state.Blend); }
            catch (Exception ex) { Log.Write($"激活着色失败: {ex.Message}"); }
        }
    }

    /// <summary>把根元素当前主题广播给材质实例：与控制器记录的主题不一致就原地重推默认值。</summary>
    private static void BroadcastTheme(FrameworkElement root, SystemBackdropTheme theme)
    {
        foreach (var (tint, _) in Tints.ToArray())
        {
            try { tint.OnThemeChanged(root, theme); }
            catch (Exception ex) { Log.Write($"主题同步失败: {ex.Message}"); }
        }
    }
}

/// <summary>
/// 自建 SystemBackdropConfiguration 的唯一出口。
/// 框架托管的那份会在失焦时被改成 IsInputActive = false，材质随即降级成纯色兜底色。
/// </summary>
internal static class BackdropConfigs
{
    public static SystemBackdropConfiguration Create(XamlRoot? root) => new()
    {
        IsInputActive = true,
        Theme = ThemeOf(root),
        HighContrastBackgroundColor = BackdropMaterial.ThemeTint(IsLight(root)),
    };

    /// <summary>框架每次报告默认配置变化时重新钉住：恢复激活态并同步主题。</summary>
    public static void PinActive(SystemBackdropConfiguration? config, SystemBackdropTheme theme)
    {
        if (config is null) return;
        try
        {
            config.IsInputActive = true;
            config.Theme = theme;
            config.HighContrastBackgroundColor = BackdropMaterial.ThemeTint(theme == SystemBackdropTheme.Light);
        }
        catch (Exception ex)
        {
            Log.Write($"背景配置钉住失败: {ex.Message}");
        }
    }

    private static bool IsLight(XamlRoot? root) => ThemeOf(root) != SystemBackdropTheme.Dark;

    /// <summary>按根元素取主题。优先用它：XamlRoot 在某些时序下读到的还是旧主题。</summary>
    internal static SystemBackdropTheme ThemeOfPanel(FrameworkElement element)
        => element.ActualTheme == ElementTheme.Light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;

    internal static SystemBackdropTheme ThemeOf(XamlRoot? root)
        => (root?.Content as FrameworkElement)?.ActualTheme == ElementTheme.Light
            ? SystemBackdropTheme.Light
            : SystemBackdropTheme.Dark;
}

/// <summary>
/// 激活态着色：材质 TintOpacity 激活时取系统原生值（自定义档 0%）、非激活时 100%。
/// 着色层是无模糊纯色层，所以失焦时毛玻璃会消失——这是 PiezzaKey 明确接受的效果。
/// </summary>
internal interface IActivationTint
{
    void SetActivation(bool active, double blend);

    /// <summary>根元素主题变化：把该主题的系统默认值原地推回控制器。</summary>
    void OnThemeChanged(FrameworkElement? panel, SystemBackdropTheme theme);
}

/// <summary>
/// 「系统默认档」的观感表（PiezzaKey 本机取样定稿）。
/// 新建控制器拿到的原生默认值按应用级主题算、不看配置主题，切主题同帧也不重算，
/// 所以运行时按表显式写，不依赖任何时序。
/// </summary>
internal static class BackdropDefaults
{
    public static Color Tint(bool acrylic, bool light) => acrylic
        ? (light ? Color.FromArgb(255, 0xFC, 0xFC, 0xFC) : Color.FromArgb(255, 0x2C, 0x2C, 0x2C))
        : BackdropMaterial.ThemeTint(light);

    /// <summary>云母 浅 0.5 / 深 0.8；亚克力 浅 0 / 深 0.15。</summary>
    public static float TintOpacity(bool acrylic, bool light)
        => acrylic ? (light ? 0f : 0.15f) : (light ? 0.5f : 0.8f);

    /// <summary>云母两主题 1.00；亚克力 浅 0.85 / 深 0.96。</summary>
    public static float Luminosity(bool acrylic, bool light)
        => acrylic ? (light ? 0.85f : 0.96f) : 1f;
}

/// <summary>
/// 兜住「控制器属性写进去了但画面不重绘」（microsoft-ui-xaml #10212）：
/// 写完着色后把亮度层先写 ±1/255 的近值再写回真值。
/// </summary>
internal static class BackdropMaterialPush
{
    private const float Nudge = 1f / 255f;

    public static void Luminosity(IMaterialController controller, float lum)
    {
        float clamped = Math.Clamp(lum, 0f, 1f);
        controller.LuminosityOpacity = clamped > 1f - Nudge ? clamped - Nudge : clamped + Nudge;
        controller.LuminosityOpacity = clamped;
    }
}

/// <summary>两种控制器公共的可写面（WinUI 没给它们抽公共接口）。</summary>
internal interface IMaterialController : IDisposable
{
    SystemBackdropState State { get; }
    Color TintColor { get; set; }
    float TintOpacity { get; set; }
    float LuminosityOpacity { get; set; }
    Color FallbackColor { get; set; }
    void AddSystemBackdropTarget(ICompositionSupportsSystemBackdrop target);
    void RemoveAllSystemBackdropTargets();
    void SetSystemBackdropConfiguration(SystemBackdropConfiguration configuration);
    void ResetProperties();
}

internal sealed class MicaMaterial : IMaterialController
{
    private readonly MicaController _c = new();
    public SystemBackdropState State => _c.State;
    public Color TintColor { get => _c.TintColor; set => _c.TintColor = value; }
    public float TintOpacity { get => _c.TintOpacity; set => _c.TintOpacity = value; }
    public float LuminosityOpacity { get => _c.LuminosityOpacity; set => _c.LuminosityOpacity = value; }
    public Color FallbackColor { get => _c.FallbackColor; set => _c.FallbackColor = value; }
    public void AddSystemBackdropTarget(ICompositionSupportsSystemBackdrop target) => _c.AddSystemBackdropTarget(target);
    public void RemoveAllSystemBackdropTargets() => _c.RemoveAllSystemBackdropTargets();
    public void SetSystemBackdropConfiguration(SystemBackdropConfiguration configuration) => _c.SetSystemBackdropConfiguration(configuration);
    public void ResetProperties() => _c.ResetProperties();
    public void Dispose() => _c.Dispose();
}

internal sealed class AcrylicMaterial : IMaterialController
{
    private readonly DesktopAcrylicController _c = new();
    public SystemBackdropState State => _c.State;
    public Color TintColor { get => _c.TintColor; set => _c.TintColor = value; }
    public float TintOpacity { get => _c.TintOpacity; set => _c.TintOpacity = value; }
    public float LuminosityOpacity { get => _c.LuminosityOpacity; set => _c.LuminosityOpacity = value; }
    public Color FallbackColor { get => _c.FallbackColor; set => _c.FallbackColor = value; }
    public void AddSystemBackdropTarget(ICompositionSupportsSystemBackdrop target) => _c.AddSystemBackdropTarget(target);
    public void RemoveAllSystemBackdropTargets() => _c.RemoveAllSystemBackdropTargets();
    public void SetSystemBackdropConfiguration(SystemBackdropConfiguration configuration) => _c.SetSystemBackdropConfiguration(configuration);
    public void ResetProperties() => _c.ResetProperties();
    public void Dispose() => _c.Dispose();
}

/// <summary>
/// 材质引擎：真正管控制器的那一层（云母 / 亚克力各一份实例，共用同一套流程）。
/// 引擎不挂到窗口上——挂窗口的是宿主 <see cref="TunableBackdrop"/>。
/// </summary>
internal sealed class BackdropEngine : IActivationTint
{
    private readonly bool _acrylic;
    private readonly Func<IMaterialController> _factory;

    private float _lum;
    private bool _custom;

    /// <summary>激活态过渡值：0 = 全激活、1 = 全非激活（过渡期间逐帧变化）。</summary>
    private double _blend;

    private IMaterialController? _controller;
    private SystemBackdropConfiguration? _config;
    private XamlRoot? _root;
    private FrameworkElement? _panel;
    private ICompositionSupportsSystemBackdrop? _target;
    private DispatcherQueue? _queue;

    /// <summary>连接那一刻的该主题原生着色不透明度：默认档激活态要还原它。</summary>
    private float _defaultTintOpacity;

    /// <summary>控制器当前承载的系统默认值属于哪个主题（「要不要重推」只比它）。</summary>
    private SystemBackdropTheme _builtTheme;

    private bool _retired;
    private int _generation;
    private int _recoveries;
    private IMaterialController? _pendingController;
    private SystemBackdropConfiguration? _pendingConfig;

    public BackdropEngine(bool acrylic, float lum, bool custom)
    {
        _acrylic = acrylic;
        _custom = custom;
        _lum = lum;
        _factory = acrylic ? () => new AcrylicMaterial() : () => new MicaMaterial();
    }

    /// <summary>先建控制器（不挂目标）：避免「摘旧 + 建新 + 挂新」之间有一瞬没有材质。</summary>
    private (IMaterialController? Controller, SystemBackdropConfiguration? Config) Prepare(XamlRoot xamlRoot)
    {
        try
        {
            var controller = _factory();
            var config = BackdropConfigs.Create(xamlRoot);
            controller.SetSystemBackdropConfiguration(config);
            return (controller, config);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}控制器创建失败: {ex.Message}");
            return (null, null);
        }
    }

    private string Name => _acrylic ? "亚克力" : "云母";

    /// <summary>
    /// 挂目标。控制器已存在（换家族时被 Suspend 收起来）就不重建，直接复挂并按当前主题重推默认值——
    /// 换家族来回切因此完全不触碰 DWM 材质。
    /// </summary>
    public void Mount(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        if (_controller is not null)
        {
            try
            {
                _target = target;
                _root = xamlRoot;
                _panel = xamlRoot.Content as FrameworkElement;
                _controller.AddSystemBackdropTarget(target);
            }
            catch (Exception ex)
            {
                Log.Write($"{Name}复挂失败: {ex.Message}");
                return;
            }

            Resume(xamlRoot);
            return;
        }

        var controller = _pendingController;
        var config = _pendingConfig;
        _pendingController = null;
        _pendingConfig = null;
        if (controller is null || config is null)
            (controller, config) = Prepare(xamlRoot);
        if (controller is null || config is null) return;

        try
        {
            controller.AddSystemBackdropTarget(target);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}挂载失败: {ex.Message}");
            return;
        }

        Adopt(controller, config, target, xamlRoot);
    }

    private void Adopt(IMaterialController controller, SystemBackdropConfiguration config,
        ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        try
        {
            _config = config;
            _controller = controller;
            _root = xamlRoot;
            _target = target;
            _panel = xamlRoot.Content as FrameworkElement;
            _retired = false;
            _queue ??= DispatcherQueue.GetForCurrentThread();
            Finish(config.Theme);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}接管失败: {ex.Message}");
        }
    }

    private void Resume(XamlRoot xamlRoot)
    {
        try
        {
            _retired = false;
            _queue ??= DispatcherQueue.GetForCurrentThread();
            _config ??= BackdropConfigs.Create(xamlRoot);

            // 收起来这段时间主题可能换过：主题取根元素（它的主题已落地）。
            var theme = _panel is not null ? BackdropConfigs.ThemeOfPanel(_panel) : BackdropConfigs.ThemeOf(xamlRoot);
            Finish(theme);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}恢复失败: {ex.Message}");
        }
    }

    /// <summary>挂上之后的共同收尾：推默认值 → 取证日志 → 登记广播 → 下一轮复核状态。</summary>
    private void Finish(SystemBackdropTheme theme)
    {
        ApplyDefaultsForTheme(theme);
        try
        {
            var controller = _controller;
            if (controller is not null)
            {
                Log.Write($"{Name}背景已挂载: theme={theme} state={controller.State} " +
                    $"tint={controller.TintColor} tintOpacity={controller.TintOpacity:0.###} lum={controller.LuminosityOpacity:0.###}");
            }
        }
        catch { /* 取证失败不影响材质 */ }

        BackdropMaterial.Register(this, _panel);
        if (_controller is not null && _config is not null) VerifyActiveLater(_controller);
    }

    /// <summary>系统默认值的唯一出口：把控制器恢复到当前主题的原生默认观感。</summary>
    private void ApplyDefaultsForTheme(SystemBackdropTheme theme)
    {
        var controller = _controller;
        var config = _config;
        if (controller is null || config is null) return;

        bool light = theme == SystemBackdropTheme.Light;

        try
        {
            // 1. 让控制器知道主题（配置是快照，改字段不会生效，必须重新 Set）。
            config.Theme = theme;
            config.HighContrastBackgroundColor = BackdropMaterial.ThemeTint(light);
            controller.SetSystemBackdropConfiguration(config);

            // 2. 让控制器按当前主题重算内部量（没有公开属性的亮度层颜色）。返回值不采信。
            try { controller.ResetProperties(); }
            catch (Exception ex) { Log.Write($"{Name}属性重置失败: {ex.Message}"); }

            // 3. 系统默认值按表显式写：切主题同帧即正确。
            controller.TintColor = BackdropDefaults.Tint(_acrylic, light);
            _defaultTintOpacity = BackdropDefaults.TintOpacity(_acrylic, light);
            controller.TintOpacity = _defaultTintOpacity;
            BackdropMaterialPush.Luminosity(controller, BackdropDefaults.Luminosity(_acrylic, light));
            _builtTheme = theme;

            // 4. 兜底色按主题给：任何 Fallback 帧都不会是系统的浅色近白。
            controller.FallbackColor = BackdropMaterial.ThemeTint(light);

            // 5. 自定义档只额外接管亮度层。
            if (_custom) BackdropMaterialPush.Luminosity(controller, Math.Clamp(_lum, 0f, 1f));
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}写入默认值失败: {ex.Message}");
        }

        // Set 会把着色打回默认，最后按当前激活态补推。
        ApplyActivationTint();
    }

    /// <summary>下一轮再确认一次状态：控制器若掉到 Fallback（画兜底色 = 闪色）就自愈。</summary>
    private void VerifyActiveLater(IMaterialController controller)
    {
        var queue = _queue ?? DispatcherQueue.GetForCurrentThread();
        queue?.TryEnqueue(() =>
        {
            try
            {
                if (!ReferenceEquals(controller, _controller)) return;
                if (controller.State == SystemBackdropState.Active) return;

                Log.Write($"{Name}背景状态={controller.State}，重新钉默认值");
                ApplyDefaultsForTheme(_builtTheme);

                // 还是没回到 Active：整条重挂（RemoveAll + Add）。
                if (controller.State != SystemBackdropState.Active) Remount();

                // 仍不行说明这个控制器已经废了：丢掉重建一个。上限 2 次，避免打转。
                if (controller.State != SystemBackdropState.Active && _recoveries < 2)
                {
                    _recoveries++;
                    Log.Write($"{Name}背景重建控制器");
                    DropController();
                    if (_target is not null && _root is not null) Mount(_target, _root);
                }
            }
            catch (Exception ex)
            {
                Log.Write($"{Name}背景状态复核失败: {ex.Message}");
            }
        });
    }

    /// <summary>补挂：把材质钉回来。</summary>
    public void Remount()
    {
        var controller = _controller;
        var target = _target;
        if (controller is null || target is null) return;

        try
        {
            controller.RemoveAllSystemBackdropTargets();
            controller.AddSystemBackdropTarget(target);
            ApplyDefaultsForTheme(_builtTheme);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}补挂失败: {ex.Message}");
        }
    }

    /// <summary>挂载前先落参数。只记字段，不碰控制器。</summary>
    public void SetTargetSettings(bool custom, float lum)
    {
        _custom = custom;
        _lum = lum;
    }

    /// <summary>摘下目标、保留控制器与配置（换家族用）。不 Dispose 就不会拆掉 DWM 材质。</summary>
    public void Suspend()
    {
        BackdropMaterial.Unregister(this);
        try { _controller?.RemoveAllSystemBackdropTargets(); }
        catch (Exception ex) { Log.Write($"{Name}摘除失败: {ex.Message}"); }
        _target = null;
    }

    /// <summary>档位 / 亮度变化：只改属性，不摘挂目标。</summary>
    public void Reconfigure(bool custom, float lum)
    {
        if (custom == _custom && lum == _lum) return;

        bool modeChanged = custom != _custom;
        _custom = custom;
        _lum = lum;
        if (_controller is null) return;

        if (modeChanged) ApplyDefaultsForTheme(_builtTheme);
        else if (_custom) PushLuminosity();
    }

    private void PushLuminosity()
    {
        if (_controller is null) return;
        try { BackdropMaterialPush.Luminosity(_controller, Math.Clamp(_lum, 0f, 1f)); }
        catch (Exception ex) { Log.Write($"{Name}亮度推送失败: {ex.Message}"); }
    }

    /// <summary>窗口真的没了：摘控制器并注销（这里才允许 Dispose）。</summary>
    public void Detach() => Retire();

    public void SetActivation(bool active, double blend)
    {
        _blend = Math.Clamp(blend, 0, 1);
        ApplyActivationTint();
    }

    private void ApplyActivationTint()
    {
        var controller = _controller;
        if (controller is null) return;

        float target = BackdropMaterial.ActivationTintFor(_custom, _defaultTintOpacity, _blend);

        try
        {
            if (Math.Abs(controller.TintOpacity - target) < 0.001f) return;

            // 只写 TintOpacity 不会重绘：借亮度层的微扰把这一帧刷出来。
            float lumNow = controller.LuminosityOpacity;
            controller.TintOpacity = target;
            BackdropMaterialPush.Luminosity(controller, lumNow);
        }
        catch (Exception ex)
        {
            Log.Write($"{Name}激活着色失败: {ex.Message}");
        }
    }

    private void DropController()
    {
        var controller = _controller;
        _controller = null;
        _config = null;
        if (controller is null) return;

        // 必须先摘目标再释放，否则控制器会在已销毁的呈现树上继续合成。
        try { controller.RemoveAllSystemBackdropTargets(); }
        catch (Exception ex) { Log.Write($"{Name}摘除失败: {ex.Message}"); }
        try { controller.Dispose(); }
        catch (Exception ex) { Log.Write($"{Name}释放失败: {ex.Message}"); }
    }

    /// <summary>退休（幂等）：摘控制器、注销、作废排队中的同步。</summary>
    private void Retire()
    {
        if (_retired) return;
        _retired = true;
        _generation++;
        BackdropMaterial.Unregister(this);
        DropController();
        _root = null;
    }

    /// <summary>
    /// 框架报告默认配置变化（主题 / 激活 / 高对比度），由宿主转发到这里。
    /// 只重新钉住自建配置；主题真的变了就推迟一帧原地重推默认值。
    /// </summary>
    public void OnFrameworkConfigChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        // 主题以根元素为准：这条回调有时比主题真正落地更早，读 XamlRoot 会拿到旧值。
        var theme = _panel is not null ? BackdropConfigs.ThemeOfPanel(_panel) : BackdropConfigs.ThemeOf(xamlRoot);
        BackdropConfigs.PinActive(_config, theme);

        if (_builtTheme != theme)
        {
            ScheduleRebuild(() => SyncTheme(theme));
            return;
        }

        // 主题没变：重新 Set 会把 tint 与亮度层打回系统默认，统一走主题表出口再写一遍。
        ApplyDefaultsForTheme(_builtTheme);
    }

    /// <summary>根元素主题变化（可靠路径）：原地重推该主题的系统默认值。</summary>
    public void OnThemeChanged(FrameworkElement? panel, SystemBackdropTheme theme)
    {
        if (_panel is null || !ReferenceEquals(_panel, panel)) return;
        SyncTheme(theme);
    }

    private void SyncTheme(SystemBackdropTheme theme)
    {
        if (_retired || _controller is null || _config is null || _builtTheme == theme) return;
        Log.Write($"{Name}背景主题同步: {_builtTheme} -> {theme}");
        ApplyDefaultsForTheme(theme);
    }

    /// <summary>把主题同步推迟一帧：框架通知回调里直接改控制器属性风险太高。</summary>
    private void ScheduleRebuild(Action action)
    {
        int generation = ++_generation;
        var queue = _queue ?? DispatcherQueue.GetForCurrentThread();
        bool queued = queue is not null && queue.TryEnqueue(() =>
        {
            if (generation != _generation || _retired || _controller is null) return;
            action();
        });
        if (!queued) action();
    }
}

/// <summary>
/// 窗口材质的唯一宿主：一个窗口只挂这一个 SystemBackdrop，并且永不替换。
/// 替换时框架会先把旧材质的目标摘掉，那一帧窗口没有任何材质，DWM 用白底合成——深色下就是白闪。
/// </summary>
internal sealed class TunableBackdrop : SystemBackdrop
{
    private bool _acrylic;
    private bool _custom;
    private float _lum;

    /// <summary>最近一次激活态与过渡值：引擎是后建的，建好要立刻补上。</summary>
    private bool _active = true;
    private double _blend;

    /// <summary>两个家族各一份引擎，都常驻：换家族只是把旧的摘下来收着。</summary>
    private BackdropEngine? _mica;
    private BackdropEngine? _acrylicEngine;
    private BackdropEngine? _engine;

    private ICompositionSupportsSystemBackdrop? _target;
    private XamlRoot? _root;

    public TunableBackdrop(bool acrylic, bool custom, float lum)
    {
        _acrylic = acrylic;
        _custom = custom;
        _lum = lum;
    }

    /// <summary>家族 / 档位 / 亮度的唯一入口。已连上就原地换，没连上只记参数。</summary>
    public void Configure(bool acrylic, bool custom, float lum)
    {
        bool familyChanged = acrylic != _acrylic;
        _acrylic = acrylic;

        if (_engine is null || _target is null || _root is null)
        {
            _custom = custom;
            _lum = lum;
            return;
        }

        if (familyChanged)
        {
            var next = Slot(acrylic);
            next.SetTargetSettings(custom, lum);

            // 两个控制器不能同时挂同一个目标：先摘旧、再挂新。全程不 Dispose。
            _engine.Suspend();
            next.Mount(_target, _root);
            _engine = next;
        }
        else
        {
            _engine.Reconfigure(custom, lum);
        }

        _custom = custom;
        _lum = lum;
    }

    public void SetActivation(bool active, double blend)
    {
        _active = active;
        _blend = Math.Clamp(blend, 0, 1);
        _engine?.SetActivation(active, _blend);
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);

        _target = target;
        _root = xamlRoot;
        _engine = Slot(_acrylic);
        _engine.SetTargetSettings(_custom, _lum);
        _engine.Mount(target, xamlRoot);
        _engine.SetActivation(_active, _blend);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        // 窗口真的没了：两个家族都彻底释放（这里才允许 Dispose）。
        try { _mica?.Detach(); } catch (Exception ex) { Log.Write($"云背景释放失败: {ex.Message}"); }
        try { _acrylicEngine?.Detach(); } catch (Exception ex) { Log.Write($"亚克力背景释放失败: {ex.Message}"); }
        _mica = null;
        _acrylicEngine = null;
        _engine = null;
        _target = null;
        _root = null;
        base.OnTargetDisconnected(target);
    }

    /// <summary>
    /// 框架回调：绝不调 base——基类会拿已经不属于它的 target 去 native 层刷配置，直接崩进程。
    /// </summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(
        ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        try { _engine?.OnFrameworkConfigChanged(target, xamlRoot); }
        catch (Exception ex) { Log.Write($"背景配置回调失败: {ex.Message}"); }
    }

    private BackdropEngine Slot(bool acrylic)
        => acrylic
            ? _acrylicEngine ??= new BackdropEngine(true, _lum, _custom)
            : _mica ??= new BackdropEngine(false, _lum, _custom);
}
