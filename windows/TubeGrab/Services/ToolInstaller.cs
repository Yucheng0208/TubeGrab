using System.IO.Compression;
using System.Net.Http;

namespace TubeGrab.Services;

/// <summary>
/// 找不到 yt-dlp / ffmpeg 時自動安裝：從官方 GitHub 發佈頁下載執行檔到 %LOCALAPPDATA%\TubeGrab\bin
/// </summary>
public sealed class ToolInstaller
{
    public static readonly ToolInstaller Shared = new();

    private const string YtdlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    /// <summary>yt-dlp 官方維護的 ffmpeg 建置（shared 版檔案較小）</summary>
    private const string FfmpegUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/ffmpeg-master-latest-win64-gpl-shared.zip";
    private const string DenoUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";

    public readonly Signal<bool> IsInstalling = new(false);
    public readonly Signal<string> Log = new("");
    public readonly Signal<double> Progress = new(0);
    public readonly Signal<string?> LastError = new(null);

    public bool ToolsReady => File.Exists(AppSettings.Shared.YtdlpPath.Value) && File.Exists(AppSettings.Shared.FfmpegPath.Value);

    /// <summary>重新偵測；找不到就自動安裝</summary>
    public async Task DetectOrInstall()
    {
        Redetect();
        if (!ToolsReady) await Install();
    }

    public void Redetect()
    {
        AppSettings.Shared.YtdlpPath.Value = ToolLocator.Find("yt-dlp") ?? "";
        AppSettings.Shared.FfmpegPath.Value = ToolLocator.Find("ffmpeg") ?? "";
    }

    private async Task Install()
    {
        if (IsInstalling.Peek) return;
        IsInstalling.Value = true; LastError.Value = null; Log.Value = ""; Progress.Value = 0;
        try
        {
            Directory.CreateDirectory(AppPaths.BinDir);
            if (ToolLocator.Find("yt-dlp") == null)
            {
                Append("↓ yt-dlp (github.com/yt-dlp/yt-dlp)");
                var f = await Download(YtdlpUrl, 0, 0.15);
                Place(f, "yt-dlp.exe");
            }
            if (ToolLocator.Find("ffmpeg") == null)
            {
                Append("↓ ffmpeg (github.com/yt-dlp/FFmpeg-Builds)");
                var f = await Download(FfmpegUrl, 0.15, 0.75);
                // ffmpeg.exe、ffprobe.exe 與它們需要的 DLL
                await Unzip(f, e => e.FullName.Contains("/bin/") && e.Name.Length > 0 && e.Name != "ffplay.exe", "ffmpeg.exe");
            }
            if (ToolLocator.Find("deno") == null)
            {
                // 新版 yt-dlp 需要 JavaScript 執行環境才能完整支援 YouTube
                Append("↓ deno (github.com/denoland/deno)");
                var f = await Download(DenoUrl, 0.75, 0.98);
                await Unzip(f, e => e.Name == "deno.exe", "deno.exe");
            }
            Redetect();
            Progress.Value = 1;
            if (!ToolsReady) throw new ToolError(t("set.missing"));
            Append(t("set.found"));
        }
        catch (Exception e)
        {
            LastError.Value = e.Message;
            Append(t("status.failed") + ": " + e.Message);
        }
        finally { IsInstalling.Value = false; }
    }

    private void Append(string s) => Log.Value = Log.Peek.Length == 0 ? s : Log.Peek + "\n" + s;

    private async Task<string> Download(string url, double from, double to)
    {
        var tmp = Path.Combine(AppPaths.BinDir, $"download-{Guid.NewGuid():N}.tmp");
        var progress = new Progress<double>(p => Progress.Value = from + p * (to - from));
        try
        {
            await Task.Run(() => DownloadTo(url, tmp, progress));
            return tmp;
        }
        catch { File.Delete(tmp); throw; }
    }

    private static async Task DownloadTo(string url, string file, IProgress<double> progress)
    {
        using var resp = await Http.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!resp.IsSuccessStatusCode) throw new ToolError($"Download failed ({(int)resp.StatusCode}): {url}");
        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var input = await resp.Content.ReadAsStreamAsync();
        await using var output = File.Create(file);
        var buf = new byte[1 << 17];
        long done = 0; double reported = 0;
        while (true)
        {
            // 網路中斷時不要無限等待
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            int n = await input.ReadAsync(buf, timeout.Token);
            if (n == 0) break;
            await output.WriteAsync(buf.AsMemory(0, n), CancellationToken.None);
            done += n;
            if (total > 0 && (double)done / total - reported > 0.005) progress.Report(reported = (double)done / total);
        }
        if (total > 0 && done != total) throw new ToolError($"Download incomplete: {url}");
    }

    private void Place(string file, string name)
    {
        var dest = Path.Combine(AppPaths.BinDir, name);
        File.Move(file, dest, true);
        Append($"  → {dest}");
    }

    private async Task Unzip(string zip, Func<ZipArchiveEntry, bool> want, string main)
    {
        try
        {
            await Task.Run(() =>
            {
                using var z = ZipFile.OpenRead(zip);
                var entries = z.Entries.Where(want).ToList();
                if (entries.All(e => e.Name != main)) throw new ToolError($"{main} not found in archive");
                // 主程式最後放，中途失敗時下次會重新安裝；只用檔名，不採用壓縮檔裡的路徑
                foreach (var e in entries.OrderBy(e => e.Name == main))
                    e.ExtractToFile(Path.Combine(AppPaths.BinDir, Path.GetFileName(e.Name)), true);
            });
            Append($"  → {Path.Combine(AppPaths.BinDir, main)}");
        }
        finally { File.Delete(zip); }
    }
}
