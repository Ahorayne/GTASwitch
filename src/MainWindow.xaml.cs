using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace GTASwitch;

public class CheckVM
{
    public Check Src { get; set; }
    public string Glyph => Src.Level switch { Level.Ok => "\uE73E", Level.Info => "\uE946", Level.Warn => "\uE7BA", _ => "\uEA39" };
    public Brush Brush => (Brush)Application.Current.Resources[Src.Level switch { Level.Ok => "OkBrush", Level.Info => "InfoBrush", Level.Warn => "WarnBrush", _ => "ErrBrush" }];
    public string Text => Src.Text;
    public string ActionText => Src.ActionText;
    public Visibility ActionVisibility => Src.HasAction ? Visibility.Visible : Visibility.Collapsed;
}

public class DriveVM
{
    public string Title { get; set; }
    public string Line1 { get; set; }
    public string Line2 { get; set; }
    public Brush Line2Brush { get; set; }
    public bool Enabled { get; set; }
    public string Target { get; set; }
}

public class ProfileRow
{
    public string Edition { get; set; }
    public string Platform { get; set; }
    public string Files { get; set; }
    public string Saved { get; set; }
    public string State { get; set; }
    public Brush StateBrush { get; set; }
}

public partial class MainWindow : Window
{
    readonly Core core;
    readonly CliProxyManager cliProxy;
    readonly TrayManager tray;
    readonly string logFile;
    readonly List<string> allLogLines = new();
    Dictionary<string, string> driveTypes = new();
    readonly Dictionary<string, long> sizes = new();
    bool busy, moving, forceExit, trayBalloonShown;
    CancellationTokenSource moveCts, watchCts;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };

    Edition Ed => core.GetEdition(rbLeg.IsChecked == true ? "legacy" : "enhanced");
    Edition Any(string id) => core.GetEdition(id) ?? core.Cfg.Editions.FirstOrDefault();
    Platform Pl => rbRockstar.IsChecked == true ? Platform.Rockstar : rbEpic.IsChecked == true ? Platform.Epic : Platform.Steam;
    Edition DEd => Any(dLeg.IsChecked == true ? "legacy" : "enhanced");
    Edition PEd => Any(pLeg.IsChecked == true ? "legacy" : "enhanced");
    Platform PPl => pRockstar.IsChecked == true ? Platform.Rockstar : pEpic.IsChecked == true ? Platform.Epic : Platform.Steam;

    static Brush Res(string k) => (Brush)Application.Current.Resources[k];

    public MainWindow()
    {
        InitializeComponent();
        // данные лежат рядом с exe (для отладки можно переопределить через GTASWITCH_ROOT)
        var root = Environment.GetEnvironmentVariable("GTASWITCH_ROOT") ?? Path.GetDirectoryName(Environment.ProcessPath);
        if (Environment.GetEnvironmentVariable("GTASWITCH_ROOT") == null && Path.GetFileName(Environment.ProcessPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) root = AppContext.BaseDirectory.TrimEnd('\\');
        logFile = Path.Combine(root, "log.txt");
        core = new Core(root) { Log = AppendLog, SkipLauncherCheck = Environment.GetEnvironmentVariable("GTASWITCH_NOCLOSE") == "1" }; // NOCLOSE — только для отладки
        cliProxy = new CliProxyManager(root);
        try { core.LockProfiles(); } catch (Exception ex) { AppendLog("Не удалось защитить профили: " + ex.Message); }

        (core.Cfg.LastEdition == "legacy" ? rbLeg : rbEnh).IsChecked = true;
        (core.Cfg.LastPlatform switch { "Rockstar" => rbRockstar, "Epic" => rbEpic, _ => rbSteam }).IsChecked = true;
        try
        {
            if (File.Exists(logFile))
            {
                allLogLines.AddRange(File.ReadLines(logFile).TakeLast(500));
                RefreshLogView();
            }
        }
        catch { }
        InitOrders();
        tray = new TrayManager(
            () => Dispatcher.Invoke(ShowFromTray),
            () => Dispatcher.Invoke(ToggleCliProxyConsoleFromTray),
            () => Dispatcher.Invoke(() => QuickAiChatToggle_Click(null, null)),
            () => Dispatcher.Invoke(ExitFromTray),
            () => Dispatcher.Invoke(() => { ShowFromTray(); FixRockstar1007_Click(null, null); }));
        if (App.StartInTray)
        {
            ShowInTaskbar = false;
            WindowState = WindowState.Minimized;
        }

        SourceInitialized += (_, _) =>
        {
            int dark = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
        };
        Loaded += async (_, _) =>
        {
            if (core.Cfg.AutoStartCliProxy && cliProxy.IsInstalled && !cliProxy.IsRunning)
            {
                try { cliProxy.Start(); AppendLog("CLIProxyAPI запущен автоматически (в фоне, без cmd)."); }
                catch (Exception ex) { AppendLog("Автозапуск CLIProxyAPI: " + ex.Message); }
                UpdateCliProxyStatus();
            }
            else if (cliProxy.IsRunning)
            {
                UpdateCliProxyStatus();
            }
            if (core.Cfg.ShowCliProxyConsole && !App.StartInTray)
                OpenCliConsoleWindow();
            if (App.StartInTray)
            {
                Hide();
                AppendLog("GTASwitch запущен в трее (--tray).");
            }
            if (!core.Cfg.Editions.Any() && core.Cfg.AutoSwapFiles) navSetup.IsChecked = true;
            else navOrders.IsChecked = true;
            if (core.Cfg.AutoCheckUpdates)
                _ = CheckUpdatesSilentOnStartupAsync();
            RefreshAll();
            await Task.Run(() =>
            {
                driveTypes = Core.DriveTypes();
                foreach (var e in core.Cfg.Editions) UpdateSize(e);
            });
            RefreshAll();
            if (pageSetup.Visibility == Visibility.Visible && session == null) BuildSetup();
            // отладка: GTASWITCH_DEMO_SESSION=Rockstar|Epic|Steam — сразу открыть панель настройки (вместе с GTASWITCH_NOCLOSE=1)
            if (Enum.TryParse<Platform>(Environment.GetEnvironmentVariable("GTASWITCH_DEMO_SESSION"), out var demo) && core.Cfg.Editions.Any())
            { navSetup.IsChecked = true; StartSession(core.Cfg.Editions[0], demo, confirm: false); }
        };
        Activated += (_, _) => RefreshAll();
        timer.Tick += (_, _) => { if (IsActive || pagePlay.Visibility == Visibility.Visible) RefreshAll(light: true); };
        timer.Start();
        Closing += (_, ev) =>
        {
            if (moving && MessageBox.Show(this, "Идёт перенос игры. Если закрыть программу, перенос прервётся (оригинал останется на месте).\nЗакрыть?",
                    "GTA Switcher", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                ev.Cancel = true;
                return;
            }
            if (!forceExit && core.Cfg.MinimizeToTray)
            {
                ev.Cancel = true;
                HideToTray();
                return;
            }
            moveCts?.Cancel();
            CloseCliConsoleWindow(fromAppShutdown: true);
            cliProxy.StopOwned();
            tray?.Dispose();
        };
    }

    void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        if (!trayBalloonShown)
        {
            trayBalloonShown = true;
            tray?.ShowBalloon("GTA Switcher работает в трее", "Отслеживание заказов, ИИ-чата FunPay и CLIProxyAPI продолжается в фоне.");
        }
    }

    void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    void ToggleCliProxyConsoleFromTray()
    {
        chkShowCliProxyConsole.IsChecked = !(chkShowCliProxyConsole.IsChecked == true);
    }

    void ExitFromTray()
    {
        forceExit = true;
        Close();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    void UpdateSize(Edition e)
    {
        var r = Core.RealPath(e.GamePath);
        try { lock (sizes) sizes[e.Id] = r == null ? 0 : Core.DirSize(r); } catch { }
    }

    // ================= общее =================

    void AppendLog(string s)
    {
        var line = $"[{DateTime.Now:dd.MM HH:mm:ss}] {s}";
        try { File.AppendAllText(logFile, line + "\r\n"); } catch { }
        Dispatcher.BeginInvoke(() =>
        {
            allLogLines.Add(line);
            if (allLogLines.Count > 800) allLogLines.RemoveAt(0);
            if (LineMatchesLogFilter(line))
            {
                logBox.AppendText(line + "\r\n");
                logBox.ScrollToEnd();
            }
            if (line.Contains("[ИИ-чат", StringComparison.OrdinalIgnoreCase))
                RefreshAiRecentLog();
        });
    }

    bool LineMatchesLogFilter(string line)
    {
        if (string.IsNullOrEmpty(line)) return false;
        if (logFilterAi?.IsChecked == true &&
            !line.Contains("[ИИ-чат", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("ИИ:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (logFilterProxy?.IsChecked == true &&
            !line.Contains("CLIProxy", StringComparison.OrdinalIgnoreCase) &&
            !line.Contains("OAuth", StringComparison.OrdinalIgnoreCase))
            return false;
        if (logFilterGame?.IsChecked == true &&
            (line.Contains("[ИИ-чат", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("CLIProxy", StringComparison.OrdinalIgnoreCase)))
            return false;

        var q = logSearchBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(q) && !line.Contains(q, StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    void RefreshLogView()
    {
        if (logBox == null) return;
        var visible = allLogLines.Where(LineMatchesLogFilter).TakeLast(400);
        logBox.Text = visible.Any() ? string.Join("\r\n", visible) + "\r\n" : "";
        logBox.ScrollToEnd();
    }

    void RefreshAiRecentLog()
    {
        if (aiRecentLogBox == null) return;
        var aiLines = allLogLines
            .Where(l => l.Contains("[ИИ-чат", StringComparison.OrdinalIgnoreCase))
            .TakeLast(40)
            .ToList();
        aiRecentLogBox.Text = aiLines.Count > 0
            ? string.Join("\r\n", aiLines)
            : "Пока нет событий ИИ-чата в этом сеансе.";
        aiRecentLogBox.ScrollToEnd();
    }

    void LogFilter_Changed(object sender, RoutedEventArgs e) => RefreshLogView();
    void LogSearch_Changed(object sender, TextChangedEventArgs e) => RefreshLogView();
    void ClearLogView_Click(object sender, RoutedEventArgs e) { allLogLines.Clear(); logBox?.Clear(); RefreshAiRecentLog(); }
    void OpenLogAi_Click(object sender, RoutedEventArgs e) { if (logFilterAi != null) logFilterAi.IsChecked = true; navLog.IsChecked = true; }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (core == null) return;
        pageOrders.Visibility = navOrders.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageAiChat.Visibility = navAiChat.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pagePlay.Visibility = navPlay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageSettings.Visibility = navSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageDisks.Visibility = navDisks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageProfiles.Visibility = navProfiles.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageGuide.Visibility = navGuide.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageLog.Visibility = navLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        pageSetup.Visibility = navSetup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (navProfiles.IsChecked != true && unlock.IsChecked == true) unlock.IsChecked = false; // ушёл со страницы — снова под замок
        foreach (var sv in new[] { pageOrders, pageAiChat, pageDisks, pageProfiles, pageGuide, pageSetup }) sv.ScrollToTop();
        if (navSetup.IsChecked == true) BuildSetup();
        if (navOrders.IsChecked == true) _ = PollOrdersAsync();
        if (navAiChat.IsChecked == true) RefreshAiRecentLog();
        UpdateSidebarAndKpis();
        RefreshAll();
    }

    void RefreshAll(bool light = false)
    {
        if (core == null || busy) return;
        try
        {
            RefreshPlay();
            if (pageDisks.Visibility == Visibility.Visible) RefreshDisks(light);
            if (pageProfiles.Visibility == Visibility.Visible && !light) RefreshProfiles();
        }
        catch (Exception ex) { playStatus.Text = "Ошибка обновления: " + ex.Message; }
    }

    string DiskLabel(string path)
    {
        if (path == null) return "диск не найден";
        var letter = Path.GetPathRoot(path).Substring(0, 1);
        return driveTypes.TryGetValue(letter, out var t) ? $"{letter}: · {t}" : $"{letter}:";
    }

    string SizeLabel(Edition e) { lock (sizes) return sizes.TryGetValue(e.Id, out var s) && s > 0 ? $"{s / (1L << 30)} ГБ" : "…"; }

    async Task RunBusy(Func<Task> a)
    {
        busy = true;
        btnPlay.IsEnabled = btnSwitchOnly.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try { await a(); }
        catch (OperationCanceledException) { AppendLog("Отменено."); }
        catch (Exception ex) { AppendLog("ОШИБКА: " + ex.Message); MessageBox.Show(this, ex.Message, "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { busy = false; Mouse.OverrideCursor = null; RefreshAll(); }
    }

    // ================= ЗАПУСК =================

    string launchNote;
    void Selection_Changed(object sender, RoutedEventArgs e) { launchNote = null; RefreshAll(); }
    void Refresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    void RefreshPlay()
    {
        foreach (var (ed, path, disk, size, cur, rb) in new[] {
            (core.GetEdition("enhanced"), enhPath, enhDisk, enhSize, enhCur, rbEnh),
            (core.GetEdition("legacy"), legPath, legDisk, legSize, legCur, rbLeg) })
        {
            rb.IsEnabled = ed != null;
            if (ed == null)
            {
                path.Text = "не настроена — вкладка «Настройка»";
                disk.Text = size.Text = cur.Text = "—";
                continue;
            }
            var real = Core.RealPath(ed.GamePath);
            path.Text = real ?? "папка не найдена";
            path.ToolTip = real;
            disk.Text = DiskLabel(real);
            size.Text = SizeLabel(ed);
            var c = core.CurrentPlatform(ed);
            cur.Text = c != null ? "файлы: " + c : "файлы: ?";
            cur.Foreground = c != null ? Res("Muted") : Res("WarnBrush");
        }

        var se = core.GetEdition("enhanced"); var sl = core.GetEdition("legacy");
        sideStatus.Text = $"Enhanced: {(se == null ? "—" : core.CurrentPlatform(se)?.ToString() ?? "?")}\nLegacy: {(sl == null ? "—" : core.CurrentPlatform(sl)?.ToString() ?? "?")}";

        var e = Ed;
        if (e == null)
        {
            var other = core.Cfg.Editions.FirstOrDefault();
            if (other != null) { (other.Id == "legacy" ? rbLeg : rbEnh).IsChecked = true; return; }
            if (!core.Cfg.AutoSwapFiles)
            {
                var checksNoEd = core.PreflightChecks(null, Pl);
                checksList.ItemsSource = checksNoEd.Select(c => new CheckVM { Src = c }).ToList();
                bool blockedNoEd = checksNoEd.Any(c => c.Blocking);
                btnPlay.IsEnabled = !blockedNoEd && !busy && !moving && session == null;
                btnSwitchOnly.IsEnabled = false;
                btnSwitchOnly.Visibility = Visibility.Collapsed;
                playSummary.Text = $"{(rbLeg.IsChecked == true ? "GTA V Legacy" : "GTA V Enhanced")}  ·  {(Pl == Platform.Epic ? "Epic Games" : Pl.ToString())}";
                playStatus.Text = launchNote ?? (blockedNoEd ? "Запуск заблокирован — смотри проверки выше" : "Подготовка лаунчера без подмены файлов");
                foreach (var tb in new[] { stSteam, stRockstar, stEpic }) tb.Text = "без подмены файлов";
                return;
            }
            checksList.ItemsSource = new[] { new CheckVM { Src = new Check { Level = Level.Info, Text = "Программа ещё не настроена. Открой вкладку «Настройка» — это займёт пару минут." } } };
            btnPlay.IsEnabled = btnSwitchOnly.IsEnabled = false;
            playSummary.Text = "Нужна настройка";
            playStatus.Text = "";
            foreach (var tb in new[] { stSteam, stRockstar, stEpic }) tb.Text = "";
            return;
        }
        var current = core.CurrentPlatform(e);
        foreach (var (p, tb) in new[] { (Platform.Steam, stSteam), (Platform.Rockstar, stRockstar), (Platform.Epic, stEpic) })
        {
            var parts = new List<string>();
            if (core.Cfg.AutoSwapFiles)
            {
                parts.Add(core.HasProfile(e, p) && Core.LauncherPath(e, p) != null ? "профиль ✔" : "не настроен");
                if (current == p) parts.Add("сейчас в папке");
            }
            else parts.Add("режим без подмены");
            bool running = p switch { Platform.Steam => Core.SteamRunning, Platform.Epic => Core.EpicRunning, _ => core.RockstarRunning };
            if (running) parts.Add("открыт");
            tb.Text = string.Join(" · ", parts);
        }

        var checks = core.PreflightChecks(e, Pl);
        checksList.ItemsSource = checks.Select(c => new CheckVM { Src = c }).ToList();
        bool blocked = checks.Any(c => c.Blocking);
        btnPlay.IsEnabled = !blocked && !busy && !moving && session == null;
        btnSwitchOnly.IsEnabled = core.Cfg.AutoSwapFiles && !blocked && !busy && !moving && session == null;
        btnSwitchOnly.Visibility = core.Cfg.AutoSwapFiles ? Visibility.Visible : Visibility.Collapsed;
        if (session != null) { playStatus.Text = "Идёт настройка лаунчера — закончи её на вкладке «Настройка»"; return; }
        playSummary.Text = $"{e.Name}  ·  {(Pl == Platform.Epic ? "Epic Games" : Pl.ToString())}";
        if (watchCts == null || watchCts.IsCancellationRequested)
            playStatus.Text = launchNote ?? (blocked ? "Запуск заблокирован — смотри проверки выше" : checks.Any(c => c.Level == Level.Warn) ? "Есть предупреждения, но можно продолжать" : "Готово к подготовке лаунчера");
    }

    async void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CheckVM vm) return;
        var a = vm.Src;
        if (a.ActionText.StartsWith("Закрыть игру") &&
            MessageBox.Show(this, "Игра будет закрыта принудительно — несохранённый прогресс пропадёт. Продолжить?", "Закрыть GTA", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (a.ActionText.Contains("Epic") &&
            MessageBox.Show(this, "Epic будет закрыт принудительно. Если он сейчас что-то качает — загрузка встанет на паузу. Продолжить?", "Закрыть Epic", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusy(() => Task.Run(a.Action));
    }

    async void Play_Click(object sender, RoutedEventArgs e)
    {
        var ed = Ed; var pl = Pl;
        var warns = core.PreflightChecks(ed, pl).Where(c => c.Level == Level.Warn).ToList();
        if (warns.Any() && MessageBox.Show(this, "Есть предупреждения:\n\n• " + string.Join("\n• ", warns.Select(w => w.Text)) + "\n\nВсё равно продолжить?",
                "GTA Switcher", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        watchCts?.Cancel();
        var running = core.RunningLaunchers();
        if (running.Any()) playStatus.Text = "Закрываю " + string.Join(", ", running) + "…";
        bool ok = false;
        await RunBusy(() => Task.Run(() =>
        {
            core.LaunchForOrder(ed, pl);
            ok = true;
        }));
        if (!ok || (ed != null && core.Cfg.AutoSwapFiles && core.CurrentPlatform(ed) != pl)) return;

        launchNote = $"Лаунчер {pl} открыт — войди в аккаунт и запускай GTA через Cherax ✔";
        playStatus.Text = launchNote;
    }

    async void SwitchOnly_Click(object sender, RoutedEventArgs e)
    {
        var ed = Ed; var pl = Pl;
        if (ed == null) return;
        await RunBusy(() => Task.Run(() => core.Switch(ed, pl)));
        if (core.CurrentPlatform(ed) == pl) playStatus.Text = $"Файлы {pl} на месте — запускай из лаунчера.";
    }

    // ================= ДИСКИ =================

    void DiskEdition_Changed(object sender, RoutedEventArgs e) { if (core != null) { dTarget.Text = ""; RefreshDisks(false); } }

    void RefreshDisks(bool light)
    {
        var e = DEd;
        if (e == null) { dCurPath.Text = "Сначала настройка"; dCurInfo.Text = ""; driveList.ItemsSource = null; btnMove.IsEnabled = false; return; }
        dEnh.IsEnabled = core.GetEdition("enhanced") != null; dLeg.IsEnabled = core.GetEdition("legacy") != null;
        var real = Core.RealPath(e.GamePath);
        long size; lock (sizes) sizes.TryGetValue(e.Id, out size);
        dCurPath.Text = real ?? "папка не найдена";
        string free = "";
        try { if (real != null) free = $"на диске свободно {new DriveInfo(Path.GetPathRoot(real)).AvailableFreeSpace >> 30} ГБ"; } catch { }
        dCurInfo.Text = $"{DiskLabel(real)} · игра {SizeLabel(e)} · {free}" +
                        (real != null && !string.Equals(real.TrimEnd('\\'), Path.GetFullPath(e.GamePath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                            ? $"\nСтарый путь Steam ведёт сюда через ссылку: {e.GamePath}" : "");

        var bl = core.MoveBlockers(e);
        var open = core.RunningLaunchers();
        dBlockBox.Visibility = (bl.Any() || open.Any()) && !moving ? Visibility.Visible : Visibility.Collapsed;
        dBlockers.Text = bl.Any() ? "Перед переносом: " + string.Join(", ", bl) + "."
                                  : $"Открыт {string.Join(", ", open)} — закрою автоматически перед переносом.";
        btnMove.IsEnabled = !bl.Any() && !moving && !string.IsNullOrWhiteSpace(dTarget.Text);

        if (light) return;
        var list = new List<DriveVM>();
        if (real != null && !string.Equals(real.TrimEnd('\\'), Path.GetFullPath(e.GamePath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.GetPathRoot(e.GamePath);
            long f = 0; try { f = new DriveInfo(root).AvailableFreeSpace; } catch { }
            bool same = string.Equals(root, Path.GetPathRoot(real), StringComparison.OrdinalIgnoreCase);
            bool ok = same || f > size + (1L << 30);
            list.Add(new DriveVM { Title = "↩ Вернуть на место", Line1 = $"{DiskLabel(e.GamePath)}", Line2 = ok ? $"{f >> 30} ГБ свободно" : $"мало места: нужно {(size >> 30) + 1} ГБ",
                Line2Brush = ok ? Res("Muted") : Res("ErrBrush"), Enabled = ok, Target = e.GamePath });
        }
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            if (real != null && string.Equals(d.Name, Path.GetPathRoot(real), StringComparison.OrdinalIgnoreCase)) continue;
            var letter = d.Name.Substring(0, 1);
            bool ok = d.AvailableFreeSpace > size + (1L << 30);
            list.Add(new DriveVM
            {
                Title = $"Диск {letter}:",
                Line1 = driveTypes.TryGetValue(letter, out var t) ? t + (string.IsNullOrEmpty(d.VolumeLabel) ? "" : " · " + d.VolumeLabel) : d.VolumeLabel,
                Line2 = ok ? $"{d.AvailableFreeSpace >> 30} ГБ свободно" : $"мало места: {d.AvailableFreeSpace >> 30} из {(size >> 30) + 1} ГБ",
                Line2Brush = ok ? Res("Muted") : Res("ErrBrush"),
                Enabled = ok && size > 0,
                Target = Path.Combine(d.Name, "Games", Path.GetFileName(e.GamePath.TrimEnd('\\')))
            });
        }
        driveList.ItemsSource = list;
    }

    void Drive_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DriveVM vm) dTarget.Text = vm.Target;
    }

    void DTarget_Changed(object sender, TextChangedEventArgs e) { if (core != null) RefreshDisks(true); }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Пустая папка, куда перенести игру" };
        if (dlg.ShowDialog(this) == true) dTarget.Text = dlg.FolderName;
    }

    async void CloseLaunchers_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Закрыть Steam, Epic и Rockstar Launcher? Если что-то качается — загрузка встанет на паузу.", "GTA Switcher",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusy(() => Task.Run(() =>
        {
            if (Core.SteamRunning) core.CloseSteam();
            if (Core.EpicRunning) core.CloseEpic();
            if (core.RockstarRunning) core.CloseRockstar();
        }));
    }

    async void Move_Click(object sender, RoutedEventArgs e)
    {
        var ed = DEd; var target = dTarget.Text.Trim();
        if (target.Length < 3) return;
        if (MessageBox.Show(this, $"Перенести {ed.Name}\n\nиз:  {Core.RealPath(ed.GamePath)}\nв:    {target}\n\nSteam, Epic и Rockstar Launcher будут закрыты автоматически. Старая папка удалится только после того, как копия будет сверена. На HDD это может занять час и больше. Компьютер не выключай.\n\nНачать?",
                "Перенос", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        moving = true;
        moveCts = new CancellationTokenSource();
        moveProgressBox.Visibility = btnCancelMove.Visibility = Visibility.Visible;
        btnMove.IsEnabled = false;
        moveProgress.Value = 0;
        var sw = Stopwatch.StartNew();
        int lastPct = -1;
        await RunBusy(() => Task.Run(() => core.Move(ed, target, (done, total) =>
        {
            int pct = (int)(done * 100 / Math.Max(total, 1));
            if (pct == lastPct) return;
            lastPct = pct;
            double mbps = done / 1048576.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.1);
            var eta = TimeSpan.FromSeconds((total - done) / 1048576.0 / Math.Max(mbps, 1));
            Dispatcher.BeginInvoke(() =>
            {
                moveProgress.Value = pct;
                moveProgressText.Text = $"{pct}% · {done >> 30} из {total >> 30} ГБ · {mbps:0} МБ/с · осталось ~{(int)eta.TotalMinutes} мин";
                Title = $"GTA Switcher — перенос {pct}%";
            });
        }, moveCts.Token)));
        moving = false;
        Title = "GTA Switcher";
        btnCancelMove.Visibility = Visibility.Collapsed;
        moveProgressText.Text = Core.RealPath(ed.GamePath) is string r ? "Сейчас лежит: " + r : "";
        dTarget.Text = "";
        await Task.Run(() => UpdateSize(ed));
        RefreshAll();
    }

    void CancelMove_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Отменить перенос? Недоделанная копия удалится, игра останется на старом месте.", "GTA Switcher",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) moveCts?.Cancel();
    }

    // ================= ПРОФИЛИ =================

    void RefreshProfiles()
    {
        var rows = new List<ProfileRow>();
        foreach (var ed in core.Cfg.Editions)
        {
            var cur = core.CurrentPlatform(ed);
            foreach (var p in Enum.GetValues<Platform>())
            {
                bool has = core.HasProfile(ed, p);
                rows.Add(new ProfileRow
                {
                    Edition = ed.Name, Platform = p.ToString(),
                    Files = string.Join(", ", core.SwapList(ed, p)),
                    Saved = core.ProfileTime(ed, p)?.ToString("dd.MM.yyyy HH:mm") ?? "—",
                    State = !has ? "✖ нет файлов" : cur == p ? "● в папке игры" : "✔ готов",
                    StateBrush = !has ? Res("ErrBrush") : cur == p ? Res("Accent") : Res("Muted"),
                });
            }
        }
        profileTable.ItemsSource = rows;
        RefreshMaint();
    }

    void Unlock_Changed(object sender, RoutedEventArgs e)
    {
        bool on = unlock.IsChecked == true;
        maintPanel.IsEnabled = on;
        maintPanel.Opacity = on ? 1 : 0.4;
        maintConfirm.Text = "";
        RefreshMaint();
    }

    void Maint_Changed(object sender, RoutedEventArgs e) { if (core != null) { maintConfirm.Text = ""; RefreshMaint(); } }

    string maintErr;

    void RefreshMaint()
    {
        if (core == null || maintPreview == null || PEd == null) return;
        var (files, err) = core.CapturePreview(PEd, PPl);
        maintErr = err;
        maintPreview.Text = files.Count == 0 ? "—" : string.Join("\n", files.Select(f => $"{f.File,-20} {f.State}"));
        maintError.Text = err == null ? "" : "✖ " + err;
        btnCapture.IsEnabled = err == null && maintConfirm.Text.Trim() == "ПЕРЕЗАПИСАТЬ";
        var b = core.Backups(PEd, PPl);
        backupList.ItemsSource = b;
        noBackups.Visibility = b.Any() ? Visibility.Collapsed : Visibility.Visible;
    }

    void MaintConfirm_Changed(object sender, TextChangedEventArgs e) =>
        btnCapture.IsEnabled = maintErr == null && maintConfirm.Text.Trim() == "ПЕРЕЗАПИСАТЬ";

    async void Capture_Click(object sender, RoutedEventArgs e)
    {
        var ed = PEd; var pl = PPl;
        if (MessageBox.Show(this, $"Последнее подтверждение.\n\nПрофиль «{ed.Name} / {pl}» будет заменён файлами, которые сейчас лежат в папке игры.\nСтарая версия сохранится в резервную копию.\n\nПродолжить?",
                "Пересохранить профиль", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunBusy(() => Task.Run(() => core.Capture(ed, pl)));
        unlock.IsChecked = false;
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Backup b) return;
        var ed = PEd; var pl = PPl;
        if (MessageBox.Show(this, $"Восстановить профиль «{ed.Name} / {pl}» из копии от {b}?\nТекущая версия тоже сохранится в копию.",
                "Восстановление", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusy(() => Task.Run(() => core.RestoreBackup(ed, pl, b)));
        unlock.IsChecked = false;
    }

    // ================= ЖУРНАЛ =================

    void OpenFolder_Click(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("explorer.exe", core.Root) { UseShellExecute = true });
    void CopyLog_Click(object sender, RoutedEventArgs e) { Clipboard.SetText(logBox.Text); AppendLog("Журнал скопирован в буфер обмена."); }
}
