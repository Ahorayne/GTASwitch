using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GTASwitch;

public partial class MainWindow
{
    SetupSession session;
    Dictionary<string, List<FoundInstall>> found;
    bool scanning;
    readonly Dictionary<string, FoundInstall> chosen = new();
    readonly Dictionary<string, Platform> manualPlatform = new();
    DispatcherTimer setupTimer;
    TextBlock sessIcon, sessText;
    Button sessFix;

    // ---------- мелкие помощники для построения интерфейса ----------
    Style St(string k) => (Style)FindResource(k);
    TextBlock T(string text, string style = null, double size = 0, bool bold = false, Brush color = null, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text };
        if (style != null) t.Style = St(style);
        if (size > 0) t.FontSize = size;
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (color != null) t.Foreground = color;
        if (margin != null) t.Margin = margin.Value;
        return t;
    }
    Border Card(UIElement child, Thickness? margin = null) => new() { Style = St("Card"), Child = child, Margin = margin ?? new Thickness(0, 0, 0, 10) };
    Button B(string text, string style, Action click, Thickness? margin = null)
    {
        var b = new Button { Content = text, Style = St(style), Margin = margin ?? new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => click();
        return b;
    }
    static StackPanel Row(params UIElement[] els) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var e in els) p.Children.Add(e); return p; }
    static StackPanel Col(params UIElement[] els) { var p = new StackPanel(); foreach (var e in els) p.Children.Add(e); return p; }
    TextBlock Icon(string glyph, Brush b) => new() { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), Foreground = b, FontSize = 15, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };

    async Task SetupAction(Action a)
    {
        await RunBusy(() => Task.Run(a));
        BuildSetup();
    }

    async void Rescan()
    {
        if (scanning) return;
        scanning = true;
        BuildSetup();
        found = await Task.Run(() => Known.Editions.ToDictionary(d => d.Id, d => core.DetectInstalls(d)));
        scanning = false;
        BuildSetup();
    }

    // ---------- страница ----------
    void BuildSetup()
    {
        if (found == null && !scanning) { Rescan(); return; }
        var root = setupRoot;
        root.Children.Clear();
        root.Children.Add(T("Папки игры", "H1"));
        root.Children.Add(T("Один раз связываем папки GTA V с лаунчерами. Дальше всё переключается на вкладке «Запуск GTA» или с карточек заказов.", "Sub"));

        // где хранятся данные
        var rootLow = core.Root.ToLowerInvariant();
        bool badPlace = new[] { "\\downloads", "\\temp", "\\desktop", "\\загрузки", "\\рабочий стол" }.Any(rootLow.Contains);
        root.Children.Add(Card(Row(Icon(badPlace ? "\uE7BA" : "\uE8B7", badPlace ? Res("WarnBrush") : Res("Muted")),
            Col(T("Профили и настройки хранятся рядом с программой:", "Sub"), T(core.Root, bold: true, margin: new Thickness(0, 2, 0, 0)),
                badPlace ? T("Похоже, это временная папка. Перенеси GTASwitch.exe в постоянное место (например C:\\GTASwitch) до настройки — иначе профили легко потерять.", color: Res("WarnBrush"), margin: new Thickness(0, 6, 0, 0)) : new TextBlock())),
            new Thickness(0, 16, 0, 0)));

        // лаунчеры на компьютере
        var lr = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (name, ok) in new[] { ("Steam", core.SteamInstalled), ("Epic Games", Core.EpicInstalled), ("Rockstar Launcher", core.RockstarInstalled) })
            lr.Children.Add(new Border { Style = (Style)FindResource("Chip"), Child = T((ok ? "✔ " : "✖ ") + name + (ok ? "" : " — не установлен"), "ChipText", color: ok ? Res("Muted") : Res("WarnBrush")) });
        root.Children.Add(lr);

        if (session != null) BuildSession(root);

        var rest = new StackPanel { IsEnabled = session == null, Opacity = session == null ? 1 : 0.4 };
        root.Children.Add(rest);

        // ===== 1. основная папка =====
        var h = new DockPanel { Margin = new Thickness(0, 18, 0, 8) };
        var rescan = B("Найти заново", "Small", Rescan, new Thickness(0));
        DockPanel.SetDock(rescan, Dock.Right); h.Children.Add(rescan);
        h.Children.Add(T("1 · ГДЕ ЛЕЖИТ ИГРА", "Section", margin: new Thickness(0)));
        rest.Children.Add(h);

        if (scanning || found == null) { rest.Children.Add(Card(T("Ищу установки GTA на всех дисках…", "Sub"))); return; }
        foreach (var d in Known.Editions) rest.Children.Add(EditionCard(d));

        // ===== 2. лаунчеры =====
        var eds = core.Cfg.Editions.ToList();
        if (eds.Any())
        {
            rest.Children.Add(T("2 · ЛАУНЧЕРЫ", "Section"));
            rest.Children.Add(T("Нажми «Настроить» у лаунчера, через который хочешь играть. Нужен аккаунт, где игра куплена на этом лаунчере.", "Sub", margin: new Thickness(0, 0, 0, 8)));
            foreach (var e in eds) rest.Children.Add(LauncherRow(e));
        }
    }

    UIElement EditionCard(EditionDef d)
    {
        var e = core.GetEdition(d.Id);
        var all = found.TryGetValue(d.Id, out var l) ? l : new List<FoundInstall>();
        // одна физическая папка (например, Epic-путь — ссылка на Steam-папку) = одна копия
        var list = all.GroupBy(f => f.Real ?? f.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        string Others(FoundInstall f) => string.Join(" + ", all.Where(x => x != f && Core.SamePath(x.Real, f.Real)).Select(x => x.Platform.ToString()));
        var col = new StackPanel();
        col.Children.Add(T(d.Name, size: 16, bold: true));

        if (e != null)
        {
            var real = Core.RealPath(e.GamePath);
            col.Children.Add(Row(Icon("\uE73E", Res("OkBrush")), T($"Основная папка: {e.GamePath}  ·  файлы {e.BasePlatform}", margin: new Thickness(0, 2, 0, 0))));
            foreach (var f in all.Where(f => Core.SamePath(f.Real, real) && f.Platform.ToString() != e.BasePlatform))
                col.Children.Add(T($"✔ {f.Platform} смотрит в эту же папку", "Sub", margin: new Thickness(25, 4, 0, 0)));

            var extra = list.Where(f => !Core.SamePath(f.Real, real)).ToList();
            if (extra.Any())
            {
                col.Children.Add(T($"Лишние копии ({extra.Count}) — каждая занимает ~100 ГБ. «Объединить» = снять с неё профиль лаунчера, перенести его служебные файлы и заменить копию ссылкой на основную папку.", "Sub", margin: new Thickness(0, 12, 0, 6)));
                foreach (var f in extra)
                {
                    var ff = f;
                    var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var btn = B("Объединить", "Small", () => Merge(e, ff), new Thickness(10, 0, 0, 0));
                    DockPanel.SetDock(btn, Dock.Right); row.Children.Add(btn);
                    row.Children.Add(T($"{f.Platform} — {f.Path}  ·  v{f.Version ?? "?"}", margin: new Thickness(0, 3, 0, 0)));
                    col.Children.Add(row);
                }
            }
            return Card(col);
        }

        if (!list.Any())
            col.Children.Add(T("Не найдена ни в Steam, ни в Epic, ни в стандартных папках Rockstar. Если она установлена — укажи папку вручную.", "Sub", margin: new Thickness(0, 4, 0, 8)));
        else
        {
            col.Children.Add(T(list.Count > 1
                ? $"Найдено копий: {list.Count}. Выбери основную — лучше ту, что на SSD и с самой новой версией. Остальные потом можно объединить и освободить место."
                : "Найдена одна копия — она и будет основной.", "Sub", margin: new Thickness(0, 4, 0, 8)));
            if (!chosen.ContainsKey(d.Id) || !list.Contains(chosen[d.Id]) && !chosen[d.Id].Manual) chosen[d.Id] = list[0];
            foreach (var f in list)
            {
                var ff = f;
                var rb = new RadioButton { Style = St("Choice"), GroupName = "base_" + d.Id, Margin = new Thickness(0, 0, 0, 6), IsChecked = chosen[d.Id] == f };
                var also = Others(f);
                rb.Content = Col(T(also.Length > 0 ? $"{f.Platform}  (сюда же смотрит {also})" : $"{f.Platform}", bold: true),
                                 T($"{f.Real ?? f.Path}  ·  {DiskLabel(f.Real)}  ·  v{f.Version ?? "?"}", "Sub", 11.5));
                rb.Checked += (_, _) => chosen[d.Id] = ff;
                col.Children.Add(rb);
            }
        }

        // вручную
        var manualRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        manualRow.Children.Add(B("Указать папку вручную…", "Small", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"Папка с {d.Name} (где лежит {d.Exe})" };
            if (dlg.ShowDialog(this) != true) return;
            if (!File.Exists(Path.Combine(dlg.FolderName, d.Exe)))
            {
                MessageBox.Show(this, $"В этой папке нет {d.Exe} — это не {d.Name}.", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            chosen[d.Id] = new FoundInstall { Platform = manualPlatform.TryGetValue(d.Id, out var mp) ? mp : Platform.Rockstar, Path = dlg.FolderName, Def = d, Manual = true };
            BuildSetup();
        }));
        if (chosen.TryGetValue(d.Id, out var ch) && ch.Manual)
        {
            manualRow.Children.Add(T($"  {ch.Path}  ·  чьи это файлы:", margin: new Thickness(4, 4, 8, 0)));
            foreach (var p in Enum.GetValues<Platform>())
            {
                var pp = p;
                var rb = new RadioButton { Style = St("Choice"), GroupName = "man_" + d.Id, Content = T(p.ToString()), IsChecked = ch.Platform == p, Padding = new Thickness(0) };
                rb.Checked += (_, _) => { ch.Platform = pp; manualPlatform[d.Id] = pp; };
                manualRow.Children.Add(rb);
            }
        }
        col.Children.Add(manualRow);

        if (list.Any() || (chosen.TryGetValue(d.Id, out var c2) && c2.Manual))
            col.Children.Add(B("Сделать основной папкой", "Primary", () => UseAsBase(d, list), new Thickness(0, 12, 0, 0)));
        return Card(col);
    }

    async void UseAsBase(EditionDef d, List<FoundInstall> list)
    {
        if (!chosen.TryGetValue(d.Id, out var c)) return;
        if (MessageBox.Show(this, $"{d.Name}: основная папка —\n{c.Path}\n\nСейчас в ней файлы {c.Platform}. Всё верно?\n(Если ты раньше подменял в этой папке файлы вручную — сначала сделай «Проверить файлы» в {c.Platform}.)",
                "Основная папка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await SetupAction(() => core.SetupEdition(d, c, found.TryGetValue(d.Id, out var fl) ? fl : list));
        await Task.Run(() => { foreach (var e in core.Cfg.Editions) UpdateSize(e); });
        RefreshAll();
    }

    async void Merge(Edition e, FoundInstall f)
    {
        var mi = await Task.Run(() => core.MergeCheck(e, f));
        if (!mi.Ok) { MessageBox.Show(this, mi.Message, "Объединение", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (MessageBox.Show(this,
                $"Объединить копию {f.Platform}:\n{f.Path}\n\n1. Сохраню профиль {f.Platform} из этой копии.\n2. Перенесу его служебные файлы ({Math.Max(1, mi.ExtrasSize >> 20)} МБ) в основную папку.\n3. УДАЛЮ копию ({mi.CopySize >> 30} ГБ) и поставлю на её место ссылку на основную папку.\n\n{f.Platform} продолжит видеть игру по тому же пути. Steam/Epic/Rockstar будут закрыты.\n\nПродолжить?",
                "Объединение копий", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await SetupAction(() => core.MergeCopy(e, f));
        Rescan();
    }

    UIElement LauncherRow(Edition e)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var name = T(e.Name, bold: true, margin: new Thickness(0, 14, 0, 0));
        grid.Children.Add(name);
        int col = 1;
        foreach (var p in Enum.GetValues<Platform>())
        {
            var pp = p;
            bool installed = p switch { Platform.Steam => core.SteamInstalled, Platform.Epic => Core.EpicInstalled, _ => core.RockstarInstalled };
            bool isBase = core.BaseOf(e) == p;
            bool done = core.HasProfile(e, p) && core.LinkOk(Core.LauncherPath(e, p), e);
            var inner = new StackPanel();
            inner.Children.Add(T(p == Platform.Epic ? "Epic Games" : p.ToString(), bold: true));
            if (isBase) inner.Children.Add(T("✔ основной", "Sub", 12, color: Res("OkBrush"), margin: new Thickness(0, 4, 0, 0)));
            else if (done) inner.Children.Add(T("✔ настроен", "Sub", 12, color: Res("OkBrush"), margin: new Thickness(0, 4, 0, 0)));
            else if (!installed) inner.Children.Add(T("лаунчер не установлен", "Sub", 12, margin: new Thickness(0, 4, 0, 0)));
            else
            {
                if (p == Platform.Steam) inner.Children.Add(T("экспериментально", "Sub", 11, color: Res("WarnBrush"), margin: new Thickness(0, 2, 0, 0)));
                inner.Children.Add(B("Настроить", "Small", () => StartSession(e, pp), new Thickness(0, 8, 0, 0)));
            }
            var card = new Border { Style = St("Card"), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, col < 3 ? 8 : 0, 0), Child = inner };
            Grid.SetColumn(card, col++);
            grid.Children.Add(card);
        }
        return grid;
    }

    // ---------- пошаговая настройка лаунчера ----------

    internal async void StartSession(Edition e, Platform p, bool confirm = true)
    {
        if (confirm && MessageBox.Show(this, $"Начать настройку {p} для {e.Name}?\n\nПрограмма закроет открытые Steam/Epic/Rockstar и подготовит папку. Дальше будут шаги на экране.",
                "Настройка лаунчера", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        SetupSession s = null;
        await RunBusy(() => Task.Run(() => s = core.PrepareLauncher(e, p)));
        if (s == null) { BuildSetup(); return; }
        session = s;
        setupTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        setupTimer.Tick -= SetupTick; setupTimer.Tick += SetupTick;
        setupTimer.Start();
        BuildSetup();
        pageSetup.ScrollToTop();
    }

    void SetupTick(object sender, EventArgs e)
    {
        if (session == null || sessText == null || busy) return;
        try
        {
            var (lvl, text, needFix) = core.SetupStatus(session);
            sessText.Text = text;
            sessIcon.Text = lvl switch { Level.Ok => "\uE73E", Level.Error => "\uEA39", _ => "\uE946" };
            sessIcon.Foreground = Res(lvl switch { Level.Ok => "OkBrush", Level.Error => "ErrBrush", _ => "InfoBrush" });
            sessFix.Visibility = needFix ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { sessText.Text = "Ошибка проверки: " + ex.Message; }
    }

    List<string> Steps(SetupSession s)
    {
        var n = s.E.Name;
        return s.P switch
        {
            Platform.Rockstar => new()
            {
                $"Открой Rockstar Games Launcher и войди в аккаунт, где куплена {n}.",
                $"Найди {n} → «Установить».",
                "В выборе папки укажи путь ниже (кнопка «Скопировать»).",
                "Rockstar должен написать «Проверка» — это нормально, жди (на HDD до 40 минут). Если он начал качать гигабайты — пауза, закрой лаунчер (трей → Выход) и нажми «Исправить».",
                "Когда проверка закончится — нажми «Проверка закончилась». Rockstar-игру при этом не запускай.",
            },
            Platform.Epic => new()
            {
                $"Открой Epic Games Launcher (аккаунт, где куплена {n}).",
                $"{n} → «Установить», папка — путь ниже (кнопка «Скопировать»).",
                "Как только начнётся загрузка — сразу «Пауза», закрой Epic полностью (трей → Выход) и нажми «Исправить». Это нормально: Epic всегда сначала создаёт пустую папку.",
                "Открой Epic и нажми «Продолжить» — он проверит файлы и докачает только своё (сотни МБ, не 100 ГБ).",
                "Когда дойдёт до 100% — нажми «Проверка закончилась».",
            },
            _ => new()
            {
                $"Открой Steam (аккаунт, где куплена {n}).",
                "«Установить» → библиотека на диске из пути ниже. Если такой библиотеки нет — добавь её: Steam → Настройки → Хранилище.",
                "Как только пойдёт загрузка — пауза, выйди из Steam (Steam → Выход) и нажми «Исправить».",
                $"Открой Steam → {n} → Свойства → Установленные файлы → «Проверить целостность файлов».",
                "Когда Steam закончит — нажми «Проверка закончилась».",
            },
        };
    }

    void BuildSession(StackPanel root)
    {
        var s = session;
        root.Children.Add(T("ИДЁТ НАСТРОЙКА", "Section"));
        var col = new StackPanel();
        col.Children.Add(T($"{s.E.Name}  →  {(s.P == Platform.Epic ? "Epic Games" : s.P.ToString())}", size: 17, bold: true, margin: new Thickness(0, 0, 0, 10)));
        int i = 1;
        foreach (var step in Steps(s))
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var num = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Res("Surface2"), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = (i++).ToString(), FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Res("Accent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            g.Children.Add(num);
            var t = T(step, color: (Brush)new BrushConverter().ConvertFrom("#D0D4DD"), margin: new Thickness(0, 2, 0, 0));
            Grid.SetColumn(t, 1); g.Children.Add(t);
            col.Children.Add(g);
        }

        var pathBox = new TextBox { Text = s.Parent, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13.5 };
        var copy = B("Скопировать", "Btn", () => { Clipboard.SetText(s.Parent); AppendLog("Путь скопирован: " + s.Parent); }, new Thickness(8, 0, 0, 0));
        var pr = new DockPanel { Margin = new Thickness(0, 6, 0, 14) };
        DockPanel.SetDock(copy, Dock.Right); pr.Children.Add(copy); pr.Children.Add(pathBox);
        col.Children.Add(pr);

        sessIcon = Icon("\uE946", Res("InfoBrush"));
        sessText = T("Жду действий в лаунчере…", color: Res("Text"));
        col.Children.Add(new Border { Background = Res("Surface2"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = new DockPanel { Children = { sessIcon, sessText } } });

        sessFix = B("Исправить: лаунчер качает с нуля", "Danger", async () =>
        {
            await SetupAction(() => core.FixLauncherFolder(session));
            MessageBox.Show(this, "Готово: папка лаунчера теперь ведёт на твою игру.\n\nОткрой лаунчер и нажми «Продолжить» / «Возобновить» (в Steam — «Проверить целостность»).", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Information);
        }, new Thickness(0, 0, 8, 0));
        sessFix.Visibility = Visibility.Collapsed;
        var done = B("Проверка закончилась — сохранить профиль", "Primary", async () =>
        {
            var ss = session;
            bool ok = false;
            await RunBusy(() => Task.Run(() => { core.FinishLauncher(ss); ok = true; }));
            if (ok) { session = null; setupTimer?.Stop(); MessageBox.Show(this, $"{ss.P} для {ss.E.Name} настроен ✔\n\nТеперь можно запускать через него на вкладке «Запуск».", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Information); }
            BuildSetup();
        }, new Thickness(0, 0, 8, 0));
        done.FontSize = 14; done.Padding = new Thickness(18, 10, 18, 10);
        var cancel = B("Отменить", "Btn", async () =>
        {
            if (MessageBox.Show(this, "Отменить настройку? Если лаунчер что-то качает — останови загрузку в нём сам.", "GTA Switcher", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var ss = session; session = null; setupTimer?.Stop();
            await SetupAction(() => core.CancelSetup(ss));
        });
        col.Children.Add(new WrapPanel { Margin = new Thickness(0, 14, 0, 0), Children = { sessFix, done, cancel } });

        root.Children.Add(new Border { Style = St("Card"), BorderBrush = Res("Accent"), Child = col });
        SetupTick(null, null);
    }
}
