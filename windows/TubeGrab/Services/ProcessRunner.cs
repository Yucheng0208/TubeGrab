using System.Diagnostics;

namespace TubeGrab.Services;

/// <summary>尋找外部命令列工具（yt-dlp、ffmpeg、deno）</summary>
public static class ToolLocator
{
    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>包含 App 自動安裝工具的資料夾，以及 winget、Scoop、Chocolatey 常見位置</summary>
    public static IEnumerable<string> SearchDirs =>
    [
        AppPaths.BinDir,
        Path.Combine(AppPaths.Local, "Microsoft", "WinGet", "Links"),
        Path.Combine(AppPaths.Home, "scoop", "shims"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey", "bin"),
    ];

    public static string? Find(string name)
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in SearchDirs.Concat(path))
        {
            try
            {
                var p = Path.Combine(dir.Trim('"'), Exe(name));
                if (File.Exists(p)) return p;
            }
            catch (ArgumentException) { /* PATH 裡有不合法的項目 */ }
        }
        return null;
    }

    /// <summary>補上自動安裝的工具資料夾，讓 yt-dlp 找得到 deno</summary>
    public static void Prepare(ProcessStartInfo i)
    {
        i.Environment["PATH"] = string.Join(Path.PathSeparator, SearchDirs) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        i.Environment["PYTHONIOENCODING"] = "utf-8";
        i.Environment["PYTHONUTF8"] = "1";
    }
}

public sealed record ProcessResult(int Status, string Stdout, string Stderr);

/// <summary>一個可取消的子行程</summary>
public sealed class RunningProcess
{
    private readonly Lock _gate = new();
    private Process? _process;
    public bool IsCancelled { get; private set; }

    internal void Started(Process p)
    {
        lock (_gate)
        {
            _process = p;
            if (IsCancelled) Kill();
        }
    }

    internal void Finished() { lock (_gate) _process = null; }

    public void Cancel()
    {
        lock (_gate) { IsCancelled = true; Kill(); }
    }

    private void Kill()
    {
        // yt-dlp.exe 會再開子行程（自己與 ffmpeg），要整串一起結束
        try { _process?.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { /* 已經結束 */ }
    }
}

public static class ProcessRunner
{
    /// <summary>執行並等待結束，回傳全部輸出</summary>
    public static Task<ProcessResult> Run(string exe, IEnumerable<string> args) => Stream(exe, args, new RunningProcess(), null);

    /// <summary>執行並逐行回呼輸出（在背景執行緒呼叫）</summary>
    public static async Task<ProcessResult> Stream(string exe, IEnumerable<string> args, RunningProcess handle, Action<string>? onLine)
    {
        if (exe.Length == 0 || !File.Exists(exe)) throw new ToolError(t("err.noYtdlp") + $"\n({exe})");
        var info = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        ToolLocator.Prepare(info);

        using var p = new Process { StartInfo = info };
        // 啟動外部程式可能要等防毒掃描，不能卡住畫面
        await Task.Run(p.Start).ConfigureAwait(false);
        handle.Started(p);
        try
        {
            p.StandardInput.Close();
            var stdout = Read(p.StandardOutput, onLine);
            var stderr = Read(p.StandardError, onLine);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            await p.WaitForExitAsync().ConfigureAwait(false);
            return new ProcessResult(p.ExitCode, stdout.Result, stderr.Result);
        }
        finally { handle.Finished(); }
    }

    /// <summary>切成一行一行（yt-dlp 的進度會用 \r 或 \n，ReadLine 兩種都認得）</summary>
    private static async Task<string> Read(StreamReader r, Action<string>? onLine)
    {
        if (onLine == null) return await r.ReadToEndAsync().ConfigureAwait(false);
        var all = new StringBuilder();
        while (await r.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            all.Append(line).Append('\n');
            if (line.Length > 0) onLine(line);
        }
        return all.ToString();
    }
}
