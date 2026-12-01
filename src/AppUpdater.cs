using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GTASwitch;

public sealed class ReleaseAssetInfo
{
    public string Name { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public long Size { get; set; }
}

public sealed class ReleaseCheckResult
{
    public string TagName { get; set; } = "";
    public string CleanVersion { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public DateTimeOffset? PublishedAt { get; set; }
    public bool IsNewer { get; set; }
    public List<ReleaseAssetInfo> Assets { get; set; } = new();

    public ReleaseAssetInfo GtaSwitchExe =>
        Assets.FirstOrDefault(a => a.Name.Equals("GTASwitch.exe", StringComparison.OrdinalIgnoreCase));

    public ReleaseAssetInfo FarmBotExe =>
        Assets.FirstOrDefault(a =>
            a.Name.Equals("FarmBot ULTRA.exe", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Equals("FarmBot.ULTRA.exe", StringComparison.OrdinalIgnoreCase));

    public ReleaseAssetInfo FarmBotPatchZip =>
        Assets.FirstOrDefault(a => a.Name.Equals("FarmBot_Patch.zip", StringComparison.OrdinalIgnoreCase));

    public ReleaseAssetInfo PackZip =>
        Assets.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            !a.Name.Equals("FarmBot_Patch.zip", StringComparison.OrdinalIgnoreCase));
}

public static class AppUpdater
{
    public const string CurrentVersion = "1.2.6";
    public const string MinFarmBotEngineVersion = "1.2.3";
    public const string DefaultGitHubRepo = "Ahorayne/GTASwitch";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024)
            return $"{bytes} Б";
        if (bytes < 1024 * 1024)
            return $"{(bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture)} КБ";
        return $"{(bytes / 1024.0 / 1024.0).ToString("0.00", CultureInfo.InvariantCulture)} МБ";
    }

    public static string GetInstalledFarmBotEngineVersion(string rootDir)
    {
        try
        {
            var p = Path.Combine(rootDir, "farmbot_patch", "engine.ver");
            return File.Exists(p) ? (File.ReadAllText(p, Encoding.UTF8) ?? "").Trim() : "";
        }
        catch
        {
            return "";
        }
    }

    public static bool NeedsFullFarmBotEngine(string rootDir, ReleaseCheckResult release)
    {
        var botPath = Path.Combine(rootDir, "FarmBot ULTRA.exe");
        if (!File.Exists(botPath)) return true;
        if (release == null) return false;

        if (release.FarmBotPatchZip != null)
        {
            var installedVer = ParseVersionSafe(GetInstalledFarmBotEngineVersion(rootDir));
            if (installedVer >= ParseVersionSafe(MinFarmBotEngineVersion))
                return false;

            if (release.FarmBotExe != null && release.FarmBotExe.Size > 0 && new FileInfo(botPath).Length == release.FarmBotExe.Size)
                return false;

            return true;
        }

        if (release.FarmBotExe != null && release.FarmBotExe.Size > 0)
            return new FileInfo(botPath).Length != release.FarmBotExe.Size;

        return false;
    }

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"GTASwitch/{CurrentVersion}");
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return c;
    }

    public static string NormalizeRepo(string raw)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return DefaultGitHubRepo;
        var m = Regex.Match(s, @"github\.com/([^/\s]+)/([^/\s#?]+)", RegexOptions.IgnoreCase);
        if (m.Success)
            return $"{m.Groups[1].Value}/{Regex.Replace(m.Groups[2].Value, @"\.git$", "", RegexOptions.IgnoreCase)}";
        if (Regex.IsMatch(s, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
            return s;
        return DefaultGitHubRepo;
    }

    public static Version ParseVersionSafe(string tagOrVer)
    {
        var s = (tagOrVer ?? "").Trim().TrimStart('v', 'V');
        var m = Regex.Match(s, @"^(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
        if (!m.Success) return new Version(0, 0, 0);
        int major = int.Parse(m.Groups[1].Value);
        int minor = int.Parse(m.Groups[2].Value);
        int build = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        int rev = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
        return m.Groups[4].Success ? new Version(major, minor, build, rev) : new Version(major, minor, build);
    }

    public static void CleanupOldExecutable(string rootDir)
    {
        try
        {
            foreach (var name in new[] { "GTASwitch.prev.exe", "GTASwitch.exe.new", "update_apply.cmd" })
            {
                var p = Path.Combine(rootDir, name);
                if (File.Exists(p))
                {
                    try { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); } catch { }
                }
            }
        }
        catch { }
    }

    public static async Task<ReleaseCheckResult> CheckLatestReleaseAsync(string repoRaw, CancellationToken ct = default)
    {
        var repo = NormalizeRepo(repoRaw);
        var url = $"https://api.github.com/repos/{repo}/releases/latest";

        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if ((int)resp.StatusCode == 404)
            throw new Exception($"Релизы в репозитории {repo} пока не опубликованы (404).");
        if (!resp.IsSuccessStatusCode)
            throw new Exception($"GitHub API HTTP {(int)resp.StatusCode}: {(body.Length > 180 ? body[..180] : body)}");

        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;

        var tag = r.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() ?? "" : "";
        var cleanVer = tag.Trim().TrimStart('v', 'V');
        var title = r.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? tag : tag;
        var notes = r.TryGetProperty("body", out var bEl) ? bEl.GetString() ?? "" : "";
        var htmlUrl = r.TryGetProperty("html_url", out var hEl) ? hEl.GetString() ?? "" : "";
        DateTimeOffset? pub = null;
        if (r.TryGetProperty("published_at", out var pEl) && pEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pEl.GetString(), out var dt))
            pub = dt;

        var assets = new List<ReleaseAssetInfo>();
        if (r.TryGetProperty("assets", out var aArr) && aArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in aArr.EnumerateArray())
            {
                var aname = item.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                var durl = item.TryGetProperty("browser_download_url", out var du) ? du.GetString() ?? "" : "";
                var sz = item.TryGetProperty("size", out var sEl) && sEl.ValueKind == JsonValueKind.Number ? sEl.GetInt64() : 0;
                if (!string.IsNullOrEmpty(aname) && !string.IsNullOrEmpty(durl))
                    assets.Add(new ReleaseAssetInfo { Name = aname, DownloadUrl = durl, Size = sz });
            }
        }

        var remoteV = ParseVersionSafe(tag);
        var localV = ParseVersionSafe(CurrentVersion);

        return new ReleaseCheckResult
        {
            TagName = tag,
            CleanVersion = string.IsNullOrEmpty(cleanVer) ? tag : cleanVer,
            Title = title,
            Body = notes,
            HtmlUrl = htmlUrl,
            PublishedAt = pub,
            IsNewer = remoteV > localV,
            Assets = assets,
        };
    }

    static async Task DownloadFileAsync(string url, string destPath, long expectedSize, string label, Action<string> progress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? expectedSize;

        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        var buf = new byte[65536];
        long read = 0;
        int lastPct = -1;
        int n;
        while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            read += n;
            if (total > 0)
            {
                int pct = (int)(read * 100 / total);
                if (pct != lastPct && (pct % 5 == 0 || pct == 100))
                {
                    lastPct = pct;
                    progress?.Invoke($"Скачивание {label}: {pct}% ({FormatBytes(read)} / {FormatBytes(total)})…");
                }
            }
        }
    }

    static void ValidatePeExecutable(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < 100_000)
            throw new Exception($"Скачанный файл повреждён или слишком мал ({fi.Length} байт).");

        Span<byte> hdr = stackalloc byte[2];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fs.Read(hdr) < 2 || hdr[0] != (byte)'M' || hdr[1] != (byte)'Z')
            throw new Exception("Скачанный файл не является корректным EXE-приложением Windows.");
    }

    /// Скачивает свежую версию с GitHub Release (GTASwitch.exe и при необходимости FarmBot ULTRA.exe),
    /// атомарно подменяет текущий EXE (не трогая config.json / orders_local.json / profiles!) и перезапускает программу.
    public static async Task DownloadAndInstallUpdateAsync(
        ReleaseCheckResult release,
        string rootDir,
        string currentExePath,
        bool includeFarmBot,
        Action<string> progress,
        CancellationToken ct = default)
    {
        if (release == null) throw new ArgumentNullException(nameof(release));
        Directory.CreateDirectory(rootDir);

        var exeAsset = release.GtaSwitchExe;
        var botAsset = release.FarmBotExe;
        var zipAsset = release.PackZip;

        if (exeAsset == null && zipAsset == null)
            throw new Exception("В релизе на GitHub не найден файл GTASwitch.exe или архив обновления.");

        var stagedSwitch = Path.Combine(rootDir, "GTASwitch.exe.new");
        var stagedBot = Path.Combine(rootDir, "FarmBot ULTRA.exe.new");

        // 1. Скачиваем отдельно GTASwitch.exe (~600 КБ), либо достаём из архива если загружен только zip
        if (exeAsset != null)
        {
            progress?.Invoke("Скачиваю обновлённый GTASwitch.exe…");
            await DownloadFileAsync(exeAsset.DownloadUrl, stagedSwitch, exeAsset.Size, "GTASwitch.exe", progress, ct).ConfigureAwait(false);
            ValidatePeExecutable(stagedSwitch);

            if (includeFarmBot)
            {
                if (botAsset != null)
                {
                    progress?.Invoke("Скачиваю обновлённый FarmBot ULTRA.exe…");
                    await DownloadFileAsync(botAsset.DownloadUrl, stagedBot, botAsset.Size, "FarmBot ULTRA.exe", progress, ct).ConfigureAwait(false);
                    ValidatePeExecutable(stagedBot);
                }
                else if (zipAsset != null)
                {
                    var tmpZip = Path.Combine(rootDir, "update_pack.tmp.zip");
                    try
                    {
                        await DownloadFileAsync(zipAsset.DownloadUrl, tmpZip, zipAsset.Size, zipAsset.Name, progress, ct).ConfigureAwait(false);
                        using var za = ZipFile.OpenRead(tmpZip);
                        var botEntry = za.Entries.FirstOrDefault(e => e.Name.Equals("FarmBot ULTRA.exe", StringComparison.OrdinalIgnoreCase));
                        if (botEntry != null)
                        {
                            botEntry.ExtractToFile(stagedBot, overwrite: true);
                            ValidatePeExecutable(stagedBot);
                        }
                    }
                    finally
                    {
                        try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                    }
                }
            }
        }
        else if (zipAsset != null)
        {
            var tmpZip = Path.Combine(rootDir, "update_pack.tmp.zip");
            try
            {
                await DownloadFileAsync(zipAsset.DownloadUrl, tmpZip, zipAsset.Size, zipAsset.Name, progress, ct).ConfigureAwait(false);
                progress?.Invoke("Распаковываю обновление…");
                using var za = ZipFile.OpenRead(tmpZip);
                var swEntry = za.Entries.FirstOrDefault(e => e.Name.Equals("GTASwitch.exe", StringComparison.OrdinalIgnoreCase))
                              ?? throw new Exception("В архиве релиза не найден GTASwitch.exe.");
                swEntry.ExtractToFile(stagedSwitch, overwrite: true);
                ValidatePeExecutable(stagedSwitch);

                if (includeFarmBot)
                {
                    var botEntry = za.Entries.FirstOrDefault(e => e.Name.Equals("FarmBot ULTRA.exe", StringComparison.OrdinalIgnoreCase));
                    if (botEntry != null)
                    {
                        botEntry.ExtractToFile(stagedBot, overwrite: true);
                        ValidatePeExecutable(stagedBot);
                    }
                }
            }
            finally
            {
                try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
            }
        }

        // 2. Обновляем FarmBot ULTRA.exe если он был скачан
        var targetBot = Path.Combine(rootDir, "FarmBot ULTRA.exe");
        var patchDir = Path.Combine(rootDir, "farmbot_patch");
        if (File.Exists(stagedBot))
        {
            foreach (var p in Process.GetProcessesByName("FarmBot ULTRA"))
            {
                try { p.Kill(true); p.WaitForExit(3000); } catch { }
            }
            File.Move(stagedBot, targetBot, overwrite: true);
            Directory.CreateDirectory(patchDir);
            File.WriteAllText(Path.Combine(patchDir, "engine.ver"), release.CleanVersion, new UTF8Encoding(false));
        }
        else if (File.Exists(targetBot) && release.FarmBotExe != null && release.FarmBotExe.Size > 0 && new FileInfo(targetBot).Length == release.FarmBotExe.Size)
        {
            var curEngine = ParseVersionSafe(GetInstalledFarmBotEngineVersion(rootDir));
            if (curEngine < ParseVersionSafe(MinFarmBotEngineVersion))
            {
                Directory.CreateDirectory(patchDir);
                File.WriteAllText(Path.Combine(patchDir, "engine.ver"), release.CleanVersion, new UTF8Encoding(false));
            }
        }

        // 2b. Докачиваем лёгкий патч скриптов (~20 КБ), если он есть в релизе и установлен движок
        if (release.FarmBotPatchZip != null && File.Exists(targetBot))
        {
            var tmpPatchZip = Path.Combine(rootDir, "farmbot_patch.tmp.zip");
            try
            {
                progress?.Invoke($"Скачиваю лёгкий патч FarmBot ({FormatBytes(release.FarmBotPatchZip.Size)})…");
                await DownloadFileAsync(release.FarmBotPatchZip.DownloadUrl, tmpPatchZip, release.FarmBotPatchZip.Size, "FarmBot_Patch.zip", progress, ct).ConfigureAwait(false);

                foreach (var p in Process.GetProcessesByName("FarmBot ULTRA"))
                {
                    try { p.Kill(true); p.WaitForExit(3000); } catch { }
                }

                Directory.CreateDirectory(patchDir);
                var patchRootFull = Path.GetFullPath(patchDir);
                if (!patchRootFull.EndsWith(Path.DirectorySeparatorChar))
                    patchRootFull += Path.DirectorySeparatorChar;

                using (var za = ZipFile.OpenRead(tmpPatchZip))
                {
                    foreach (var entry in za.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        var destPath = Path.GetFullPath(Path.Combine(patchDir, entry.FullName));
                        if (!destPath.StartsWith(patchRootFull, StringComparison.OrdinalIgnoreCase))
                            throw new Exception($"Небезопасный путь в архиве патча: {entry.FullName}");
                        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                }
                File.WriteAllText(Path.Combine(patchDir, "patch.ver"), release.CleanVersion, new UTF8Encoding(false));
            }
            finally
            {
                try { if (File.Exists(tmpPatchZip)) File.Delete(tmpPatchZip); } catch { }
            }
        }

        // 3. Атомарно заменяем запущенный GTASwitch.exe (NTFS позволяет переименовать запущенный EXE!)
        progress?.Invoke("Применяю обновление и перезапускаю программу…");
        var targetExe = string.IsNullOrWhiteSpace(currentExePath) || Path.GetFileName(currentExePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(rootDir, "GTASwitch.exe")
            : currentExePath;
        var prevExe = Path.Combine(Path.GetDirectoryName(targetExe) ?? rootDir, "GTASwitch.prev.exe");

        try
        {
            if (File.Exists(prevExe))
            {
                File.SetAttributes(prevExe, FileAttributes.Normal);
                File.Delete(prevExe);
            }
        }
        catch { }

        bool swappedInPlace = false;
        try
        {
            if (File.Exists(targetExe))
                File.Move(targetExe, prevExe, overwrite: true);
            File.Move(stagedSwitch, targetExe, overwrite: true);
            swappedInPlace = true;
        }
        catch { }

        if (swappedInPlace)
        {
            Process.Start(new ProcessStartInfo(targetExe)
            {
                WorkingDirectory = Path.GetDirectoryName(targetExe) ?? rootDir,
                UseShellExecute = true,
            });
            return;
        }

        // Резервный способ через короткий .cmd-скрипт, если файл удерживался антивирусом
        var cmdPath = Path.Combine(rootDir, "update_apply.cmd");
        var script =
            "@echo off\r\n" +
            "chcp 65001 > nul\r\n" +
            "ping 127.0.0.1 -n 3 > nul\r\n" +
            $"move /y \"{stagedSwitch}\" \"{targetExe}\" > nul\r\n" +
            $"start \"\" \"{targetExe}\"\r\n" +
            "del \"%~f0\"\r\n";
        File.WriteAllText(cmdPath, script, new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmdPath}\"")
        {
            WorkingDirectory = rootDir,
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
