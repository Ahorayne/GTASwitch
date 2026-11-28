using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GTASwitch;

public record EditionDef(string Id, string Name, string SteamAppId, string EpicAppName, string RockstarFolder, string EpicFolder, string Exe);

public static class Known
{
    public static readonly EditionDef[] Editions =
    {
        new("enhanced", "GTA V Enhanced", "3240220", "8769e24080ea413b8ebca3f1b8c50951", "Grand Theft Auto V Enhanced", "GTAVEnhanced", "GTA5_Enhanced.exe"),
        new("legacy", "GTA V Legacy", "271590", "9d2d0eb64d5c44529cece33fe2a46482", "Grand Theft Auto V Legacy", "GTAV", "GTA5.exe"),
    };
    public static EditionDef Get(string id) => Editions.First(d => d.Id == id);

    /// Файлы, которыми отличаются лаунчеры.
    public static readonly string[] SwapCandidates = { "title.rgl", "versioninfo.txt", "index.bin" };
    /// Папки, где различия между копиями нормальны (античит обновляется сам, установщики, служебное Epic).
    public static readonly string[] IgnoredDirs = { "BattlEye", "Redistributables", ".egstore" };
}

/// Найденная на диске копия игры.
public class FoundInstall
{
    public Platform Platform { get; set; }
    public string Path { get; set; }
    public string Real => Core.RealPath(Path);
    public string Version => Core.ExeVersion(Path, Def);
    public EditionDef Def { get; set; }
    public bool Manual { get; set; }
}

/// Идёт настройка одного лаунчера (между «Подготовить» и «Сохранить профиль»).
public class SetupSession
{
    public Edition E { get; set; }
    public Platform P { get; set; }
    public string Parent { get; set; }
    public Dictionary<string, byte[]> Baseline { get; } = new();
}

public partial class Core
{
    // ================= поиск =================

    public void DetectRockstarDir()
    {
        try
        {
            var candidates = new[]
            {
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Rockstar Games\Launcher", "InstallFolder", null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Rockstar Games Launcher", "InstallLocation", null) as string,
                @"C:\Program Files\Rockstar Games\Launcher",
                @"C:\Program Files (x86)\Rockstar Games\Launcher",
            };
            foreach (var dir in candidates)
            {
                if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "LauncherPatcher.exe")))
                {
                    Cfg.RockstarLauncherDir = dir;
                    return;
                }
            }
        }
        catch { }
    }

    public bool RockstarInstalled => File.Exists(RockstarPatcher);
    public bool SteamInstalled => SteamExe != null && File.Exists(SteamExe);

    public static string ExeVersion(string dir, EditionDef d)
    {
        try { return FileVersionInfo.GetVersionInfo(Path.Combine(dir, d.Exe)).FileVersion; } catch { return null; }
    }

    static bool LooksLikeGame(string dir, EditionDef d) =>
        dir != null && File.Exists(Path.Combine(dir, d.Exe)) && File.Exists(Path.Combine(dir, "title.rgl"));

    public List<string> SteamLibraries()
    {
        var r = new List<string>();
        try
        {
            var root = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (root == null) return r;
            root = Path.GetFullPath(root);
            r.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    r.Add(Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\")));
        }
        catch { }
        return r.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// Steam-путь игры по appmanifest (или null).
    public string SteamInstallDir(EditionDef d)
    {
        foreach (var lib in SteamLibraries())
        {
            var acf = Path.Combine(lib, "steamapps", $"appmanifest_{d.SteamAppId}.acf");
            if (!File.Exists(acf)) continue;
            var m = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"");
            if (m.Success) return Path.Combine(lib, "steamapps", "common", m.Groups[1].Value);
        }
        return null;
    }

    public string EpicInstallDir(EditionDef d)
    {
        var (found, _, loc) = EpicState(new Edition { EpicAppName = d.EpicAppName });
        return found ? loc : null;
    }

    /// Все копии редакции на компьютере: Steam, Epic, Rockstar (по типичным папкам).
    public List<FoundInstall> DetectInstalls(EditionDef d)
    {
        var r = new List<FoundInstall>();
        var s = SteamInstallDir(d);
        if (LooksLikeGame(RealPath(s), d)) r.Add(new FoundInstall { Platform = Platform.Steam, Path = s, Def = d });
        var ep = EpicInstallDir(d);
        if (LooksLikeGame(RealPath(ep), d)) r.Add(new FoundInstall { Platform = Platform.Epic, Path = ep, Def = d });

        var names = d.Id == "legacy" ? new[] { d.RockstarFolder, "Grand Theft Auto V" } : new[] { d.RockstarFolder };
        foreach (var drv in DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType == DriveType.Fixed))
            foreach (var parent in new[] { @"Program Files\Rockstar Games", @"Program Files (x86)\Rockstar Games", "Rockstar Games", @"Games\Rockstar Games" })
                foreach (var n in names)
                {
                    var dir = Path.Combine(drv.Name, parent, n);
                    if (LooksLikeGame(RealPath(dir), d) && File.Exists(Path.Combine(dir, "index.bin")) &&
                        !r.Any(x => SamePath(x.Path, dir)))
                        r.Add(new FoundInstall { Platform = Platform.Rockstar, Path = dir, Def = d });
                }
        return r;
    }

    // ================= основная папка =================

    public Edition SetupEdition(EditionDef d, FoundInstall baseCopy, List<FoundInstall> all)
    {
        if (GetEdition(d.Id) != null) throw new Exception($"{d.Name} уже настроена.");
        var real = baseCopy.Real ?? throw new Exception("Папка не найдена: " + baseCopy.Path);
        var e = new Edition
        {
            Id = d.Id, Name = d.Name, SteamAppId = d.SteamAppId, EpicAppName = d.EpicAppName,
            GamePath = baseCopy.Path, BasePlatform = baseCopy.Platform.ToString(),
        };
        foreach (var f in all.Append(baseCopy).Where(f => SamePath(f.Real, real)))
            SetLauncherPath(e, f.Platform, f.Path);

        if (!HasProfile(e, baseCopy.Platform)) SaveProfileFrom(e, baseCopy.Platform, e.GamePath, onlyChanged: null);
        Cfg.Editions.Add(e);
        Cfg.Editions.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
        SaveConfig();
        Log($"{e.Name}: основная папка — {e.GamePath} (файлы {e.BasePlatform}).");
        return e;
    }

    static void SetLauncherPath(Edition e, Platform p, string path)
    {
        if (p == Platform.Steam) e.SteamPath = path;
        else if (p == Platform.Epic) e.EpicPath = path;
        else e.RockstarPath = path;
    }

    public static string LauncherPath(Edition e, Platform p) => p switch { Platform.Steam => e.SteamPath, Platform.Epic => e.EpicPath, _ => e.RockstarPath };

    public Platform BaseOf(Edition e) => Enum.TryParse<Platform>(e.BasePlatform, out var p) ? p : Platform.Steam;

    /// Сохраняет профиль p из файлов папки dir. onlyChanged != null — брать versioninfo/index.bin только если они изменились.
    void SaveProfileFrom(Edition e, Platform p, string dir, ICollection<string> onlyChanged)
    {
        var title = Path.Combine(dir, "title.rgl");
        if (!File.Exists(title)) throw new Exception("В папке нет title.rgl: " + dir);
        foreach (var other in Enum.GetValues<Platform>().Where(o => o != p && HasProfile(e, o)))
            if (SameFile(title, ProfileFile(e, other, "title.rgl")))
                throw new Exception($"title.rgl в {dir} совпадает с профилем {other} — это не файлы {p}. Профиль не сохранён.");

        var list = new List<string> { "title.rgl" };
        if (File.Exists(Path.Combine(dir, "versioninfo.txt")) && (onlyChanged == null || onlyChanged.Contains("versioninfo.txt"))) list.Add("versioninfo.txt");
        if (p == Platform.Rockstar && File.Exists(Path.Combine(dir, "index.bin")) && (onlyChanged == null || onlyChanged.Contains("index.bin"))) list.Add("index.bin");

        if (HasProfile(e, p)) BackupProfile(e, p);
        var pd = ProfileDir(e, p);
        Directory.CreateDirectory(Path.Combine(pd, "files"));
        foreach (var f in list)
        {
            var dst = ProfileFile(e, p, f);
            if (File.Exists(dst)) File.SetAttributes(dst, FileAttributes.Normal);
            File.Copy(Path.Combine(dir, f), dst, true);
        }
        File.WriteAllLines(Path.Combine(pd, "swap.txt"), list);
        LockProfiles();
        Log($"{e.Name}: сохранён профиль {p} ({string.Join(", ", list)}).");
    }

    // ================= объединение лишних копий =================

    public class MergeInfo { public bool Ok; public string Message; public long CopySize; public long ExtrasSize; }

    /// Можно ли превратить вторую копию в ссылку на основную (без потери файлов лаунчера).
    public MergeInfo MergeCheck(Edition e, FoundInstall f)
    {
        var d = Known.Get(e.Id);
        var mi = new MergeInfo();
        var src = f.Real; var dst = RealPath(e.GamePath);
        if (src == null || dst == null) { mi.Message = "Папка не найдена."; return mi; }
        if (SamePath(src, dst)) { mi.Message = "Это и есть основная папка."; return mi; }
        string v1 = ExeVersion(src, d), v2 = ExeVersion(dst, d);
        if (v1 != v2) { mi.Message = $"Версии разные: в копии {v1}, в основной папке {v2}. Сначала обнови обе в своих лаунчерах."; return mi; }

        var mismatch = new List<string>();
        foreach (var fi in new DirectoryInfo(src).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            var rel = Path.GetRelativePath(src, fi.FullName);
            mi.CopySize += fi.Length;
            if (Known.SwapCandidates.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
            var other = new FileInfo(Path.Combine(dst, rel));
            if (!other.Exists) { mi.ExtrasSize += fi.Length; continue; }
            if (other.Length != fi.Length && !Known.IgnoredDirs.Any(x => rel.StartsWith(x + "\\", StringComparison.OrdinalIgnoreCase)))
                mismatch.Add(rel);
        }
        if (mismatch.Any()) { mi.Message = $"Файлы игры в копиях различаются ({mismatch.Count} шт., напр. {mismatch[0]}). Проверь файлы в обоих лаунчерах и попробуй снова."; return mi; }
        if (mi.ExtrasSize > 3L << 30) { mi.Message = $"В копии {mi.ExtrasSize >> 30} ГБ файлов, которых нет в основной папке. Это подозрительно — объединять автоматически не буду."; return mi; }
        mi.Ok = true;
        mi.Message = $"Можно объединить: освободится ~{mi.CopySize >> 30} ГБ.";
        return mi;
    }

    /// Снимает профиль с копии, переносит её уникальные файлы в основную папку и заменяет копию ссылкой.
    public void MergeCopy(Edition e, FoundInstall f)
    {
        var mi = MergeCheck(e, f);
        if (!mi.Ok) throw new Exception(mi.Message);
        if (GameProcesses().Any()) throw new Exception("Закрой игру.");
        if (!SkipLauncherCheck) CloseLaunchers(RunningLaunchers());
        var src = f.Real; var dst = RealPath(e.GamePath);

        if (!HasProfile(e, f.Platform)) SaveProfileFrom(e, f.Platform, src, onlyChanged: null);

        // файлы, которых нет в основной папке (DLL лаунчера, .egstore и т.п.)
        foreach (var fi in new DirectoryInfo(src).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            var rel = Path.GetRelativePath(src, fi.FullName);
            if (Known.SwapCandidates.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
            var to = Path.Combine(dst, rel);
            if (File.Exists(to)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            fi.CopyTo(to);
        }

        var linkPath = Path.GetFullPath(f.Path);
        if (new DirectoryInfo(linkPath).LinkTarget != null) throw new Exception("Копия уже является ссылкой.");
        Log($"Удаляю копию {linkPath} ({mi.CopySize >> 30} ГБ)...");
        DeleteRealDir(linkPath);
        MakeJunction(linkPath, e.GamePath);
        SetLauncherPath(e, f.Platform, linkPath);
        SaveConfig();
        Switch(e, BaseOf(e));
        Log($"{e.Name}: копия {f.Platform} объединена. Освобождено ~{mi.CopySize >> 30} ГБ.");
    }

    // ================= пошаговая настройка лаунчера =================

    string PickParent(Edition e, string sub)
    {
        long need = DirSize(RealPath(e.GamePath)) + (3L << 30);
        var gameRoot = Path.GetPathRoot(RealPath(e.GamePath));
        var drives = DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType == DriveType.Fixed).ToList();
        var ok = drives.Where(x => x.AvailableFreeSpace >= need)
            .OrderByDescending(x => string.Equals(x.Name, gameRoot, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => x.AvailableFreeSpace).FirstOrDefault();
        if (ok == null)
            throw new Exception($"Лаунчеры проверяют свободное место так, будто качают игру заново: нужен диск, где свободно хотя бы {need >> 30} ГБ " +
                                $"(реально место не займётся). Сейчас: {string.Join(", ", drives.Select(x => $"{x.Name} {x.AvailableFreeSpace >> 30} ГБ"))}. Освободи место временно и попробуй снова.");
        return Path.Combine(ok.Name, "GTASwitch Links", sub);
    }

    public SetupSession PrepareLauncher(Edition e, Platform p)
    {
        var bp = BaseOf(e);
        if (p == bp) throw new Exception($"{p} — основной лаунчер, его настраивать не нужно.");
        if (HasProfile(e, p) && LinkOk(LauncherPath(e, p), e)) throw new Exception($"{p} уже настроен. Пересохранить профиль можно на вкладке «Профили».");
        if (GameProcesses().Any()) throw new Exception("Закрой игру.");
        if (!HasProfile(e, bp)) throw new Exception("Нет профиля основного лаунчера.");
        if (p == Platform.Rockstar && !RockstarInstalled) throw new Exception("Rockstar Games Launcher не установлен.");
        if (p == Platform.Epic && !EpicInstalled) throw new Exception("Epic Games Launcher не установлен.");
        if (p == Platform.Steam && !SteamInstalled) throw new Exception("Steam не установлен.");

        if (!SkipLauncherCheck) CloseLaunchers(RunningLaunchers());
        Switch(e, bp);

        var s = new SetupSession { E = e, P = p };
        foreach (var f in Known.SwapCandidates)
        {
            var path = Path.Combine(e.GamePath, f);
            s.Baseline[f] = File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        var d = Known.Get(e.Id);
        switch (p)
        {
            case Platform.Rockstar:
                s.Parent = PickParent(e, "Rockstar");
                Directory.CreateDirectory(s.Parent);
                var link = Path.Combine(s.Parent, d.RockstarFolder);
                if (!Directory.Exists(link)) MakeJunction(link, e.GamePath);
                else if (!LinkOk(link, e)) throw new Exception($"{link} уже существует и ведёт не туда. Удали эту папку вручную.");
                e.RockstarPath = link;
                break;
            case Platform.Epic:
                s.Parent = PickParent(e, "Epic");
                Directory.CreateDirectory(s.Parent);
                break;
            case Platform.Steam:
                long need = DirSize(RealPath(e.GamePath)) + (3L << 30);
                s.Parent = SteamLibraries().FirstOrDefault(l => new DriveInfo(Path.GetPathRoot(l)).AvailableFreeSpace >= need)
                           ?? Path.Combine(Path.GetPathRoot(PickParent(e, "x")), "SteamLibrary");
                break;
        }
        SaveConfig();
        Log($"{e.Name}: начата настройка {p}. Папка для лаунчера: {s.Parent}");
        return s;
    }

    /// Папки, которые лаунчер создал сам (= начал качать с нуля) и которые надо заменить ссылкой.
    public List<string> LauncherCreatedDirs(SetupSession s)
    {
        var r = new List<string>();
        var e = s.E; var d = Known.Get(e.Id);
        switch (s.P)
        {
            case Platform.Rockstar:
                if (Directory.Exists(s.Parent))
                    r.AddRange(new DirectoryInfo(s.Parent).GetDirectories().Where(x => x.LinkTarget == null).Select(x => x.FullName));
                break;
            case Platform.Epic:
                var ep = EpicInstallDir(d);
                if (ep != null && Directory.Exists(ep) && new DirectoryInfo(ep).LinkTarget == null && !LinkOk(ep, e)) r.Add(ep);
                break;
            case Platform.Steam:
                var sp = SteamInstallDir(d);
                if (sp != null && Directory.Exists(sp) && new DirectoryInfo(sp).LinkTarget == null && !LinkOk(sp, e)) r.Add(sp);
                break;
        }
        return r;
    }

    public List<string> ChangedSinceBaseline(SetupSession s) =>
        s.Baseline.Where(kv =>
        {
            var path = Path.Combine(s.E.GamePath, kv.Key);
            var now = File.Exists(path) ? File.ReadAllBytes(path) : null;
            return now == null ? kv.Value != null : kv.Value == null || !now.AsSpan().SequenceEqual(kv.Value);
        }).Select(kv => kv.Key).ToList();

    public (Level level, string text, bool needFix) SetupStatus(SetupSession s)
    {
        var created = LauncherCreatedDirs(s);
        if (created.Any())
            return (Level.Error, $"{s.P} создал свою папку и качает игру заново: {created[0]}. Поставь загрузку на паузу, закрой лаунчер и нажми «Исправить».", true);
        if (s.P == Platform.Epic)
        {
            var (found, incomplete, loc) = EpicState(s.E);
            if (found && incomplete && LinkOk(loc, s.E)) return (Level.Info, "Epic проверяет файлы… дождись 100%.", false);
        }
        var ch = ChangedSinceBaseline(s);
        if (ch.Contains("title.rgl"))
            return (Level.Ok, $"{s.P} записал свои файлы ({string.Join(", ", ch)}). Когда проверка дойдёт до конца — жми «Проверка закончилась».", false);
        return (Level.Info, "Жду действий в лаунчере…", false);
    }

    public void FixLauncherFolder(SetupSession s)
    {
        if (GameProcesses().Any()) throw new Exception("Закрой игру.");
        if (!SkipLauncherCheck) CloseLaunchers(RunningLaunchers());
        var e = s.E;
        var dirs = LauncherCreatedDirs(s);
        if (!dirs.Any()) throw new Exception("Не вижу папки, которую создал лаунчер. Если он ещё не начал установку — начни её и сразу поставь на паузу.");
        foreach (var dir in dirs)
        {
            var full = Path.GetFullPath(dir);
            if (s.P != Platform.Steam && !full.StartsWith(Path.GetFullPath(s.Parent) + "\\", StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Лаунчер ставит игру в {full}, а не в {s.Parent}. Отмени установку в лаунчере и укажи папку {s.Parent}.");
            var egs = Path.Combine(full, ".egstore");
            if (Directory.Exists(egs))
            {
                var to = Path.Combine(e.GamePath, ".egstore");
                if (Directory.Exists(to)) Directory.Move(to, to + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                CopyDir(egs, to);
            }
            Log($"Удаляю недокачанную папку {full}...");
            DeleteRealDir(full);
            MakeJunction(full, e.GamePath);
            SetLauncherPath(e, s.P, full);
            Log($"{full} теперь ведёт на {e.GamePath}.");
        }
        SaveConfig();
    }

    static void CopyDir(string src, string dst)
    {
        foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dst, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(f, to, true);
        }
    }

    public void FinishLauncher(SetupSession s)
    {
        var e = s.E; var d = Known.Get(e.Id);
        if (GameProcesses().Any()) throw new Exception("Закрой игру.");
        if (LauncherCreatedDirs(s).Any()) throw new Exception("Лаунчер всё ещё смотрит в свою папку — сначала «Исправить».");
        switch (s.P)
        {
            case Platform.Epic:
                var (found, incomplete, loc) = EpicState(e);
                if (!found) throw new Exception("Epic не знает об установке — начни установку в Epic.");
                if (incomplete) throw new Exception("Epic ещё не закончил (установка не завершена). Дождись 100%.");
                if (!LinkOk(loc, e)) throw new Exception($"Epic смотрит в {loc}, а не в папку игры.");
                e.EpicPath = loc;
                break;
            case Platform.Steam:
                var sp = SteamInstallDir(d);
                if (!LinkOk(sp, e)) throw new Exception("Steam смотрит не в папку игры — нажми «Исправить».");
                e.SteamPath = sp;
                if (SteamState(e) != "4") throw new Exception("Steam ещё не закончил проверку/загрузку.");
                break;
            case Platform.Rockstar:
                if (!LinkOk(e.RockstarPath, e)) throw new Exception("Ссылка для Rockstar сломана.");
                break;
        }
        var changed = ChangedSinceBaseline(s);
        if (!changed.Contains("title.rgl"))
            throw new Exception($"title.rgl не изменился — {s.P} ещё не проверил файлы этой папки. Дождись конца проверки.");
        if (!SkipLauncherCheck) CloseLaunchers(RunningLaunchers()); // чтобы лаунчер не переписал файлы прямо во время сохранения
        SaveProfileFrom(e, s.P, e.GamePath, changed);
        Switch(e, BaseOf(e));
        SaveConfig();
        Log($"{e.Name}: {s.P} настроен.");
    }

    public void CancelSetup(SetupSession s)
    {
        if (!GameProcesses().Any()) Switch(s.E, BaseOf(s.E));
        Log($"{s.E.Name}: настройка {s.P} отменена.");
    }
}
