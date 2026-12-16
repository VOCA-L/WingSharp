using System.Windows;
using System.Windows.Media;

namespace Wing.Theme;

/// <summary>
/// 테마 적용 진입점 (컨트롤 테마, 다크 / 라이트).
/// 앱 시작 시 <see cref="Initialize"/> 를 한 번 부르고, 이후 <see cref="SetDarkMode"/> 로 실행 중에 바꿀 수 있습니다.
/// XAML 에서는 <c>{DynamicResource Wing.PrimaryBrush}</c> 처럼 키로 참조합니다 (키 목록은 <see cref="WingKeys"/>).
/// </summary>
public static class WingTheme
{
    private static readonly Uri ControlsUri = new("pack://application:,,,/Wing.Theme;component/Themes/Controls.xaml", UriKind.Absolute);
    private static ResourceDictionary? s_colors;

    /// <summary>지금 적용된 색 묶음.</summary>
    public static WingTokens Tokens { get; private set; } = WingPalette.Dark;

    public static bool IsDark { get; private set; } = true;

    /// <summary>테마가 바뀐 뒤 발생합니다.</summary>
    public static event EventHandler? Changed;

    /// <summary>앱 리소스에 컨트롤 스타일과 색을 등록합니다. <c>App.OnStartup</c> 에서 호출하세요.</summary>
    public static void Initialize(Application app, bool dark = true)
    {
        ArgumentNullException.ThrowIfNull(app);
        s_colors = new ResourceDictionary();
        app.Resources.MergedDictionaries.Add(s_colors);
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = ControlsUri });
        SetDarkMode(dark);
    }

    /// <summary>다크(true) / 라이트(false) 전환.</summary>
    public static void SetDarkMode(bool dark) => Apply(dark ? WingPalette.Dark : WingPalette.Light, dark);

    public static void ToggleDarkMode() => SetDarkMode(!IsDark);

    /// <summary>직접 만든 색 묶음을 적용합니다 (예: <c>WingPalette.Dark with { Focus = ... }</c>).</summary>
    public static void Apply(WingTokens tokens, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var target = s_colors ?? throw new InvalidOperationException("WingTheme.Initialize 를 먼저 호출하세요.");
        Tokens = tokens;
        IsDark = isDark;
        foreach (var (key, value) in BuildResources(tokens, isDark))
            target[key] = value;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>색 묶음으로 실제 리소스(색/브러시/모서리) 값을 만듭니다.</summary>
    public static IReadOnlyDictionary<string, object> BuildResources(WingTokens t, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(t);
        // 다크 모드에서는 강조 글자에 포인트 색을, 라이트에서는 메인 색을 쓴다.
        var primaryText = isDark ? t.Accent : t.Primary;

        var hero = new LinearGradientBrush(t.HeroStart, t.HeroEnd, new Point(0, 0), new Point(1, 1));
        hero.Freeze();

        var map = new Dictionary<string, object>
        {
            [WingKeys.PrimaryColor] = t.Primary,
            [WingKeys.AccentColor] = t.Accent,
            [WingKeys.PrimaryBrush] = B(t.Primary),
            [WingKeys.PrimaryHoverBrush] = B(Mix(t.Primary, t.Accent, 0.35)),
            [WingKeys.AccentBrush] = B(t.Accent),
            [WingKeys.OnPrimaryBrush] = B(Colors.White),
            [WingKeys.PrimaryTextBrush] = B(primaryText),
            [WingKeys.BackgroundBrush] = B(t.Background),
            [WingKeys.SurfaceBrush] = B(t.Surface),
            [WingKeys.SurfaceHoverBrush] = B(t.SurfaceHover),
            [WingKeys.SoftBrush] = B(t.Soft),
            [WingKeys.BorderBrush] = B(t.Border),
            [WingKeys.BorderAccentBrush] = B(t.BorderAccent),
            [WingKeys.TextBrush] = B(t.Text),
            [WingKeys.TextMutedBrush] = B(t.TextMuted),
            [WingKeys.TextSubtleBrush] = B(t.TextSubtle),
            [WingKeys.CodeBackgroundBrush] = B(t.CodeBackground),
            [WingKeys.CodeForegroundBrush] = B(t.CodeForeground),
            [WingKeys.HeroBrush] = hero,
            [WingKeys.ScrollThumbBrush] = B(WithAlpha(t.TextSubtle, 0.45)),
            [WingKeys.ToolTipBrush] = B(isDark ? t.GridHeader : t.Primary),
            [WingKeys.ToolTipTextBrush] = B(isDark ? t.Text : Colors.White),
            [WingKeys.SuccessBrush] = B(t.Success),
            [WingKeys.DangerBrush] = B(t.Danger),
            [WingKeys.WarningBrush] = B(t.Warning),
            [WingKeys.InfoBrush] = B(t.Info),

            [WingKeys.FocusBrush] = B(t.Focus),
            [WingKeys.SelectedBrush] = B(t.Selected),
            [WingKeys.OnSelectedBrush] = B(t.OnSelected),
            [WingKeys.ButtonBrush] = B(t.Button),
            [WingKeys.ButtonTextBrush] = B(t.ButtonText),
            [WingKeys.ButtonBorderBrush] = B(t.ButtonBorder),
            [WingKeys.ButtonHoverBrush] = B(t.ButtonHover),
            [WingKeys.InputBrush] = B(t.Input),
            [WingKeys.InputBorderBrush] = B(t.InputBorder),
            [WingKeys.PanelBrush] = B(t.Panel),

            [WingKeys.GridBrush] = B(t.Grid),
            [WingKeys.GridHeaderBrush] = B(t.GridHeader),
            [WingKeys.GridLineBrush] = B(t.GridLine),
            [WingKeys.GridHoverBrush] = B(t.GridHover),
            [WingKeys.GridSelectedBrush] = B(t.GridSelected),

            [WingKeys.StatusNormalBackgroundBrush] = B(t.Normal.Background),
            [WingKeys.StatusNormalBorderBrush] = B(t.Normal.Border),
            [WingKeys.StatusNormalTextBrush] = B(t.Normal.Text),
            [WingKeys.StatusFaultBackgroundBrush] = B(t.Fault.Background),
            [WingKeys.StatusFaultBorderBrush] = B(t.Fault.Border),
            [WingKeys.StatusFaultTextBrush] = B(t.Fault.Text),
            [WingKeys.StatusOfflineBackgroundBrush] = B(t.Offline.Background),
            [WingKeys.StatusOfflineBorderBrush] = B(t.Offline.Border),
            [WingKeys.StatusOfflineTextBrush] = B(t.Offline.Text),
            [WingKeys.StatusExcludedBackgroundBrush] = B(t.Excluded.Background),
            [WingKeys.StatusExcludedBorderBrush] = B(t.Excluded.Border),
            [WingKeys.StatusExcludedTextBrush] = B(t.Excluded.Text),

            [WingKeys.Radius] = t.Radius,
            [WingKeys.RadiusLarge] = t.RadiusLarge,
        };
        for (int i = 0; i < 8; i++)
            map[WingKeys.LevelBrush(i + 1)] = B(i < t.Levels.Count ? t.Levels[i] : t.TextSubtle);
        return map;
    }

    private static SolidColorBrush B(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public static Color WithAlpha(Color c, double opacity) => Color.FromArgb((byte)Math.Round(255 * opacity), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
