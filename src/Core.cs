using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace GTASwitch;

public enum Platform { Steam, Rockstar, Epic }
public enum Level { Ok, Info, Warn, Error }

public class Edition
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string GamePath { get; set; }      // основная (единственная) папка с игрой — тут подменяются файлы
    public string BasePlatform { get; set; }  // чьи файлы были в папке изначально
    public string SteamPath { get; set; }     // путь, где игру видит Steam (может быть ссылкой), null = не настроен
    public string SteamAppId { get; set; }
    public string EpicAppName { get; set; }
    public string RockstarPath { get; set; }
    public string EpicPath { get; set; }
}

public class Config
{
    public const string DefaultAskCode1 = "Отправил запрос на вход 🔐 Пришли сюда код из почты / Steam Guard.";
    public const string DefaultAskCodeRepeat = "Код не подошёл или истёк 🔐 Отправь, пожалуйста, новый код ещё раз пж.";
    public const string DefaultOrderDone =
        "✅ Заказ выполнен!\n\n" +
        "📍 Где продавать: Ангар на военной базе → ноутбук.\n\n" +
        "⚠️ Правила вывода — соблюдай, иначе риск бана:\n" +
        "• Жми только «Продать 2 млн». «Продать всё» — нельзя.\n" +
        "• Не больше 30 млн за 30 часов.\n" +
        "• После каждой продажи перезаходи в закрытую сессию.\n\n" +
        "📊 Первые 30 млн уже выведены — следующий вывод через 30 часов.\n\n" +
        "Спасибо за заказ! Если всё ок — подтверди его и оставь отзыв 🤍";

    public string RockstarLauncherDir { get; set; } = @"C:\Launcher";
    public string LastEdition { get; set; } = "enhanced";
    public string LastPlatform { get; set; } = "Steam";
    public string GoldenKey { get; set; } = "";
    public string BridgeUrl { get; set; } = "";
    public string BridgeToken { get; set; } = "";
    public string AiProvider { get; set; } = "Gemini";
    public string AiApiKey { get; set; } = "";
    public string AiModel { get; set; } = "gemini-2.5-flash-lite";
    public string AiBaseUrl { get; set; } = "";
    public string AiReasoningEffort { get; set; } = "auto";
    public long CargoUnitPrice { get; set; } = 30000;
    public string CheraxPath { get; set; } = "";
    public bool AutoLaunchCherax { get; set; } = false;
    public string FarmBotPath { get; set; } = "";
    public bool AutoLaunchFarmBot { get; set; } = false;
    public bool AutoSwapFiles { get; set; } = false;
    public bool ForceEnglish { get; set; } = true;
    public bool AutoStartCliProxy { get; set; } = false;
    public bool ShowCliProxyConsole { get; set; } = false;
    public string CliProxyUpstreamProxy { get; set; } = "";
    public bool AutoStartWithWindows { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool SoundNotifications { get; set; } = true;
    public string UpdateRepo { get; set; } = AppUpdater.DefaultGitHubRepo;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool DisableBattlEye { get; set; } = true;
    public bool AiChatAutoReply { get; set; } = false;
    public bool AiChatAutoPauseOnManual { get; set; } = true;
    public bool AiHumanizer { get; set; } = true;
    public string AiChatAllowedLots { get; set; } = "";
    public string AiChatLotFilter { get; set; } = "gta, гта, grand theft auto, ангар, прокачка";
    public string AiChatRules { get; set; } = "Ты — дружелюбный и честный ИИ-помощник продавца GTA 5 Online на FunPay. Общайся на «ты», живо и по-простому (на языке покупателя), без канцелярита. Если спрашивают «ты ИИ / бот / человек?» — честно говори, что ты ИИ-помощник продавца, а сам заказ делает продавец. Не выдумывай цены, скидки, точное время ожидания/очереди прямо сейчас или услуги, которых нет в списке лотов — если не уверен, честно скажи, что лучше уточнить у продавца. Продаём прокачку и валюту GTA 5 Online на ПК (Steam, Epic Games, Rockstar; Legacy и Enhanced; консоли не делаем). В разделе «Деньги» 1 кк = 1 млн GTA$ (цена ~0.03–0.035 ₽ за 1 кк, от 100 ₽ ≈ 3.3 млрд $ чисто валютой без уровня и анлоков), поэтому если покупатель пишет по валюте, с витрины «ОТ 1 ₽» или спрашивает что выгоднее взять — дружелюбно советуй подходящие готовые пакеты из раздела «Услуги» под его платформу (например, 5 млрд $ за ~150 ₽, 10 млрд $ за ~200 ₽ и выше — там сразу включены уровень 1–8000 и все разблокировки) и давай прямую ссылку на нужный лот из каталога. Риск бана минимальный, но честно предупреждай, что при любой накрутке риск не нулевой. Если просят написать скрипт/код/домашку/перевод или заходят про политику, религию, агрессию, 18+ или сделки мимо FunPay — вежливо и без духоты отказывай; на лёгкие обычные темы по играм или жизни можно коротко и дружелюбно поболтать. Про !гта проси один раз перед покупкой по делу; не повторяй прошлые ответы и не вставляй про ангар/30 млн, если про вывод не спрашивали. До оплаты логин, пароль и коды не проси, а после оплаты помоги уточнить платформу (где куплена игра), версию (Legacy/Enhanced), желаемый уровень и данные для входа.";
    public string MsgAskCode1 { get; set; } = DefaultAskCode1;
    public string MsgAskCodeRepeat { get; set; } = DefaultAskCodeRepeat;
    public string MsgOrderDone { get; set; } = DefaultOrderDone;
    public List<Edition> Editions { get; set; } = new();
}

/// Одна строка в списке проверок перед запуском.
public class Check
{
    public Level Level { get; set; }
    public string Text { get; set; }
    public string ActionText { get; set; }
    public Action Action { get; set; }
    public bool Blocking => Level == Level.Error;
    public bool HasAction => Action != null;
}

public class Backup
{
    public string Dir { get; set; }
    public DateTime Time { get; set; }
    public override string ToString() => Time.ToString("dd.MM.yyyy HH:mm:ss");
}

public partial class Core
{
    public string Root { get; }
    public Config Cfg { get; private set; }
    public Action<string> Log = _ => { };
    public bool SkipLauncherCheck; // только для тестов

    public static readonly string[] GameProcs = { "GTA5", "GTA5_BE", "GTA5_Enhanced", "GTA5_Enhanced_BE", "PlayGTAV" };
    const string EpicManifests = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";

    public Core(string root)
    {
        Root = root;
        Directory.CreateDirectory(Root);
        var cfgPath = Path.Combine(Root, "config.json");
        Cfg = File.Exists(cfgPath) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(cfgPath)) : new Config();
        foreach (var e in Cfg.Editions) // миграция старого формата
        {
            e.GamePath ??= e.SteamPath;
            e.BasePlatform ??= "Steam";
        }
        if (string.IsNullOrWhiteSpace(Cfg.CheraxPath) && File.Exists(@"E:\Svalka\Cherax.exe"))
            Cfg.CheraxPath = @"E:\Svalka\Cherax.exe";
        if (string.IsNullOrWhiteSpace(Cfg.FarmBotPath) || !File.Exists(Cfg.FarmBotPath))
        {
            var localBot = Path.Combine(Root, "FarmBot ULTRA.exe");
            var devBot = @"E:\tgkal\FarmBot_ULTRA\FarmBot_ULTRA\FarmBot ULTRA.exe";
            if (File.Exists(localBot)) Cfg.FarmBotPath = localBot;
            else if (File.Exists(devBot)) Cfg.FarmBotPath = devBot;
        }
        if (Cfg.CargoUnitPrice <= 0) Cfg.CargoUnitPrice = 30000;
        if (string.IsNullOrWhiteSpace(Cfg.AiProvider)) Cfg.AiProvider = "Gemini";
        if (string.IsNullOrWhiteSpace(Cfg.AiModel)) Cfg.AiModel = OrderAiParser.DefaultModelFor(Cfg.AiProvider);
        if (string.IsNullOrWhiteSpace(Cfg.AiReasoningEffort)) Cfg.AiReasoningEffort = "auto";
        if (string.IsNullOrWhiteSpace(Cfg.MsgAskCode1)) Cfg.MsgAskCode1 = Config.DefaultAskCode1;
        if (string.IsNullOrWhiteSpace(Cfg.MsgAskCodeRepeat)) Cfg.MsgAskCodeRepeat = Config.DefaultAskCodeRepeat;
        if (string.IsNullOrWhiteSpace(Cfg.MsgOrderDone)) Cfg.MsgOrderDone = Config.DefaultOrderDone;
        if (Cfg.AiChatRules != null &&
            (Cfg.AiChatRules.StartsWith("Продаём прокачку/валюту GTA 5 Online (ПК: Steam, Epic Games, Rockstar Launcher; версии Legacy и Enhanced). После оплаты покупатель", StringComparison.Ordinal) ||
             Cfg.AiChatRules.StartsWith("Общайся дружелюбно на «ты», как живой продавец на FunPay (1–3 коротких предложения", StringComparison.Ordinal) ||
             Cfg.AiChatRules.StartsWith("Общайся как живой продавец на FunPay: на «ты», просто и естественно", StringComparison.Ordinal)))
        {
            Cfg.AiChatRules = new Config().AiChatRules;
        }
        if (string.IsNullOrWhiteSpace(Cfg.UpdateRepo)) Cfg.UpdateRepo = AppUpdater.DefaultGitHubRepo;
        AppUpdater.CleanupOldExecutable(Root);
        DetectRockstarDir();
        SaveConfig();
    }

    public void SaveConfig() =>
        File.WriteAllText(Path.Combine(Root, "config.json"),
            JsonSerializer.Serialize(Cfg, new JsonSerializerOptions { WriteIndented = true }));

    public Edition GetEdition(string id) => Cfg.Editions.FirstOrDefault(e => e.Id == id);

    // ================= профили =================

    public string ProfileDir(Edition e, Platform p) => Path.Combine(Root, "profiles", e.Id, p.ToString().ToLower());
    string ProfileFile(Edition e, Platform p, string f) => Path.Combine(ProfileDir(e, p), "files", f);

    public List<string> SwapList(Edition e, Platform p)
    {
        var f = Path.Combine(ProfileDir(e, p), "swap.txt");
        return File.Exists(f) ? File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : new();
    }

    public bool HasProfile(Edition e, Platform p)
    {
        var l = SwapList(e, p);
        return l.Count > 0 && l.All(f => File.Exists(ProfileFile(e, p, f)));
    }

    public DateTime? ProfileTime(Edition e, Platform p) =>
        HasProfile(e, p) ? SwapList(e, p).Max(f => File.GetLastWriteTime(ProfileFile(e, p, f))) : null;

    public static bool SameFile(string a, string b)
    {
        try
        {
            if (!File.Exists(a) || !File.Exists(b)) return false;
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch { return false; }
    }

    bool GameMatches(Edition e, Platform p) =>
        HasProfile(e, p) && SwapList(e, p).All(f => SameFile(ProfileFile(e, p, f), Path.Combine(e.GamePath, f)));

    public Platform? CurrentPlatform(Edition e)
    {
        if (RealPath(e.GamePath) == null) return null;
        foreach (var p in Enum.GetValues<Platform>()) if (GameMatches(e, p)) return p;
        return null;
    }

    /// Защищаем файлы профилей от случайной правки.
    public void LockProfiles()
    {
        foreach (var e in Cfg.Editions)
            foreach (var p in Enum.GetValues<Platform>())
                foreach (var f in SwapList(e, p))
                {
                    var path = ProfileFile(e, p, f);
                    if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                }
    }

    // ================= пути / процессы / лаунчеры =================

    public static string RealPath(string path)
    {
        try
        {
            var di = new DirectoryInfo(path);
            if (!di.Exists) return null;
            var t = di.ResolveLinkTarget(true);
            return t != null ? Path.GetFullPath(t.FullName) : di.FullName;
        }
        catch { return null; }
    }

    public static bool SamePath(string a, string b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static List<Process> GameProcesses() => GameProcs.SelectMany(Process.GetProcessesByName).ToList();

    public string SteamExe => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string;
    public static bool EpicInstalled => Registry.ClassesRoot.OpenSubKey("com.epicgames.launcher") != null;
    public string EpicExe
    {
        get
        {
            try
            {
                var cmd = Registry.ClassesRoot.OpenSubKey(@"com.epicgames.launcher\shell\open\command")?.GetValue("") as string;
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    var m = Regex.Match(cmd, "\"?([^\"]+\\.exe)\"?", RegexOptions.IgnoreCase);
                    if (m.Success && File.Exists(m.Groups[1].Value)) return m.Groups[1].Value;
                }
            }
            catch { }
            foreach (var p in new[] {
                @"C:\Program Files\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe",
                @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe" })
                if (File.Exists(p)) return p;
            return null;
        }
    }
    public string RockstarPatcher => Path.Combine(Cfg.RockstarLauncherDir, "LauncherPatcher.exe");

    public static bool SteamRunning => Process.GetProcessesByName("steam").Any();
    public static bool EpicRunning => Process.GetProcessesByName("EpicGamesLauncher").Any();
    public bool RockstarRunning => RockstarProcs().Any();

    List<Process> RockstarProcs() => Process.GetProcessesByName("Launcher").Where(p =>
    {
        try { return p.MainModule?.FileName?.StartsWith(Cfg.RockstarLauncherDir, StringComparison.OrdinalIgnoreCase) == true; }
        catch { return true; }
    }).ToList();

    /// Лаунчеры, которые мешают запуску через p (могут переписать файлы или полезть обновлять папку).
    public List<string> LaunchersToClose(Platform p)
    {
        var r = new List<string>();
        if (p != Platform.Steam && SteamRunning) r.Add("Steam");
        if (p != Platform.Epic && EpicRunning) r.Add("Epic Games");
        if (p != Platform.Rockstar && RockstarRunning) r.Add("Rockstar Launcher");
        return r;
    }

    public void CloseLaunchers(IEnumerable<string> names)
    {
        foreach (var n in names.ToList())
        {
            Log($"Закрываю {n}...");
            if (n == "Steam") CloseSteam();
            else if (n == "Epic Games") CloseEpic();
            else if (n == "Rockstar Launcher") CloseRockstar();
        }
    }

    public List<string> RunningLaunchers()
    {
        var r = new List<string>();
        if (SteamRunning) r.Add("Steam");
        if (EpicRunning) r.Add("Epic Games");
        if (RockstarRunning) r.Add("Rockstar Launcher");
        return r;
    }

    public void CloseSteam()
    {
        var exe = SteamExe;
        if (exe != null && File.Exists(exe)) Process.Start(exe, "-shutdown");
        WaitGone(() => SteamRunning, 20, "Steam");
    }

    public void CloseEpic()
    {
        foreach (var p in Process.GetProcessesByName("EpicGamesLauncher")) try { p.Kill(true); } catch { }
        WaitGone(() => EpicRunning, 10, "Epic Games");
    }

    public void CloseRockstar()
    {
        foreach (var p in RockstarProcs()) try { p.Kill(true); } catch { }
        WaitGone(() => RockstarRunning, 10, "Rockstar Launcher");
    }

    public void KillGame()
    {
        foreach (var p in GameProcesses()) try { p.Kill(true); } catch { }
        WaitGone(() => GameProcesses().Any(), 10, "GTA");
    }

    void WaitGone(Func<bool> running, int sec, string name)
    {
        for (int i = 0; i < sec * 2 && running(); i++) Thread.Sleep(500);
        if (running()) throw new Exception($"{name} не закрылся. Закрой его вручную (через трей).");
        Log($"{name} закрыт.");
    }

    // ---- состояние лаунчеров по игре ----

    /// StateFlags: 4 = установлено и актуально.
    public string SteamState(Edition e)
    {
        try
        {
            if (e.SteamPath == null) return "no-manifest";
            var steamapps = Path.GetDirectoryName(Path.GetDirectoryName(e.SteamPath.TrimEnd('\\')));
            var acf = Path.Combine(steamapps, $"appmanifest_{e.SteamAppId}.acf");
            if (!File.Exists(acf)) return "no-manifest";
            var m = Regex.Match(File.ReadAllText(acf), "\"StateFlags\"\\s+\"(\\d+)\"");
            return m.Success ? m.Groups[1].Value : "?";
        }
        catch { return "?"; }
    }

    public (bool found, bool incomplete, string location) EpicState(Edition e)
    {
        try
        {
            if (!Directory.Exists(EpicManifests)) return (false, false, null);
            foreach (var f in Directory.GetFiles(EpicManifests, "*.item"))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                if (r.TryGetProperty("AppName", out var an) && an.GetString() == e.EpicAppName)
                    return (true, r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.GetBoolean(),
                        r.TryGetProperty("InstallLocation", out var loc) ? loc.GetString() : null);
            }
        }
        catch { }
        return (false, false, null);
    }

    public bool LinkOk(string link, Edition e) => link != null && SamePath(RealPath(link), RealPath(e.GamePath));

    public void RepairLink(string link, Edition e)
    {
        var di = new DirectoryInfo(link);
        if (di.Exists)
        {
            if (di.LinkTarget == null)
            {
                if (di.EnumerateFileSystemInfos().Any())
                    throw new Exception($"{link} — настоящая папка с файлами, а не ссылка. Удалять её автоматически не буду, разберись вручную.");
                di.Delete();
            }
            else Directory.Delete(link);
        }
        MakeJunction(link, e.GamePath);
        Log($"Ссылка {link} восстановлена.");
    }

    // ================= проверки перед запуском =================

    public List<Check> PreflightChecks(Edition e, Platform p)
    {
        var c = new List<Check>();
        var game = GameProcesses();
        if (game.Any())
            c.Add(new Check { Level = Level.Error, Text = "GTA уже запущена (" + string.Join(", ", game.Select(x => x.ProcessName).Distinct()) + "). Закрой игру перед сменой аккаунта.", ActionText = "Закрыть игру", Action = KillGame });

        if (!Cfg.AutoSwapFiles)
        {
            switch (p)
            {
                case Platform.Steam:
                    if (SteamExe == null || !File.Exists(SteamExe)) c.Add(new Check { Level = Level.Error, Text = "Steam не установлен." });
                    break;
                case Platform.Epic:
                    if (!EpicInstalled) c.Add(new Check { Level = Level.Error, Text = "Epic Games Launcher не установлен." });
                    break;
                case Platform.Rockstar:
                    if (!File.Exists(RockstarPatcher)) c.Add(new Check { Level = Level.Error, Text = "Rockstar Games Launcher не найден в " + Cfg.RockstarLauncherDir });
                    break;
            }
            var running = RunningLaunchers();
            if (running.Any())
                c.Add(new Check { Level = Level.Info, Text = $"Открыт {string.Join(", ", running)} — закрою автоматически перед сменой аккаунта." });
            c.Add(new Check { Level = Level.Info, Text = "Подмена файлов выключена — программа только сбросит вход, применит флаги (-nobattleye / язык) и откроет лаунчер." });
            if (!c.Any(x => x.Level >= Level.Warn))
                c.Insert(0, new Check { Level = Level.Ok, Text = "Всё готово." });
            return c;
        }

        if (e == null)
        {
            c.Add(new Check { Level = Level.Error, Text = "Редакция игры не настроена — открой вкладку «Настройка»." });
            return c;
        }

        var real = RealPath(e.GamePath);
        if (real == null)
        {
            c.Add(new Check { Level = Level.Error, Text = $"Папка игры не найдена: {e.GamePath}. Диск отключён или игра удалена." });
            return c;
        }

        if (!HasProfile(e, p))
            c.Add(new Check { Level = Level.Error, Text = $"Нет профиля {p} для {e.Name}. Его нужно один раз снять (см. «Гайд»)." });

        if ((p switch { Platform.Steam => e.SteamPath, Platform.Epic => e.EpicPath, _ => e.RockstarPath }) == null)
        {
            c.Add(new Check { Level = Level.Error, Text = $"{p} ещё не настроен для {e.Name} — вкладка «Настройка»." });
            return c;
        }

        switch (p)
        {
            case Platform.Steam:
                if (SteamExe == null || !File.Exists(SteamExe)) c.Add(new Check { Level = Level.Error, Text = "Steam не установлен." });
                var st = SteamState(e);
                if (st == "no-manifest") c.Add(new Check { Level = Level.Error, Text = "Steam не считает игру установленной (нет appmanifest)." });
                else if (st != "4" && st != "?") c.Add(new Check { Level = Level.Warn, Text = $"Steam хочет обновить игру (StateFlags={st}). После обновления может понадобиться пересохранить профили." });
                break;
            case Platform.Epic:
                if (!EpicInstalled) c.Add(new Check { Level = Level.Error, Text = "Epic Games Launcher не установлен." });
                var (found, incomplete, loc) = EpicState(e);
                if (!found) c.Add(new Check { Level = Level.Error, Text = "Epic не знает об установленной игре — нужна первичная настройка (см. «Гайд»)." });
                else if (incomplete) c.Add(new Check { Level = Level.Warn, Text = "Epic считает установку незавершённой — он может начать проверку/докачку." });
                if (!LinkOk(e.EpicPath, e))
                    c.Add(new Check { Level = Level.Error, Text = $"Ссылка для Epic сломана: {e.EpicPath}", ActionText = "Починить", Action = () => RepairLink(e.EpicPath, e) });
                else if (loc != null && !SamePath(loc, e.EpicPath))
                    c.Add(new Check { Level = Level.Warn, Text = $"Epic ждёт игру в {loc}, а не в {e.EpicPath}." });
                break;
            case Platform.Rockstar:
                if (!File.Exists(RockstarPatcher)) c.Add(new Check { Level = Level.Error, Text = "Rockstar Games Launcher не найден в " + Cfg.RockstarLauncherDir });
                if (!LinkOk(e.RockstarPath, e))
                    c.Add(new Check { Level = Level.Error, Text = $"Ссылка для Rockstar сломана: {e.RockstarPath}", ActionText = "Починить", Action = () => RepairLink(e.RockstarPath, e) });
                break;
        }

        var toClose = LaunchersToClose(p);
        if (toClose.Any())
            c.Add(new Check { Level = Level.Info, Text = $"Открыт {string.Join(", ", toClose)} — закрою автоматически перед запуском, чтобы не полез в файлы игры." });
        if (p == Platform.Rockstar && RockstarRunning)
            c.Add(new Check { Level = Level.Info, Text = "Rockstar Launcher уже открыт. Если в нём не тот аккаунт — игра предложит сменить, это нормально." });

        var cur = CurrentPlatform(e);
        if (cur == null)
            c.Add(new Check { Level = Level.Warn, Text = "Файлы в папке не совпадают ни с одним профилем — их переписал лаунчер (проверка/обновление). Программа сейчас поставит нужные. Если игра обновилась — пересохрани профиль." });

        try
        {
            var free = new DriveInfo(Path.GetPathRoot(real)).AvailableFreeSpace;
            if (free < 3L << 30) c.Add(new Check { Level = Level.Warn, Text = $"На диске {Path.GetPathRoot(real)} осталось {free >> 30} ГБ. Обновлениям и BattlEye может не хватить места." });
        }
        catch { }

        if (!c.Any(x => x.Level >= Level.Warn))
            c.Insert(0, new Check { Level = Level.Ok, Text = "Всё готово к запуску." });
        return c;
    }

    // ================= переключение и запуск =================

    public void Switch(Edition e, Platform p)
    {
        if (GameProcesses().Any()) throw new Exception("Сначала закрой игру.");
        if (!HasProfile(e, p)) throw new Exception($"Нет сохранённого профиля {p} для {e.Name}.");
        if (RealPath(e.GamePath) == null) throw new Exception("Папка игры не найдена: " + e.GamePath);

        foreach (var f in SwapList(e, p))
        {
            var src = ProfileFile(e, p, f);
            var dst = Path.Combine(e.GamePath, f);
            if (SameFile(src, dst)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            if (File.Exists(dst)) File.SetAttributes(dst, FileAttributes.Normal);
            File.Copy(src, dst, true);
            File.SetAttributes(dst, FileAttributes.Normal);
            if (!SameFile(src, dst)) throw new Exception("Не удалось записать " + f);
        }
        Log($"{e.Name}: файлы переключены на {p}.");
    }

    public void Launch(Edition e, Platform p)
    {
        var blocking = PreflightChecks(e, p).Where(x => x.Blocking).ToList();
        if (blocking.Any()) throw new Exception(blocking[0].Text);

        CloseLaunchers(LaunchersToClose(p));
        if (Cfg.AutoSwapFiles && e != null) Switch(e, p);
        if (Cfg.DisableBattlEye || Cfg.ForceEnglish)
        {
            try { EnsureLaunchFlags(p, e); }
            catch (Exception ex) { Log("Предупреждение флагов запуска: " + ex.Message); }
        }
        switch (p)
        {
            case Platform.Steam:
                if ((Cfg.DisableBattlEye || Cfg.ForceEnglish) && SteamExe != null && File.Exists(SteamExe))
                {
                    var psiSteam = new ProcessStartInfo(SteamExe) { UseShellExecute = false };
                    psiSteam.ArgumentList.Add("-applaunch");
                    psiSteam.ArgumentList.Add(e.SteamAppId);
                    if (Cfg.DisableBattlEye) psiSteam.ArgumentList.Add("-nobattleye");
                    if (Cfg.ForceEnglish) { psiSteam.ArgumentList.Add("-uilanguage"); psiSteam.ArgumentList.Add("american"); }
                    Process.Start(psiSteam);
                }
                else
                    Open("steam://rungameid/" + e.SteamAppId);
                break;
            case Platform.Epic: Open($"com.epicgames.launcher://apps/{e.EpicAppName}?action=launch&silent=true"); break;
            case Platform.Rockstar:
                var psi = new ProcessStartInfo(RockstarPatcher) { UseShellExecute = false };
                psi.ArgumentList.Add("-launchTitleInFolder=" + e.RockstarPath);
                if (Cfg.DisableBattlEye) psi.ArgumentList.Add("-nobattleye");
                if (Cfg.ForceEnglish) { psi.ArgumentList.Add("-uilanguage"); psi.ArgumentList.Add("american"); }
                Process.Start(psi);
                break;
        }
        if (Cfg.AutoLaunchCherax && !string.IsNullOrWhiteSpace(Cfg.CheraxPath) && File.Exists(Cfg.CheraxPath))
        {
            try { LaunchCherax(); }
            catch (Exception ex) { Log("Не удалось запустить Cherax: " + ex.Message); }
        }
        if (Cfg.AutoLaunchFarmBot && !string.IsNullOrWhiteSpace(Cfg.FarmBotPath) && File.Exists(Cfg.FarmBotPath))
        {
            try { LaunchFarmBot(); }
            catch (Exception ex) { Log("Не удалось запустить FarmBot ULTRA: " + ex.Message); }
        }
        if (e != null) Cfg.LastEdition = e.Id;
        Cfg.LastPlatform = p.ToString(); SaveConfig();
        Log($"{e?.Name ?? "GTA V"}: запуск через {p}...");
    }

    /// Подготовка под заказ / Cherax: закрыть лаунчеры, при необходимости подставить файлы, применить флаги, сбросить автовход и открыть лаунчер.
    public void LaunchForOrder(Edition e, Platform p)
    {
        if (GameProcesses().Any()) throw new Exception("Сначала закрой GTA.");
        if (Cfg.AutoSwapFiles && e != null)
        {
            if (p == Platform.Epic && e.EpicPath != null && !LinkOk(e.EpicPath, e)) RepairLink(e.EpicPath, e);
            if (p == Platform.Rockstar && e.RockstarPath != null && !LinkOk(e.RockstarPath, e)) RepairLink(e.RockstarPath, e);
        }

        var blocking = PreflightChecks(e, p).Where(x => x.Blocking).ToList();
        if (blocking.Any()) throw new Exception(blocking[0].Text);

        var open = RunningLaunchers();
        if (open.Any()) CloseLaunchers(open);

        if (Cfg.AutoSwapFiles && e != null) Switch(e, p);
        if (Cfg.DisableBattlEye || Cfg.ForceEnglish)
        {
            try { EnsureLaunchFlags(p, e); }
            catch (Exception ex) { Log("Предупреждение флагов запуска: " + ex.Message); }
        }
        ClearLauncherAutoLogin(p);
        OpenLauncherSignIn(p);
        if (Cfg.AutoLaunchCherax && !string.IsNullOrWhiteSpace(Cfg.CheraxPath) && File.Exists(Cfg.CheraxPath))
        {
            try { LaunchCherax(); }
            catch (Exception ex) { Log("Не удалось запустить Cherax: " + ex.Message); }
        }
        if (Cfg.AutoLaunchFarmBot && !string.IsNullOrWhiteSpace(Cfg.FarmBotPath) && File.Exists(Cfg.FarmBotPath))
        {
            try { LaunchFarmBot(); }
            catch (Exception ex) { Log("Не удалось запустить FarmBot ULTRA: " + ex.Message); }
        }

        if (e != null) Cfg.LastEdition = e.Id;
        Cfg.LastPlatform = p.ToString(); SaveConfig();
        Log($"{e?.Name ?? "GTA V"}: открыт {p} на экране входа (для заказа / Cherax).");
    }

    public bool LaunchCherax()
    {
        var path = (Cfg.CheraxPath ?? "").Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new Exception($"Cherax не найден: {(string.IsNullOrWhiteSpace(path) ? "(путь не указан)" : path)}");

        var procName = Path.GetFileNameWithoutExtension(path);
        if (Process.GetProcessesByName(procName).Any())
        {
            Log("Cherax уже запущен.");
            return false;
        }
        Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true });
        Log("Запущен Cherax: " + path);
        return true;
    }

    public bool LaunchFarmBot()
    {
        var path = (Cfg.FarmBotPath ?? "").Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new Exception($"FarmBot ULTRA не найден: {(string.IsNullOrWhiteSpace(path) ? "(путь не указан — положи FarmBot ULTRA.exe рядом с GTASwitch.exe или укажи в настройках)" : path)}");

        var procName = Path.GetFileNameWithoutExtension(path);
        if (Process.GetProcessesByName(procName).Any())
        {
            Log("FarmBot ULTRA уже запущен.");
            return false;
        }
        Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true });
        Log("Запущен FarmBot ULTRA: " + path);
        return true;
    }

    public string EnsureNoBattlEye(Platform p, Edition e = null) => EnsureLaunchFlags(p, e);
    public string ApplyNoBattlEyeAll() => ApplyLaunchFlagsAll();

    public string EnsureLaunchFlags(Platform p, Edition e = null)
    {
        var steamIds = (e != null && !string.IsNullOrWhiteSpace(e.SteamAppId))
            ? new[] { e.SteamAppId }
            : Cfg.Editions.Select(x => x.SteamAppId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().DefaultIfEmpty("3240220").ToArray();

        if (Cfg.ForceEnglish || Cfg.DisableBattlEye)
            EnsureGameCommandlineFlags(e);

        return p switch
        {
            Platform.Steam => EnsureSteamLaunchFlags(steamIds, Cfg.DisableBattlEye, Cfg.ForceEnglish),
            Platform.Epic => EnsureEpicLaunchFlags(Cfg.DisableBattlEye, Cfg.ForceEnglish),
            Platform.Rockstar => EnsureRockstarNoBattlEyeNote(),
            _ => "",
        };
    }

    public string ApplyLaunchFlagsAll()
    {
        var steamIds = Cfg.Editions.Select(x => x.SteamAppId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        if (!steamIds.Contains("3240220")) steamIds.Add("3240220");
        if (!steamIds.Contains("271590")) steamIds.Add("271590");
        var lang = (Cfg.ForceEnglish || Cfg.DisableBattlEye) ? EnsureGameCommandlineFlags(null) : "";
        var s = EnsureSteamLaunchFlags(steamIds, Cfg.DisableBattlEye, Cfg.ForceEnglish);
        var e = EnsureEpicLaunchFlags(Cfg.DisableBattlEye, Cfg.ForceEnglish);
        var r = EnsureRockstarNoBattlEyeNote();
        return string.IsNullOrEmpty(lang) ? $"{s}; {e}; {r}" : $"{lang}; {s}; {e}; {r}";
    }

    string EnsureGameCommandlineFlags(Edition e)
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<Edition> eds = e != null ? new[] { e } : Cfg.Editions;
        foreach (var ed in eds)
        {
            foreach (var p in new[] { ed.GamePath, ed.SteamPath, ed.RockstarPath, ed.EpicPath })
            {
                var rp = RealPath(p);
                if (rp != null && Directory.Exists(rp)) dirs.Add(rp);
            }
        }
        int count = 0;
        foreach (var dir in dirs)
        {
            try
            {
                var cmdPath = Path.Combine(dir, "commandline.txt");
                var orig = File.Exists(cmdPath) ? File.ReadAllText(cmdPath, Encoding.UTF8) : "";
                var next = UpdateCommandlineTxt(orig, Cfg.ForceEnglish, Cfg.DisableBattlEye);
                if (!string.Equals(orig, next, StringComparison.Ordinal))
                {
                    File.WriteAllText(cmdPath, next, new UTF8Encoding(false));
                    count++;
                }
            }
            catch { }
        }
        if (count > 0)
        {
            var flagsDesc = string.Join(" ", new[] { Cfg.DisableBattlEye ? "-nobattleye" : null, Cfg.ForceEnglish ? "-uilanguage american" : null }.Where(x => x != null));
            Log($"commandline.txt: прописан {flagsDesc} в {count} папках игры.");
        }
        return $"commandline.txt: {count} папок";
    }

    public static string UpdateCommandlineTxt(string existing, bool forceEnglish, bool noBattlEye = false)
    {
        if (!forceEnglish && !noBattlEye) return existing ?? "";
        var lines = (existing ?? "").Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        if (noBattlEye)
        {
            lines.RemoveAll(l => string.Equals(l, "-nobattleye", StringComparison.OrdinalIgnoreCase));
            lines.Add("-nobattleye");
        }
        if (forceEnglish)
        {
            lines.RemoveAll(l =>
                Regex.IsMatch(l, @"^-uilanguage(\s+.*)?$", RegexOptions.IgnoreCase) ||
                string.Equals(l, "-english", StringComparison.OrdinalIgnoreCase));
            lines.Add("-uilanguage american");
        }
        return lines.Count > 0 ? string.Join("\r\n", lines) + "\r\n" : "";
    }

    public static string MergeLaunchArgs(string existing, bool noBattlEye, bool forceEnglish)
    {
        var tokens = new List<string>();
        var raw = Regex.Matches(existing ?? "", "\"[^\"]*\"|\\S+").Select(m => m.Value).ToList();
        for (int i = 0; i < raw.Count; i++)
        {
            var t = raw[i];
            if (noBattlEye && string.Equals(t, "-nobattleye", StringComparison.OrdinalIgnoreCase)) continue;
            if (forceEnglish)
            {
                if (string.Equals(t, "-english", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(t, "-uilanguage", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < raw.Count && !raw[i + 1].StartsWith("-")) i++;
                    continue;
                }
            }
            tokens.Add(t);
        }
        if (noBattlEye) tokens.Add("-nobattleye");
        if (forceEnglish) { tokens.Add("-uilanguage"); tokens.Add("american"); }
        return string.Join(" ", tokens);
    }

    string EnsureSteamLaunchFlags(IEnumerable<string> appIds, bool noBattlEye, bool forceEnglish)
    {
        if (SteamRunning)
        {
            Log("Steam запущен — пропускаю запись localconfig.vdf (флаги передадутся при старте через GTASwitch).");
            return "Steam открыт";
        }
        var steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                        ?? (SteamExe != null ? Path.GetDirectoryName(SteamExe) : null);
        if (string.IsNullOrWhiteSpace(steamPath)) return "Steam не найден";
        var userdata = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userdata)) return "Steam userdata не найдена";

        var targets = appIds.Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.Ordinal);
        int updated = 0;
        foreach (var vdf in Directory.GetFiles(userdata, "localconfig.vdf", SearchOption.AllDirectories))
        {
            try
            {
                var orig = File.ReadAllText(vdf, Encoding.UTF8);
                var next = UpdateSteamVdfLaunchOptions(orig, targets, noBattlEye, forceEnglish);
                if (!string.Equals(orig, next, StringComparison.Ordinal))
                {
                    File.WriteAllText(vdf, next, new UTF8Encoding(false));
                    updated++;
                }
            }
            catch { }
        }
        if (updated > 0) Log($"Steam: обновлены параметры запуска в {updated} аккаунт(ах).");
        return $"Steam: обновлено {updated} профилей";
    }

    string EnsureEpicLaunchFlags(bool noBattlEye, bool forceEnglish)
    {
        if (EpicRunning)
        {
            Log("Epic Games запущен — закрой его для записи GameUserSettings.ini.");
            return "Epic открыт (закрой для записи)";
        }
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b0cd075465c44f87be3b505ac04a2e46:122e5e90b7b8424d930be8bc1a7e05fb:8769e24080ea413b8ebca3f1b8c50951",
            "0584d2013f0149a791e7b9bad0eec102:6e563a2c0f5f46e3b4e88b5f4ed50cca:9d2d0eb64d5c44529cece33fe2a46482",
        };
        try
        {
            if (Directory.Exists(EpicManifests))
            {
                foreach (var f in Directory.GetFiles(EpicManifests, "*.item"))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(f));
                    var r = doc.RootElement;
                    var app = r.TryGetProperty("AppName", out var a) ? a.GetString() : null;
                    if (app is "8769e24080ea413b8ebca3f1b8c50951" or "9d2d0eb64d5c44529cece33fe2a46482")
                    {
                        var ns = r.TryGetProperty("CatalogNamespace", out var n) ? n.GetString() : null;
                        var item = r.TryGetProperty("CatalogItemId", out var ci) ? ci.GetString() : null;
                        if (!string.IsNullOrEmpty(ns) && !string.IsNullOrEmpty(item))
                            keys.Add($"{ns}:{item}:{app}");
                    }
                }
            }
        }
        catch { }

        var cfgBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"EpicGamesLauncher\Saved\Config");
        int updated = 0;
        foreach (var sub in new[] { "WindowsEditor", "Windows", "WindowsClient" })
        {
            var ini = Path.Combine(cfgBase, sub, "GameUserSettings.ini");
            if (!File.Exists(ini)) continue;
            try
            {
                var orig = File.ReadAllText(ini, Encoding.UTF8);
                var next = UpdateEpicIniNoBattlEye(orig, keys.ToList(), noBattlEye, forceEnglish);
                if (!string.Equals(orig, next, StringComparison.Ordinal))
                {
                    File.WriteAllText(ini, next, new UTF8Encoding(false));
                    updated++;
                }
            }
            catch { }
        }
        if (updated > 0) Log($"Epic Games: обновлены параметры запуска в {updated} файл(ах) настроек.");
        return $"Epic: обновлено {updated} конфигов";
    }

    string EnsureRockstarNoBattlEyeNote()
    {
        Log("Rockstar Launcher: настройки в зашифрованном settings_machine.dat — переключатель BattlEye общий; язык игры для RGL/Cherax задан через commandline.txt (-uilanguage american).");
        return "Rockstar: общий тумблер в RGL + commandline.txt";
    }

    public static string UpdateSteamVdfLaunchOptions(string text, IEnumerable<string> appIds, bool noBattlEye = true, bool forceEnglish = false)
    {
        if (string.IsNullOrEmpty(text) || (!noBattlEye && !forceEnglish)) return text;
        var targets = new HashSet<string>(appIds, StringComparer.Ordinal);
        if (targets.Count == 0) return text;

        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var stack = new List<string>();
        string pendingKey = null;

        for (int i = 0; i < lines.Count; i++)
        {
            var tr = lines[i].Trim();
            if (tr == "{")
            {
                stack.Add(pendingKey ?? "");
                pendingKey = null;

                // Если только что вошли в блок Steam -> ... -> apps -> <appId>
                if (stack.Count >= 2 &&
                    targets.Contains(stack[^1]) &&
                    string.Equals(stack[^2], "apps", StringComparison.OrdinalIgnoreCase))
                {
                    int blockDepth = stack.Count;
                    int curDepth = blockDepth;
                    int launchLine = -1;
                    int closeLine = -1;
                    string pk = null;

                    for (int j = i + 1; j < lines.Count; j++)
                    {
                        var ltr = lines[j].Trim();
                        if (ltr == "{")
                        {
                            curDepth++;
                            pk = null;
                            continue;
                        }
                        if (ltr == "}")
                        {
                            curDepth--;
                            pk = null;
                            if (curDepth < blockDepth)
                            {
                                closeLine = j;
                                break;
                            }
                            continue;
                        }
                        if (curDepth == blockDepth)
                        {
                            var kv = Regex.Match(lines[j], "^(\\s*)\"([^\"]+)\"\\s+\"([^\"]*)\"\\s*$");
                            if (kv.Success && string.Equals(kv.Groups[2].Value, "LaunchOptions", StringComparison.OrdinalIgnoreCase))
                                launchLine = j;
                            else
                            {
                                var ko = Regex.Match(ltr, "^\"([^\"]+)\"$");
                                pk = ko.Success ? ko.Groups[1].Value : null;
                            }
                        }
                    }

                    if (launchLine >= 0)
                    {
                        var kv = Regex.Match(lines[launchLine], "^(\\s*)\"([^\"]+)\"(\\s+)\"([^\"]*)\"(\\s*)$");
                        var curVal = kv.Groups[4].Value;
                        var nextVal = MergeLaunchArgs(curVal, noBattlEye, forceEnglish);
                        if (!string.Equals(curVal, nextVal, StringComparison.Ordinal))
                            lines[launchLine] = $"{kv.Groups[1].Value}\"{kv.Groups[2].Value}\"{kv.Groups[3].Value}\"{nextVal}\"{kv.Groups[5].Value}";
                    }
                    else if (closeLine > i)
                    {
                        var indent = Regex.Match(lines[i], @"^(\s*)").Groups[1].Value + "\t";
                        var nextVal = MergeLaunchArgs("", noBattlEye, forceEnglish);
                        lines.Insert(i + 1, $"{indent}\"LaunchOptions\"\t\t\"{nextVal}\"");
                        closeLine++;
                    }

                    if (closeLine > i)
                    {
                        stack.RemoveAt(stack.Count - 1);
                        i = closeLine;
                    }
                }
                continue;
            }
            if (tr == "}")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                pendingKey = null;
                continue;
            }
            var mKeyOnly = Regex.Match(tr, "^\"([^\"]+)\"$");
            pendingKey = mKeyOnly.Success ? mKeyOnly.Groups[1].Value : null;
        }

        return string.Join(eol, lines);
    }

    public static string UpdateEpicIniNoBattlEye(string content, IReadOnlyList<string> catalogKeys, bool noBattlEye = true, bool forceEnglish = false)
    {
        if (string.IsNullOrEmpty(content) || catalogKeys == null || catalogKeys.Count == 0 || (!noBattlEye && !forceEnglish)) return content;

        var eol = content.Contains("\r\n") ? "\r\n" : "\n";
        var lines = content.Replace("\r\n", "\n").Split('\n').ToList();

        // Находим все аккаунты Epic по секциям вида [<32hex>_Settings / _Launcher / _General]
        var accounts = new List<string>();
        var accountSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var m = Regex.Match(line.Trim(), @"^\[([0-9a-fA-F]{16,})_(Settings|Launcher|General)\]$");
            if (m.Success && accountSet.Add(m.Groups[1].Value))
                accounts.Add(m.Groups[1].Value);
        }
        if (accounts.Count == 0) return content;

        var sections = new Dictionary<string, (int start, int end)>(StringComparer.OrdinalIgnoreCase);
        void RebuildSections()
        {
            sections.Clear();
            string cur = null;
            int start = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                var tr = lines[i].Trim();
                if (tr.StartsWith("[") && tr.EndsWith("]"))
                {
                    if (cur != null) sections[cur] = (start, i);
                    cur = tr;
                    start = i;
                }
            }
            if (cur != null) sections[cur] = (start, lines.Count);
        }

        RebuildSections();
        foreach (var acc in accounts)
        {
            var secName = $"[{acc}_Settings]";
            if (!sections.ContainsKey(secName))
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add("");
                lines.Add(secName);
                RebuildSections();
            }

            foreach (var key in catalogKeys)
            {
                var (s0, s1) = sections[secName];
                var enPrefix = key + "_AdditionalCommandsEnabled=";
                var cmdPrefix = key + "_AdditionalCommands=";
                int enIdx = -1, cmdIdx = -1;
                for (int i = s0 + 1; i < s1; i++)
                {
                    var tr = lines[i].Trim();
                    if (tr.StartsWith(enPrefix, StringComparison.OrdinalIgnoreCase)) enIdx = i;
                    else if (tr.StartsWith(cmdPrefix, StringComparison.OrdinalIgnoreCase)) cmdIdx = i;
                }

                if (enIdx >= 0)
                    lines[enIdx] = enPrefix + "True";
                else
                {
                    int insertAt = s1;
                    while (insertAt > s0 + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;
                    lines.Insert(insertAt, enPrefix + "True");
                    if (cmdIdx >= insertAt) cmdIdx++;
                    s1++;
                }

                if (cmdIdx >= 0)
                {
                    var val = lines[cmdIdx].Split('=', 2)[1].Trim();
                    var nextVal = MergeLaunchArgs(val, noBattlEye, forceEnglish);
                    if (!string.Equals(val, nextVal, StringComparison.Ordinal))
                        lines[cmdIdx] = cmdPrefix + nextVal;
                }
                else
                {
                    int insertAt = s1;
                    while (insertAt > s0 + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;
                    lines.Insert(insertAt, cmdPrefix + MergeLaunchArgs("", noBattlEye, forceEnglish));
                }
                RebuildSections();
            }
        }

        return string.Join(eol, lines);
    }

    public void ClearLauncherAutoLogin(Platform p)
    {
        switch (p)
        {
            case Platform.Steam:
                try
                {
                    Registry.SetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "AutoLoginUser", "", RegistryValueKind.String);
                    Registry.SetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RememberPassword", 0, RegistryValueKind.DWord);
                }
                catch { }
                try
                {
                    var steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                                    ?? (SteamExe != null ? Path.GetDirectoryName(SteamExe) : null);
                    var vdf = steamPath != null ? Path.Combine(steamPath, "config", "loginusers.vdf") : null;
                    if (vdf != null && File.Exists(vdf))
                    {
                        var text = File.ReadAllText(vdf, Encoding.UTF8);
                        var updated = Regex.Replace(text, "(\"(?:AllowAutoLogin|AutoLogin|MostRecent)\"\\s+\")1(\")", "${1}0${2}", RegexOptions.IgnoreCase);
                        if (updated != text) File.WriteAllText(vdf, updated, new UTF8Encoding(false));
                    }
                }
                catch { }
                break;

            case Platform.Epic:
                try
                {
                    var cfgBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"EpicGamesLauncher\Saved\Config");
                    foreach (var sub in new[] { "WindowsEditor", "Windows", "WindowsClient" })
                    {
                        var ini = Path.Combine(cfgBase, sub, "GameUserSettings.ini");
                        if (!File.Exists(ini)) continue;
                        var lines = File.ReadAllLines(ini, Encoding.UTF8);
                        var outLines = new List<string>(lines.Length);
                        string section = "";
                        foreach (var line in lines)
                        {
                            var tr = line.Trim();
                            if (tr.StartsWith("[") && tr.EndsWith("]"))
                            {
                                section = tr;
                                outLines.Add(line);
                                continue;
                            }
                            if (string.Equals(section, "[RememberMe]", StringComparison.OrdinalIgnoreCase))
                            {
                                if (tr.StartsWith("Enable=", StringComparison.OrdinalIgnoreCase)) { outLines.Add("Enable=False"); continue; }
                                if (tr.StartsWith("Data=", StringComparison.OrdinalIgnoreCase)) continue;
                            }
                            else if (string.Equals(section, "[Offline]", StringComparison.OrdinalIgnoreCase))
                            {
                                if (tr.StartsWith("Data=", StringComparison.OrdinalIgnoreCase)) continue;
                            }
                            outLines.Add(line);
                        }
                        File.WriteAllLines(ini, outLines, new UTF8Encoding(false));
                    }
                }
                catch { }
                break;

            case Platform.Rockstar:
                foreach (var docs in GetCandidateDocumentsDirs())
                {
                    try
                    {
                        var rsg = Path.Combine(docs, "Rockstar Games");
                        if (Directory.Exists(rsg))
                        {
                            foreach (var f in Directory.GetFiles(rsg, "autosignin.dat", SearchOption.AllDirectories))
                                try { File.Delete(f); } catch { }
                        }
                    }
                    catch { }
                }
                break;
        }
    }

    public void OpenLauncherSignIn(Platform p)
    {
        switch (p)
        {
            case Platform.Steam:
                if (SteamExe == null || !File.Exists(SteamExe)) throw new Exception("Steam не найден.");
                Process.Start(new ProcessStartInfo(SteamExe) { UseShellExecute = true });
                break;
            case Platform.Epic:
                var epicExe = EpicExe;
                if (epicExe != null && File.Exists(epicExe))
                    Process.Start(new ProcessStartInfo(epicExe) { WorkingDirectory = Path.GetDirectoryName(epicExe), UseShellExecute = true });
                else
                    Open("com.epicgames.launcher://");
                break;
            case Platform.Rockstar:
                if (!File.Exists(RockstarPatcher)) throw new Exception("Rockstar Launcher не найден.");
                Process.Start(new ProcessStartInfo(RockstarPatcher) { WorkingDirectory = Cfg.RockstarLauncherDir, UseShellExecute = true });
                break;
        }
    }

    /// Следим после запуска: не переписал ли лаунчер файлы и стартовала ли игра.
    public void Watch(Edition e, Platform p, Action<string> status, CancellationToken ct)
    {
        bool warned = false;
        for (int i = 0; i < 90 && !ct.IsCancellationRequested; i++)
        {
            Thread.Sleep(2000);
            var gp = GameProcesses().Where(x => x.ProcessName.StartsWith("GTA5")).ToList();
            if (gp.Any()) { status($"Игра запущена ({gp[0].ProcessName}.exe) ✔"); Log($"{e.Name}: игра запущена."); return; }
            if (!warned && !GameMatches(e, p))
            {
                warned = true;
                Log($"ВНИМАНИЕ: пока игра запускалась, кто-то изменил файлы {e.Name} (скорее всего лаунчер). Если игра не стартует — закрой лаунчеры и нажми «Играть» ещё раз.");
                status("Лаунчер изменил файлы — смотри журнал");
            }
        }
        if (!ct.IsCancellationRequested) status("Игра не стартовала за 3 минуты — проверь окно лаунчера");
    }

    static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    // ================= пересохранение профиля (защищённое) =================

    public class CaptureFile { public string File; public string State; }

    /// Что произойдёт при пересохранении. Возвращает ошибку, если пересохранять нельзя.
    public (List<CaptureFile> files, string error) CapturePreview(Edition e, Platform p)
    {
        var list = SwapList(e, p);
        var res = new List<CaptureFile>();
        if (list.Count == 0) return (res, "У этого профиля нет списка файлов (swap.txt).");
        if (RealPath(e.GamePath) == null) return (res, "Папка игры не найдена.");
        if (GameProcesses().Any()) return (res, "Закрой игру.");

        foreach (var f in list)
        {
            var g = Path.Combine(e.GamePath, f);
            var pf = ProfileFile(e, p, f);
            res.Add(new CaptureFile
            {
                File = f,
                State = !File.Exists(g) ? "нет в папке игры!" : !File.Exists(pf) ? "новый" : SameFile(g, pf) ? "без изменений" : "ИЗМЕНИТСЯ"
            });
        }
        if (res.Any(x => x.State == "нет в папке игры!")) return (res, "В папке игры не хватает файлов этого профиля.");
        if (HasProfile(e, p) && GameMatches(e, p)) return (res, "Файлы в папке уже совпадают с этим профилем — пересохранять нечего.");
        foreach (var other in Enum.GetValues<Platform>().Where(x => x != p))
            if (GameMatches(e, other))
                return (res, $"Сейчас в папке игры лежат файлы профиля {other}, а не {p}. Сначала дай лаунчеру {p} проверить файлы, потом пересохраняй.");
        if (SwapList(e, p).Any(f => Enum.GetValues<Platform>().Where(x => x != p).Any(o => SameFile(Path.Combine(e.GamePath, f), ProfileFile(e, o, f)) && f == "title.rgl")))
            return (res, "title.rgl в папке совпадает с другим лаунчером — это не файл " + p + ".");
        return (res, null);
    }

    public void Capture(Edition e, Platform p)
    {
        var (_, err) = CapturePreview(e, p);
        if (err != null) throw new Exception(err);
        var bak = BackupProfile(e, p);
        foreach (var f in SwapList(e, p))
        {
            var dst = ProfileFile(e, p, f);
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            if (File.Exists(dst)) File.SetAttributes(dst, FileAttributes.Normal);
            File.Copy(Path.Combine(e.GamePath, f), dst, true);
        }
        LockProfiles();
        Log($"{e.Name}: профиль {p} пересохранён. Старая версия: {Path.GetFileName(bak)}.");
    }

    string BackupProfile(Edition e, Platform p)
    {
        var bak = Path.Combine(ProfileDir(e, p), "backups", DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        while (Directory.Exists(bak)) { Thread.Sleep(5); bak = Path.Combine(ProfileDir(e, p), "backups", DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")); }
        foreach (var f in SwapList(e, p))
        {
            var src = ProfileFile(e, p, f);
            if (!File.Exists(src)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(bak, f)));
            File.Copy(src, Path.Combine(bak, f), true);
        }
        return bak;
    }

    public List<Backup> Backups(Edition e, Platform p)
    {
        var d = Path.Combine(ProfileDir(e, p), "backups");
        if (!Directory.Exists(d)) return new();
        return Directory.GetDirectories(d)
            .Select(x => DateTime.TryParseExact(Path.GetFileName(x), new[] { "yyyyMMdd_HHmmss_fff", "yyyyMMdd_HHmmss" }, null, System.Globalization.DateTimeStyles.None, out var t) ? new Backup { Dir = x, Time = t } : null)
            .Where(x => x != null).OrderByDescending(x => x.Time).ToList();
    }

    public void RestoreBackup(Edition e, Platform p, Backup b)
    {
        var cur = BackupProfile(e, p);
        foreach (var f in SwapList(e, p))
        {
            var src = Path.Combine(b.Dir, f);
            if (!File.Exists(src)) continue;
            var dst = ProfileFile(e, p, f);
            if (File.Exists(dst)) File.SetAttributes(dst, FileAttributes.Normal);
            File.Copy(src, dst, true);
        }
        LockProfiles();
        Log($"{e.Name}: профиль {p} восстановлен из копии {b}. Текущий сохранён в {Path.GetFileName(cur)}.");
    }

    // ================= перенос на другой диск =================

    public static long DirSize(string dir) =>
        new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Sum(f => f.Length);

    public List<string> MoveBlockers(Edition e)
    {
        var r = new List<string>();
        if (GameProcesses().Any()) r.Add("игра запущена");
        if (RealPath(e.GamePath) == null) r.Add("папка игры не найдена");
        return r;
    }

    /// target — новая папка игры. Если target == SteamPath, игра возвращается в папку Steam.
    public void Move(Edition e, string target, Action<long, long> progress, CancellationToken ct = default)
    {
        target = Path.GetFullPath(target.TrimEnd('\\'));
        var steam = Path.GetFullPath(e.GamePath.TrimEnd('\\'));
        var real = RealPath(steam) ?? throw new Exception("Папка игры не найдена: " + steam);
        bool backToSteam = SamePath(target, steam);

        if (SamePath(target, real)) throw new Exception("Игра уже лежит в этой папке.");
        var bl = MoveBlockers(e);
        if (!SkipLauncherCheck) CloseLaunchers(RunningLaunchers());
        if (!SkipLauncherCheck && RunningLaunchers().Any()) bl.Add("не закрылись: " + string.Join(", ", RunningLaunchers()));
        if (bl.Any()) throw new Exception("Нельзя переносить: " + string.Join(", ", bl) + ".");
        if (!backToSteam && Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            throw new Exception("Папка назначения не пустая: " + target);
        if (target.StartsWith(real + "\\", StringComparison.OrdinalIgnoreCase)) throw new Exception("Нельзя переносить внутрь самой игры.");

        string dest = backToSteam ? steam + "__moving" : target;
        bool sameVolume = string.Equals(Path.GetPathRoot(real), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));

        if (sameVolume)
        {
            Log("Тот же диск — просто перемещаю папку...");
            if (Directory.Exists(dest)) Directory.Delete(dest);
            Directory.Move(real, dest);
        }
        else
        {
            long total = DirSize(real);
            var drive = new DriveInfo(Path.GetPathRoot(dest));
            if (drive.AvailableFreeSpace < total + (1L << 30))
                throw new Exception($"На диске {drive.Name} мало места: нужно {(total >> 30) + 1} ГБ, свободно {drive.AvailableFreeSpace >> 30} ГБ.");
            if (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any()) throw new Exception("Временная папка уже существует: " + dest);
            Log($"Копирую {total >> 30} ГБ в {dest}...");
            try
            {
                long done = 0;
                var buf = new byte[8 << 20];
                foreach (var src in Directory.EnumerateFiles(real, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                {
                    var rel = Path.GetRelativePath(real, src);
                    var dst = Path.Combine(dest, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
                    using (var o = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None, 1))
                    {
                        int n;
                        while ((n = i.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            o.Write(buf, 0, n); done += n; progress?.Invoke(done, total);
                        }
                    }
                    File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(src));
                    if (new FileInfo(dst).Length != new FileInfo(src).Length) throw new Exception("Ошибка копирования: " + rel);
                }
                long copied = DirSize(dest);
                if (copied != total) throw new Exception($"Размер копии не совпал ({copied} != {total}).");
            }
            catch
            {
                Log("Перенос прерван — удаляю недоделанную копию, оригинал не тронут.");
                try { DeleteRealDir(dest); } catch (Exception ex) { Log("Не удалось удалить " + dest + ": " + ex.Message); }
                throw;
            }
            Log("Копия проверена, удаляю старую папку...");
            DeleteRealDir(real);
        }

        var steamInfo = new DirectoryInfo(steam);
        if (steamInfo.Exists && steamInfo.LinkTarget != null) Directory.Delete(steam); // удаляет только ссылку
        if (backToSteam) Directory.Move(dest, steam);
        else MakeJunction(steam, target);

        Log(backToSteam ? $"{e.Name} возвращена в {steam}." : $"{e.Name} перенесена в {target}. Steam/Rockstar/Epic видят её по старым путям.");
    }

    public static void DeleteRealDir(string dir)
    {
        var di = new DirectoryInfo(dir);
        if (!di.Exists) return;
        if (di.LinkTarget != null) throw new Exception("Отказ: " + dir + " — ссылка, а не папка.");
        foreach (var f in di.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            f.Attributes = FileAttributes.Normal;
        di.Delete(true);
    }

    public static void MakeJunction(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link));
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.Arguments = $"/c mklink /J \"{link}\" \"{target}\"";
        using var p = Process.Start(psi);
        p.WaitForExit();
        if (p.ExitCode != 0 || RealPath(link) == null) throw new Exception("Не удалось создать ссылку " + link);
    }

    // ================= диски =================

    /// Тип дисков (SSD/HDD) по буквам. Медленно (~1-2 с) — вызывать в фоне.
    public static Dictionary<string, string> DriveTypes()
    {
        var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"Get-Partition | ? DriveLetter | % { $d = Get-PhysicalDisk -DeviceNumber $_.DiskNumber -ErrorAction SilentlyContinue; \\\"$($_.DriveLetter)=$($d.MediaType)=$($d.FriendlyName)\\\" }\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi);
            foreach (var line in p.StandardOutput.ReadToEnd().Split('\n'))
            {
                var parts = line.Trim().Split('=');
                if (parts.Length >= 2 && parts[0].Length == 1) r[parts[0]] = parts[1] == "Unspecified" ? "?" : parts[1];
            }
            p.WaitForExit(5000);
        }
        catch { }
        return r;
    }
}
