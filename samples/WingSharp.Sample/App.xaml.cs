using System.Windows;
using Wing.Theme;

namespace WingSharp.Sample;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 컨트롤 테마(다크)로 시작. 상단에서 다크 / 라이트를 바꿀 수 있습니다.
        WingTheme.Initialize(this, dark: true);
        // 샘플 공용 리소스(로그 템플릿 등)는 Wing.Theme 스타일을 쓰므로 Initialize 다음에 합친다.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("SampleResources.xaml", UriKind.Relative) });

        // --screenshot <폴더> : CI 에서 화면을 PNG 로 저장하고 종료
        string? screenshotDir = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
            if (e.Args[i] == "--screenshot") screenshotDir = e.Args[i + 1];

        var window = new MainWindow(screenshotDir);
        MainWindow = window;
        window.Show();
    }
}
