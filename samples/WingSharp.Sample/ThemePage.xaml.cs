using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wing.Theme;

namespace WingSharp.Sample;

public enum ItemState { Normal, Warning, Danger, Info }

/// <summary>목록 한 줄.</summary>
public sealed record ItemRow(string Id, string Kind, ItemState State, string Value)
{
    public string StateText => "● " + State switch
    {
        ItemState.Warning => "경고",
        ItemState.Danger => "위험",
        ItemState.Info => "정보",
        _ => "정상",
    };
}

public partial class ThemePage : UserControl
{
    // 오른쪽 목록에 보여줄 색 키 (WingKeys 상수)
    private static readonly (string Name, string Key)[] Swatches =
    [
        ("창 배경", WingKeys.BackgroundBrush),
        ("카드 / 표면", WingKeys.SurfaceBrush),
        ("패널", WingKeys.PanelBrush),
        ("테두리", WingKeys.BorderBrush),
        ("글자", WingKeys.TextBrush),
        ("보조 글자", WingKeys.TextSubtleBrush),
        ("포커스 테두리", WingKeys.FocusBrush),
        ("눌림 / 선택", WingKeys.SelectedBrush),
        ("기본 버튼", WingKeys.ButtonBrush),
        ("마우스 오버", WingKeys.ButtonHoverBrush),
        ("입력칸", WingKeys.InputBrush),
        ("그리드 헤더", WingKeys.GridHeaderBrush),
        ("정상 (Success)", WingKeys.SuccessBrush),
        ("경고 (Warning)", WingKeys.WarningBrush),
        ("위험 (Danger)", WingKeys.DangerBrush),
        ("정보 (Info)", WingKeys.InfoBrush),
        ("상태: 정상 테두리", WingKeys.StatusNormalBorderBrush),
        ("상태: 고장 테두리", WingKeys.StatusFaultBorderBrush),
        ("상태: 미연동 테두리", WingKeys.StatusOfflineBorderBrush),
        ("상태: 점검제외 테두리", WingKeys.StatusExcludedBorderBrush),
    ];

    public ThemePage()
    {
        InitializeComponent();
        ItemGrid.ItemsSource = new[]
        {
            new ItemRow("01", "A", ItemState.Normal, "4.2"),
            new ItemRow("02", "B", ItemState.Warning, "6.8"),
            new ItemRow("03", "C", ItemState.Danger, "1.1"),
            new ItemRow("04", "D", ItemState.Info, "—"),
            new ItemRow("05", "A", ItemState.Normal, "9.7"),
        };
        foreach (var (name, key) in Swatches) SwatchList.Items.Add(CreateSwatch(name, key));
        WingTheme.Changed += (_, _) => Dispatcher.Invoke(UpdateTexts);
        Loaded += (_, _) => UpdateTexts();
    }

    private static FrameworkElement CreateSwatch(string name, string key)
    {
        var chip = new Border { Width = 34, Height = 20, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) };
        chip.SetResourceReference(Border.CornerRadiusProperty, WingKeys.Radius);
        chip.SetResourceReference(Border.BackgroundProperty, key);   // DynamicResource 와 같음: 테마가 바뀌면 따라 바뀐다
        chip.SetResourceReference(Border.BorderBrushProperty, WingKeys.BorderBrush);
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        var hex = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Tag = key, FontSize = 11 };
        hex.SetResourceReference(TextBlock.ForegroundProperty, WingKeys.TextSubtleBrush);
        hex.SetResourceReference(TextBlock.FontFamilyProperty, "Wing.MonoFontFamily");
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(chip, Dock.Left);
        DockPanel.SetDock(hex, Dock.Right);
        row.Children.Add(chip);
        row.Children.Add(hex);
        row.Children.Add(label);
        return row;
    }

    private void UpdateTexts()
    {
        ThemeBadge.Text = WingTheme.IsDark ? "컨트롤 · 다크" : "컨트롤 · 라이트";
        foreach (DockPanel row in SwatchList.Items)
        {
            var hex = (TextBlock)row.Children[1];
            hex.Text = TryFindResource((string)hex.Tag) is SolidColorBrush b ? ToHex(b.Color) : "";
        }
    }

    private static string ToHex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private void LevelDown_Click(object sender, RoutedEventArgs e) => SetLevel(LevelBar.Level - 1);
    private void LevelUp_Click(object sender, RoutedEventArgs e) => SetLevel(LevelBar.Level + 1);

    private void SetLevel(int level)
    {
        LevelBar.Level = Math.Clamp(level, 0, WingLevelBar.Steps);
        LevelText.Text = $"{LevelBar.Level} / {WingLevelBar.Steps}";
    }
}
