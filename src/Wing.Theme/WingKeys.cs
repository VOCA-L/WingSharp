namespace Wing.Theme;

/// <summary>테마 리소스 키. XAML 에서는 문자열 그대로 <c>{DynamicResource Wing.PrimaryBrush}</c> 로 씁니다.</summary>
public static class WingKeys
{
    public const string PrimaryColor = "Wing.PrimaryColor";
    public const string AccentColor = "Wing.AccentColor";

    public const string PrimaryBrush = "Wing.PrimaryBrush";
    public const string PrimaryHoverBrush = "Wing.PrimaryHoverBrush";
    public const string AccentBrush = "Wing.AccentBrush";
    public const string OnPrimaryBrush = "Wing.OnPrimaryBrush";
    /// <summary>강조 글자색 (라이트: 메인, 다크: 포인트).</summary>
    public const string PrimaryTextBrush = "Wing.PrimaryTextBrush";

    public const string BackgroundBrush = "Wing.BackgroundBrush";
    public const string SurfaceBrush = "Wing.SurfaceBrush";
    public const string SurfaceHoverBrush = "Wing.SurfaceHoverBrush";
    public const string SoftBrush = "Wing.SoftBrush";
    public const string BorderBrush = "Wing.BorderBrush";
    public const string BorderAccentBrush = "Wing.BorderAccentBrush";

    public const string TextBrush = "Wing.TextBrush";
    public const string TextMutedBrush = "Wing.TextMutedBrush";
    public const string TextSubtleBrush = "Wing.TextSubtleBrush";

    public const string CodeBackgroundBrush = "Wing.CodeBackgroundBrush";
    public const string CodeForegroundBrush = "Wing.CodeForegroundBrush";
    public const string HeroBrush = "Wing.HeroBrush";
    public const string ScrollThumbBrush = "Wing.ScrollThumbBrush";

    public const string SuccessBrush = "Wing.SuccessBrush";
    public const string DangerBrush = "Wing.DangerBrush";
    public const string WarningBrush = "Wing.WarningBrush";
    public const string InfoBrush = "Wing.InfoBrush";
    public const string ToolTipBrush = "Wing.ToolTipBrush";
    public const string ToolTipTextBrush = "Wing.ToolTipTextBrush";

    // ---- 컨트롤 ----
    /// <summary>포커스·마우스 오버 테두리.</summary>
    public const string FocusBrush = "Wing.FocusBrush";
    /// <summary>눌림·선택 채움.</summary>
    public const string SelectedBrush = "Wing.SelectedBrush";
    public const string OnSelectedBrush = "Wing.OnSelectedBrush";
    public const string ButtonBrush = "Wing.ButtonBrush";
    public const string ButtonTextBrush = "Wing.ButtonTextBrush";
    public const string ButtonBorderBrush = "Wing.ButtonBorderBrush";
    public const string ButtonHoverBrush = "Wing.ButtonHoverBrush";
    public const string InputBrush = "Wing.InputBrush";
    public const string InputBorderBrush = "Wing.InputBorderBrush";
    public const string PanelBrush = "Wing.PanelBrush";

    // ---- 그리드 ----
    public const string GridBrush = "Wing.GridBrush";
    public const string GridHeaderBrush = "Wing.GridHeaderBrush";
    public const string GridLineBrush = "Wing.GridLineBrush";
    public const string GridHoverBrush = "Wing.GridHoverBrush";
    public const string GridSelectedBrush = "Wing.GridSelectedBrush";

    // ---- 장비 상태: Wing.Status{Normal|Fault|Offline|Excluded}{Background|Border|Text}Brush ----
    public const string StatusNormalBackgroundBrush = "Wing.StatusNormalBackgroundBrush";
    public const string StatusNormalBorderBrush = "Wing.StatusNormalBorderBrush";
    public const string StatusNormalTextBrush = "Wing.StatusNormalTextBrush";
    public const string StatusFaultBackgroundBrush = "Wing.StatusFaultBackgroundBrush";
    public const string StatusFaultBorderBrush = "Wing.StatusFaultBorderBrush";
    public const string StatusFaultTextBrush = "Wing.StatusFaultTextBrush";
    public const string StatusOfflineBackgroundBrush = "Wing.StatusOfflineBackgroundBrush";
    public const string StatusOfflineBorderBrush = "Wing.StatusOfflineBorderBrush";
    public const string StatusOfflineTextBrush = "Wing.StatusOfflineTextBrush";
    public const string StatusExcludedBackgroundBrush = "Wing.StatusExcludedBackgroundBrush";
    public const string StatusExcludedBorderBrush = "Wing.StatusExcludedBorderBrush";
    public const string StatusExcludedTextBrush = "Wing.StatusExcludedTextBrush";

    /// <summary>레벨 바 색 키. <paramref name="level"/> 은 1~8.</summary>
    public static string LevelBrush(int level) => $"Wing.Level{level}Brush";

    // ---- 모양 ----
    public const string Radius = "Wing.Radius";
    public const string RadiusLarge = "Wing.RadiusLarge";
}
