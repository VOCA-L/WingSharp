using System.Windows;
using System.Windows.Media;

namespace Wing.Theme;

/// <summary>
/// 테마 하나의 모든 색과 모서리 값. 기본값은 <see cref="WingPalette.Dark"/> / <see cref="WingPalette.Light"/> 입니다.
/// </summary>
public sealed record WingTokens
{
    // ---- 기본 ----
    public required Color Primary { get; init; }
    public required Color Accent { get; init; }
    public required Color Background { get; init; }
    public required Color Surface { get; init; }
    public required Color SurfaceHover { get; init; }
    public required Color Soft { get; init; }
    public required Color Border { get; init; }
    public required Color BorderAccent { get; init; }
    public required Color Text { get; init; }
    public required Color TextMuted { get; init; }
    public required Color TextSubtle { get; init; }
    public required Color CodeBackground { get; init; }
    public required Color CodeForeground { get; init; }
    /// <summary>히어로 배너 그라데이션 시작 / 끝 색.</summary>
    public required Color HeroStart { get; init; }
    public required Color HeroEnd { get; init; }

    // ---- 컨트롤 ----
    /// <summary>포커스·마우스 오버 테두리.</summary>
    public required Color Focus { get; init; }
    /// <summary>눌림·선택 채움색.</summary>
    public required Color Selected { get; init; }
    public Color OnSelected { get; init; } = Colors.White;
    public required Color Button { get; init; }
    public required Color ButtonText { get; init; }
    public required Color ButtonBorder { get; init; }
    public required Color ButtonHover { get; init; }
    public required Color Input { get; init; }
    public required Color InputBorder { get; init; }
    /// <summary>입력 묶음 같은 안쪽 패널 (입력 영역 등).</summary>
    public required Color Panel { get; init; }

    // ---- 그리드 ----
    public required Color Grid { get; init; }
    public required Color GridHeader { get; init; }
    public required Color GridLine { get; init; }
    public required Color GridHover { get; init; }
    public required Color GridSelected { get; init; }

    // ---- 의미 색 ----
    public required Color Success { get; init; }
    public required Color Warning { get; init; }
    public required Color Danger { get; init; }
    public required Color Info { get; init; }

    // ---- 장비 상태 (배경 / 테두리 / 글자) ----
    public required WingStatusColors Normal { get; init; }
    public required WingStatusColors Fault { get; init; }
    public required WingStatusColors Offline { get; init; }
    public required WingStatusColors Excluded { get; init; }

    /// <summary>레벨 바 1~8 단계 색.</summary>
    public required IReadOnlyList<Color> Levels { get; init; }

    public CornerRadius Radius { get; init; } = new(10);
    public CornerRadius RadiusLarge { get; init; } = new(16);
}

/// <summary>장비 상태 하나의 배경·테두리·글자 색.</summary>
public readonly record struct WingStatusColors(Color Background, Color Border, Color Text)
{
    public static WingStatusColors Of(string background, string border, string text)
        => new(WingPalette.C(background), WingPalette.C(border), WingPalette.C(text));
}
