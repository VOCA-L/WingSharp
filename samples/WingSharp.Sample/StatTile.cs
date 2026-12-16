using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WingSharp.Sample;

/// <summary>히어로 배너 안의 작은 숫자 타일.</summary>
public sealed class StatTile : Border
{
    private readonly TextBlock _label = new() { FontSize = 11, Opacity = 0.8 };
    private readonly TextBlock _value = new() { FontSize = 20, FontWeight = FontWeights.ExtraBold, Margin = new Thickness(0, 2, 0, 0) };

    public StatTile()
    {
        Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        SetResourceReference(CornerRadiusProperty, Wing.Theme.WingKeys.Radius);
        Padding = new Thickness(14, 10, 14, 10);
        Margin = new Thickness(8, 0, 0, 0);
        MinWidth = 82;
        var panel = new StackPanel();
        panel.Children.Add(_label);
        panel.Children.Add(_value);
        Child = panel;
    }

    public string Label { get => _label.Text; set => _label.Text = value; }
    public string Value { get => _value.Text; set => _value.Text = value; }
}
