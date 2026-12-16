using System.Windows;
using System.Windows.Media;

namespace Wing.Theme;

/// <summary>
/// 컨트롤 테마의 색 값 (다크 / 라이트).
/// 다크: Control &amp; Testing 시안 다크 모드 + 중간 테마의 버튼 오버·장비 상태색.
/// 라이트: 같은 역할을 시안 라이트 모드 값에 대응시킨 것.
/// 색을 바꾸려면 <c>WingPalette.Dark with { ... }</c> 로 새 값을 만들어 <see cref="WingTheme.Apply"/> 에 넘기세요.
/// </summary>
public static class WingPalette
{
    /// <summary>"#RRGGBB" 또는 "#AARRGGBB" 문자열을 색으로 바꿉니다.</summary>
    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static WingTokens Dark { get; } = new()
    {
        Primary = C("#1E3A8A"),
        Accent = C("#3B82F6"),
        Background = C("#0F141C"),
        Surface = C("#161D27"),
        SurfaceHover = C("#1A2232"),
        Soft = C("#263B82F6"),
        Border = C("#1E2734"),
        BorderAccent = C("#593B82F6"),
        Text = C("#F8FAFC"),
        TextMuted = C("#CBD5E1"),
        TextSubtle = C("#94A3B8"),
        CodeBackground = C("#0F141C"),
        CodeForeground = C("#93C5FD"),
        HeroStart = C("#0F172A"),   // 라이트 모드의 진한 남색 배너와 서로 바꿈
        HeroEnd = C("#2563EB"),

        Focus = C("#3B82F6"),
        Selected = C("#1E3A8A"),
        Button = C("#1E2734"),
        ButtonText = C("#F8FAFC"),
        ButtonBorder = C("#1E2734"),
        ButtonHover = C("#1A2232"),
        Input = C("#0F141C"),
        InputBorder = C("#1E2734"),
        Panel = C("#161D27"),

        Grid = C("#161D27"),
        GridHeader = C("#1E2734"),
        GridLine = C("#1E2734"),
        GridHover = C("#243B82F6"),
        GridSelected = C("#401E3A8A"),

        Success = C("#10B981"),
        Warning = C("#F59E0B"),
        Danger = C("#EF4444"),
        Info = C("#3B82F6"),

        Normal = WingStatusColors.Of("#085E1A", "#1AC74C", "#E0E3E9"),
        Fault = WingStatusColors.Of("#4C0E14", "#DA3838", "#E0E3E9"),
        Offline = WingStatusColors.Of("#272E3E", "#3C4659", "#9DACC2"),
        Excluded = WingStatusColors.Of("#172742", "#1E9EFA", "#E0E3E9"),

        Levels = [C("#6E0E0E"), C("#DA3838"), C("#F47A1E"), C("#FDA112"), C("#FEDC24"), C("#1AC74C"), C("#16C8A1"), C("#1E9EFA")],
        Radius = new CornerRadius(5),
        RadiusLarge = new CornerRadius(8),
    };

    public static WingTokens Light { get; } = new()
    {
        Primary = C("#0F172A"),
        Accent = C("#2563EB"),
        Background = C("#F1F5F9"),
        Surface = C("#FFFFFF"),
        SurfaceHover = C("#EEF2F8"),
        Soft = C("#E6EEFB"),
        Border = C("#CBD5E1"),
        BorderAccent = C("#93B4F0"),
        Text = C("#0F172A"),
        TextMuted = C("#475569"),
        TextSubtle = C("#64748B"),
        CodeBackground = C("#F1F5F9"),
        CodeForeground = C("#1E3A8A"),
        HeroStart = C("#1E3A8A"),
        HeroEnd = C("#3B82F6"),

        Focus = C("#2563EB"),
        Selected = C("#0F172A"),
        Button = C("#FFFFFF"),
        ButtonText = C("#0F172A"),
        ButtonBorder = C("#CBD5E1"),
        ButtonHover = C("#EEF2F8"),
        Input = C("#FFFFFF"),
        InputBorder = C("#CBD5E1"),
        Panel = C("#FFFFFF"),

        Grid = C("#FFFFFF"),
        GridHeader = C("#F8FAFC"),
        GridLine = C("#E2E8F0"),
        GridHover = C("#142563EB"),
        GridSelected = C("#262563EB"),

        Success = C("#059669"),
        Warning = C("#D97706"),
        Danger = C("#DC2626"),
        Info = C("#2563EB"),

        Normal = WingStatusColors.Of("#E7F6EC", "#1A9A44", "#0F6B2F"),
        Fault = WingStatusColors.Of("#FBE9E9", "#C62828", "#8F1D1D"),
        Offline = WingStatusColors.Of("#F1F5F9", "#94A3B8", "#475569"),
        Excluded = WingStatusColors.Of("#E6F3FE", "#1281D6", "#0B5A99"),

        Levels = [C("#7F1D1D"), C("#DC2626"), C("#EA580C"), C("#D97706"), C("#CA8A04"), C("#16A34A"), C("#0D9488"), C("#2563EB")],
        Radius = new CornerRadius(5),
        RadiusLarge = new CornerRadius(8),
    };
}
