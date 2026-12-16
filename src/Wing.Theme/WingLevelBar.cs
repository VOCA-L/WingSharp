using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Wing.Theme;

/// <summary>
/// 1~8 단계 레벨 바. 각 칸은 테마의 <c>Wing.Level1Brush</c> ~ <c>Wing.Level8Brush</c> 색을 쓰고,
/// <see cref="Level"/> 보다 높은 칸은 흐리게 표시됩니다. <see cref="Level"/> 이 8 이면 모두 켜집니다.
/// </summary>
/// <example><code>&lt;theme:WingLevelBar Level="5" Height="14" /&gt;</code></example>
public sealed class WingLevelBar : UniformGrid
{
    public const int Steps = 8;

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(int), typeof(WingLevelBar),
        new FrameworkPropertyMetadata(Steps, (d, _) => ((WingLevelBar)d).UpdateCells()), v => v is int i && i is >= 0 and <= Steps);

    public static readonly DependencyProperty DimOpacityProperty = DependencyProperty.Register(
        nameof(DimOpacity), typeof(double), typeof(WingLevelBar),
        new FrameworkPropertyMetadata(0.18, (d, _) => ((WingLevelBar)d).UpdateCells()));

    private readonly Border[] _cells = new Border[Steps];

    public WingLevelBar()
    {
        Rows = 1;
        Columns = Steps;
        MinHeight = 10;
        for (int i = 0; i < Steps; i++)
        {
            var cell = new Border { Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0) };
            cell.SetResourceReference(Border.CornerRadiusProperty, WingKeys.Radius);
            cell.SetResourceReference(Border.BackgroundProperty, WingKeys.LevelBrush(i + 1));
            _cells[i] = cell;
            Children.Add(cell);
        }
        UpdateCells();
    }

    /// <summary>켜진 칸 수 (0~8).</summary>
    public int Level
    {
        get => (int)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>꺼진 칸의 불투명도.</summary>
    public double DimOpacity
    {
        get => (double)GetValue(DimOpacityProperty);
        set => SetValue(DimOpacityProperty, value);
    }

    private void UpdateCells()
    {
        for (int i = 0; i < Steps; i++)
            _cells[i].Opacity = i < Level ? 1.0 : DimOpacity;
    }
}
