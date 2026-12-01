using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace GTASwitch;

public partial class Core
{
    public const string RockstarOfficialInstallerUrl =
        "https://gamedownloads.rockstargames.com/public/installer/Rockstar-Games-Launcher.exe";

    static readonly HttpClient RglHttp = new() { Timeout = TimeSpan.FromMinutes(4) };

    /// Собирает все возможные пути к папке «Документы» текущего пользователя
    /// (включая OneDrive\Documents, OneDrive\Документы, перенесённые папки из реестра и стандартный профиль).
    public static List<string> GetCandidateDocumentsDirs()
    {
        var dirs = new List<string>();
        void Add(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                var expanded = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
                if (string.IsNullOrWhiteSpace(expanded)) return;
                var full = Path.GetFullPath(expanded).TrimEnd('\\');
                if (!dirs.Contains(full, StringComparer.OrdinalIgnoreCase))
                    dirs.Add(full);
            }
            catch { }
        }

        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); } catch { }
        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.Personal)); } catch { }
        try
        {
            Add(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "Personal", null) as string);
        }
        catch { }
        try
        {
            Add(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders",
                "Personal", null) as string);
        }
        catch { }

        foreach (var envName in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var od = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(od))
            {
                Add(Path.Combine(od, "Documents"));
                Add(Path.Combine(od, "Документы"));
            }
        }

        var up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(up))
        {
            Add(Path.Combine(up, "Documents"));
            Add(Path.Combine(up, "Документы"));
            Add(Path.Combine(up, "OneDrive", "Documents"));
            Add(Path.Combine(up, "OneDrive", "Документы"));
        }

        return dirs;
    }

    /// Возвращает все реально существующие папки Social Club и кэша Launcher в Документах и AppData/ProgramData.
    /// Сохранения игры (Documents\Rockstar Games\GTA V и GTAV Enhanced) НИКОГДА не включаются!
    public static List<string> FindRockstarCleanupDirs(IEnumerable<string> customDocRoots = null, bool includeAppData = true)
    {
        var result = new List<string>();
        void AddIfExists(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                var full = Path.GetFullPath(p).TrimEnd('\\');
                if (Directory.Exists(full) && !result.Contains(full, StringComparer.OrdinalIgnoreCase))
                    result.Add(full);
            }
            catch { }
        }

        var docRoots = (customDocRoots ?? GetCandidateDocumentsDirs()).ToList();
        foreach (var doc in docRoots)
        {
            AddIfExists(Path.Combine(doc, "Rockstar Games", "Social Club"));
            AddIfExists(Path.Combine(doc, "Rockstar Games", "Launcher"));
        }

        if (includeAppData)
        {
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localApp))
            {
                AddIfExists(Path.Combine(localApp, "Rockstar Games", "Social Club"));
                AddIfExists(Path.Combine(localApp, "Rockstar Games", "Launcher"));
            }

            var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(progData))
            {
                AddIfExists(Path.Combine(progData, "Rockstar Games", "Social Club"));
                AddIfExists(Path.Combine(progData, "Social Club"));
            }
        }

        return result;
    }

    public static readonly string[] PreservedProgramDataLauncherFiles =
    {
        "titles.dat",
        "preqs.dat",
        "recognised_titles.dat",
        "settings_machine.dat",
    };

    public static string GetProgramDataRockstarLauncherDir()
    {
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return string.IsNullOrWhiteSpace(progData) ? "" : Path.Combine(progData, "Rockstar Games", "Launcher");
    }

    public static int BackupRockstarTitlesData(string sourceProgramDataLauncherDir, string backupDir, Action<string> log = null)
    {
        if (string.IsNullOrWhiteSpace(sourceProgramDataLauncherDir) || !Directory.Exists(sourceProgramDataLauncherDir))
            return 0;
        Directory.CreateDirectory(backupDir);
        int count = 0;
        foreach (var name in PreservedProgramDataLauncherFiles)
        {
            var src = Path.Combine(sourceProgramDataLauncherDir, name);
            if (!File.Exists(src)) continue;
            var dst = Path.Combine(backupDir, name);
            File.Copy(src, dst, overwrite: true);
            count++;
        }
        if (count > 0)
            log?.Invoke($"[Фикс 1007] Сохранена резервная копия файлов RGL ({count} шт.): {backupDir}");
        return count;
    }

    public static int RestoreRockstarTitlesData(string backupDir, string targetProgramDataLauncherDir, Action<string> log = null)
    {
        if (string.IsNullOrWhiteSpace(backupDir) || !Directory.Exists(backupDir) || string.IsNullOrWhiteSpace(targetProgramDataLauncherDir))
            return 0;
        Directory.CreateDirectory(targetProgramDataLauncherDir);
        int count = 0;
        foreach (var name in PreservedProgramDataLauncherFiles)
        {
            var src = Path.Combine(backupDir, name);
            if (!File.Exists(src)) continue;
            var dst = Path.Combine(targetProgramDataLauncherDir, name);
            if (File.Exists(dst))
            {
                try { File.SetAttributes(dst, FileAttributes.Normal); } catch { }
            }
            File.Copy(src, dst, overwrite: true);
            count++;
        }
        if (count > 0)
            log?.Invoke($"[Фикс 1007] Восстановлена база установленных игр Rockstar ({string.Join(", ", PreservedProgramDataLauncherFiles.Where(f => File.Exists(Path.Combine(targetProgramDataLauncherDir, f))))}).");
        return count;
    }

    /// Удаляет только папки Social Club и кэш Launcher (не трогая сохранения GTA V и ProgramData\Rockstar Games\Launcher\titles.dat!).
    public static int WipeRockstarCleanupDirs(IEnumerable<string> customDocRoots = null, bool includeAppData = true, Action<string> log = null)
    {
        var targets = FindRockstarCleanupDirs(customDocRoots, includeAppData);
        var protectedProgDataLauncher = "";
        try
        {
            var pdl = GetProgramDataRockstarLauncherDir();
            if (!string.IsNullOrWhiteSpace(pdl))
                protectedProgDataLauncher = Path.GetFullPath(pdl).TrimEnd('\\');
        }
        catch { }

        int removed = 0;
        foreach (var dir in targets)
        {
            var fullDir = Path.GetFullPath(dir).TrimEnd('\\');
            if (!string.IsNullOrEmpty(protectedProgDataLauncher) &&
                fullDir.Equals(protectedProgDataLauncher, StringComparison.OrdinalIgnoreCase))
                continue;

            var leaf = Path.GetFileName(fullDir);
            if (!leaf.Equals("Social Club", StringComparison.OrdinalIgnoreCase) &&
                !leaf.Equals("Launcher", StringComparison.OrdinalIgnoreCase))
                continue;

            if (DeleteDirectoryRobust(dir, log))
                removed++;
        }
        return removed;
    }

    static bool DeleteDirectoryRobust(string dir, Action<string> log = null)
    {
        try
        {
            var di = new DirectoryInfo(dir);
            if (!di.Exists) return false;
            if (di.LinkTarget != null)
            {
                log?.Invoke($"Пропускаю ссылку (junction): {dir}");
                return false;
            }
            foreach (var f in di.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                try { f.Attributes = FileAttributes.Normal; } catch { }
            }
            foreach (var d in di.EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                try { d.Attributes = FileAttributes.Normal; } catch { }
            }
            di.Attributes = FileAttributes.Normal;
            di.Delete(true);
            log?.Invoke($"Удалена папка: {dir}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Не удалось полностью удалить {dir}: {ex.Message}");
            return false;
        }
    }

    public void KillAllRockstarProcessesAndService()
    {
        try
        {
            using var sc = Process.Start(new ProcessStartInfo("sc.exe", "stop \"Rockstar Service\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            sc?.WaitForExit(4000);
        }
        catch { }

        string[] procNames =
        {
            "Launcher",
            "LauncherPatcher",
            "RockstarService",
            "RockstarSteamHelper",
            "RockstarErrorHandler",
            "SocialClubHelper",
            "uninstallRGSCRedistributable",
        };

        for (int pass = 0; pass < 3; pass++)
        {
            bool anyAlive = false;
            foreach (var name in procNames)
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (name.Equals("Launcher", StringComparison.OrdinalIgnoreCase))
                        {
                            string mod = null;
                            try { mod = p.MainModule?.FileName; } catch { }
                            if (mod != null && !mod.Contains("Rockstar", StringComparison.OrdinalIgnoreCase))
                                continue;
                        }
                        anyAlive = true;
                        p.Kill(true);
                    }
                    catch { }
                }
            }
            if (!anyAlive) break;
            Thread.Sleep(600);
        }
    }

    /// Ищет локальный установщик Rockstar-Games-Launcher.exe в кэше GTASwitch или папке Redistributables игры.
    public string FindLocalRockstarInstaller()
    {
        var cachePath = Path.Combine(Root, "cache", "Rockstar-Games-Launcher.exe");
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 40_000_000)
            return cachePath;

        foreach (var ed in Cfg.Editions)
        {
            foreach (var p in new[] { ed.GamePath, ed.SteamPath, ed.EpicPath, ed.RockstarPath })
            {
                var real = RealPath(p);
                if (real == null) continue;
                var candidate = Path.Combine(real, "Redistributables", "Rockstar-Games-Launcher.exe");
                if (File.Exists(candidate) && new FileInfo(candidate).Length > 40_000_000)
                    return candidate;
            }
        }

        foreach (var d in Known.Editions)
        {
            var s = SteamInstallDir(d);
            if (s != null)
            {
                var cand = Path.Combine(s, "Redistributables", "Rockstar-Games-Launcher.exe");
                if (File.Exists(cand) && new FileInfo(cand).Length > 40_000_000)
                    return cand;
            }
            var ep = EpicInstallDir(d);
            if (ep != null)
            {
                var cand = Path.Combine(ep, "Redistributables", "Rockstar-Games-Launcher.exe");
                if (File.Exists(cand) && new FileInfo(cand).Length > 40_000_000)
                    return cand;
            }
        }

        return null;
    }

    async Task<string> ObtainRockstarInstallerAsync(Action<string> progress, CancellationToken ct)
    {
        var cacheDir = Path.Combine(Root, "cache");
        Directory.CreateDirectory(cacheDir);
        var cacheExe = Path.Combine(cacheDir, "Rockstar-Games-Launcher.exe");

        // Если свежий установщик уже скачан за последние 7 дней — используем сразу
        if (File.Exists(cacheExe))
        {
            var fi = new FileInfo(cacheExe);
            if (fi.Length > 50_000_000 && (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalDays < 7)
            {
                Log($"Использую кэшированный установщик Rockstar ({fi.Length >> 20} МБ): {cacheExe}");
                return cacheExe;
            }
        }

        try
        {
            progress?.Invoke("Скачиваю свежий Rockstar Games Launcher с официального сайта Rockstar…");
            var tmp = cacheExe + ".download";
            using var resp = await RglHttp.GetAsync(RockstarOfficialInstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 113_000_000L;

            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buf = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    readTotal += n;
                    int pct = (int)(readTotal * 100 / Math.Max(total, 1));
                    if (pct != lastPct && pct % 5 == 0)
                    {
                        lastPct = pct;
                        progress?.Invoke($"Скачивание Rockstar Launcher: {pct}% ({readTotal >> 20} / {total >> 20} МБ)…");
                    }
                }
            }

            if (new FileInfo(tmp).Length > 40_000_000)
            {
                File.Move(tmp, cacheExe, overwrite: true);
                Log($"Скачан официальный установщик Rockstar Games Launcher ({new FileInfo(cacheExe).Length >> 20} МБ).");
                return cacheExe;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log("Не удалось скачать с CDN Rockstar (" + ex.Message + ") — ищу локальный установщик в папке GTA…");
        }

        var fallback = FindLocalRockstarInstaller();
        if (fallback != null)
        {
            Log("Использую локальный установщик из папки игры: " + fallback);
            return fallback;
        }

        throw new Exception("Не удалось скачать установщик Rockstar Games Launcher и не найден локальный Redistributables\\Rockstar-Games-Launcher.exe.");
    }

    void UninstallRockstarLauncherAndSdk(Action<string> progress)
    {
        DetectRockstarDir();
        var rglDir = Cfg.RockstarLauncherDir;
        if (string.IsNullOrWhiteSpace(rglDir) || !Directory.Exists(rglDir))
            rglDir = @"C:\Program Files\Rockstar Games\Launcher";

        // 1. Деинсталляция Rockstar Games Launcher (синхронный режим NSIS: /S _?=<dir>)
        var uninstLauncher = Path.Combine(rglDir, "uninstall.exe");
        if (File.Exists(uninstLauncher))
        {
            progress?.Invoke("Удаляю Rockstar Games Launcher (тихий режим)…");
            Log("Запуск деинсталлятора RGL: " + uninstLauncher);
            try
            {
                using var p = Process.Start(new ProcessStartInfo(uninstLauncher, $"/S _?={rglDir}")
                {
                    WorkingDirectory = Path.GetTempPath(),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                p?.WaitForExit(60_000);
            }
            catch (Exception ex) { Log("Предупреждение uninstall.exe: " + ex.Message); }
        }

        // 2. Деинсталляция Rockstar Games SDK / Social Club Redistributable
        foreach (var sdkUninst in new[]
        {
            @"C:\Program Files\Rockstar Games\Social Club\uninstallRGSCRedistributable.exe",
            @"C:\Program Files (x86)\Rockstar Games\Social Club\uninstallRGSCRedistributable.exe",
        })
        {
            if (!File.Exists(sdkUninst)) continue;
            var sdkDir = Path.GetDirectoryName(sdkUninst);
            progress?.Invoke("Удаляю Rockstar Social Club SDK…");
            try
            {
                using var p = Process.Start(new ProcessStartInfo(sdkUninst, $"/S _?={sdkDir}")
                {
                    WorkingDirectory = Path.GetTempPath(),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                p?.WaitForExit(45_000);
            }
            catch (Exception ex) { Log("Предупреждение SDK uninstall: " + ex.Message); }
        }

        KillAllRockstarProcessesAndService();
        Thread.Sleep(500);

        // 3. Дочищаем остатки папок лаунчера и Social Club в Program Files (НЕ трогая возможные игры в Rockstar Games!)
        foreach (var dir in new[]
        {
            rglDir,
            @"C:\Program Files\Rockstar Games\Launcher",
            @"C:\Program Files (x86)\Rockstar Games\Launcher",
            @"C:\Program Files\Rockstar Games\Social Club",
            @"C:\Program Files (x86)\Rockstar Games\Social Club",
        }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var leaf = Path.GetFileName(dir.TrimEnd('\\'));
            if (leaf.Equals("Launcher", StringComparison.OrdinalIgnoreCase) ||
                leaf.Equals("Social Club", StringComparison.OrdinalIgnoreCase))
            {
                DeleteDirectoryRobust(dir, Log);
            }
        }
    }

    /// Полный автоматический фикс ошибки 1007 Rockstar:
    /// 1) Закрывает процессы и службу RGL;
    /// 2) Полностью удаляет Rockstar Games Launcher и Social Club SDK;
    /// 3) Удаляет папки Social Club и кэша Launcher в Документах (включая OneDrive) и LocalAppData/ProgramData;
    /// 4) Скачивает (или берёт из кэша/Redistributables) и тихо устанавливает свежий Rockstar Games Launcher заново.
    public async Task FixRockstarError1007Async(bool fullReinstallLauncher, bool openAfterInstall, Action<string> progress = null, CancellationToken ct = default)
    {
        if (GameProcesses().Any())
            throw new Exception("Сначала закрой GTA V перед сбросом Rockstar Games Launcher.");

        progress?.Invoke("1/4 · Останавливаю процессы и службу Rockstar…");
        Log("[Фикс 1007] Останавливаю процессы Rockstar и Social Club…");
        await Task.Run(KillAllRockstarProcessesAndService, ct).ConfigureAwait(false);

        if (!fullReinstallLauncher)
        {
            progress?.Invoke("Удаляю папки Social Club и кэш Launcher…");
            int wipedOnly = await Task.Run(() => WipeRockstarCleanupDirs(log: Log), ct).ConfigureAwait(false);
            Log($"[Фикс 1007] Быстрая очистка Social Club завершена (удалено папок: {wipedOnly}).");
            progress?.Invoke($"✔ Готово! Очищено папок Social Club / Launcher: {wipedOnly}.");
            if (openAfterInstall && File.Exists(RockstarPatcher))
                OpenLauncherSignIn(Platform.Rockstar);
            return;
        }

        var installerPath = await ObtainRockstarInstallerAsync(progress, ct).ConfigureAwait(false);

        var progDataLauncherDir = GetProgramDataRockstarLauncherDir();
        var backupDir = Path.Combine(Root, "cache", "rgl_titles_backup");
        int backedUp = BackupRockstarTitlesData(progDataLauncherDir, backupDir, Log);

        progress?.Invoke("2/4 · Полностью удаляю Rockstar Games Launcher и Social Club SDK…");
        await Task.Run(() => UninstallRockstarLauncherAndSdk(progress), ct).ConfigureAwait(false);

        progress?.Invoke("3/4 · Удаляю папки Social Club в Документах (OneDrive / профиль) и AppData…");
        int wiped = await Task.Run(() => WipeRockstarCleanupDirs(log: Log), ct).ConfigureAwait(false);
        Log($"[Фикс 1007] Очищено пользовательских папок Social Club / Launcher: {wiped}.");

        progress?.Invoke("4/4 · Устанавливаю чистый Rockstar Games Launcher (/s /f)…");
        Log("[Фикс 1007] Запускаю тихую установку: " + installerPath);
        await Task.Run(() =>
        {
            using var proc = Process.Start(new ProcessStartInfo(installerPath, "/s /f")
            {
                WorkingDirectory = Path.GetDirectoryName(installerPath),
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (proc == null)
                throw new Exception("Не удалось запустить установщик Rockstar-Games-Launcher.exe.");
            if (!proc.WaitForExit(180_000))
            {
                try { proc.Kill(true); } catch { }
                throw new Exception("Превышено время ожидания установки Rockstar Games Launcher (3 мин).");
            }
        }, ct).ConfigureAwait(false);

        if (backedUp > 0)
        {
            await Task.Run(() =>
            {
                KillAllRockstarProcessesAndService();
                RestoreRockstarTitlesData(backupDir, progDataLauncherDir, Log);
                DeleteDirectoryRobust(backupDir);
            }, ct).ConfigureAwait(false);
        }

        DetectRockstarDir();
        SaveConfig();

        if (!File.Exists(RockstarPatcher))
        {
            Log("[Фикс 1007] Тихий ключ /s /f не создал LauncherPatcher.exe — открываю установщик в обычном окне.");
            progress?.Invoke("Открываю установщик Rockstar Games Launcher для завершения…");
            Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
            return;
        }

        Log("[Фикс 1007] ✔ Rockstar Games Launcher успешно переустановлен: " + Cfg.RockstarLauncherDir);
        if (openAfterInstall)
        {
            progress?.Invoke("✔ Готово! Открываю свежий Rockstar Games Launcher…");
            OpenLauncherSignIn(Platform.Rockstar);
        }
        else
        {
            progress?.Invoke("✔ Готово! Лаунчер и Social Club чисто переустановлены.");
        }
    }
}
