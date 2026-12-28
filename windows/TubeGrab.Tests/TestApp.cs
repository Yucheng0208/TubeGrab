using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using TubeGrab.Core;

[assembly: AvaloniaTestApplication(typeof(TubeGrab.Tests.TestApp))]
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace TubeGrab.Tests;

public static class TestApp
{
    /// <summary>測試使用自己的設定資料夾，不碰使用者的設定</summary>
    [ModuleInitializer]
    public static void Init()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tubegrab-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("TUBEGRAB_DATA_DIR", dir);
        L10n.SystemCulture = CultureInfo.GetCultureInfo("zh-TW");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(dir, true); } catch (IOException) { } };
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
