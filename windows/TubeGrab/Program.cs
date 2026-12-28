using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;

namespace TubeGrab;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        L10n.SystemCulture = CultureInfo.CurrentUICulture;
        // 組 ffmpeg / yt-dlp 參數時數字一律用小數點，不受系統地區影響
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Log.Write(x); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write(e.Exception); e.SetObserved(); };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        AppSettings.Shared.Store.Save();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://TubeGrab/")) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        Dispatcher.UIThread.UnhandledException += (_, e) => { Log.Write(e.Exception); e.Handled = true; };
        BindAppearance();
    }

    /// <summary>深色 / 淺色、主題色、字型改變時更新系統元件（選單、勾選框、滑桿…）用的資源</summary>
    private void BindAppearance()
    {
        ActualThemeVariantChanged += (_, _) => Look.Dark.Value = ActualThemeVariant == ThemeVariant.Dark;
        Keep(() => RequestedThemeVariant = Look.Variant);
        Keep(() =>
        {
            var c = Look.Accent.A;
            Resources["SystemAccentColor"] = c;
            foreach (var (name, k) in new[] { ("Dark1", -0.12), ("Dark2", -0.24), ("Dark3", -0.36), ("Light1", 0.12), ("Light2", 0.24), ("Light3", 0.36) })
                Resources["SystemAccentColor" + name] = Mix(c, k);
        });
        Keep(() => Resources["ContentControlThemeFontFamily"] = Look.CurrentFamily);
        Keep(() =>
        {
            // 輸入欄右鍵選單的文字
            string[][] s = [["剪下", "剪切", "Cut", "切り取り", "잘라내기"], ["複製", "复制", "Copy", "コピー", "복사"], ["貼上", "粘贴", "Paste", "貼り付け", "붙여넣기"]];
            int i = L10n.Index(AppSettings.Shared.Language.Value);
            foreach (var (key, row) in new[] { "StringTextFlyoutCutText", "StringTextFlyoutCopyText", "StringTextFlyoutPasteText" }.Zip(s)) Resources[key] = row[i];
        });
        Look.Dark.Value = ActualThemeVariant == ThemeVariant.Dark;
    }

    private static readonly List<object> Alive = [];
    private static void Keep(Action a) => Alive.Add(new Computed<int>(() => { a(); return 0; }));

    private static Color Mix(Color c, double k)
    {
        byte F(byte v) => (byte)Math.Clamp(k < 0 ? v * (1 + k) : v + (255 - v) * k, 0, 255);
        return Color.FromRgb(F(c.R), F(c.G), F(c.B));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            d.MainWindow = new MainWindow();
            d.ShutdownMode = ShutdownMode.OnMainWindowClose;
            d.Exit += (_, _) => { DownloadManager.Shared.StopAll(); AudioPreviewPlayer.Shared.Stop(); };
            Task.Run(PreviewRenderer.CleanupLeftovers).Forget();
            UpdateChecker.Shared.CheckOnLaunch();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
