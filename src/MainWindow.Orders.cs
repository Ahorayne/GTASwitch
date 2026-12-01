using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GTASwitch;

public class OrdersLocalState
{
    public HashSet<string> StartedIds { get; set; } = new();
    public HashSet<string> HiddenIds { get; set; } = new();
    public HashSet<long> AiRepliedMsgIds { get; set; } = new();
    public HashSet<long> AiOwnSentMsgIds { get; set; } = new();
    public Dictionary<long, string> ManualChats { get; set; } = new();
    public Dictionary<long, long> ManualResumeAfterMsgId { get; set; } = new();
    public Dictionary<long, string> KnownGtaChats { get; set; } = new();
}

public class ChatBookmarkDto
{
    public long ChatId { get; set; }
    public string Username { get; set; } = "";
    public string LastMsg { get; set; } = "";
    public long NodeMsgId { get; set; }
    public long UserMsgId { get; set; }
    public bool Unread { get; set; }
    public bool LastByBot { get; set; }
}

public class FunPayLotInfo
{
    public string OfferId { get; set; } = "";
    public string ChipsId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string SubcategoryId { get; set; } = "";
    public string SubcategoryType { get; set; } = "";
    public string SubcategoryName { get; set; } = "";
    public string PriceText { get; set; } = "";
}

public class FunPayLotPageInfo
{
    public string OfferId { get; set; } = "";
    public string SubcategoryId { get; set; } = "";
    public long SellerId { get; set; }
    public string ShortDesc { get; set; } = "";
    public string DetailedDesc { get; set; } = "";
}

public class FunPayChatViewingInfo
{
    public long ChatId { get; set; }
    public string LookingLink { get; set; } = "";
    public string LookingText { get; set; } = "";
    public string LookingKind { get; set; } = "";
    public string LookingOfferId { get; set; } = "";
    public string LookingChipsId { get; set; } = "";
    public string LookingSubcatId { get; set; } = "";
}

public class OrderDto
{
    public string Id { get; set; } = "";
    public string Buyer { get; set; } = "";
    public long BuyerId { get; set; }
    public string ChatNode { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Subcategory { get; set; } = "";
    public string Amount { get; set; } = "";
    public long? AmountUsd { get; set; }
    public double? Price { get; set; }
    public string Currency { get; set; } = "₽";
    public int? Level { get; set; }
    public string LevelText { get; set; } = "Уточняется";
    public string Platform { get; set; } = "";
    public string Edition { get; set; } = "";
    public string Step { get; set; } = "platform";
    public string StatusText { get; set; } = "";
    public int ElapsedSec { get; set; }
    public string Creds { get; set; } = "";
    public string AiLogin { get; set; } = "";
    public string AiPassword { get; set; } = "";
    public bool AiParsed { get; set; }
    public string ChatTranscript { get; set; } = "";
    public string Code { get; set; } = "";
    public int CodeRequests { get; set; }
    public bool Started { get; set; }
    public string LastMsg { get; set; } = "";
    public string FunPayStatus { get; set; } = "PAID";
    public bool IsTest { get; set; }
    public string OrderUrl { get; set; } = "";
    public int FunPayIndex { get; set; }
}

public class OrderCardVM : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    void OnChanged([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    DateTimeOffset anchorUtc = DateTimeOffset.UtcNow;
    int anchorElapsedSec;

    public string Id { get; private set; } = "";
    public string ChatNode { get; private set; } = "";
    public string IdLabel => IsTest ? $"#{Id} (ТЕСТ)" : $"#{Id}";
    public string Buyer { get; private set; } = "";
    public string Desc { get; private set; } = "";
    public string Amount { get; private set; } = "";
    public long? AmountUsd { get; private set; }
    public long CargoUnitPrice { get; private set; } = 30000;
    public double? Price { get; private set; }
    public string Currency { get; private set; } = "₽";
    public string LevelText { get; private set; } = "—";
    public string PlatformRaw { get; private set; } = "";
    public string EditionRaw { get; private set; } = "";
    public string Step { get; private set; } = "";
    public string StatusText { get; private set; } = "";
    public string Creds { get; private set; } = "";
    public string AiLogin { get; private set; } = "";
    public string AiPassword { get; private set; } = "";
    public bool AiParsed { get; private set; }
    public string Code { get; private set; } = "";
    public int CodeRequests { get; private set; }
    public bool Started { get; private set; }
    public bool IsManualChat { get; private set; }
    public string LastMsg { get; private set; } = "";
    public bool IsTest { get; private set; }
    public string OrderUrl { get; private set; } = "";

    public string AiManualBtnText => IsManualChat ? "▶ Вернуть ИИ" : "✋ Перехватить";

    bool actionBusy;
    public bool ActionBusy
    {
        get => actionBusy;
        set
        {
            if (actionBusy == value) return;
            actionBusy = value;
            OnChanged();
            OnChanged(nameof(CanStart));
            OnChanged(nameof(CanCode));
            OnChanged(nameof(CanDone));
        }
    }

    public string AmountDisplay
    {
        get
        {
            var hasAmt = !string.IsNullOrWhiteSpace(Amount);
            var hasPrice = Price.HasValue && Price.Value > 0;
            if (hasAmt && hasPrice) return $"{Amount} · {Price.Value:0.##} {Currency}";
            if (hasAmt) return Amount;
            if (hasPrice) return $"{Price.Value:0.##} {Currency}";
            return "—";
        }
    }

    public string PlatformDisplay => string.IsNullOrWhiteSpace(PlatformRaw) ? "Уточняется" : PlatformRaw;
    public string EditionDisplay => string.IsNullOrWhiteSpace(EditionRaw) ? "Уточняется" : EditionRaw;

    public Platform? TargetPlatform => PlatformRaw switch
    {
        "Steam" => GTASwitch.Platform.Steam,
        "Epic Games" => GTASwitch.Platform.Epic,
        "Rockstar" => GTASwitch.Platform.Rockstar,
        _ => null,
    };

    public string EditionId => EditionRaw switch
    {
        "Enhanced" => "enhanced",
        "Legacy" => "legacy",
        _ => null,
    };

    static Brush Res(string k) => (Brush)Application.Current.Resources[k];

    public Brush PlatformBrush => PlatformRaw switch
    {
        "Steam" => new SolidColorBrush(Color.FromRgb(0x66, 0xC0, 0xF4)),
        "Rockstar" => new SolidColorBrush(Color.FromRgb(0xFC, 0xAF, 0x17)),
        "Epic Games" => new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)),
        _ => Res("Muted"),
    };

    public Brush StatusBg
    {
        get
        {
            if (Step == "done") return new SolidColorBrush(Color.FromRgb(0x16, 0x2B, 0x20));
            if (!string.IsNullOrEmpty(Code)) return new SolidColorBrush(Color.FromRgb(0x14, 0x38, 0x24));
            if (Step == "code") return new SolidColorBrush(Color.FromRgb(0x36, 0x2B, 0x12));
            if (Started) return new SolidColorBrush(Color.FromRgb(0x14, 0x29, 0x3D));
            if (TargetPlatform != null && EditionId != null) return new SolidColorBrush(Color.FromRgb(0x18, 0x2D, 0x23));
            return Res("Surface2");
        }
    }

    public Brush StatusFg
    {
        get
        {
            if (Step == "done") return Res("OkBrush");
            if (!string.IsNullOrEmpty(Code)) return Res("Accent");
            if (Step == "code") return Res("WarnBrush");
            if (Started) return Res("InfoBrush");
            if (TargetPlatform != null && EditionId != null) return Res("OkBrush");
            return Res("Muted");
        }
    }

    public Brush CardBorderBrush
    {
        get
        {
            if (!string.IsNullOrEmpty(Code) && Step != "done") return Res("Accent");
            if (Step == "code") return Res("WarnBrush");
            if (Started && Step != "done") return Res("InfoBrush");
            return Res("Border");
        }
    }

    public string ElapsedText
    {
        get
        {
            var sec = Math.Max(0, anchorElapsedSec + (int)(DateTimeOffset.UtcNow - anchorUtc).TotalSeconds);
            if (sec < 3600) return $"⏱ {sec / 60:00}:{sec % 60:00}";
            return $"⏱ {sec / 3600} ч {(sec % 3600) / 60:00} м";
        }
    }

    public void RefreshElapsed() => OnChanged(nameof(ElapsedText));

    public long? CargoUnits =>
        AmountUsd.HasValue && AmountUsd.Value > 0 && CargoUnitPrice > 0
            ? (long)Math.Ceiling((double)AmountUsd.Value / CargoUnitPrice)
            : null;
    public string CargoUnitsRaw => CargoUnits?.ToString(CultureInfo.InvariantCulture) ?? "";
    public string CargoUnitsDisplay =>
        CargoUnits.HasValue ? CargoUnits.Value.ToString("#,0", CultureInfo.GetCultureInfo("ru-RU")) + " шт." : "—";
    public string CargoHeaderText =>
        CargoUnitPrice >= 1000 && CargoUnitPrice % 1000 == 0
            ? $"ТОВАРОВ (÷{CargoUnitPrice / 1000}к)"
            : $"ТОВАРОВ (÷{CargoUnitPrice})";
    public Visibility CargoCopyVisibility => CargoUnits.HasValue ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AiBadgeVisibility => AiParsed ? Visibility.Visible : Visibility.Collapsed;

    public Visibility OrderUrlVisibility => !string.IsNullOrWhiteSpace(OrderUrl) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CredsVisibility => !string.IsNullOrWhiteSpace(Creds) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CodeVisibility => !string.IsNullOrWhiteSpace(Code) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HideBtnVisibility => Step == "done" ? Visibility.Visible : Visibility.Collapsed;

    public (string login, string pass) SplitCreds()
    {
        if (!string.IsNullOrWhiteSpace(AiLogin) && !string.IsNullOrWhiteSpace(AiPassword))
            return (AiLogin.Trim(), AiPassword.Trim());
        var (l, p) = FunPayDirectClient.TryExtractLabeledOrPairCreds(Creds);
        if (!string.IsNullOrEmpty(l) && !string.IsNullOrEmpty(p))
            return (l, p);
        return ("", "");
    }

    public Visibility SplitCredsVisibility
    {
        get
        {
            var (l, p) = SplitCreds();
            return !string.IsNullOrEmpty(l) && !string.IsNullOrEmpty(p) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public string LastMsgDisplay => string.IsNullOrWhiteSpace(LastMsg) ? "" : $"💬 Клиент: {LastMsg}";
    public Visibility LastMsgVisibility
    {
        get
        {
            if (string.IsNullOrWhiteSpace(LastMsg)) return Visibility.Collapsed;
            var m = LastMsg.Trim();
            if (m == Creds.Trim() || (!string.IsNullOrEmpty(Code) && m == Code.Trim())) return Visibility.Collapsed;
            return Visibility.Visible;
        }
    }

    public string StartBtnText => Started ? "▶ Лаунчер снова" : "▶ Начать";
    public string CodeBtnText => CodeRequests >= 1
        ? $"🔐 Запросить код ещё раз ({CodeRequests + 1})"
        : "🔐 Запросить код";

    public bool CanStart => !ActionBusy && Step != "done" && TargetPlatform != null && EditionId != null;
    public bool CanCode => !ActionBusy && Step != "done";
    public bool CanDone => !ActionBusy && Step != "done";

    public void UpdateFrom(OrderDto d, long cargoUnitPrice = 30000, bool isManualChat = false)
    {
        Id = d.Id ?? "";
        ChatNode = d.ChatNode ?? "";
        Buyer = d.Buyer ?? "Покупатель";
        Desc = d.Desc ?? "";
        Amount = d.Amount ?? "";
        AmountUsd = d.AmountUsd;
        CargoUnitPrice = cargoUnitPrice > 0 ? cargoUnitPrice : 30000;
        Price = d.Price;
        Currency = string.IsNullOrWhiteSpace(d.Currency) ? "₽" : d.Currency;
        LevelText = string.IsNullOrWhiteSpace(d.LevelText) ? "Уточняется" : d.LevelText;
        PlatformRaw = d.Platform ?? "";
        EditionRaw = d.Edition ?? "";
        Step = d.Step ?? "";
        StatusText = string.IsNullOrWhiteSpace(d.StatusText) ? Step : d.StatusText;
        Creds = d.Creds ?? "";
        AiLogin = d.AiLogin ?? "";
        AiPassword = d.AiPassword ?? "";
        AiParsed = d.AiParsed;
        Code = d.Code ?? "";
        CodeRequests = d.CodeRequests;
        Started = d.Started;
        IsManualChat = isManualChat;
        LastMsg = d.LastMsg ?? "";
        IsTest = d.IsTest;
        OrderUrl = d.OrderUrl ?? "";

        anchorUtc = DateTimeOffset.UtcNow;
        anchorElapsedSec = Math.Max(0, d.ElapsedSec);

        OnChanged(string.Empty);
    }
}

public sealed class FunPayDirectClient
{
    // Невидимый маркер Cardinal (Account.__bot_character): бот на VPS распознает сообщение как отправленное ботом и не уходит в manual
    const string BotChar = "\u2061";
    const string OldBotChar = "\u2064";
    const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    readonly CookieContainer cookies = new();
    readonly HttpClient http;
    readonly Dictionary<string, long> chatNumericIds = new();
    readonly Dictionary<string, FunPayLotPageInfo> lotPageCache = new();
    List<FunPayLotInfo> cachedMyLots;
    long cachedLotsUserId;
    DateTime cachedLotsAtUtc = DateTime.MinValue;

    public bool TryGetNumericChatId(string chatNode, out long chatId) =>
        chatNumericIds.TryGetValue(chatNode ?? "", out chatId);

    string currentKey = "";
    public long MyUserId { get; private set; }
    public string MyUsername { get; private set; } = "";
    public string CsrfToken { get; private set; } = "";

    public FunPayDirectClient()
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
        };
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en;q=0.8");
    }

    public void SetGoldenKey(string key)
    {
        var clean = CleanKey(key);
        if (clean == currentKey && !string.IsNullOrEmpty(clean)) return;
        currentKey = clean;
        MyUserId = 0;
        MyUsername = "";
        CsrfToken = "";
        chatNumericIds.Clear();
        cachedMyLots = null;
        cachedLotsUserId = 0;
        lotPageCache.Clear();
        var uri = new Uri("https://funpay.com/");
        cookies.Add(uri, new Cookie("golden_key", clean, "/", "funpay.com"));
        cookies.Add(uri, new Cookie("cookie_prefs", "1", "/", "funpay.com"));
    }

    public static string CleanKey(string raw)
    {
        var s = (raw ?? "").Trim();
        var m = Regex.Match(s, @"golden_key\s*=\s*([^;\s]+)", RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value.Trim();
        return s.Trim(';', ' ', '"', '\'');
    }

    public async Task<List<OrderDto>> FetchOrdersAsync(string goldenKey, OrdersLocalState localState)
    {
        SetGoldenKey(goldenKey);
        if (string.IsNullOrEmpty(currentKey))
            throw new Exception("golden_key не указан.");

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://funpay.com/orders/trade");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var resp = await http.SendAsync(req);
        if ((int)resp.StatusCode == 403 || resp.RequestMessage?.RequestUri?.AbsolutePath.Contains("login", StringComparison.OrdinalIgnoreCase) == true)
            throw new Exception("Неверный golden_key или сессия FunPay истекла.");
        resp.EnsureSuccessStatusCode();

        var html = await resp.Content.ReadAsStringAsync();

        // 1. Проверяем авторизацию и берём userId + csrf-token
        var userMatch = Regex.Match(html, @"<div[^>]*class=""[^""]*user-link-name[^""]*""[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!userMatch.Success)
            throw new Exception("Не удалось авторизоваться на FunPay (проверь golden_key).");
        MyUsername = StripHtml(userMatch.Groups[1].Value);

        var appMatch = Regex.Match(html, @"data-app-data=""([^""]+)""", RegexOptions.IgnoreCase);
        if (appMatch.Success)
        {
            var appJson = WebUtility.HtmlDecode(appMatch.Groups[1].Value);
            using var doc = JsonDocument.Parse(appJson);
            if (doc.RootElement.TryGetProperty("userId", out var uidEl) && uidEl.ValueKind == JsonValueKind.Number)
                MyUserId = uidEl.GetInt64();
            if (doc.RootElement.TryGetProperty("csrf-token", out var csrfEl))
                CsrfToken = csrfEl.GetString() ?? CsrfToken;
        }
        if (MyUserId == 0 || string.IsNullOrEmpty(CsrfToken))
            throw new Exception("Не найдены данные аккаунта FunPay.");

        // 2. Парсим заказы из таблицы продаж
        var orders = new List<OrderDto>();
        foreach (Match m in Regex.Matches(html, @"<a\b([^>]*\btc-item\b[^>]*)>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var attrs = m.Groups[1].Value;
            var body = m.Groups[2].Value;

            var cls = ExtractAttr(attrs, "class");
            var href = ExtractAttr(attrs, "href");
            var fpStatus = cls.Contains("warning", StringComparison.OrdinalIgnoreCase) ? "REFUNDED"
                         : cls.Contains("info", StringComparison.OrdinalIgnoreCase) ? "PAID"
                         : "CLOSED";

            var oid = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*tc-order[^""]*""[^>]*>(.*?)</div>")).TrimStart('#').Trim();
            if (string.IsNullOrEmpty(oid)) continue;

            var descBlock = MatchInner(body, @"<div[^>]*class=""[^""]*order-desc[^""]*""[^>]*>(.*?)<div[^>]*class=""[^""]*text-muted[^""]*""[^>]*>");
            var desc = StripHtml(descBlock);
            var subcat = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*order-desc[^""]*""[^>]*>.*?<div[^>]*class=""[^""]*text-muted[^""]*""[^>]*>(.*?)</div>"));
            if (string.IsNullOrEmpty(subcat))
                subcat = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*text-muted[^""]*""[^>]*>(.*?)</div>"));

            // Фильтр только по GTA
            bool isGta = subcat.Contains("GTA", StringComparison.OrdinalIgnoreCase)
                      || subcat.Contains("Grand Theft Auto", StringComparison.OrdinalIgnoreCase)
                      || desc.Contains("GTA", StringComparison.OrdinalIgnoreCase);
            if (!isGta) continue;
            if (localState.HiddenIds.Contains(oid)) continue;

            var priceText = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*tc-price[^""]*""[^>]*>(.*?)</div>"));
            var (price, currency) = ParsePrice(priceText);

            var buyerBlock = MatchInner(body, @"<div[^>]*class=""[^""]*media-user-name[^""]*""[^>]*>(.*?)</div>");
            var buyerName = StripHtml(buyerBlock);
            var buyerIdStr = Regex.Match(buyerBlock, @"/users/(\d+)/").Groups[1].Value;
            long.TryParse(buyerIdStr, out var buyerId);

            var dateText = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*tc-date-time[^""]*""[^>]*>(.*?)</div>"));
            var elapsedSec = ParseFunPayElapsedSeconds(dateText);

            var chatNode = buyerId > 0 ? $"users-{Math.Min(MyUserId, buyerId)}-{Math.Max(MyUserId, buyerId)}" : "";
            var (amtText, amtUsd) = ParseBoostAmount(desc);
            var dto = new OrderDto
            {
                Id = oid,
                Buyer = string.IsNullOrEmpty(buyerName) ? "Покупатель" : buyerName,
                BuyerId = buyerId,
                ChatNode = chatNode,
                Desc = desc,
                Subcategory = subcat,
                Amount = amtText,
                AmountUsd = amtUsd,
                Price = price,
                Currency = currency,
                ElapsedSec = elapsedSec,
                Started = localState.StartedIds.Contains(oid),
                FunPayStatus = fpStatus,
                Step = fpStatus == "CLOSED" ? "done" : "platform",
                OrderUrl = string.IsNullOrWhiteSpace(href) ? $"https://funpay.com/orders/{oid}/" : (href.StartsWith("http") ? href : "https://funpay.com" + href),
                FunPayIndex = orders.Count,
            };
            orders.Add(dto);
        }

        // 3. Для всех активных GTA-заказов (и первых 10 закрытых, если нужно) загружаем историю чатов
        var chatsToFetch = orders
            .Where(o => !string.IsNullOrEmpty(o.ChatNode))
            .OrderBy(o => o.FunPayStatus == "PAID" ? 0 : 1)
            .Select(o => o.ChatNode)
            .Distinct()
            .Take(25)
            .ToList();

        var histories = await FetchChatHistoriesAsync(chatsToFetch);

        foreach (var o in orders)
        {
            if (!string.IsNullOrEmpty(o.ChatNode) && histories.TryGetValue(o.ChatNode, out var msgs))
                AnalyzeOrderDialog(o, msgs);
            else
                FinalizeOrderWithoutChat(o);
        }

        // Активные сверху, выполненные/возвраты снизу (в порядке FunPay — от новых к старым)
        return orders
            .OrderBy(o => o.Step == "done" || o.FunPayStatus != "PAID" ? 1 : 0)
            .ThenBy(o => o.FunPayIndex)
            .ToList();
    }

    public async Task<Dictionary<string, List<ChatMsg>>> FetchChatHistoriesAsync(List<string> chatNodes)
    {
        var result = new Dictionary<string, List<ChatMsg>>();
        if (chatNodes.Count == 0) return result;

        for (int i = 0; i < chatNodes.Count; i += 15)
        {
            var chunk = chatNodes.Skip(i).Take(15).ToList();
            var objs = chunk.Select(n => new
            {
                type = "chat_node",
                id = n,
                tag = "00000000",
                data = new { node = n, last_message = -1, content = "" }
            }).ToList();

            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("csrf_token", CsrfToken),
                new KeyValuePair<string, string>("objects", JsonSerializer.Serialize(objs)),
                new KeyValuePair<string, string>("request", "false"),
            });

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://funpay.com/runner/") { Content = form };
            req.Headers.TryAddWithoutValidation("Accept", "*/*");
            req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

            using var resp = await http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("objects", out var objectsEl) || objectsEl.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var obj in objectsEl.EnumerateArray())
            {
                if (!obj.TryGetProperty("type", out var tEl) || tEl.GetString() != "chat_node") continue;
                if (!obj.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Object) continue;
                if (!dataEl.TryGetProperty("node", out var nodeEl) || nodeEl.ValueKind != JsonValueKind.Object) continue;

                var nodeName = nodeEl.TryGetProperty("name", out var nn) ? nn.GetString() ?? "" : "";
                var nodeId = nodeEl.TryGetProperty("id", out var ni) && ni.ValueKind == JsonValueKind.Number ? ni.GetInt64() : 0;
                var objId = obj.TryGetProperty("id", out var oi) ? oi.ToString() : "";

                if (nodeId > 0 && !string.IsNullOrEmpty(nodeName)) chatNumericIds[nodeName] = nodeId;
                if (nodeId > 0 && !string.IsNullOrEmpty(objId)) chatNumericIds[objId] = nodeId;

                var list = new List<ChatMsg>();
                if (dataEl.TryGetProperty("messages", out var msgsEl) && msgsEl.ValueKind == JsonValueKind.Array)
                {
                    DateTimeOffset? lastParsedUtc = null;
                    foreach (var m in msgsEl.EnumerateArray())
                    {
                        var id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64() : 0;
                        var author = m.TryGetProperty("author", out var aEl) && aEl.ValueKind == JsonValueKind.Number ? aEl.GetInt64() : -1;
                        var msgHtml = m.TryGetProperty("html", out var hEl) ? hEl.GetString() ?? "" : "";
                        var ts = ParseFunPayMsgDateUtc(msgHtml);
                        if (ts.HasValue) lastParsedUtc = ts;
                        var (text, byBot) = ParseMessageHtmlEx(msgHtml, author == 0);
                        list.Add(new ChatMsg { Id = id, Author = author, ByBot = byBot, SentAtUtc = ts ?? lastParsedUtc, Text = text });
                    }
                }
                if (!string.IsNullOrEmpty(nodeName)) result[nodeName] = list;
                if (!string.IsNullOrEmpty(objId)) result[objId] = list;
                if (nodeId > 0) result[nodeId.ToString(CultureInfo.InvariantCulture)] = list;
            }
        }
        return result;
    }

    public async Task SendChatMessageAsync(string chatNode, string text)
    {
        if (string.IsNullOrEmpty(CsrfToken) || string.IsNullOrEmpty(chatNode))
            throw new Exception("Нет активной сессии FunPay или чата.");

        object targetNode = chatNumericIds.TryGetValue(chatNode, out var numId) ? numId : chatNode;
        await SendChatMessageRawAsync(chatNode, targetNode, text);
    }

    public Task<long> SendChatMessageByIdAsync(long chatId, string text) =>
        SendChatMessageRawAsync(chatId.ToString(CultureInfo.InvariantCulture), chatId, text);

    async Task<long> SendChatMessageRawAsync(string chatKey, object targetNode, string text)
    {
        if (string.IsNullOrEmpty(CsrfToken))
            throw new Exception("Нет активной сессии FunPay.");

        var objectsJson = JsonSerializer.Serialize(new[]
        {
            new { type = "chat_node", id = targetNode, tag = "00000000", data = new { node = targetNode, last_message = -1, content = "" } }
        });
        var requestJson = JsonSerializer.Serialize(new
        {
            action = "chat_message",
            data = new { node = targetNode, last_message = -1, content = BotChar + text }
        });

        var form = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("csrf_token", CsrfToken),
            new KeyValuePair<string, string>("objects", objectsJson),
            new KeyValuePair<string, string>("request", requestJson),
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://funpay.com/runner/") { Content = form };
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

        using var resp = await http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync();

        long sentMsgId = 0;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("response", out var rEl) && rEl.ValueKind == JsonValueKind.Object)
        {
            if (rEl.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(errEl.GetString()))
                throw new Exception("FunPay: " + errEl.GetString());
        }
        if (doc.RootElement.TryGetProperty("objects", out var objsEl) && objsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var obj in objsEl.EnumerateArray())
            {
                if (obj.TryGetProperty("type", out var tEl) && tEl.GetString() == "chat_node" &&
                    obj.TryGetProperty("data", out var dEl) && dEl.ValueKind == JsonValueKind.Object &&
                    dEl.TryGetProperty("messages", out var msgsEl) && msgsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in msgsEl.EnumerateArray())
                    {
                        if (m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number)
                            sentMsgId = Math.Max(sentMsgId, idEl.GetInt64());
                    }
                }
            }
        }
        return sentMsgId;
    }

    public async Task<List<ChatBookmarkDto>> FetchChatBookmarksAsync()
    {
        var list = new List<ChatBookmarkDto>();
        if (string.IsNullOrEmpty(CsrfToken)) return list;

        var objectsJson = JsonSerializer.Serialize(new[]
        {
            new { type = "chat_bookmarks", id = MyUserId, tag = Guid.NewGuid().ToString("N")[..10], data = false }
        });
        var form = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("csrf_token", CsrfToken),
            new KeyValuePair<string, string>("objects", objectsJson),
            new KeyValuePair<string, string>("request", "false"),
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://funpay.com/runner/") { Content = form };
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

        using var resp = await http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("objects", out var objectsEl) || objectsEl.ValueKind != JsonValueKind.Array)
            return list;

        string html = "";
        foreach (var obj in objectsEl.EnumerateArray())
        {
            if (obj.TryGetProperty("type", out var tEl) && tEl.GetString() == "chat_bookmarks" &&
                obj.TryGetProperty("data", out var dEl) && dEl.TryGetProperty("html", out var hEl))
            {
                html = hEl.GetString() ?? "";
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(html)) return list;

        foreach (Match m in Regex.Matches(html, @"<a\b([^>]*\bcontact-item\b[^>]*)>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var attrs = m.Groups[1].Value;
            var body = m.Groups[2].Value;
            if (!long.TryParse(ExtractAttr(attrs, "data-id"), out var chatId)) continue;
            long.TryParse(ExtractAttr(attrs, "data-node-msg"), out var nodeMsgId);
            long.TryParse(ExtractAttr(attrs, "data-user-msg"), out var userMsgId);
            var cls = ExtractAttr(attrs, "class");
            bool unread = cls.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("unread", StringComparer.OrdinalIgnoreCase);

            var user = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*media-user-name[^""]*""[^>]*>(.*?)</div>"));
            var rawMsg = MatchInner(body, @"<div[^>]*class=""[^""]*contact-item-message[^""]*""[^>]*>(.*?)</div>");
            var msgText = StripHtml(rawMsg);
            bool byBot = msgText.StartsWith(BotChar, StringComparison.Ordinal) || msgText.StartsWith(OldBotChar, StringComparison.Ordinal);
            msgText = StripInvisible(msgText.TrimStart(BotChar[0], OldBotChar[0]));

            list.Add(new ChatBookmarkDto
            {
                ChatId = chatId,
                Username = string.IsNullOrEmpty(user) ? "Покупатель" : user,
                LastMsg = msgText,
                NodeMsgId = nodeMsgId,
                UserMsgId = userMsgId,
                Unread = unread,
                LastByBot = byBot,
            });
        }
        return list;
    }

    static string ExtractDivInnerByClass(string html, string className)
    {
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(className)) return "";
        var openMatch = Regex.Match(
            html,
            $@"<div\b[^>]*class=""[^""]*\b{Regex.Escape(className)}\b[^""]*""[^>]*>",
            RegexOptions.IgnoreCase);
        if (!openMatch.Success) return "";

        int contentStart = openMatch.Index + openMatch.Length;
        int depth = 1;
        var tagRx = new Regex(@"</?div\b[^>]*>", RegexOptions.IgnoreCase);
        foreach (Match tm in tagRx.Matches(html, contentStart))
        {
            if (tm.Value.StartsWith("</", StringComparison.Ordinal))
            {
                depth--;
                if (depth == 0)
                    return html.Substring(contentStart, tm.Index - contentStart);
            }
            else if (!tm.Value.EndsWith("/>", StringComparison.Ordinal))
            {
                depth++;
            }
        }
        return "";
    }

    public static FunPayChatViewingInfo ParseChatViewingHtml(long chatId, string html)
    {
        var info = new FunPayChatViewingInfo { ChatId = chatId };
        if (string.IsNullOrWhiteSpace(html)) return info;

        var panelHtml = ExtractDivInnerByClass(html, "chat-panel-mobile");
        if (string.IsNullOrWhiteSpace(panelHtml))
            panelHtml = ExtractDivInnerByClass(html, "chat-panel");
        if (string.IsNullOrWhiteSpace(panelHtml)) return info;

        var aMatch = Regex.Match(panelHtml, @"<a[^>]*href=""([^""]*)""[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!aMatch.Success)
        {
            var plain = StripHtml(panelHtml);
            if (!string.IsNullOrWhiteSpace(plain)) info.LookingText = plain;
            return info;
        }

        var href = WebUtility.HtmlDecode(aMatch.Groups[1].Value);
        var (kind, offerId, chipsId, subcatId) = ParseFunPayOfferLink(href);
        if (kind is not ("lots" or "chips"))
            return info;

        info.LookingLink = href;
        info.LookingText = StripHtml(aMatch.Groups[2].Value);
        info.LookingKind = kind;
        info.LookingOfferId = offerId;
        info.LookingChipsId = chipsId;
        info.LookingSubcatId = subcatId;
        return info;
    }

    public static List<ChatBookmarkDto> SelectChatCandidates(
        List<ChatBookmarkDto> bookmarks,
        Dictionary<long, long> seenMap,
        HashSet<long> repliedIds,
        ref bool baselineReady,
        bool forceCheckTopRead = false)
    {
        bookmarks ??= new List<ChatBookmarkDto>();
        seenMap ??= new Dictionary<long, long>();
        repliedIds ??= new HashSet<long>();

        var result = new List<ChatBookmarkDto>();
        if (forceCheckTopRead)
        {
            foreach (var c in bookmarks)
            {
                if (c.NodeMsgId > 0) seenMap[c.ChatId] = c.NodeMsgId;
                if (result.Count < 5 && c.NodeMsgId > 0)
                    result.Add(c);
            }
            baselineReady = true;
            return result;
        }

        if (!baselineReady)
        {
            foreach (var c in bookmarks)
            {
                if (c.NodeMsgId <= 0) continue;
                bool cardinalJustReplied = c.LastByBot && IsCardinalAutoMessage(c.LastMsg);
                if ((c.Unread || cardinalJustReplied) && !repliedIds.Contains(c.NodeMsgId))
                    result.Add(c);
                seenMap[c.ChatId] = c.NodeMsgId;
            }
            baselineReady = true;
            return result.Take(5).ToList();
        }

        foreach (var c in bookmarks)
        {
            if (c.NodeMsgId <= 0) continue;
            bool isNewMsg = !seenMap.TryGetValue(c.ChatId, out var prev) || c.NodeMsgId > prev;
            seenMap[c.ChatId] = c.NodeMsgId;

            if ((c.Unread || isNewMsg) && !repliedIds.Contains(c.NodeMsgId))
                result.Add(c);
        }
        return result.Take(5).ToList();
    }

    public async Task<FunPayChatViewingInfo> FetchChatViewingAsync(long chatId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://funpay.com/chat/?node={chatId}");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var resp = await http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return new FunPayChatViewingInfo { ChatId = chatId };
        var html = await resp.Content.ReadAsStringAsync();
        return ParseChatViewingHtml(chatId, html);
    }

    public async Task<(string lookingText, string lookingLink)> FetchChatLookingLotAsync(long chatId)
    {
        var v = await FetchChatViewingAsync(chatId);
        return (v.LookingText, v.LookingLink);
    }

    public static (string kind, string offerId, string chipsId, string subcatId) ParseFunPayOfferLink(string rawUrl)
    {
        var s = WebUtility.HtmlDecode((rawUrl ?? "").Trim());
        if (string.IsNullOrEmpty(s)) return ("", "", "", "");

        var mLot = Regex.Match(s, @"lots/offer\?id=(\d+)", RegexOptions.IgnoreCase);
        if (mLot.Success)
            return ("lots", mLot.Groups[1].Value, "", "");

        var mChips = Regex.Match(s, @"chips/offer\?id=((\d+)-(\d+)-(\d+)-(\d+)-(\d+))", RegexOptions.IgnoreCase);
        if (mChips.Success)
            return ("chips", "", mChips.Groups[1].Value, mChips.Groups[4].Value);

        var mSub = Regex.Match(s, @"/(lots|chips)/(\d+)/?", RegexOptions.IgnoreCase);
        if (mSub.Success)
            return (mSub.Groups[1].Value.ToLowerInvariant(), "", "", mSub.Groups[2].Value);

        if (Regex.IsMatch(s, @"^\d{4,}$"))
            return ("lots", s, "", "");

        return ("", "", "", "");
    }

    public static List<FunPayLotInfo> ParseUserLotsHtml(string html)
    {
        var result = new List<FunPayLotInfo>();
        if (string.IsNullOrWhiteSpace(html)) return result;

        var secStarts = Regex.Matches(html, @"<div[^>]*class=""[^""]*\boffer-list-title-container\b[^""]*""[^>]*>", RegexOptions.IgnoreCase);
        for (int i = 0; i < secStarts.Count; i++)
        {
            int start = secStarts[i].Index;
            int end = i + 1 < secStarts.Count ? secStarts[i + 1].Index : html.Length;
            var block = html.Substring(start, end - start);

            var subMatch = Regex.Match(block, @"<a[^>]*href=""([^""]*?/(lots|chips)/(\d+)/?[^""]*)""[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!subMatch.Success) continue;

            var subType = subMatch.Groups[2].Value.ToLowerInvariant();
            var subId = subMatch.Groups[3].Value;
            var subName = StripHtml(subMatch.Groups[4].Value);

            foreach (Match m in Regex.Matches(block, @"<a\b([^>]*\btc-item\b[^>]*)>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                var attrs = m.Groups[1].Value;
                var body = m.Groups[2].Value;
                var href = ExtractAttr(attrs, "href");
                if (string.IsNullOrWhiteSpace(href)) continue;

                var fullUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? href : "https://funpay.com" + href;
                var (_, offerId, chipsId, _) = ParseFunPayOfferLink(fullUrl);
                if (string.IsNullOrEmpty(offerId) && string.IsNullOrEmpty(chipsId)) continue;

                var desc = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*\btc-desc-text\b[^""]*""[^>]*>(.*?)</div>"));
                var server = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*\btc-server\b[^""]*""[^>]*>(.*?)</div>"));
                var price = StripHtml(MatchInner(body, @"<div[^>]*class=""[^""]*\btc-price\b[^""]*""[^>]*>(.*?)</div>"));
                var title = !string.IsNullOrEmpty(server) && !string.IsNullOrEmpty(desc)
                    ? $"{server} — {desc}"
                    : (!string.IsNullOrEmpty(desc) ? desc : (!string.IsNullOrEmpty(server) ? server : subName));

                result.Add(new FunPayLotInfo
                {
                    OfferId = offerId,
                    ChipsId = chipsId,
                    Url = fullUrl,
                    Title = title,
                    SubcategoryId = subId,
                    SubcategoryType = subType,
                    SubcategoryName = subName,
                    PriceText = price,
                });
            }
        }
        return result;
    }

    public async Task<List<FunPayLotInfo>> FetchMyLotsAsync(bool forceRefresh = false)
    {
        if (MyUserId == 0)
            throw new Exception("Сначала подключи FunPay (golden_key).");

        if (!forceRefresh && cachedMyLots != null && cachedLotsUserId == MyUserId &&
            (DateTime.UtcNow - cachedLotsAtUtc).TotalMinutes < 5)
        {
            return cachedMyLots;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://funpay.com/users/{MyUserId}/");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var resp = await http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var html = await resp.Content.ReadAsStringAsync();

        var parsed = ParseUserLotsHtml(html);
        cachedMyLots = parsed;
        cachedLotsUserId = MyUserId;
        cachedLotsAtUtc = DateTime.UtcNow;
        return parsed;
    }

    public async Task<FunPayLotPageInfo> FetchLotPageInfoAsync(string offerId)
    {
        if (string.IsNullOrWhiteSpace(offerId)) return null;
        if (lotPageCache.TryGetValue(offerId, out var hit)) return hit;

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://funpay.com/lots/offer?id={Uri.EscapeDataString(offerId)}");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var resp = await http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return null;
        var html = await resp.Content.ReadAsStringAsync();

        var subcatMatch = Regex.Match(html, @"<a[^>]*class=""[^""]*\bjs-back-link\b[^""]*""[^>]*href=""[^""]*?/(?:lots|chips)/(\d+)/?""", RegexOptions.IgnoreCase);
        var subcatId = subcatMatch.Success ? subcatMatch.Groups[1].Value : "";

        long sellerId = MyUserId;
        var chatHeader = MatchInner(html, @"<div[^>]*class=""[^""]*\bchat-header\b[^""]*""[^>]*>(.*?)</div>\s*</div>");
        if (!string.IsNullOrEmpty(chatHeader))
        {
            var sm = Regex.Match(chatHeader, @"/users/(\d+)/");
            if (sm.Success && long.TryParse(sm.Groups[1].Value, out var sid))
                sellerId = sid;
        }

        string shortDesc = "";
        string detailedDesc = "";
        var paramMatches = Regex.Matches(html, @"<div[^>]*class=""[^""]*\bparam-item\b[^""]*""[^>]*>(.*?)</div>\s*(?=<div[^>]*class=""[^""]*\bparam-item\b|</div>|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        foreach (Match pm in paramMatches)
        {
            var chunk = pm.Groups[1].Value;
            var h5 = StripHtml(MatchInner(chunk, @"<h5[^>]*>(.*?)</h5>"));
            var val = StripHtml(MatchInner(chunk, @"<div[^>]*>(.*?)</div>"));
            if (h5 is "Краткое описание" or "Короткий опис" or "Short description")
                shortDesc = val;
            else if (h5 is "Подробное описание" or "Докладний опис" or "Detailed description")
                detailedDesc = val;
        }

        var pageInfo = new FunPayLotPageInfo
        {
            OfferId = offerId,
            SubcategoryId = subcatId,
            SellerId = sellerId,
            ShortDesc = shortDesc,
            DetailedDesc = detailedDesc,
        };
        lotPageCache[offerId] = pageInfo;
        return pageInfo;
    }

    static bool IsGtaSubcategory(string subcatName)
    {
        if (string.IsNullOrWhiteSpace(subcatName)) return false;
        return subcatName.Contains("GTA", StringComparison.OrdinalIgnoreCase)
            || subcatName.Contains("ГТА", StringComparison.OrdinalIgnoreCase)
            || subcatName.Contains("Grand Theft Auto", StringComparison.OrdinalIgnoreCase);
    }

    static string FormatLotPageExtra(FunPayLotPageInfo p, int maxLen = 1200)
    {
        if (p == null) return "";
        var extra = !string.IsNullOrWhiteSpace(p.DetailedDesc) && !string.IsNullOrWhiteSpace(p.ShortDesc)
            ? $"{p.ShortDesc} | {p.DetailedDesc}"
            : (!string.IsNullOrWhiteSpace(p.DetailedDesc) ? p.DetailedDesc : p.ShortDesc);
        extra = (extra ?? "").Trim();
        if (extra.Length > maxLen) extra = extra[..maxLen].TrimEnd() + "…";
        return extra;
    }

    static (bool hasExplicit, HashSet<string> offerIds, HashSet<string> chipsIds, HashSet<string> subcatIds, HashSet<string> subcatNames) ResolveAllowedLotSets(
        List<FunPayLotInfo> myLots, string allowedLotsConfig)
    {
        myLots ??= new List<FunPayLotInfo>();

        var explicitOfferIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var explicitChipsIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var explicitSubcatIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(allowedLotsConfig))
        {
            foreach (var tok in allowedLotsConfig.Split(new[] { '\r', '\n', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var (_, oid, cid, sid) = ParseFunPayOfferLink(tok);
                if (!string.IsNullOrEmpty(oid)) explicitOfferIds.Add(oid);
                if (!string.IsNullOrEmpty(cid)) explicitChipsIds.Add(cid);
                if (!string.IsNullOrEmpty(sid)) explicitSubcatIds.Add(sid);
            }
        }

        bool hasExplicit = explicitOfferIds.Count > 0 || explicitChipsIds.Count > 0 || explicitSubcatIds.Count > 0;
        var allowedOfferIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowedChipsIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowedSubcatIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowedSubcatNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (hasExplicit)
        {
            foreach (var x in explicitOfferIds) allowedOfferIds.Add(x);
            foreach (var x in explicitChipsIds) allowedChipsIds.Add(x);
            foreach (var x in explicitSubcatIds) allowedSubcatIds.Add(x);
            foreach (var lot in myLots)
            {
                bool bySub = !string.IsNullOrEmpty(lot.SubcategoryId) && explicitSubcatIds.Contains(lot.SubcategoryId);
                bool byOffer = !string.IsNullOrEmpty(lot.OfferId) && explicitOfferIds.Contains(lot.OfferId);
                bool byChips = !string.IsNullOrEmpty(lot.ChipsId) && explicitChipsIds.Contains(lot.ChipsId);
                if (bySub)
                {
                    if (!string.IsNullOrEmpty(lot.OfferId)) allowedOfferIds.Add(lot.OfferId);
                    if (!string.IsNullOrEmpty(lot.ChipsId)) allowedChipsIds.Add(lot.ChipsId);
                }
                if ((bySub || byOffer || byChips) && !string.IsNullOrEmpty(lot.SubcategoryName))
                    allowedSubcatNames.Add(lot.SubcategoryName);
            }
        }
        else
        {
            foreach (var lot in myLots.Where(l => IsGtaSubcategory(l.SubcategoryName)))
            {
                if (!string.IsNullOrEmpty(lot.OfferId)) allowedOfferIds.Add(lot.OfferId);
                if (!string.IsNullOrEmpty(lot.ChipsId)) allowedChipsIds.Add(lot.ChipsId);
                if (!string.IsNullOrEmpty(lot.SubcategoryId)) allowedSubcatIds.Add(lot.SubcategoryId);
                if (!string.IsNullOrEmpty(lot.SubcategoryName)) allowedSubcatNames.Add(lot.SubcategoryName);
            }
        }

        return (hasExplicit, allowedOfferIds, allowedChipsIds, allowedSubcatIds, allowedSubcatNames);
    }

    public static string BuildSellerGtaCatalog(List<FunPayLotInfo> myLots, string allowedLotsConfig, int maxChars = 9500)
    {
        if (myLots == null || myLots.Count == 0) return "";
        var (hasExplicit, allowedOfferIds, allowedChipsIds, allowedSubcatIds, _) = ResolveAllowedLotSets(myLots, allowedLotsConfig);

        var sb = new StringBuilder();
        foreach (var lot in myLots)
        {
            bool include = (!string.IsNullOrEmpty(lot.OfferId) && allowedOfferIds.Contains(lot.OfferId))
                        || (!string.IsNullOrEmpty(lot.ChipsId) && allowedChipsIds.Contains(lot.ChipsId))
                        || (!string.IsNullOrEmpty(lot.SubcategoryId) && allowedSubcatIds.Contains(lot.SubcategoryId))
                        || (!hasExplicit && IsGtaSubcategory(lot.SubcategoryName));
            if (!include) continue;

            var line = $"- [{lot.SubcategoryName}] {lot.Title} — {lot.PriceText} ({lot.Url})";
            int addLen = line.Length + (sb.Length > 0 ? 1 : 0);
            if (sb.Length > 0 && sb.Length + addLen > maxChars)
                break;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }
        return sb.ToString();
    }

    public static (bool matched, string reason, string lotContext) EvaluateViewingLotMatch(
        FunPayChatViewingInfo viewing,
        List<FunPayLotInfo> myLots,
        string allowedLotsConfig,
        OrderDto activeOrder,
        IEnumerable<string> recentMsgTexts,
        FunPayLotPageInfo fetchedLotPage = null,
        long myUserId = 0,
        string knownGtaLotContext = null)
    {
        myLots ??= new List<FunPayLotInfo>();
        var (hasExplicit, allowedOfferIds, allowedChipsIds, allowedSubcatIds, allowedSubcatNames) =
            ResolveAllowedLotSets(myLots, allowedLotsConfig);

        // 1. В чате есть плашка «Покупатель смотрит …» (looking_link)
        if (!string.IsNullOrWhiteSpace(viewing?.LookingLink))
        {
            if (viewing.LookingKind == "lots" && !string.IsNullOrEmpty(viewing.LookingOfferId) && allowedOfferIds.Contains(viewing.LookingOfferId))
            {
                var found = myLots.FirstOrDefault(l => string.Equals(l.OfferId, viewing.LookingOfferId, StringComparison.OrdinalIgnoreCase));
                var ctx = found != null
                    ? $"{found.SubcategoryName}: {found.Title} ({found.PriceText}) [{viewing.LookingLink}]"
                    : $"{viewing.LookingText} [{viewing.LookingLink}]";
                var extra = FormatLotPageExtra(fetchedLotPage);
                if (!string.IsNullOrWhiteSpace(extra))
                    ctx += $"\nОписание лота: {extra}";
                return (true, "Лот совпадает (FunPay looking_link)", ctx);
            }

            if (viewing.LookingKind == "chips" &&
                ((!string.IsNullOrEmpty(viewing.LookingChipsId) && allowedChipsIds.Contains(viewing.LookingChipsId)) ||
                 (!string.IsNullOrEmpty(viewing.LookingSubcatId) && allowedSubcatIds.Contains(viewing.LookingSubcatId))))
            {
                var found = myLots.FirstOrDefault(l => string.Equals(l.ChipsId, viewing.LookingChipsId, StringComparison.OrdinalIgnoreCase));
                var ctx = found != null
                    ? $"{found.SubcategoryName}: {found.Title} ({found.PriceText}) [{viewing.LookingLink}]"
                    : $"{viewing.LookingText} [{viewing.LookingLink}]";
                return (true, "Лот валюты совпадает (FunPay looking_link)", ctx);
            }

            if (fetchedLotPage != null &&
                (myUserId == 0 || fetchedLotPage.SellerId == myUserId) &&
                !string.IsNullOrEmpty(fetchedLotPage.SubcategoryId) &&
                allowedSubcatIds.Contains(fetchedLotPage.SubcategoryId))
            {
                var extra = FormatLotPageExtra(fetchedLotPage);
                var ctx = $"{viewing.LookingText} [{viewing.LookingLink}]" + (string.IsNullOrWhiteSpace(extra) ? "" : $"\nОписание лота: {extra}");
                return (true, "Подкатегория лота совпадает (FunPayAPI)", ctx);
            }

            return (false, $"Покупатель смотрит другой лот: {viewing.LookingText} ({viewing.LookingLink})", "");
        }

        // 2. Нет плашки looking_link: проверяем активный оплаченный заказ или явную ссылку на наш лот в истории
        if (activeOrder != null &&
            ((!string.IsNullOrWhiteSpace(activeOrder.Subcategory) && allowedSubcatNames.Contains(activeOrder.Subcategory)) ||
             (!hasExplicit && IsGtaSubcategory(activeOrder.Subcategory))))
        {
            return (true, $"Активный заказ #{activeOrder.Id}", $"{activeOrder.Subcategory}: {activeOrder.Desc}");
        }

        if (recentMsgTexts != null)
        {
            foreach (var txt in recentMsgTexts)
            {
                if (string.IsNullOrWhiteSpace(txt)) continue;
                foreach (Match lm in Regex.Matches(txt, @"https?://[^\s<>""]+|(?:lots|chips)/offer\?id=[^\s<>""]+", RegexOptions.IgnoreCase))
                {
                    var url = lm.Value;
                    var (kind, oid, cid, sid) = ParseFunPayOfferLink(url);
                    bool hit = (kind == "lots" && !string.IsNullOrEmpty(oid) && allowedOfferIds.Contains(oid))
                            || (kind == "chips" && ((!string.IsNullOrEmpty(cid) && allowedChipsIds.Contains(cid)) ||
                                                    (!string.IsNullOrEmpty(sid) && allowedSubcatIds.Contains(sid))));
                    if (hit)
                    {
                        var found = myLots.FirstOrDefault(l =>
                            (!string.IsNullOrEmpty(oid) && l.OfferId == oid) ||
                            (!string.IsNullOrEmpty(cid) && l.ChipsId == cid));
                        var ctx = found != null
                            ? $"{found.SubcategoryName}: {found.Title} ({found.PriceText}) [{found.Url}]"
                            : url;
                        return (true, "Ссылка на разрешённый лот в чате", ctx);
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(knownGtaLotContext))
            return (true, "Продолжение GTA-чата (ранее открыт с лота GTA)", knownGtaLotContext);

        return (false, "Покупатель не смотрит подходящий лот FunPay", "");
    }

    public async Task<List<ChatMsg>> FetchChatHistoryByIdAsync(long chatId)
    {
        var key = chatId.ToString(CultureInfo.InvariantCulture);
        var dict = await FetchChatHistoriesAsync(new List<string> { key });
        return dict.TryGetValue(key, out var msgs) ? msgs : new List<ChatMsg>();
    }

    public static DateTimeOffset? ParseFunPayMsgDateUtc(string html, DateTimeOffset? referenceNowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        try
        {
            var tag = Regex.Match(html, @"<div[^>]*\bchat-msg-date\b[^>]*>", RegexOptions.IgnoreCase);
            if (!tag.Success) return null;
            var title = ExtractAttr(tag.Value, "title");
            if (string.IsNullOrWhiteSpace(title)) return null;

            var mskOffset = TimeSpan.FromHours(3);
            var mskNow = (referenceNowUtc ?? DateTimeOffset.UtcNow).ToOffset(mskOffset);
            var split = title.Split(',', 2);
            if (split.Length < 2) return null;

            var timeMatch = Regex.Match(split[1], @"(\d{1,2}):(\d{2})(?::(\d{2}))?");
            if (!timeMatch.Success) return null;
            int hh = int.Parse(timeMatch.Groups[1].Value);
            int mm = int.Parse(timeMatch.Groups[2].Value);
            int ss = timeMatch.Groups[3].Success ? int.Parse(timeMatch.Groups[3].Value) : 0;

            var datePart = split[0].Trim().ToLowerInvariant();
            DateTime date;
            bool explicitYear = false;
            if (datePart is "сегодня" or "сьогодні" or "today")
            {
                date = mskNow.Date;
                explicitYear = true;
            }
            else if (datePart is "вчера" or "вчора" or "yesterday")
            {
                date = mskNow.AddDays(-1).Date;
                explicitYear = true;
            }
            else
            {
                var parts = split[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !int.TryParse(parts[0], out var day)) return null;
                if (!Months.TryGetValue(parts[1], out var month)) return null;
                int year = mskNow.Year;
                if (parts.Length >= 3 && int.TryParse(parts[2], out var parsedYear))
                {
                    year = parsedYear < 100 ? 2000 + parsedYear : parsedYear;
                    explicitYear = true;
                }
                date = new DateTime(year, month, day);
            }

            var dtMsk = new DateTimeOffset(date.Year, date.Month, date.Day, hh, mm, ss, mskOffset);
            if (!explicitYear && dtMsk > mskNow.AddDays(1))
                dtMsk = new DateTimeOffset(date.Year - 1, date.Month, date.Day, hh, mm, ss, mskOffset);

            return dtMsk.ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    public static List<ChatMsg> FilterMessagesByWindow(
        List<ChatMsg> msgs, TimeSpan maxAge, DateTimeOffset nowUtc, int fallbackCount = 18)
    {
        if (msgs == null || msgs.Count == 0) return new List<ChatMsg>();
        if (!msgs.Any(m => m.SentAtUtc.HasValue))
            return msgs.TakeLast(fallbackCount).ToList();

        var filtered = msgs
            .Where(m => !m.SentAtUtc.HasValue || (nowUtc - m.SentAtUtc.Value) <= maxAge)
            .ToList();
        if (filtered.Count == 0)
            filtered.Add(msgs[^1]);
        return filtered;
    }

    public static bool IsBareBotCommand(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = StripInvisible(text).Trim();
        return Regex.IsMatch(s, @"^![\p{L}\p{N}_-]{1,25}$");
    }

    public static bool IsCardinalAutoMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = StripInvisible(text).Trim();
        if (s.StartsWith("🌸", StringComparison.Ordinal) ||
            s.StartsWith("💮", StringComparison.Ordinal) ||
            s.StartsWith("🤍", StringComparison.Ordinal) ||
            s.StartsWith("⌛", StringComparison.Ordinal) ||
            s.StartsWith("💎", StringComparison.Ordinal) ||
            s.StartsWith("🫧", StringComparison.Ordinal) ||
            s.StartsWith("ℹ️", StringComparison.Ordinal) ||
            s.StartsWith("⭐", StringComparison.Ordinal) ||
            Regex.IsMatch(s, @"^\[\d+/\d+\]"))
            return true;
        if (s.Contains("!аренда", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("!кредиты", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Чтобы получить аккаунт, напишите !acc", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Ваш аккаунт готов", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Ваш личный кабинет:", StringComparison.OrdinalIgnoreCase) ||
            (s.Contains("!гта", StringComparison.OrdinalIgnoreCase) && s.Contains('•')) ||
            s.Contains("ИНФОРМАЦИЯ О НАЧИСЛЕНИИ ВАЛЮТЫ", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Оставьте отзыв, пожалуйста", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Оставьте отзыв — получите", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public static List<ChatMsg> FindPendingBuyerMessages(
        List<ChatMsg> recent,
        long myUserId,
        HashSet<long> repliedIds,
        HashSet<long> ownSentIds,
        TimeSpan maxBuyerMsgAge,
        DateTimeOffset nowUtc)
    {
        var pending = new List<ChatMsg>();
        if (recent == null || recent.Count == 0 || myUserId <= 0)
            return pending;
        repliedIds ??= new HashSet<long>();
        ownSentIds ??= new HashSet<long>();

        for (int i = recent.Count - 1; i >= 0; i--)
        {
            var m = recent[i];
            if (m.Author == 0)
                continue;

            if (m.Author == myUserId)
            {
                if (!m.ByBot)
                    break;
                if (ownSentIds.Contains(m.Id))
                    break;
                if (IsCardinalAutoMessage(m.Text))
                    continue;

                ChatMsg prevBuyer = null;
                for (int j = i - 1; j >= 0; j--)
                {
                    if (recent[j].Author != myUserId && recent[j].Author != 0)
                    {
                        prevBuyer = recent[j];
                        break;
                    }
                    if (recent[j].Author == myUserId && !IsCardinalAutoMessage(recent[j].Text))
                        break;
                }
                bool isInstantExternalBot = prevBuyer != null
                    && !repliedIds.Contains(prevBuyer.Id)
                    && m.SentAtUtc.HasValue
                    && prevBuyer.SentAtUtc.HasValue
                    && Math.Abs((m.SentAtUtc.Value - prevBuyer.SentAtUtc.Value).TotalSeconds) <= 6.0;
                if (isInstantExternalBot)
                    continue;

                break;
            }

            if (repliedIds.Contains(m.Id))
                break;
            if (m.SentAtUtc.HasValue && (nowUtc - m.SentAtUtc.Value) > maxBuyerMsgAge)
                break;
            if (IsBareBotCommand(m.Text))
                continue;

            pending.Add(m);
        }

        pending.Reverse();
        return pending;
    }

    public static string BuildTranscript(IEnumerable<ChatMsg> msgs, long myUserId, int maxChars = 12000)
    {
        if (msgs == null) return "";
        var lines = msgs.Select(m =>
        {
            var prefix = m.Author == myUserId
                ? (m.ByBot && IsCardinalAutoMessage(m.Text) ? "Авто-меню бота (шаблон): " : "Продавец: ")
                : m.Author == 0
                    ? "Система: "
                    : "Покупатель: ";
            return prefix + m.Text;
        }).ToList();
        if (lines.Count == 0) return "";

        var picked = new List<string>(lines.Count);
        int total = 0;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            int addLen = lines[i].Length + (picked.Count > 0 ? 1 : 0);
            if (picked.Count > 0 && total + addLen > maxChars)
                break;
            picked.Add(lines[i]);
            total += addLen;
        }
        picked.Reverse();
        return string.Join("\n", picked);
    }

    public static (bool shouldPause, long manualMsgId) ShouldAutoPauseForManualReply(
        List<ChatMsg> msgs,
        long myUserId,
        long resumeAfterMsgId,
        DateTimeOffset? referenceNowUtc = null,
        TimeSpan? maxManualAge = null)
    {
        if (msgs == null || myUserId <= 0) return (false, 0);
        long maxManualId = 0;
        foreach (var m in msgs)
        {
            if (m.Author != myUserId || m.ByBot || m.Id <= resumeAfterMsgId)
                continue;
            if (IsCardinalAutoMessage(m.Text))
                continue;
            if (referenceNowUtc.HasValue && maxManualAge.HasValue && m.SentAtUtc.HasValue &&
                (referenceNowUtc.Value - m.SentAtUtc.Value) > maxManualAge.Value)
                continue;
            if (m.Id > maxManualId)
                maxManualId = m.Id;
        }
        return maxManualId > 0 ? (true, maxManualId) : (false, 0);
    }

    public sealed class ChatMsg
    {
        public long Id;
        public long Author;
        public bool ByBot;
        public DateTimeOffset? SentAtUtc;
        public string Text = "";
    }

    // ==================== парсер диалога заказа (совместим с gta_suite.py) ====================

    static readonly (string name, string pattern)[] PlatformPatterns =
    {
        ("Steam", @"steam|стим|ст[еэ]м"),
        ("Epic Games", @"epic|эпик|[еэ]гс|egs"),
        ("Rockstar", @"rockstar|рокстар|роксгар|social ?club|соц(иал)? ?клаб|rgl|рокс"),
    };

    static readonly (string name, string pattern)[] EditionPatterns =
    {
        ("Enhanced", @"enhanc|энханс|инханс|энхенс|новая|нов(ую|ой)|некст|next|gen ?9"),
        ("Legacy", @"legacy|легаси|лег[ао]си|старая|стар(ую|ой)|обычн"),
    };

    static readonly HashSet<string> NotCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "STEAM", "HELLO", "ERROR", "SORRY", "THANK", "LOGIN", "READY", "EMAIL", "AGAIN", "CHECK", "ENTER",
        "LEGACY", "ENHANCED", "EPIC", "GAMES", "ROCKSTAR"
    };

    void AnalyzeOrderDialog(OrderDto o, List<ChatMsg> allMsgs)
    {
        // Находим срез сообщений конкретного заказа (#ID)
        int startIdx = allMsgs.FindLastIndex(m => m.Author == 0 && m.Text.Contains("#" + o.Id, StringComparison.OrdinalIgnoreCase));
        List<ChatMsg> slice;
        List<ChatMsg> preSlice = new();
        string purchaseSysMsg = "";
        if (startIdx >= 0)
        {
            purchaseSysMsg = allMsgs[startIdx].Text;
            int endIdx = allMsgs.Count;
            for (int i = startIdx + 1; i < allMsgs.Count; i++)
            {
                if (allMsgs[i].Author == 0 &&
                    (allMsgs[i].Text.Contains("оплатил заказ #", StringComparison.OrdinalIgnoreCase) ||
                     allMsgs[i].Text.Contains("has paid for order #", StringComparison.OrdinalIgnoreCase)) &&
                    !allMsgs[i].Text.Contains("#" + o.Id, StringComparison.OrdinalIgnoreCase))
                {
                    endIdx = i;
                    break;
                }
            }
            slice = allMsgs.Skip(startIdx + 1).Take(endIdx - startIdx - 1).ToList();

            int prevOrderIdx = -1;
            for (int i = startIdx - 1; i >= 0; i--)
            {
                if (allMsgs[i].Author == 0 &&
                    (allMsgs[i].Text.Contains("оплатил заказ #", StringComparison.OrdinalIgnoreCase) ||
                     allMsgs[i].Text.Contains("вернул деньги", StringComparison.OrdinalIgnoreCase) ||
                     allMsgs[i].Text.Contains("has paid for order #", StringComparison.OrdinalIgnoreCase)))
                {
                    prevOrderIdx = i;
                    break;
                }
            }
            int preFrom = Math.Max(prevOrderIdx + 1, startIdx - 8);
            if (preFrom < startIdx)
                preSlice = allMsgs.Skip(preFrom).Take(startIdx - preFrom).ToList();
        }
        else
        {
            int lastOtherOrder = allMsgs.FindLastIndex(m => m.Author == 0 &&
                (m.Text.Contains("оплатил заказ #", StringComparison.OrdinalIgnoreCase) || m.Text.Contains("has paid for order #", StringComparison.OrdinalIgnoreCase)) &&
                !m.Text.Contains("#" + o.Id, StringComparison.OrdinalIgnoreCase));
            slice = lastOtherOrder >= 0 ? allMsgs.Skip(lastOtherOrder + 1).ToList() : allMsgs;
        }

        string hintPlatform = DetectSingle(purchaseSysMsg, PlatformPatterns) ?? DetectSingle(o.Desc, PlatformPatterns) ?? "";

        string botStage = "platform";
        string platform = "";
        string edition = "";
        int? level = null;
        string parsedLogin = "";
        string parsedPass = "";
        string creds = "";
        string code = "";
        int codeRequests = 0;
        bool doneInChat = false;
        string lastBuyerMsg = "";

        foreach (var msg in slice)
        {
            if (msg.Author == 0) continue;
            var text = (msg.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) continue;

            if (msg.Author == MyUserId)
            {
                var pHit = DetectSingle(text, PlatformPatterns);
                var eHit = DetectSingle(text, EditionPatterns);
                if (text.Contains("✅") && pHit != null && eHit != null)
                {
                    platform = pHit;
                    edition = eHit;
                }

                if (text.Contains("Заказ выполнен", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Где продавать: Ангар", StringComparison.OrdinalIgnoreCase))
                {
                    doneInChat = true;
                    botStage = "done";
                }
                else if (text.Contains("Отправил запрос на вход", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("Пришли сюда код", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("новый код ещё раз", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("код еще раз", StringComparison.OrdinalIgnoreCase) ||
                         (!IsCardinalAutoMessage(text) && Regex.IsMatch(text, @"\b(пришли|скинь|кинь|отправь|дай|жду)\b.*\bкод\b|\bкод\b.*\b(почт\w*|стим\w*|steam|guard|вход\w*)\b", RegexOptions.IgnoreCase)))
                {
                    codeRequests++;
                    code = "";
                    botStage = "code";
                }
                else if (text.Contains("Принял ✅", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("Сейчас захожу", StringComparison.OrdinalIgnoreCase))
                {
                    botStage = "wait";
                }
                else if (text.Contains("логин и пароль", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("почту и пароль", StringComparison.OrdinalIgnoreCase))
                {
                    botStage = "creds";
                }
                else if (text.Contains("Какой уровень нужен", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("уровень числом", StringComparison.OrdinalIgnoreCase))
                {
                    botStage = "level";
                }
                else if (text.Contains("Чтобы начать", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("версия какая", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("игра где", StringComparison.OrdinalIgnoreCase))
                {
                    botStage = "platform";
                }
                continue;
            }

            if (msg.Author == o.BuyerId)
            {
                lastBuyerMsg = text.Length > 300 ? text[..300] : text;

                var pDet = DetectSingle(text, PlatformPatterns);
                var eDet = DetectSingle(text, EditionPatterns);
                if (string.IsNullOrEmpty(platform) && pDet != null)
                    platform = pDet;
                if (string.IsNullOrEmpty(edition) && eDet != null)
                    edition = eDet;

                // Сначала проверяем логин/пароль (включая ручной диалог без стадий Cardinal!)
                var (lTry, pTry) = TryExtractLabeledOrPairCreds(text, allowUnlabeledPair: botStage is "creds" or "wait" or "code" || (!string.IsNullOrEmpty(platform) && pDet == null && eDet == null));
                bool msgWasCreds = false;
                if (!string.IsNullOrEmpty(lTry) && !string.IsNullOrEmpty(pTry))
                {
                    parsedLogin = lTry;
                    parsedPass = pTry;
                    creds = $"{lTry} {pTry}";
                    msgWasCreds = true;
                }
                else if (!string.IsNullOrEmpty(lTry) && string.IsNullOrEmpty(pTry))
                {
                    parsedLogin = lTry;
                    if (lTry.Equals("QR", StringComparison.OrdinalIgnoreCase))
                        creds = "QR";
                    else if (!string.IsNullOrEmpty(parsedPass))
                        creds = $"{parsedLogin} {parsedPass}";
                    else if (string.IsNullOrEmpty(creds))
                        creds = lTry;
                    msgWasCreds = true;
                }
                else if (string.IsNullOrEmpty(lTry) && !string.IsNullOrEmpty(pTry))
                {
                    parsedPass = pTry;
                    if (!string.IsNullOrEmpty(parsedLogin))
                        creds = $"{parsedLogin} {parsedPass}";
                    msgWasCreds = true;
                }
                else if (botStage == "creds" && LooksLikeCreds(text))
                {
                    creds = text;
                    msgWasCreds = true;
                }

                // Уровень извлекаем ТОЛЬКО если это не сообщение с логином/паролем (либо явно написано "120 лвл")
                var lv = ParseLevel(text, standaloneAllowed: botStage == "level" && !msgWasCreds);
                if (lv != null && (!msgWasCreds || Regex.IsMatch(text, @"\b(лвл|lvl|уров\w*|ранг|rank)\b", RegexOptions.IgnoreCase)))
                    level = lv;

                if (!msgWasCreds && (botStage == "code" || codeRequests > 0 || Regex.IsMatch(text, @"^\s*код\s*[:=\-]?\s*[A-Z0-9]{4,8}\s*$", RegexOptions.IgnoreCase)))
                {
                    var c = ExtractCode(text);
                    if (c != null) code = c;
                }
            }
        }

        // Если покупатель назвал платформу/версию за минуту до оплаты заказа — подхватываем из preSlice
        if ((string.IsNullOrEmpty(platform) || string.IsNullOrEmpty(edition)) && preSlice.Count > 0)
        {
            foreach (var pm in preSlice.Where(m => m.Author == o.BuyerId))
            {
                if (string.IsNullOrEmpty(platform))
                    platform = DetectSingle(pm.Text, PlatformPatterns) ?? "";
                if (string.IsNullOrEmpty(edition))
                    edition = DetectSingle(pm.Text, EditionPatterns) ?? "";
            }
        }

        if (string.IsNullOrEmpty(platform) && !string.IsNullOrEmpty(hintPlatform))
            platform = hintPlatform;

        o.Platform = platform;
        o.Edition = edition;
        o.Level = level;
        o.LevelText = level == null ? "Уточняется" : (level == 0 ? "Не нужен" : $"{level} LVL");
        if (!string.IsNullOrEmpty(parsedLogin)) o.AiLogin = parsedLogin;
        if (!string.IsNullOrEmpty(parsedPass)) o.AiPassword = parsedPass;
        o.Creds = creds;
        o.Code = code;
        o.CodeRequests = codeRequests;
        o.LastMsg = lastBuyerMsg;

        var transcriptLines = new List<string>();
        foreach (var pm in preSlice)
        {
            if (pm.Author == 0) continue;
            var pt = (pm.Text ?? "").Trim();
            if (string.IsNullOrEmpty(pt) || IsCardinalAutoMessage(pt)) continue;
            transcriptLines.Add((pm.Author == MyUserId ? "[Seller pre-order]: " : "[Buyer pre-order]: ") + pt);
        }
        if (!string.IsNullOrWhiteSpace(purchaseSysMsg))
            transcriptLines.Add("[System]: " + purchaseSysMsg);
        foreach (var msg in slice)
        {
            if (msg.Author == 0) continue;
            var t = (msg.Text ?? "").Trim();
            if (string.IsNullOrEmpty(t)) continue;
            transcriptLines.Add((msg.Author == MyUserId ? "[Seller]: " : "[Buyer]: ") + t);
        }
        o.ChatTranscript = string.Join("\n", transcriptLines);
        if (o.AmountUsd == null && !string.IsNullOrWhiteSpace(purchaseSysMsg))
        {
            var (t2, u2) = ParseBoostAmount(purchaseSysMsg);
            if (u2 != null) { o.AmountUsd = u2; if (string.IsNullOrEmpty(o.Amount)) o.Amount = t2; }
        }

        if (o.FunPayStatus == "CLOSED" || doneInChat)
            o.Step = "done";
        else if (codeRequests > 0 || botStage == "code")
            o.Step = "code";
        else if (!string.IsNullOrEmpty(creds) || botStage == "wait")
            o.Step = "wait";
        else if (botStage == "creds")
            o.Step = "creds";
        else if (botStage == "level")
            o.Step = "level";
        else if (!string.IsNullOrEmpty(platform) && !string.IsNullOrEmpty(edition))
            o.Step = "wait";
        else
            o.Step = "platform";

        o.StatusText = StatusLabel(o);
    }

    public static void RefreshOrderStepAndStatus(OrderDto o)
    {
        if (o.FunPayStatus == "CLOSED" || o.Step == "done")
            o.Step = "done";
        else if (o.CodeRequests > 0)
            o.Step = "code";
        else if (!string.IsNullOrEmpty(o.Creds))
            o.Step = "wait";
        else if (!string.IsNullOrEmpty(o.Platform) && !string.IsNullOrEmpty(o.Edition) && o.Step is "platform" or "")
            o.Step = "wait";
        o.StatusText = StatusLabel(o);
    }

    static void FinalizeOrderWithoutChat(OrderDto o)
    {
        if (string.IsNullOrEmpty(o.Platform))
            o.Platform = DetectSingle(o.Desc, PlatformPatterns) ?? "";
        o.Step = o.FunPayStatus == "CLOSED" ? "done" : "platform";
        o.StatusText = StatusLabel(o);
    }

    static string StatusLabel(OrderDto o)
    {
        if (o.FunPayStatus is "REFUNDED" or "PARTIALLY_REFUNDED") return "Возврат";
        if (o.Step == "done") return "Выполнен";
        if (o.Step == "code") return !string.IsNullOrEmpty(o.Code) ? "Код получен!" : "Ждём код";
        if (!string.IsNullOrEmpty(o.Code) && o.Started) return "Код получен!";
        if (o.Started) return "В работе";
        if (o.Step == "platform") return "Ждём платформу";
        if (o.Step == "level") return "Ждём уровень";
        if (o.Step == "creds") return "Ждём данные";
        if (o.Step == "wait") return (!string.IsNullOrEmpty(o.Platform) && !string.IsNullOrEmpty(o.Edition)) ? "Готов к старту" : "Ожидает старта";
        return "Новый";
    }

    static string DetectSingle(string text, (string name, string pattern)[] table)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var low = text.ToLowerInvariant();
        string matched = null;
        int count = 0;
        foreach (var (name, pat) in table)
        {
            if (Regex.IsMatch(low, pat, RegexOptions.IgnoreCase))
            {
                matched = name;
                count++;
            }
        }
        return count == 1 ? matched : null;
    }

    static bool IsPurePlatformReply(string text)
    {
        var stripped = Regex.Replace(text.ToLowerInvariant(), @"steam|стим|ст[еэ]м|epic|эпик|[еэ]гс|egs|rockstar|рокстар|social ?club|соц ?клаб|rgl|enhanc\w*|энханс\w*|legacy|легаси|обычн\w*|нов\w*|стар\w*|games|launcher|edition|версия", "");
        stripped = Regex.Replace(stripped, @"[\s,.;:/+\-]+", "");
        return stripped.Length == 0;
    }

    public static int? ParseLevel(string text, bool standaloneAllowed)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();

        // Явный отказ от изменения уровня
        if (Regex.IsMatch(t, @"\b(не\s*(нужн\w*|надо|трог\w*|меня\w*)|без\s*(уров\w*|лвл\w*)|оставь\s*(как\s*есть|мой|уров\w*|лвл\w*))\b", RegexOptions.IgnoreCase) ||
            (standaloneAllowed && Regex.IsMatch(t, @"^\s*(нет|не\s*надо|не\s*нужен|0|-|no|любой|пофиг)\s*[!.)]*$", RegexOptions.IgnoreCase)))
        {
            return 0;
        }

        // Явное указание уровня рядом со словом лвл / lvl / уровень / ранг / rank
        var mExplicit = Regex.Match(
            t,
            @"(?:(?:\b(?:лвл\w*|lvl|level|уров\w*|ранг\w*|rank)\s*[:=\-]?\s*(\d{1,4})\b)|(?:\b(\d{1,4})\s*(?:лвл\w*|lvl|level|уров\w*|ранг\w*|rank)\b))",
            RegexOptions.IgnoreCase);
        if (mExplicit.Success)
        {
            var numStr = mExplicit.Groups[1].Success ? mExplicit.Groups[1].Value : mExplicit.Groups[2].Value;
            if (int.TryParse(numStr, out var val) && val >= 1 && val <= 8000)
                return val;
        }

        // Голое число принимаем ТОЛЬКО когда бот прямо спросил уровень и сообщение состоит только из этого числа
        if (standaloneAllowed)
        {
            var mBare = Regex.Match(t, @"^\s*(\d{1,4})\s*[!.)]*$");
            if (mBare.Success && int.TryParse(mBare.Groups[1].Value, out var bareVal) && bareVal >= 1 && bareVal <= 8000)
                return bareVal;
        }

        return null;
    }

    public static (string login, string pass) TryExtractLabeledOrPairCreds(string text, bool allowUnlabeledPair = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return ("", "");
        var t = text.Trim();
        if (Regex.IsMatch(t, @"^(qr|кьюар|куар|по qr|qr[- ]?код)$", RegexOptions.IgnoreCase))
            return ("QR", "");
        if (IsPurePlatformReply(t))
            return ("", "");

        // 1. Поиск явно подписанных полей (ник / логин / почта + пароль / пасс) в одной или нескольких строках
        var mLogin = Regex.Match(
            t,
            @"(?:^|[\s,;])(?:логин|лог|ник|никнейм|почта|мейл|мэйл|мыло|login|user|username|email|mail)\s*[:=\-]?\s*([^\s,;:]+)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);
        var mPass = Regex.Match(
            t,
            @"(?:^|[\s,;])(?:пароль|пасс|пас|пар|password|pass|pwd)\s*[:=\-]?\s*([^\s,;]+)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);

        if (mLogin.Success || mPass.Success)
        {
            var l = mLogin.Success ? mLogin.Groups[1].Value.Trim() : "";
            var p = mPass.Success ? mPass.Groups[1].Value.Trim() : "";
            return (l, p);
        }

        if (!allowUnlabeledPair)
            return ("", "");

        // 2. Формат email:password или login:password или две строки / два токена без русских бытовых слов
        var lines = t.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(x => x.Trim())
                     .Where(x => x.Length > 0)
                     .ToArray();
        if (lines.Length == 2 && !lines[0].Contains(' ') && !lines[1].Contains(' ') &&
            Regex.IsMatch(lines[0], @"^[A-Za-z0-9._@+\-]{3,64}$") && lines[1].Length >= 4)
        {
            return (lines[0], lines[1]);
        }

        if (lines.Length == 1)
        {
            var parts = t.Split(new[] { ' ', '\t', ':', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                Regex.IsMatch(parts[0], @"^[A-Za-z0-9._@+\-]{3,64}$") &&
                Regex.IsMatch(parts[1], @"^[\x21-\x7E]{4,64}$") &&
                !Regex.IsMatch(parts[0], @"^(steam|epic|rockstar|legacy|enhanced|привет|давай|ладно|понял|спасибо)$", RegexOptions.IgnoreCase))
            {
                return (parts[0], parts[1]);
            }
        }

        return ("", "");
    }

    static bool LooksLikeCreds(string text)
    {
        var t = (text ?? "").Trim();
        if (string.IsNullOrEmpty(t)) return false;
        if (Regex.IsMatch(t, @"^(qr|кьюар|куар|по qr|qr[- ]?код)$", RegexOptions.IgnoreCase))
            return true;
        if (IsPurePlatformReply(t)) return false;
        var parts = Regex.Split(t, @"[\s:;|/\\]+").Where(p => p.Length > 0).ToArray();
        return parts.Length >= 2 || t.Contains('@');
    }

    static string ExtractCode(string text)
    {
        var t = (text ?? "").Trim();
        if (string.IsNullOrEmpty(t)) return null;
        var up = t.ToUpperInvariant();
        foreach (Match m in Regex.Matches(up, @"\b([A-Z0-9]{5,8}|\d{4,8})\b"))
        {
            var tok = m.Groups[1].Value;
            if (tok.Any(char.IsDigit)) return tok;
        }
        foreach (Match m in Regex.Matches(t, @"\b([A-Z]{5})\b"))
        {
            var tok = m.Groups[1].Value;
            if (!NotCodes.Contains(tok)) return tok;
        }
        return null;
    }

    static (string text, bool byBot) ParseMessageHtmlEx(string html, bool isSystem)
    {
        if (string.IsNullOrEmpty(html)) return ("", false);
        string inner = "";
        if (isSystem)
        {
            var m = Regex.Match(html, @"<div[^>]*role=""alert""[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            inner = m.Success ? m.Groups[1].Value : html;
        }
        else
        {
            var m = Regex.Match(html, @"<div[^>]*class=""[^""]*chat-msg-text[^""]*""[^>]*>(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!m.Success)
                return (html.Contains("chat-img-link", StringComparison.OrdinalIgnoreCase) ? "[Изображение]" : "", false);
            inner = m.Groups[1].Value;
        }

        var decoded = StripHtml(inner.Replace("<br>", "\n").Replace("<br/>", "\n").Replace("<br />", "\n"));
        bool byBot = decoded.StartsWith(BotChar, StringComparison.Ordinal) || decoded.StartsWith(OldBotChar, StringComparison.Ordinal);
        return (StripInvisible(decoded.TrimStart(BotChar[0], OldBotChar[0])), byBot);
    }

    static string StripInvisible(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            if (char.GetUnicodeCategory(ch) == UnicodeCategory.Format ||
                ch is '\u200b' or '\u200c' or '\u200d' or '\u2060' or '\ufeff')
                continue;
            sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    static string ExtractAttr(string attrs, string name)
    {
        var m = Regex.Match(attrs, $@"\b{name}\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
    }

    static string MatchInner(string html, string pattern)
    {
        var m = Regex.Match(html, pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    static string StripHtml(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var noTags = Regex.Replace(raw, @"<[^>]+>", "");
        return WebUtility.HtmlDecode(noTags).Trim();
    }

    static (double? price, string currency) ParsePrice(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "₽");
        var parts = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return (null, "₽");
        var cur = parts[^1];
        var numStr = string.Concat(parts[..^1]).Replace(" ", "").Replace(",", ".");
        return double.TryParse(numStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? (p, cur) : (null, cur);
    }

    static (string text, long? usd) ParseBoostAmount(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return ("", null);
        var t = title.Replace('\u00A0', ' ');

        long best = 0;
        foreach (Match m in Regex.Matches(t, @"(?<!\d)(\d{1,3}(?:[ .,]\d{3}){2,})(?!\d)"))
        {
            var digits = Regex.Replace(m.Groups[1].Value, @"[ .,]", "");
            if (long.TryParse(digits, out var v) && v >= 1_000_000 && v > best) best = v;
        }
        if (best > 0) return (FormatUsd(best), best);

        var mb = Regex.Match(t, @"(\d[\d\s]*(?:[.,]\d+)?)\s*(ккк|kkk|млрд|bil)", RegexOptions.IgnoreCase);
        if (mb.Success && double.TryParse(Regex.Replace(mb.Groups[1].Value, @"\s+", "").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out var vb))
        {
            var val = (long)Math.Round(vb * 1_000_000_000);
            return (FormatUsd(val), val);
        }

        var mm = Regex.Match(t, @"(\d[\d\s]*(?:[.,]\d+)?)\s*(кк|kk|млн|mil)", RegexOptions.IgnoreCase);
        if (mm.Success && double.TryParse(Regex.Replace(mm.Groups[1].Value, @"\s+", "").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out var vm))
        {
            var val = (long)Math.Round(vm * 1_000_000);
            return (FormatUsd(val), val);
        }

        var mQty = Regex.Match(t, @"(\d[\d\s]*)\s*(шт\.?|pcs)\b", RegexOptions.IgnoreCase);
        if (mQty.Success)
            return (Regex.Replace(mQty.Groups[1].Value, @"\s+", "") + " шт.", null);

        return ("", null);
    }

    public static string FormatUsdPublic(long v) => FormatUsd(v);

    static string FormatUsd(long v) => v >= 1_000_000_000 ? $"{v / 1e9:0.##} млрд $" : $"{v / 1e6:0.##} млн $";

    static readonly Dictionary<string, int> Months = new(StringComparer.OrdinalIgnoreCase)
    {
        ["января"] = 1, ["февраля"] = 2, ["марта"] = 3, ["апреля"] = 4, ["мая"] = 5, ["июня"] = 6,
        ["июля"] = 7, ["августа"] = 8, ["сентября"] = 9, ["октября"] = 10, ["ноября"] = 11, ["декабря"] = 12,
        ["січня"] = 1, ["лютого"] = 2, ["березня"] = 3, ["квітня"] = 4, ["травня"] = 5, ["червня"] = 6,
        ["липня"] = 7, ["серпня"] = 8, ["вересня"] = 9, ["жовтня"] = 10, ["листопада"] = 11, ["грудня"] = 12,
        ["January"] = 1, ["February"] = 2, ["March"] = 3, ["April"] = 4, ["May"] = 5, ["June"] = 6,
        ["July"] = 7, ["August"] = 8, ["September"] = 9, ["October"] = 10, ["November"] = 11, ["December"] = 12,
    };

    static int ParseFunPayElapsedSeconds(string dateText)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dateText)) return 0;
            var mskNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3));
            var split = dateText.Split(", ");
            if (split.Length < 2) return 0;
            var hm = split[1].Split(':');
            int h = int.Parse(hm[0]), min = int.Parse(hm[1]);

            DateTimeOffset dt;
            var d = split[0].Trim().ToLowerInvariant();
            if (d is "сегодня" or "сьогодні" or "today")
                dt = new DateTimeOffset(mskNow.Year, mskNow.Month, mskNow.Day, h, min, 0, TimeSpan.FromHours(3));
            else if (d is "вчера" or "вчора" or "yesterday")
            {
                var y = mskNow.AddDays(-1);
                dt = new DateTimeOffset(y.Year, y.Month, y.Day, h, min, 0, TimeSpan.FromHours(3));
            }
            else
            {
                var parts = split[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int day = int.Parse(parts[0]);
                int month = Months.TryGetValue(parts[1], out var mm) ? mm : mskNow.Month;
                int year = parts.Length >= 3 ? int.Parse(parts[2]) : mskNow.Year;
                dt = new DateTimeOffset(year, month, day, h, min, 0, TimeSpan.FromHours(3));
            }
            return Math.Max(0, (int)(mskNow - dt).TotalSeconds);
        }
        catch { return 0; }
    }
}

public partial class MainWindow
{
    string EffectiveAskCode1 => string.IsNullOrWhiteSpace(core?.Cfg?.MsgAskCode1) ? Config.DefaultAskCode1 : core.Cfg.MsgAskCode1;
    string EffectiveAskCode2 => string.IsNullOrWhiteSpace(core?.Cfg?.MsgAskCodeRepeat) ? Config.DefaultAskCodeRepeat : core.Cfg.MsgAskCodeRepeat;
    string EffectiveDoneOrder => string.IsNullOrWhiteSpace(core?.Cfg?.MsgOrderDone) ? Config.DefaultOrderDone : core.Cfg.MsgOrderDone;
    bool syncingSecrets;

    void SetGoldenKeyUi(string v)
    {
        syncingSecrets = true;
        try
        {
            var s = v ?? "";
            if (goldenKeyBox != null && goldenKeyBox.Text != s) goldenKeyBox.Text = s;
            if (goldenKeyPassBox != null && goldenKeyPassBox.Password != s) goldenKeyPassBox.Password = s;
        }
        finally { syncingSecrets = false; }
    }

    void SetAiKeyUi(string v)
    {
        syncingSecrets = true;
        try
        {
            var s = v ?? "";
            if (aiKeyBox != null && aiKeyBox.Text != s) aiKeyBox.Text = s;
            if (aiKeyPassBox != null && aiKeyPassBox.Password != s) aiKeyPassBox.Password = s;
        }
        finally { syncingSecrets = false; }
    }

    void GoldenKeyPass_Changed(object sender, RoutedEventArgs e)
    {
        if (syncingSecrets || goldenKeyBox == null || goldenKeyPassBox == null) return;
        syncingSecrets = true;
        try { goldenKeyBox.Text = goldenKeyPassBox.Password; }
        finally { syncingSecrets = false; }
    }

    void GoldenKeyText_Changed(object sender, TextChangedEventArgs e)
    {
        if (syncingSecrets || goldenKeyBox == null || goldenKeyPassBox == null) return;
        syncingSecrets = true;
        try { goldenKeyPassBox.Password = goldenKeyBox.Text; }
        finally { syncingSecrets = false; }
    }

    void ToggleGoldenKeyMask_Click(object sender, RoutedEventArgs e)
    {
        if (goldenKeyBox == null || goldenKeyPassBox == null) return;
        bool showPlain = goldenKeyBox.Visibility != Visibility.Visible;
        goldenKeyBox.Visibility = showPlain ? Visibility.Visible : Visibility.Collapsed;
        goldenKeyPassBox.Visibility = showPlain ? Visibility.Collapsed : Visibility.Visible;
        if (btnToggleGoldenKey != null) btnToggleGoldenKey.Content = showPlain ? "🙈" : "👁";
    }

    void AiKeyPass_Changed(object sender, RoutedEventArgs e)
    {
        if (syncingSecrets || aiKeyBox == null || aiKeyPassBox == null) return;
        syncingSecrets = true;
        try { aiKeyBox.Text = aiKeyPassBox.Password; }
        finally { syncingSecrets = false; }
    }

    void AiKeyText_Changed(object sender, TextChangedEventArgs e)
    {
        if (syncingSecrets || aiKeyBox == null || aiKeyPassBox == null) return;
        syncingSecrets = true;
        try { aiKeyPassBox.Password = aiKeyBox.Text; }
        finally { syncingSecrets = false; }
    }

    void ToggleAiKeyMask_Click(object sender, RoutedEventArgs e)
    {
        if (aiKeyBox == null || aiKeyPassBox == null) return;
        bool showPlain = aiKeyBox.Visibility != Visibility.Visible;
        aiKeyBox.Visibility = showPlain ? Visibility.Visible : Visibility.Collapsed;
        aiKeyPassBox.Visibility = showPlain ? Visibility.Collapsed : Visibility.Visible;
        if (btnToggleAiKey != null) btnToggleAiKey.Content = showPlain ? "🙈" : "👁";
    }

    readonly FunPayDirectClient fpClient = new();
    readonly ObservableCollection<OrderCardVM> orderCards = new();
    readonly List<OrderDto> latestOrders = new();
    readonly List<OrderDto> testOrders = new();
    readonly HashSet<string> knownOrderIds = new();
    OrdersLocalState localOrderState = new();
    string localOrdersPath;
    bool initialOrdersLoaded;
    bool pollInFlight;
    bool aiChatBusy;
    bool aiChatBaselineReady;
    readonly Dictionary<long, long> seenChatNodeMsgIds = new();
    DateTime lastAiChatPollUtc = DateTime.MinValue;
    bool initializingOrders;
    Window cliConsoleWindow;
    TextBox cliConsoleBox;
    TextBlock cliConsoleStateLabel;
    Button cliConsoleHeadlessBtn;
    Action<string> cliConsoleHandler;
    DispatcherTimer ordersPollTimer, ordersTickTimer;

    void InitOrders()
    {
        initializingOrders = true;
        try
        {
            localOrdersPath = Path.Combine(core.Root, "orders_local.json");
            try
            {
                if (File.Exists(localOrdersPath))
                    localOrderState = JsonSerializer.Deserialize<OrdersLocalState>(File.ReadAllText(localOrdersPath)) ?? new();
            }
            catch { localOrderState = new(); }
            localOrderState.AiRepliedMsgIds ??= new();
            localOrderState.ManualChats ??= new();
            localOrderState.ManualResumeAfterMsgId ??= new();
            localOrderState.KnownGtaChats ??= new();

            ordersList.ItemsSource = orderCards;
            SetGoldenKeyUi(core.Cfg.GoldenKey);
            SetAiKeyUi(core.Cfg.AiApiKey);
            aiBaseUrlBox.Text = core.Cfg.AiBaseUrl ?? "";
            cargoPriceBox.Text = (core.Cfg.CargoUnitPrice > 0 ? core.Cfg.CargoUnitPrice : 30000).ToString(CultureInfo.InvariantCulture);
            cheraxPathBox.Text = core.Cfg.CheraxPath ?? "";
            farmBotPathBox.Text = core.Cfg.FarmBotPath ?? "";
            chkAutoCherax.IsChecked = core.Cfg.AutoLaunchCherax;
            chkAutoFarmBot.IsChecked = core.Cfg.AutoLaunchFarmBot;
            chkNoBattlEye.IsChecked = core.Cfg.DisableBattlEye;
            chkForceEnglish.IsChecked = core.Cfg.ForceEnglish;
            chkAutoSwapFiles.IsChecked = core.Cfg.AutoSwapFiles;
            chkAutoCliProxy.IsChecked = core.Cfg.AutoStartCliProxy;
            chkShowCliProxyConsole.IsChecked = core.Cfg.ShowCliProxyConsole;
            if (cliProxyUpstreamBox != null)
            {
                var pUrl = !string.IsNullOrWhiteSpace(core.Cfg.CliProxyUpstreamProxy)
                    ? core.Cfg.CliProxyUpstreamProxy
                    : (cliProxy?.ReadUpstreamProxyUrl() ?? "");
                cliProxyUpstreamBox.Text = pUrl;
            }
            chkAutoStartWindows.IsChecked = core.Cfg.AutoStartWithWindows || TrayManager.IsWindowsAutostartEnabled();
            chkMinimizeToTray.IsChecked = core.Cfg.MinimizeToTray;
            chkSoundNotify.IsChecked = core.Cfg.SoundNotifications;
            if (updateRepoBox != null) updateRepoBox.Text = AppUpdater.NormalizeRepo(core.Cfg.UpdateRepo);
            if (chkAutoCheckUpdates != null) chkAutoCheckUpdates.IsChecked = core.Cfg.AutoCheckUpdates;
            if (sideVerBadge != null) sideVerBadge.Text = "v" + AppUpdater.CurrentVersion;
            chkAiChatAuto.IsChecked = core.Cfg.AiChatAutoReply;
            chkAiAutoPauseManual.IsChecked = core.Cfg.AiChatAutoPauseOnManual;
            chkAiHumanizer.IsChecked = core.Cfg.AiHumanizer;
            aiLotFilterBox.Text = core.Cfg.AiChatAllowedLots ?? "";
            aiChatRulesBox.Text = core.Cfg.AiChatRules ?? "";
            if (rulesCharCount != null) rulesCharCount.Text = $"{(aiChatRulesBox.Text ?? "").Length} симв.";
            askCode1Box.Text = EffectiveAskCode1;
            askCode2Box.Text = EffectiveAskCode2;
            doneMsgBox.Text = EffectiveDoneOrder;

            var prov = (core.Cfg.AiProvider ?? "Gemini").Trim();
            (prov switch
            {
                "CLIProxyAPI" => aiProvCliProxy,
                "Groq" => aiProvGroq,
                "OpenRouter" => aiProvOpenRouter,
                "Custom" => aiProvCustom,
                _ => aiProvGemini,
            }).IsChecked = true;
            PopulateModelCombo(prov, core.Cfg.AiModel);
            if (aiEffortBox != null)
            {
                var efforts = new[] { "auto", "none", "low", "medium", "high", "xhigh" };
                aiEffortBox.ItemsSource = efforts;
                var curEff = (core.Cfg.AiReasoningEffort ?? "auto").Trim().ToLowerInvariant();
                aiEffortBox.SelectedItem = efforts.Contains(curEff) ? curEff : "auto";
            }
            UpdateAiProviderUi(prov, resetModel: false);
            if (prov == "CLIProxyAPI")
                SyncCliProxyFromLocalConfig(forceOverwrite: false);
            UpdateCliProxyStatus();
            UpdateAiChatQuickControls();
            RefreshAiRecentLog();
            UpdateSidebarAndKpis();
        }
        finally
        {
            initializingOrders = false;
        }

        ordersPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        ordersPollTimer.Tick += async (_, _) => await PollOrdersAsync();
        ordersPollTimer.Start();

        ordersTickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        ordersTickTimer.Tick += (_, _) =>
        {
            if (pageOrders.Visibility == Visibility.Visible)
                foreach (var card in orderCards) card.RefreshElapsed();
            foreach (var t in testOrders)
                if (t.Step != "done") t.ElapsedSec++;
        };
        ordersTickTimer.Start();

        if (!string.IsNullOrWhiteSpace(core.Cfg.GoldenKey))
            _ = PollOrdersAsync();
    }

    void SaveLocalOrdersState()
    {
        try
        {
            File.WriteAllText(localOrdersPath, JsonSerializer.Serialize(localOrderState, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    string SelectedAiProvider()
    {
        if (aiProvCliProxy?.IsChecked == true) return "CLIProxyAPI";
        if (aiProvGroq?.IsChecked == true) return "Groq";
        if (aiProvOpenRouter?.IsChecked == true) return "OpenRouter";
        if (aiProvCustom?.IsChecked == true) return "Custom";
        return "Gemini";
    }

    void PopulateModelCombo(string prov, string currentModel = null)
    {
        if (aiModelBox == null) return;
        var presets = OrderAiParser.PresetModelsFor(prov);
        aiModelBox.ItemsSource = presets;
        var chosen = string.IsNullOrWhiteSpace(currentModel) ? OrderAiParser.DefaultModelFor(prov) : currentModel.Trim();
        aiModelBox.Text = chosen;
    }

    void UpdateCliProxyStatus()
    {
        if (cliProxyStatus == null || cliProxy == null) return;

        var exe = cliProxy.FindExe();
        if (cliProxy.IsRunning)
        {
            var (port, cfgKey, _) = cliProxy.ReadLocalProxySettings();
            var modeNote = cliProxy.IsExternal ? ", внешнее cmd-окно" : ", фон без cmd";
            bool keyMismatch = SelectedAiProvider() == "CLIProxyAPI"
                            && !string.IsNullOrEmpty(cfgKey)
                            && !string.Equals((aiKeyBox?.Text ?? "").Trim(), cfgKey, StringComparison.Ordinal);

            cliProxyStatus.Text = $"CLIProxyAPI: запущен (127.0.0.1:{port}{modeNote})" +
                (keyMismatch ? " · ⚠ ключ не совпадает с config.yaml" : "");
            cliProxyStatus.Foreground = Res(keyMismatch ? "WarnBrush" : "OkBrush");
            if (btnCliInstall != null) btnCliInstall.Content = "↻ Переустановить";
        }
        else if (exe != null)
        {
            cliProxyStatus.Text = $"CLIProxyAPI: найден ({Path.GetDirectoryName(exe)}), остановлен";
            cliProxyStatus.Foreground = Res("Muted");
            if (btnCliInstall != null) btnCliInstall.Content = "↻ Переустановить";
        }
        else
        {
            cliProxyStatus.Text = "CLIProxyAPI: не установлен (нажми «⬇ Установить»)";
            cliProxyStatus.Foreground = Res("WarnBrush");
            if (btnCliInstall != null) btnCliInstall.Content = "⬇ Установить CLIProxyAPI";
        }
        UpdateSidebarAndKpis();
    }

    bool SyncCliProxyFromLocalConfig(bool forceOverwrite)
    {
        if (cliProxy == null) return false;
        var (port, cfgKey, cfgPath) = cliProxy.ReadLocalProxySettings();
        if (!File.Exists(cfgPath)) return false;

        var endpoint = $"http://127.0.0.1:{port}/v1";
        bool changed = false;

        if (aiBaseUrlBox != null && (forceOverwrite || string.IsNullOrWhiteSpace(aiBaseUrlBox.Text) || aiBaseUrlBox.Text.Trim().StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase)))
        {
            if (!string.Equals(aiBaseUrlBox.Text?.Trim(), endpoint, StringComparison.Ordinal))
            {
                aiBaseUrlBox.Text = endpoint;
                changed = true;
            }
        }

        if (aiKeyBox != null && !string.IsNullOrWhiteSpace(cfgKey))
        {
            var cur = (aiKeyBox.Text ?? "").Trim();
            if (forceOverwrite || string.IsNullOrEmpty(cur) || cur == "gtaswitch-local")
            {
                if (!string.Equals(cur, cfgKey, StringComparison.Ordinal))
                {
                    SetAiKeyUi(cfgKey);
                    changed = true;
                }
            }
        }

        if (cliProxyUpstreamBox != null)
        {
            var cfgProxy = cliProxy.ReadUpstreamProxyUrl();
            var curProxy = (cliProxyUpstreamBox.Text ?? "").Trim();
            if (forceOverwrite || (string.IsNullOrEmpty(curProxy) && !string.IsNullOrEmpty(cfgProxy)))
            {
                if (!string.Equals(curProxy, cfgProxy, StringComparison.Ordinal))
                {
                    cliProxyUpstreamBox.Text = cfgProxy;
                    changed = true;
                }
            }
        }

        if (changed && core != null && SelectedAiProvider() == "CLIProxyAPI")
        {
            core.Cfg.AiBaseUrl = aiBaseUrlBox?.Text?.Trim() ?? endpoint;
            core.Cfg.AiApiKey = aiKeyBox?.Text?.Trim() ?? cfgKey;
            if (cliProxyUpstreamBox != null)
                core.Cfg.CliProxyUpstreamProxy = CliProxyManager.NormalizeProxyUrl(cliProxyUpstreamBox.Text);
            core.SaveConfig();
            OrderAiParser.ClearCache();
            AppendLog($"[CLIProxyAPI] Подхвачен config.yaml ({cfgPath}) · порт {port}");
        }
        return changed;
    }

    void UpdateAiProviderUi(string prov, bool resetModel)
    {
        bool showBase = prov is "CLIProxyAPI" or "Custom";
        if (aiBaseUrlPanel != null)
            aiBaseUrlPanel.Visibility = showBase ? Visibility.Visible : Visibility.Collapsed;
        if (btnAiModels != null)
            btnAiModels.Visibility = showBase ? Visibility.Visible : Visibility.Collapsed;
        if (cliProxyPanel != null)
            cliProxyPanel.Visibility = prov == "CLIProxyAPI" ? Visibility.Visible : Visibility.Collapsed;
        if (resetModel && aiModelBox != null)
            PopulateModelCombo(prov, null);
        if (resetModel && prov == "CLIProxyAPI")
        {
            SyncCliProxyFromLocalConfig(forceOverwrite: true);
            if (aiBaseUrlBox != null && string.IsNullOrWhiteSpace(aiBaseUrlBox.Text))
                aiBaseUrlBox.Text = OrderAiParser.DefaultEndpointFor("CLIProxyAPI");
            if (aiKeyBox != null && string.IsNullOrWhiteSpace(aiKeyBox.Text))
                SetAiKeyUi("gtaswitch-local");
        }
        UpdateCliProxyStatus();
    }

    void AiProvider_Checked(object sender, RoutedEventArgs e)
    {
        if (core == null || sender is not RadioButton rb || rb.Tag is not string prov) return;
        UpdateAiProviderUi(prov, resetModel: true);
    }

    bool SaveOrdersSettingsFromUi(bool requireFunPayKey)
    {
        var key = FunPayDirectClient.CleanKey(goldenKeyBox.Text);
        if (requireFunPayKey && (string.IsNullOrWhiteSpace(key) || key.Length < 10))
        {
            ordersConnHint.Text = "⚠ Вставь корректный golden_key из cookie funpay.com.";
            ordersConnHint.Foreground = Res("ErrBrush");
            return false;
        }
        if (!long.TryParse(cargoPriceBox.Text.Trim().Replace(" ", ""), out var unitPrice) || unitPrice <= 0)
        {
            ordersConnHint.Text = "⚠ Цена 1 товара должна быть положительным числом (например, 30000).";
            ordersConnHint.Foreground = Res("ErrBrush");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(key)) core.Cfg.GoldenKey = key;
        else core.Cfg.GoldenKey = "";

        var prov = SelectedAiProvider();
        core.Cfg.AiProvider = prov;
        core.Cfg.AiApiKey = (aiKeyBox.Text ?? "").Trim();
        core.Cfg.AiModel = string.IsNullOrWhiteSpace(aiModelBox.Text)
            ? OrderAiParser.DefaultModelFor(prov)
            : aiModelBox.Text.Trim();
        core.Cfg.AiReasoningEffort = (aiEffortBox?.SelectedItem as string ?? "auto").Trim();
        core.Cfg.AiBaseUrl = (aiBaseUrlBox.Text ?? "").Trim();
        if (prov == "CLIProxyAPI")
        {
            var (port, cfgKey, cfgPath) = cliProxy.ReadLocalProxySettings();
            if (string.IsNullOrWhiteSpace(core.Cfg.AiBaseUrl))
                core.Cfg.AiBaseUrl = File.Exists(cfgPath) ? $"http://127.0.0.1:{port}/v1" : OrderAiParser.DefaultEndpointFor("CLIProxyAPI");
            if (string.IsNullOrWhiteSpace(core.Cfg.AiApiKey))
                core.Cfg.AiApiKey = !string.IsNullOrEmpty(cfgKey) ? cfgKey : "gtaswitch-local";
        }
        core.Cfg.CargoUnitPrice = unitPrice;
        core.Cfg.CheraxPath = (cheraxPathBox.Text ?? "").Trim().Trim('"');
        core.Cfg.AutoLaunchCherax = chkAutoCherax.IsChecked == true;
        core.Cfg.FarmBotPath = (farmBotPathBox.Text ?? "").Trim().Trim('"');
        core.Cfg.AutoLaunchFarmBot = chkAutoFarmBot.IsChecked == true;
        core.Cfg.DisableBattlEye = chkNoBattlEye.IsChecked == true;
        core.Cfg.ForceEnglish = chkForceEnglish.IsChecked == true;
        core.Cfg.AutoSwapFiles = chkAutoSwapFiles.IsChecked == true;
        core.Cfg.AutoStartCliProxy = chkAutoCliProxy.IsChecked == true;
        core.Cfg.ShowCliProxyConsole = chkShowCliProxyConsole.IsChecked == true;
        var normProxy = CliProxyManager.NormalizeProxyUrl(cliProxyUpstreamBox?.Text ?? "");
        if (cliProxyUpstreamBox != null && !string.Equals(cliProxyUpstreamBox.Text?.Trim() ?? "", normProxy, StringComparison.Ordinal))
            cliProxyUpstreamBox.Text = normProxy;
        core.Cfg.CliProxyUpstreamProxy = normProxy;
        if (prov == "CLIProxyAPI" && cliProxy != null && cliProxy.ApplyUpstreamProxyUrl(normProxy, out _, out _, out bool proxyChanged) && proxyChanged)
        {
            AppendLog($"[CLIProxyAPI] Прокси обновлён: {CliProxyManager.MaskProxyForLog(normProxy)}");
            if (cliProxy.IsRunning)
            {
                try { cliProxy.RestartHeadless(); } catch { }
            }
        }
        core.Cfg.MinimizeToTray = chkMinimizeToTray.IsChecked == true;
        core.Cfg.SoundNotifications = chkSoundNotify.IsChecked == true;
        if (updateRepoBox != null) core.Cfg.UpdateRepo = AppUpdater.NormalizeRepo(updateRepoBox.Text);
        if (chkAutoCheckUpdates != null) core.Cfg.AutoCheckUpdates = chkAutoCheckUpdates.IsChecked == true;
        core.Cfg.AiChatAutoReply = chkAiChatAuto.IsChecked == true;
        core.Cfg.AiChatAutoPauseOnManual = chkAiAutoPauseManual.IsChecked == true;
        core.Cfg.AiHumanizer = chkAiHumanizer.IsChecked == true;
        core.Cfg.AiChatAllowedLots = (aiLotFilterBox.Text ?? "").Trim();
        core.Cfg.AiChatRules = (aiChatRulesBox.Text ?? "").Trim();
        core.Cfg.MsgAskCode1 = string.IsNullOrWhiteSpace(askCode1Box?.Text) ? Config.DefaultAskCode1 : askCode1Box.Text.Trim();
        core.Cfg.MsgAskCodeRepeat = string.IsNullOrWhiteSpace(askCode2Box?.Text) ? Config.DefaultAskCodeRepeat : askCode2Box.Text.Trim();
        core.Cfg.MsgOrderDone = string.IsNullOrWhiteSpace(doneMsgBox?.Text) ? Config.DefaultOrderDone : doneMsgBox.Text.Trim();

        bool wantAutostart = chkAutoStartWindows.IsChecked == true;
        if (wantAutostart && cliProxy.IsInstalled && !core.Cfg.AutoStartCliProxy)
        {
            core.Cfg.AutoStartCliProxy = true;
            chkAutoCliProxy.IsChecked = true;
        }
        if (wantAutostart != core.Cfg.AutoStartWithWindows || (wantAutostart && !TrayManager.IsWindowsAutostartEnabled()))
        {
            var exePath = Environment.ProcessPath;
            var (autoOk, autoErr) = TrayManager.SetWindowsAutostart(wantAutostart, exePath);
            if (autoOk)
            {
                core.Cfg.AutoStartWithWindows = wantAutostart;
                AppendLog(wantAutostart ? "Автозапуск с Windows (в трей) включён." : "Автозапуск с Windows отключён.");
            }
            else
            {
                AppendLog("Ошибка настройки автозапуска: " + autoErr);
                ordersConnHint.Text = "⚠ Автозапуск: " + autoErr;
                ordersConnHint.Foreground = Res("WarnBrush");
            }
        }
        core.SaveConfig();

        OrderAiParser.ClearCache();
        SetGoldenKeyUi(core.Cfg.GoldenKey);
        SetAiKeyUi(core.Cfg.AiApiKey);
        aiModelBox.Text = core.Cfg.AiModel;
        aiBaseUrlBox.Text = core.Cfg.AiBaseUrl;
        UpdateCliProxyStatus();
        UpdateAiChatQuickControls();
        UpdateSidebarAndKpis();
        RefreshPlay();
        return true;
    }

    async void OrdersSaveConn_Click(object sender, RoutedEventArgs e)
    {
        var hasKey = !string.IsNullOrWhiteSpace(FunPayDirectClient.CleanKey(goldenKeyBox.Text));
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: hasKey)) return;

        if (string.IsNullOrWhiteSpace(core.Cfg.GoldenKey))
        {
            ordersConnHint.Text = "✔ Настройки сохранены (ИИ / товары / Cherax / FarmBot / BattlEye).";
            ordersConnHint.Foreground = Res("OkBrush");
            RefreshMergedOrders();
            return;
        }

        ordersConnHint.Text = "Проверяю вход на FunPay…";
        ordersConnHint.Foreground = Res("Muted");
        initialOrdersLoaded = false;
        knownOrderIds.Clear();
        await PollOrdersAsync(manual: true);
    }

    async void AiTest_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: false)) return;
        aiStatusHint.Text = "Проверяю нейросеть…";
        aiStatusHint.Foreground = Res("Muted");
        try
        {
            var summary = await OrderAiParser.TestConnectionAsync(core.Cfg);
            aiStatusHint.Text = "✔ " + summary;
            aiStatusHint.Foreground = Res("OkBrush");
        }
        catch (Exception ex)
        {
            aiStatusHint.Text = "✖ " + ex.Message;
            aiStatusHint.Foreground = Res("ErrBrush");
        }
    }

    async void AiListModels_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: false)) return;
        aiStatusHint.Text = "Загружаю список моделей…";
        aiStatusHint.Foreground = Res("Muted");
        try
        {
            var models = await OrderAiParser.ListModelsAsync(core.Cfg);
            if (models.Count == 0)
            {
                aiStatusHint.Text = "⚠ Прокси не вернул ни одной модели.";
                aiStatusHint.Foreground = Res("WarnBrush");
                return;
            }
            var prev = aiModelBox.Text;
            var merged = models.Concat(OrderAiParser.PresetModelsFor(core.Cfg.AiProvider))
                               .Distinct(StringComparer.OrdinalIgnoreCase)
                               .ToList();
            aiModelBox.ItemsSource = merged;
            aiModelBox.Text = string.IsNullOrWhiteSpace(prev) ? merged[0] : prev;
            AppendLog($"[{core.Cfg.AiProvider}] Доступные модели ({models.Count}): {string.Join(", ", models)}");
            aiStatusHint.Text = $"✔ Загружено моделей: {models.Count} (доступны в списке «Модель»)";
            aiStatusHint.Foreground = Res("OkBrush");
        }
        catch (Exception ex)
        {
            aiStatusHint.Text = "✖ " + ex.Message;
            aiStatusHint.Foreground = Res("ErrBrush");
        }
    }

    async void CliProxyInstall_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        btnCliInstall.IsEnabled = false;
        cliProxyStatus.Text = "CLIProxyAPI: скачивание…";
        cliProxyStatus.Foreground = Res("InfoBrush");
        try
        {
            var tag = await cliProxy.InstallAsync(status =>
                Dispatcher.InvokeAsync(() => cliProxyStatus.Text = "CLIProxyAPI: " + status));
            cliProxyStatus.Text = $"CLIProxyAPI: установлен ({tag})";
            cliProxyStatus.Foreground = Res("OkBrush");
            if (string.IsNullOrWhiteSpace(aiBaseUrlBox.Text))
                aiBaseUrlBox.Text = OrderAiParser.DefaultEndpointFor("CLIProxyAPI");
            if (string.IsNullOrWhiteSpace(aiKeyBox.Text))
                SetAiKeyUi("gtaswitch-local");
            SaveOrdersSettingsFromUi(requireFunPayKey: false);
            cliProxy.Start(core.Cfg.ShowCliProxyConsole);
            AppendLog($"[CLIProxyAPI] Установлен ({tag}) и запущен на 127.0.0.1:8317.");
        }
        catch (Exception ex)
        {
            cliProxyStatus.Text = "CLIProxyAPI ✖ " + ex.Message;
            cliProxyStatus.Foreground = Res("ErrBrush");
            AppendLog("[CLIProxyAPI] Ошибка установки: " + ex.Message);
            MessageBox.Show(this, ex.Message, "CLIProxyAPI — Установка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            btnCliInstall.IsEnabled = true;
            UpdateCliProxyStatus();
        }
    }

    void CliProxyStart_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        try
        {
            if (cliProxyUpstreamBox != null)
            {
                cliProxy.ApplyUpstreamProxyUrl(cliProxyUpstreamBox.Text, out var normP, out _, out _);
                core.Cfg.CliProxyUpstreamProxy = normP;
                core.SaveConfig();
            }
            cliProxy.Start(core.Cfg.ShowCliProxyConsole);
            SyncCliProxyFromLocalConfig(forceOverwrite: false);
            var (port, _, _) = cliProxy.ReadLocalProxySettings();
            AppendLog($"[CLIProxyAPI] Запущен (127.0.0.1:{port}).");
        }
        catch (Exception ex)
        {
            AppendLog("[CLIProxyAPI] Ошибка запуска: " + ex.Message);
            MessageBox.Show(this, ex.Message, "CLIProxyAPI", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            UpdateCliProxyStatus();
        }
    }

    void CliProxyStop_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        cliProxy.Stop();
        AppendLog("[CLIProxyAPI] Остановлен.");
        UpdateCliProxyStatus();
    }

    void CliProxyRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        if (SelectedAiProvider() == "CLIProxyAPI")
            SyncCliProxyFromLocalConfig(forceOverwrite: false);
        UpdateCliProxyStatus();
    }

    void CliProxySyncConfig_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        var (port, cfgKey, cfgPath) = cliProxy.ReadLocalProxySettings();
        if (!File.Exists(cfgPath))
        {
            MessageBox.Show(this, "Файл config.yaml от CLIProxyAPI не найден.", "CLIProxyAPI", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SyncCliProxyFromLocalConfig(forceOverwrite: true);
        UpdateCliProxyStatus();
        aiStatusHint.Text = $"✔ Подхвачен {cfgPath} (порт {port}" + (string.IsNullOrEmpty(cfgKey) ? "" : ", ключ обновлён") + ")";
        aiStatusHint.Foreground = Res("OkBrush");
    }

    void OpenCliConsoleWindow()
    {
        if (cliProxy == null) return;
        if (cliConsoleWindow != null)
        {
            cliConsoleWindow.Show();
            if (cliConsoleWindow.WindowState == WindowState.Minimized)
                cliConsoleWindow.WindowState = WindowState.Normal;
            cliConsoleWindow.Activate();
            return;
        }

        var win = new Window
        {
            Title = "CLIProxyAPI — Консоль",
            Width = 780,
            Height = 470,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = Res("Bg"),
            Foreground = Res("Text"),
        };

        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);

        var btnHeadless = new Button
        {
            Style = (Style)FindResource("Small"),
            Content = "Перевести в фон (убрать cmd)",
            Margin = new Thickness(0, 0, 8, 0),
        };
        var btnClear = new Button
        {
            Style = (Style)FindResource("Small"),
            Content = "Очистить",
        };
        btns.Children.Add(btnHeadless);
        btns.Children.Add(btnClear);

        var stateLabel = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            Foreground = Res("Muted"),
            Text = cliProxy.IsExternal
                ? "Сейчас CLIProxyAPI запущен внешне (с окном cmd) — логи доступны только после перевода в фоновый режим."
                : (cliProxy.IsManaged ? "CLIProxyAPI работает в фоне (без окна на панели задач)" : "CLIProxyAPI остановлен"),
        };
        btnHeadless.Visibility = cliProxy.IsExternal ? Visibility.Visible : Visibility.Collapsed;

        top.Children.Add(btns);
        top.Children.Add(stateLabel);
        Grid.SetRow(top, 0);
        root.Children.Add(top);

        var box = new TextBox
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Res("Surface"),
            Foreground = Res("Text"),
            BorderBrush = Res("Border"),
            Text = cliProxy.GetLogSnapshot(),
        };
        if (string.IsNullOrEmpty(box.Text) && cliProxy.IsExternal)
            box.Text = "CLIProxyAPI сейчас запущен внешним процессом — чтобы перевести его полностью в фон (без cmd на панели задач) и видеть логи прямо здесь, нажми кнопку «Перевести в фон (убрать cmd)».";
        box.ScrollToEnd();
        Grid.SetRow(box, 1);
        root.Children.Add(box);

        Action<string> handler = line =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (cliConsoleBox == null) return;
                if (cliConsoleBox.Text.Length > 0) cliConsoleBox.AppendText(Environment.NewLine);
                cliConsoleBox.AppendText(line);
                cliConsoleBox.ScrollToEnd();
            });
        };
        cliProxy.OutputLine += handler;

        btnHeadless.Click += (_, _) =>
        {
            try
            {
                cliProxy.RestartHeadless();
                btnHeadless.Visibility = Visibility.Collapsed;
                stateLabel.Text = "CLIProxyAPI работает в фоне (без окна на панели задач)";
                box.Text = cliProxy.GetLogSnapshot();
                UpdateCliProxyStatus();
            }
            catch (Exception ex)
            {
                MessageBox.Show(win, ex.Message, "CLIProxyAPI", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        btnClear.Click += (_, _) =>
        {
            cliProxy.ClearLogs();
            box.Clear();
        };

        win.Content = root;
        win.Closing += (_, _) =>
        {
            if (cliConsoleHandler != null)
                cliProxy.OutputLine -= cliConsoleHandler;
            cliConsoleHandler = null;
            cliConsoleWindow = null;
            cliConsoleBox = null;
            cliConsoleStateLabel = null;
            cliConsoleHeadlessBtn = null;

            if (win.Tag as string != "app-shutdown" && chkShowCliProxyConsole?.IsChecked == true)
            {
                initializingOrders = true;
                chkShowCliProxyConsole.IsChecked = false;
                initializingOrders = false;
                core.Cfg.ShowCliProxyConsole = false;
                core.SaveConfig();
            }
        };

        cliConsoleWindow = win;
        cliConsoleBox = box;
        cliConsoleStateLabel = stateLabel;
        cliConsoleHeadlessBtn = btnHeadless;
        cliConsoleHandler = handler;
        win.Show();
    }

    void CloseCliConsoleWindow(bool fromAppShutdown = false)
    {
        if (cliConsoleWindow == null) return;
        try
        {
            if (fromAppShutdown)
                cliConsoleWindow.Tag = "app-shutdown";
            cliConsoleWindow.Close();
        }
        catch { }
    }

    void CliProxyConsoleToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (initializingOrders || core == null || cliProxy == null) return;
        bool visible = chkShowCliProxyConsole.IsChecked == true;
        core.Cfg.ShowCliProxyConsole = visible;
        core.SaveConfig();
        if (visible)
        {
            OpenCliConsoleWindow();
        }
        else
        {
            CloseCliConsoleWindow();
            if (cliProxy.IsExternal)
            {
                try
                {
                    cliProxy.RestartHeadless();
                    AppendLog("[CLIProxyAPI] Перезапущен в скрытом фоновом режиме (без cmd на панели задач).");
                    UpdateCliProxyStatus();
                }
                catch (Exception ex)
                {
                    AppendLog("[CLIProxyAPI] Не удалось перевести в фон: " + ex.Message);
                }
            }
        }
    }

    void UpdateAiChatQuickControls()
    {
        if (btnQuickAiChat != null)
        {
            bool on = core?.Cfg?.AiChatAutoReply == true;
            btnQuickAiChat.Content = on ? "🤖 ИИ-чат: ВКЛ" : "⏸ ИИ-чат: ПАУЗА";
            btnQuickAiChat.Foreground = Res(on ? "OkBrush" : "WarnBrush");
        }
        if (btnManualChats != null)
        {
            int cnt = localOrderState.ManualChats?.Count ?? 0;
            btnManualChats.Content = $"✋ Ручной ({cnt})";
            btnManualChats.Visibility = cnt > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateSidebarAndKpis();
    }

    void QuickAiChatToggle_Click(object sender, RoutedEventArgs e)
    {
        if (core == null) return;
        bool next = !core.Cfg.AiChatAutoReply;
        core.Cfg.AiChatAutoReply = next;
        if (chkAiChatAuto != null) chkAiChatAuto.IsChecked = next;
        core.SaveConfig();
        UpdateAiChatQuickControls();
        AppendLog(next
            ? "[ИИ-чат] Автоответчик ВКЛЮЧЕН."
            : "[ИИ-чат] Поставлен на ПАУЗУ (ручное управление).");
        if (aiChatStatus != null)
        {
            aiChatStatus.Text = next ? "ИИ-чат включён" : "⏸ ИИ-чат на паузе (ты взял управление на себя)";
            aiChatStatus.Foreground = Res(next ? "OkBrush" : "WarnBrush");
        }
    }

    void ManualChatsManage_Click(object sender, RoutedEventArgs e)
    {
        localOrderState.ManualChats ??= new();
        localOrderState.ManualResumeAfterMsgId ??= new();
        if (localOrderState.ManualChats.Count == 0)
        {
            MessageBox.Show(this, "Сейчас нет чатов на ручном управлении.", "ИИ-чат", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Window
        {
            Title = "Чаты на ручном управлении (ИИ на паузе)",
            Width = 520,
            Height = 380,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = Res("Bg"),
            Foreground = Res("Text"),
        };

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hint = new TextBlock
        {
            Text = "В этих чатах ИИ молчит, пока ты не вернёшь ему управление.",
            Foreground = Res("Muted"),
            Margin = new Thickness(0, 0, 0, 10),
        };
        Grid.SetRow(hint, 0);
        root.Children.Add(hint);

        var listPanel = new StackPanel { Margin = new Thickness(10) };
        void RebuildRows()
        {
            listPanel.Children.Clear();
            foreach (var kv in localOrderState.ManualChats.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var btn = new Button
                {
                    Style = (Style)FindResource("Small"),
                    Content = "▶ Вернуть ИИ",
                    Padding = new Thickness(10, 4, 10, 4),
                };
                DockPanel.SetDock(btn, Dock.Right);
                long cid = kv.Key;
                string name = kv.Value;
                btn.Click += async (_, _) =>
                {
                    btn.IsEnabled = false;
                    await ResumeAiForChatAsync(cid, name, triggerImmediateCheck: true);
                    if (localOrderState.ManualChats.Count == 0) dlg.Close();
                    else RebuildRows();
                };
                var lbl = new TextBlock
                {
                    Text = $"{name} (чат {cid})",
                    VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = FontWeights.SemiBold,
                };
                row.Children.Add(btn);
                row.Children.Add(lbl);
                listPanel.Children.Add(row);
            }
        }
        RebuildRows();

        var scroll = new ScrollViewer
        {
            Content = listPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Res("Surface"),
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var btnAll = new Button
        {
            Style = (Style)FindResource("Primary"),
            Content = "▶ Вернуть ИИ во все чаты",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(14, 7, 14, 7),
        };
        btnAll.Click += async (_, _) =>
        {
            btnAll.IsEnabled = false;
            var allIds = localOrderState.ManualChats.ToList();
            foreach (var kv in allIds)
                await ResumeAiForChatAsync(kv.Key, kv.Value, triggerImmediateCheck: false);
            AppendLog("[ИИ-чат] ИИ возвращён во все чаты.");
            dlg.Close();
            _ = ProcessAiBuyerChatsAsync(latestOrders);
        };
        Grid.SetRow(btnAll, 2);
        root.Children.Add(btnAll);

        dlg.Content = root;
        dlg.ShowDialog();
    }

    async Task ResumeAiForChatAsync(long cid, string buyerName, bool triggerImmediateCheck)
    {
        localOrderState.ManualChats ??= new();
        localOrderState.ManualResumeAfterMsgId ??= new();
        localOrderState.AiRepliedMsgIds ??= new();

        long maxId = 0;
        if (seenChatNodeMsgIds.TryGetValue(cid, out var sId) && sId > maxId)
            maxId = sId;
        try
        {
            var liveMsgs = await fpClient.FetchChatHistoryByIdAsync(cid);
            if (liveMsgs.Count > 0)
            {
                long liveMax = liveMsgs.Max(m => m.Id);
                if (liveMax > maxId) maxId = liveMax;
                // Защищаем именно прошлые ручные ответы продавца, но оставляем возможный неотвеченный вопрос покупателя открытым!
                long maxManualSellerId = liveMsgs
                    .Where(m => m.Author == fpClient.MyUserId && !m.ByBot)
                    .Select(m => m.Id)
                    .DefaultIfEmpty(0)
                    .Max();
                if (maxManualSellerId > 0)
                    maxId = Math.Max(maxId, maxManualSellerId);
            }
        }
        catch { }

        localOrderState.ManualChats.Remove(cid);
        if (maxId > 0)
            localOrderState.ManualResumeAfterMsgId[cid] = maxId;

        if (!core.Cfg.AiChatAutoReply)
        {
            core.Cfg.AiChatAutoReply = true;
            if (chkAiChatAuto != null)
            {
                initializingOrders = true;
                chkAiChatAuto.IsChecked = true;
                initializingOrders = false;
            }
            core.SaveConfig();
            AppendLog("[ИИ-чат] Автоответчик также включён глобально.");
        }

        SaveLocalOrdersState();
        UpdateAiChatQuickControls();
        RebuildFilteredOrderCards();
        AppendLog($"[ИИ-чат {buyerName}] Возвращён под управление ИИ.");

        if (triggerImmediateCheck && OrderAiParser.IsConfigured(core.Cfg))
            await ProcessAiBuyerChatsAsync(latestOrders, forceCheckTopRead: false, forceSpecificChatId: cid);
    }

    async void OrderToggleManualChat_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        localOrderState.ManualChats ??= new();
        localOrderState.ManualResumeAfterMsgId ??= new();

        if (!fpClient.TryGetNumericChatId(vm.ChatNode, out var cid) && !string.IsNullOrEmpty(vm.ChatNode))
        {
            try
            {
                await fpClient.FetchChatHistoriesAsync(new List<string> { vm.ChatNode });
                fpClient.TryGetNumericChatId(vm.ChatNode, out cid);
            }
            catch { }
        }
        if (cid == 0)
        {
            var byName = localOrderState.ManualChats.FirstOrDefault(x => string.Equals(x.Value, vm.Buyer, StringComparison.OrdinalIgnoreCase));
            if (byName.Key != 0) cid = byName.Key;
        }
        if (cid == 0)
        {
            MessageBox.Show(this, "Не удалось определить ID чата (открой переписку или дождись обновления заказов).", "ИИ-чат", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (localOrderState.ManualChats.ContainsKey(cid))
        {
            await ResumeAiForChatAsync(cid, vm.Buyer, triggerImmediateCheck: true);
        }
        else
        {
            localOrderState.ManualChats[cid] = vm.Buyer;
            AppendLog($"[ИИ-чат {vm.Buyer}] Перехвачен на ручное управление (ИИ в этом чате молчит, но логин/пароль/версию продолжает записывать).");
            SaveLocalOrdersState();
            UpdateAiChatQuickControls();
            RebuildFilteredOrderCards();
        }
    }

    async void AiCheckChatsNow_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: true)) return;
        if (!OrderAiParser.IsConfigured(core.Cfg))
        {
            MessageBox.Show(this, "Сначала настрой ИИ (CLIProxyAPI / Gemini / Groq) и нажми «Проверить ИИ».", "ИИ-чат", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            if (fpClient.MyUserId == 0)
                await fpClient.FetchOrdersAsync(core.Cfg.GoldenKey, localOrderState);
            await ProcessAiBuyerChatsAsync(latestOrders, forceCheckTopRead: true);
        }
        catch (Exception ex)
        {
            AppendLog("[ИИ-чат] Ошибка ручной проверки: " + ex.Message);
            MessageBox.Show(this, ex.Message, "ИИ-чат", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void AiPickFunPayLots_Click(object sender, RoutedEventArgs e)
    {
        var key = FunPayDirectClient.CleanKey(goldenKeyBox.Text);
        if (string.IsNullOrWhiteSpace(key))
        {
            MessageBox.Show(this, "Сначала вставь golden_key и подключи FunPay.", "Мои лоты FunPay", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            fpClient.SetGoldenKey(key);
            if (fpClient.MyUserId == 0)
                await fpClient.FetchOrdersAsync(key, localOrderState);

            var lots = await fpClient.FetchMyLotsAsync(forceRefresh: true);
            if (lots.Count == 0)
            {
                MessageBox.Show(this, "На профиле FunPay не найдено активных лотов.", "Мои лоты FunPay", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var currentTokens = (aiLotFilterBox.Text ?? "")
                .Split(new[] { '\r', '\n', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(FunPayDirectClient.ParseFunPayOfferLink)
                .ToList();

            var dlg = new Window
            {
                Title = $"Мои лоты FunPay ({lots.Count}) — выбери, на какие отвечает ИИ",
                Width = 660,
                Height = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = Res("Bg"),
                Foreground = Res("Text"),
            };

            var listPanel = new StackPanel { Margin = new Thickness(12) };
            var checkBoxes = new List<(CheckBox cb, FunPayLotInfo lot)>();
            foreach (var lot in lots)
            {
                bool preChecked = currentTokens.Any(t =>
                    (!string.IsNullOrEmpty(lot.OfferId) && t.offerId == lot.OfferId) ||
                    (!string.IsNullOrEmpty(lot.ChipsId) && t.chipsId == lot.ChipsId) ||
                    (!string.IsNullOrEmpty(lot.SubcategoryId) && t.subcatId == lot.SubcategoryId && string.IsNullOrEmpty(t.offerId) && string.IsNullOrEmpty(t.chipsId)));

                var cb = new CheckBox
                {
                    IsChecked = preChecked,
                    Foreground = Res("Text"),
                    Margin = new Thickness(0, 0, 0, 8),
                    Content = $"[{lot.SubcategoryName}] {lot.Title} — {lot.PriceText}\n{lot.Url}",
                };
                checkBoxes.Add((cb, lot));
                listPanel.Children.Add(cb);
            }

            var root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var hint = new TextBlock
            {
                Text = "Отметь нужные лоты или оставь все снятыми + пустое поле (тогда ИИ автоматически берёт все твои лоты GTA).",
                Foreground = Res("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            };
            Grid.SetRow(hint, 0);
            root.Children.Add(hint);

            var scroll = new ScrollViewer
            {
                Content = listPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Res("Surface"),
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0),
            };
            var btnClear = new Button { Style = (Style)FindResource("Btn"), Content = "Сбросить (Авто GTA)", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 7, 12, 7) };
            var btnOk = new Button { Style = (Style)FindResource("Primary"), Content = "Применить выбранные", Padding = new Thickness(14, 7, 14, 7) };
            btnClear.Click += (_, _) =>
            {
                aiLotFilterBox.Text = "";
                dlg.DialogResult = true;
            };
            btnOk.Click += (_, _) =>
            {
                var urls = checkBoxes.Where(x => x.cb.IsChecked == true).Select(x => x.lot.Url);
                aiLotFilterBox.Text = string.Join(Environment.NewLine, urls);
                dlg.DialogResult = true;
            };
            btnRow.Children.Add(btnClear);
            btnRow.Children.Add(btnOk);
            Grid.SetRow(btnRow, 2);
            root.Children.Add(btnRow);

            dlg.Content = root;
            if (dlg.ShowDialog() == true)
                SaveOrdersSettingsFromUi(requireFunPayKey: false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось загрузить лоты с FunPay: " + ex.Message, "Мои лоты FunPay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void CliProxyLogin_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null || sender is not FrameworkElement fe) return;
        var flag = fe.Tag as string ?? "--login";
        try
        {
            if (cliProxyUpstreamBox != null)
            {
                cliProxy.ApplyUpstreamProxyUrl(cliProxyUpstreamBox.Text, out var normP, out _, out _);
                core.Cfg.CliProxyUpstreamProxy = normP;
                core.SaveConfig();
            }
            cliProxy.RunOAuthLogin(flag);
            AppendLog($"[CLIProxyAPI] Открыто окно входа OAuth ({flag}).");
        }
        catch (Exception ex)
        {
            AppendLog("[CLIProxyAPI] Ошибка OAuth: " + ex.Message);
            MessageBox.Show(this, ex.Message, "CLIProxyAPI OAuth", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void CliProxyTestProxy_Click(object sender, RoutedEventArgs e)
    {
        if (btnCliTestProxy != null) btnCliTestProxy.IsEnabled = false;
        if (cliProxyUpstreamHint != null)
        {
            cliProxyUpstreamHint.Text = "Проверяю подключение через прокси…";
            cliProxyUpstreamHint.Foreground = Res("InfoBrush");
        }
        try
        {
            var raw = cliProxyUpstreamBox?.Text ?? "";
            var norm = CliProxyManager.NormalizeProxyUrl(raw);
            if (cliProxyUpstreamBox != null && !string.IsNullOrEmpty(norm) && !string.Equals(raw.Trim(), norm, StringComparison.Ordinal))
                cliProxyUpstreamBox.Text = norm;

            var (ok, ip, country, err) = await CliProxyManager.TestProxyAsync(norm);
            if (cliProxyUpstreamHint != null)
            {
                if (ok)
                {
                    var loc = string.IsNullOrWhiteSpace(country) ? "" : $" ({country})";
                    cliProxyUpstreamHint.Text = $"✔ Прокси работает: внешний IP {ip}{loc}";
                    cliProxyUpstreamHint.Foreground = Res("OkBrush");
                }
                else
                {
                    cliProxyUpstreamHint.Text = "✖ Прокси не отвечает: " + err;
                    cliProxyUpstreamHint.Foreground = Res("ErrBrush");
                }
            }
        }
        finally
        {
            if (btnCliTestProxy != null) btnCliTestProxy.IsEnabled = true;
        }
    }

    void CliProxyApplyProxy_Click(object sender, RoutedEventArgs e)
    {
        if (cliProxy == null) return;
        try
        {
            var raw = cliProxyUpstreamBox?.Text ?? "";
            if (!cliProxy.ApplyUpstreamProxyUrl(raw, out var norm, out var cfgPath, out _))
            {
                if (cliProxyUpstreamHint != null)
                {
                    cliProxyUpstreamHint.Text = "✖ Не найден config.yaml CLIProxyAPI (сначала нажми «⬇ Установить»).";
                    cliProxyUpstreamHint.Foreground = Res("ErrBrush");
                }
                return;
            }

            if (cliProxyUpstreamBox != null) cliProxyUpstreamBox.Text = norm;
            core.Cfg.CliProxyUpstreamProxy = norm;
            core.SaveConfig();

            bool restarted = false;
            if (cliProxy.IsRunning)
            {
                cliProxy.RestartHeadless();
                restarted = true;
            }

            AppendLog($"[CLIProxyAPI] Прокси в config.yaml: {CliProxyManager.MaskProxyForLog(norm)}" + (restarted ? " (перезапущен)" : ""));
            if (cliProxyUpstreamHint != null)
            {
                cliProxyUpstreamHint.Text = string.IsNullOrEmpty(norm)
                    ? "✔ Прокси отключён (прямое подключение)" + (restarted ? ", CLIProxyAPI перезапущен" : "")
                    : $"✔ Прокси записан в config.yaml ({CliProxyManager.MaskProxyForLog(norm)})" + (restarted ? ", CLIProxyAPI перезапущен" : "");
                cliProxyUpstreamHint.Foreground = Res("OkBrush");
            }
            UpdateCliProxyStatus();
        }
        catch (Exception ex)
        {
            AppendLog("[CLIProxyAPI] Ошибка применения прокси: " + ex.Message);
            if (cliProxyUpstreamHint != null)
            {
                cliProxyUpstreamHint.Text = "✖ " + ex.Message;
                cliProxyUpstreamHint.Foreground = Res("ErrBrush");
            }
        }
    }

    void FixRockstar1007_Click(object sender, RoutedEventArgs e)
    {
        if (Core.GameProcesses().Any())
        {
            if (MessageBox.Show(this,
                    "Сейчас запущена GTA V. Чтобы сбросить и переустановить Rockstar Games Launcher, игру нужно закрыть.\n\nЗакрыть GTA V принудительно?",
                    "Фикс ошибки 1007 Rockstar", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            core.KillGame();
        }

        var detectedDirs = Core.FindRockstarCleanupDirs();
        var dirsPreview = detectedDirs.Count > 0
            ? string.Join("\r\n• ", detectedDirs.Prepend("").Skip(1).Select(x => x))
            : "(папки Social Club сейчас уже пусты / удалены)";
        if (detectedDirs.Count > 0)
            dirsPreview = "• " + string.Join("\r\n• ", detectedDirs);

        var dlg = new Window
        {
            Title = "🛠 Фикс ошибки 1007 — Rockstar Games Launcher & Social Club",
            Width = 620,
            Height = 450,
            MinWidth = 520,
            MinHeight = 390,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = IsVisible ? this : null,
            Background = Res("Bg"),
            Foreground = Res("Text"),
        };

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topInfo = new StackPanel();
        topInfo.Children.Add(new TextBlock
        {
            Text = "Автоматический сброс ошибки 1007 Rockstar",
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 6),
        });
        topInfo.Children.Add(new TextBlock
        {
            Text = "Закроет процессы RGL, полностью удалит Rockstar Games Launcher и Social Club SDK, очистит папки Social Club в Документах (включая OneDrive / перенесённые папки) и тихо установит свежий лаунчер заново. База установленных игр RGL (titles.dat, settings_machine.dat), сами игры и сохранения GTA V сохраняются и восстанавливаются.",
            Foreground = Res("Muted"),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 10),
        });
        Grid.SetRow(topInfo, 0);
        root.Children.Add(topInfo);

        var logStatusBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.8,
            Background = Res("Surface"),
            BorderBrush = Res("Border"),
            Padding = new Thickness(12, 10, 12, 10),
            Text = $"Лаунчер RGL: {core.Cfg.RockstarLauncherDir}\r\n\r\nНайденные папки Social Club / кэша на этом ПК:\r\n{dirsPreview}",
        };
        Grid.SetRow(logStatusBox, 1);
        root.Children.Add(logStatusBox);

        var chkOpenAfter = new CheckBox
        {
            Content = "Сразу открыть Rockstar Games Launcher после переустановки",
            IsChecked = true,
            Margin = new Thickness(0, 12, 0, 10),
        };
        Grid.SetRow(chkOpenAfter, 2);
        root.Children.Add(chkOpenAfter);

        var btnRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var btnOnlyClean = new Button
        {
            Style = (Style)FindResource("Btn"),
            Content = "🧹 Только удалить Social Club",
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Быстро удалить только папки Social Club в Документах и AppData без переустановки лаунчера",
        };
        var btnFullReinstall = new Button
        {
            Style = (Style)FindResource("Primary"),
            Content = "🔥 Удалить RGL + Social Club и установить заново",
            Padding = new Thickness(16, 9, 16, 9),
            FontSize = 13,
        };
        btnRow.Children.Add(btnOnlyClean);
        btnRow.Children.Add(btnFullReinstall);
        Grid.SetRow(btnRow, 3);
        root.Children.Add(btnRow);

        bool runningFix = false;
        var cts = new CancellationTokenSource();

        async Task RunFixModeAsync(bool fullReinstall)
        {
            if (runningFix) return;
            runningFix = true;
            btnFullReinstall.IsEnabled = false;
            btnOnlyClean.IsEnabled = false;
            chkOpenAfter.IsEnabled = false;
            logStatusBox.AppendText("\r\n\r\n--- ЗАПУСК ---");
            logStatusBox.ScrollToEnd();

            try
            {
                bool openAfter = chkOpenAfter.IsChecked == true;
                await core.FixRockstarError1007Async(
                    fullReinstall,
                    openAfter,
                    step => Dispatcher.BeginInvoke(() =>
                    {
                        logStatusBox.AppendText("\r\n" + step);
                        logStatusBox.ScrollToEnd();
                    }),
                    cts.Token);

                RefreshAll();
                btnFullReinstall.Content = "✔ Выполнено (закрыть)";
                btnFullReinstall.IsEnabled = true;
                btnFullReinstall.Click -= FullClick;
                btnFullReinstall.Click += (_, _) => dlg.Close();
            }
            catch (Exception ex)
            {
                AppendLog("[Фикс 1007] Ошибка: " + ex.Message);
                logStatusBox.AppendText("\r\n✖ ОШИБКА: " + ex.Message);
                logStatusBox.ScrollToEnd();
                MessageBox.Show(dlg, ex.Message, "Фикс ошибки 1007", MessageBoxButton.OK, MessageBoxImage.Warning);
                btnFullReinstall.IsEnabled = true;
                btnOnlyClean.IsEnabled = true;
                chkOpenAfter.IsEnabled = true;
            }
            finally
            {
                runningFix = false;
            }
        }

        async void FullClick(object s2, RoutedEventArgs e2) => await RunFixModeAsync(fullReinstall: true);
        btnFullReinstall.Click += FullClick;
        btnOnlyClean.Click += async (_, _) => await RunFixModeAsync(fullReinstall: false);
        dlg.Closing += (_, ev) =>
        {
            if (runningFix)
            {
                if (MessageBox.Show(dlg, "Сейчас идёт переустановка Rockstar Launcher. Прервать?", "Фикс 1007", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    ev.Cancel = true;
                    return;
                }
                cts.Cancel();
            }
        };

        dlg.Content = root;
        dlg.ShowDialog();
    }

    ReleaseCheckResult cachedLatestRelease;

    async Task CheckUpdatesSilentOnStartupAsync()
    {
        try
        {
            await Task.Delay(2500);
            var repo = AppUpdater.NormalizeRepo(core.Cfg.UpdateRepo);
            var rel = await AppUpdater.CheckLatestReleaseAsync(repo);
            cachedLatestRelease = rel;
            if (rel.IsNewer && btnSidebarUpdate != null)
            {
                btnSidebarUpdate.Content = $"⬇ Доступна {rel.TagName}";
                btnSidebarUpdate.Foreground = Res("Accent");
                btnSidebarUpdate.BorderBrush = Res("Accent");
                AppendLog($"[Обновление] На GitHub доступна новая версия {rel.TagName} (текущая v{AppUpdater.CurrentVersion}).");
            }
        }
        catch { }
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        SaveOrdersSettingsFromUi(requireFunPayKey: false);
        var repo = AppUpdater.NormalizeRepo(core.Cfg.UpdateRepo);

        var dlg = new Window
        {
            Title = "🔄 Обновление программы с GitHub",
            Width = 580,
            Height = 420,
            MinWidth = 480,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = IsVisible ? this : null,
            Background = Res("Bg"),
            Foreground = Res("Text"),
        };

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = $"Проверяю релизы в {repo}…",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        Grid.SetRow(titleText, 0);
        root.Children.Add(titleText);

        var detailsBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Background = Res("Surface"),
            BorderBrush = Res("Border"),
            Padding = new Thickness(12, 10, 12, 10),
            Text = $"Текущая установленная версия: v{AppUpdater.CurrentVersion}\r\nРепозиторий: https://github.com/{repo}",
        };
        Grid.SetRow(detailsBox, 1);
        root.Children.Add(detailsBox);

        var chkIncludeBot = new CheckBox
        {
            Content = "Также обновить / докачать FarmBot ULTRA.exe",
            Margin = new Thickness(0, 12, 0, 10),
            IsEnabled = false,
        };
        Grid.SetRow(chkIncludeBot, 2);
        root.Children.Add(chkIncludeBot);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var btnOpenRepo = new Button
        {
            Style = (Style)FindResource("Btn"),
            Content = "GitHub ↗",
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 0),
        };
        btnOpenRepo.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo($"https://github.com/{repo}/releases") { UseShellExecute = true }); } catch { }
        };
        var btnInstall = new Button
        {
            Style = (Style)FindResource("Primary"),
            Content = "⬇ Скачать и обновить",
            Padding = new Thickness(18, 8, 18, 8),
            FontSize = 13.5,
            IsEnabled = false,
        };
        btnRow.Children.Add(btnOpenRepo);
        btnRow.Children.Add(btnInstall);
        Grid.SetRow(btnRow, 3);
        root.Children.Add(btnRow);

        ReleaseCheckResult foundRelease = null;
        bool installing = false;

        dlg.Loaded += async (_, _) =>
        {
            try
            {
                foundRelease = await AppUpdater.CheckLatestReleaseAsync(repo);
                cachedLatestRelease = foundRelease;

                bool hasBotAsset = foundRelease.FarmBotExe != null || foundRelease.PackZip != null;
                bool needsEngine = AppUpdater.NeedsFullFarmBotEngine(core.Root, foundRelease);

                chkIncludeBot.IsEnabled = hasBotAsset;
                chkIncludeBot.IsChecked = hasBotAsset && needsEngine;
                if (foundRelease.FarmBotPatchZip != null)
                {
                    var botSz = foundRelease.FarmBotExe != null ? AppUpdater.FormatBytes(foundRelease.FarmBotExe.Size) : "~108 МБ";
                    var patchSz = AppUpdater.FormatBytes(foundRelease.FarmBotPatchZip.Size);
                    chkIncludeBot.Content = needsEngine
                        ? $"Также обновить движок FarmBot ULTRA.exe ({botSz}) — нужно 1 раз для лёгких патчей по ~20 КБ"
                        : $"Перекачать полный движок FarmBot ULTRA.exe ({botSz}) — не нужно, лёгкий патч ({patchSz}) поставится сам";
                }
                else
                {
                    chkIncludeBot.Content = "Также обновить / докачать FarmBot ULTRA.exe";
                }

                if (foundRelease.IsNewer)
                {
                    titleText.Text = $"🎉 Доступна новая версия {foundRelease.TagName} (у тебя v{AppUpdater.CurrentVersion})";
                    titleText.Foreground = Res("Accent");
                    btnInstall.Content = $"⬇ Обновить до {foundRelease.TagName}";
                }
                else
                {
                    titleText.Text = $"✔ У тебя актуальная версия (v{AppUpdater.CurrentVersion})";
                    titleText.Foreground = Res("OkBrush");
                    btnInstall.Content = $"↻ Переустановить {foundRelease.TagName} с GitHub";
                }

                var assetsSummary = foundRelease.Assets.Count > 0
                    ? string.Join("\r\n", foundRelease.Assets.Select(a => $"  • {a.Name} ({AppUpdater.FormatBytes(a.Size)})"))
                    : "  (нет прикреплённых файлов)";
                long downloadEstimate = (foundRelease.GtaSwitchExe?.Size ?? 0)
                    + (foundRelease.FarmBotPatchZip != null && !needsEngine ? foundRelease.FarmBotPatchZip.Size : 0)
                    + (chkIncludeBot.IsChecked == true ? (foundRelease.FarmBotExe?.Size ?? 0) : 0);
                var estimateNote = downloadEstimate > 0
                    ? $"\r\nБудет скачано сейчас: ~{AppUpdater.FormatBytes(downloadEstimate)}"
                    : "";
                detailsBox.Text =
                    $"Установлено: v{AppUpdater.CurrentVersion}\r\n" +
                    $"Последний релиз на GitHub: {foundRelease.TagName} — {foundRelease.Title}{estimateNote}\r\n" +
                    $"Файлы релиза:\r\n{assetsSummary}\r\n\r\n" +
                    (string.IsNullOrWhiteSpace(foundRelease.Body) ? "" : $"Что нового:\r\n{foundRelease.Body}");

                btnInstall.IsEnabled = foundRelease.GtaSwitchExe != null || foundRelease.PackZip != null;
            }
            catch (Exception ex)
            {
                titleText.Text = "Не удалось проверить обновления";
                titleText.Foreground = Res("WarnBrush");
                detailsBox.AppendText("\r\n\r\n✖ " + ex.Message);
            }
        };

        btnInstall.Click += async (_, _) =>
        {
            if (foundRelease == null || installing) return;
            installing = true;
            btnInstall.IsEnabled = false;
            chkIncludeBot.IsEnabled = false;
            detailsBox.AppendText("\r\n\r\n--- ОБНОВЛЕНИЕ ---");
            detailsBox.ScrollToEnd();

            try
            {
                await AppUpdater.DownloadAndInstallUpdateAsync(
                    foundRelease,
                    core.Root,
                    Environment.ProcessPath,
                    chkIncludeBot.IsChecked == true,
                    step => Dispatcher.BeginInvoke(() =>
                    {
                        detailsBox.AppendText("\r\n" + step);
                        detailsBox.ScrollToEnd();
                    }));

                AppendLog($"[Обновление] Установлена версия {foundRelease.TagName}, перезапуск…");
                installing = false;
                dlg.Close();
                ExitFromTray();
            }
            catch (Exception ex)
            {
                installing = false;
                btnInstall.IsEnabled = true;
                chkIncludeBot.IsEnabled = true;
                detailsBox.AppendText("\r\n✖ Ошибка обновления: " + ex.Message);
                detailsBox.ScrollToEnd();
                MessageBox.Show(dlg, ex.Message, "Обновление", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        dlg.Content = root;
        dlg.ShowDialog();
    }

    void CheraxBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Выбери Cherax.exe",
            Filter = "Исполняемые файлы (*.exe)|*.exe|Все файлы (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true)
            cheraxPathBox.Text = dlg.FileName;
    }

    void FarmBotBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Выбери FarmBot ULTRA.exe",
            Filter = "Исполняемые файлы (*.exe)|*.exe|Все файлы (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true)
            farmBotPathBox.Text = dlg.FileName;
    }

    async void ApplyNoBattlEyeNow_Click(object sender, RoutedEventArgs e)
    {
        SaveOrdersSettingsFromUi(requireFunPayKey: false);
        try
        {
            var msg = await Task.Run(() => core.ApplyNoBattlEyeAll());
            ordersConnHint.Text = "✔ " + msg;
            ordersConnHint.Foreground = Res("OkBrush");
        }
        catch (Exception ex)
        {
            ordersConnHint.Text = "✖ " + ex.Message;
            ordersConnHint.Foreground = Res("ErrBrush");
        }
    }

    void SettingsSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (settingsPanelFunPay == null) return;
        settingsPanelFunPay.Visibility = subTabFunPay?.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        settingsPanelAi.Visibility = subTabAi?.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        settingsPanelGame.Visibility = subTabGame?.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    void OrdersConnToggle_Click(object sender, RoutedEventArgs e)
    {
        navSettings.IsChecked = true;
        if (subTabFunPay != null) subTabFunPay.IsChecked = true;
    }

    void OpenAiChatTab_Click(object sender, RoutedEventArgs e) => navAiChat.IsChecked = true;
    void OpenAiChatCard_Click(object sender, MouseButtonEventArgs e) => navAiChat.IsChecked = true;

    void OpenAiProviderSettings_Click(object sender, RoutedEventArgs e)
    {
        navSettings.IsChecked = true;
        if (subTabAi != null) subTabAi.IsChecked = true;
    }

    void OpenAiSettingsCard_Click(object sender, MouseButtonEventArgs e) => OpenAiProviderSettings_Click(sender, e);

    void AiRulesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (rulesCharCount != null && aiChatRulesBox != null)
            rulesCharCount.Text = $"{aiChatRulesBox.Text.Length} симв.";
    }

    void AiChatSave_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: false)) return;
        if (aiChatStatus != null)
        {
            aiChatStatus.Text = $"✔ Правила и настройки ИИ-чата сохранены ({DateTime.Now:HH:mm:ss})";
            aiChatStatus.Foreground = Res("OkBrush");
        }
    }

    void ResetAiRules_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "Сбросить промпт-инструкцию продавца к стандартному универсальному шаблону?\nТвой текущий текст будет заменён.",
                "Сброс промпта ИИ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        aiChatRulesBox.Text = new Config().AiChatRules;
    }

    void ResetOrderTemplates_Click(object sender, RoutedEventArgs e)
    {
        askCode1Box.Text = Config.DefaultAskCode1;
        askCode2Box.Text = Config.DefaultAskCodeRepeat;
        doneMsgBox.Text = Config.DefaultOrderDone;
        ordersConnHint.Text = "Шаблоны восстановлены по умолчанию (нажми «Сохранить все настройки»).";
        ordersConnHint.Foreground = Res("InfoBrush");
    }

    void SandboxPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string preset || sandboxInputBox == null) return;
        sandboxInputBox.Text = preset;
        SandboxRun_Click(sender, e);
    }

    void SandboxInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            SandboxRun_Click(sender, e);
        }
    }

    async void SandboxRun_Click(object sender, RoutedEventArgs e)
    {
        var msg = (sandboxInputBox?.Text ?? "").Trim();
        if (string.IsNullOrEmpty(msg)) return;
        if (!SaveOrdersSettingsFromUi(requireFunPayKey: false)) return;

        if (!OrderAiParser.IsConfigured(core.Cfg))
        {
            sandboxMetaText.Text = "⚠ Сначала настрой модель / CLIProxyAPI во вкладке «Настройки → Нейросеть».";
            sandboxMetaText.Foreground = Res("WarnBrush");
            return;
        }

        btnSandboxRun.IsEnabled = false;
        sandboxMetaText.Text = "⏳ Генерирую ответ через " + core.Cfg.AiModel + "…";
        sandboxMetaText.Foreground = Res("Muted");
        sandboxReplyBox.Text = "";
        var sw = Stopwatch.StartNew();
        try
        {
            string catalog = "";
            if (!string.IsNullOrWhiteSpace(core.Cfg.GoldenKey) && fpClient.MyUserId > 0)
            {
                try
                {
                    var lots = await fpClient.FetchMyLotsAsync();
                    catalog = FunPayDirectClient.BuildSellerGtaCatalog(lots, core.Cfg.AiChatAllowedLots);
                }
                catch { }
            }

            bool gtaCovered = chkSandboxGtaCovered?.IsChecked == true;
            var dec = await OrderAiParser.GenerateBuyerReplyAsync(
                core.Cfg,
                "TestBuyer",
                "GTA 5 Online, Услуги: Тестовый лот прокачки",
                "",
                "",
                msg,
                gtaCovered,
                catalog);
            sw.Stop();

            if (dec.ShouldReply && !string.IsNullOrWhiteSpace(dec.Reply))
            {
                sandboxMetaText.Text = $"✔ {sw.Elapsed.TotalSeconds:0.0} с · {core.Cfg.AiModel} (effort: {core.Cfg.AiReasoningEffort}) · Humanizer: {(core.Cfg.AiHumanizer ? "ВКЛ" : "ВЫКЛ")} · !гта: {(dec.NeedsGtaCmd ? "да" : "нет")}";
                sandboxMetaText.Foreground = Res("OkBrush");
                sandboxReplyBox.Text = dec.Reply;
            }
            else
            {
                sandboxMetaText.Text = $"⏸ ИИ решил промолчать ({sw.Elapsed.TotalSeconds:0.0} с) · причина: {dec.Reason}";
                sandboxMetaText.Foreground = Res("WarnBrush");
                sandboxReplyBox.Text = "(Сообщение пропущено фильтром или решением модели — в реальном чате ответ бы не отправлялся.)";
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            sandboxMetaText.Text = "✖ Ошибка: " + ex.Message;
            sandboxMetaText.Foreground = Res("ErrBrush");
            sandboxReplyBox.Text = ex.Message;
        }
        finally
        {
            btnSandboxRun.IsEnabled = true;
        }
    }

    void UpdateSidebarAndKpis()
    {
        if (core == null) return;

        // 1. Заказы KPI
        var realList = latestOrders.ToList();
        var active = realList.Where(o => o.Step != "done" && o.FunPayStatus == "PAID").ToList();
        var done = realList.Where(o => o.Step == "done" || o.FunPayStatus == "CLOSED").ToList();

        if (kpiActiveOrders != null)
        {
            kpiActiveOrders.Text = active.Count.ToString();
            double activeSum = active.Where(x => x.Price.HasValue).Sum(x => x.Price.Value);
            kpiActiveSub.Text = active.Count == 0
                ? "очередь свободна"
                : (activeSum > 0 ? $"на сумму {activeSum:0.##} ₽" : "ждут выполнения");
        }
        if (kpiDoneOrders != null)
        {
            kpiDoneOrders.Text = done.Count.ToString();
            double doneSum = done.Where(x => x.Price.HasValue).Sum(x => x.Price.Value);
            kpiDoneSub.Text = done.Count == 0
                ? (string.IsNullOrWhiteSpace(core.Cfg.GoldenKey) ? "подключи FunPay" : "в текущей выборке")
                : (doneSum > 0 ? $"в ленте на {doneSum:0.##} ₽" : "выполнено в ленте");
        }

        // 2. ИИ-чат KPI + Боковая панель
        bool aiOn = core.Cfg.AiChatAutoReply && OrderAiParser.IsConfigured(core.Cfg);
        int manualCnt = localOrderState?.ManualChats?.Count ?? 0;
        int repliedCnt = localOrderState?.AiRepliedMsgIds?.Count ?? 0;
        if (kpiAiState != null)
        {
            kpiAiState.Text = !OrderAiParser.IsConfigured(core.Cfg)
                ? "Не настроен"
                : (core.Cfg.AiChatAutoReply
                    ? (core.Cfg.AiHumanizer ? "Активен · Humanizer" : "Активен")
                    : "На паузе");
            kpiAiState.Foreground = Res(aiOn ? "OkBrush" : (core.Cfg.AiChatAutoReply ? "WarnBrush" : "Muted"));
            kpiAiSub.Text = $"ручных чатов: {manualCnt} · обработано: {repliedCnt}";
        }
        if (sideAiDot != null && sideAiText != null)
        {
            sideAiDot.Fill = Res(aiOn ? "OkBrush" : "WarnBrush");
            sideAiText.Text = aiOn ? "ИИ-чат: активен" : "ИИ-чат: на паузе";
            sideAiText.Foreground = Res(aiOn ? "Text" : "Muted");
        }
        if (aiNavDot != null)
            aiNavDot.Fill = Res(aiOn ? "OkBrush" : "WarnBrush");

        // 3. Модель и CLIProxy KPI + Боковая панель
        var prov = core.Cfg.AiProvider ?? "Gemini";
        if (kpiModelName != null)
        {
            kpiModelName.Text = OrderAiParser.IsConfigured(core.Cfg) ? (core.Cfg.AiModel ?? "—") : "не выбрана";
            if (prov.Equals("CLIProxyAPI", StringComparison.OrdinalIgnoreCase) && cliProxy != null)
            {
                var (port, _, _) = cliProxy.ReadLocalProxySettings();
                kpiProxySub.Text = cliProxy.IsRunning
                    ? $"CLIProxy :{port} · effort: {core.Cfg.AiReasoningEffort}"
                    : $"CLIProxy остановлен · effort: {core.Cfg.AiReasoningEffort}";
            }
            else
            {
                kpiProxySub.Text = $"{prov} · effort: {core.Cfg.AiReasoningEffort}";
            }
        }
        if (sideProxyDot != null && sideProxyText != null && cliProxy != null)
        {
            bool prun = cliProxy.IsRunning;
            var (port, _, _) = cliProxy.ReadLocalProxySettings();
            sideProxyDot.Fill = Res(prun ? "OkBrush" : "Muted");
            sideProxyText.Text = prun ? $"CLIProxy: 127.0.0.1:{port}" : "CLIProxy: остановлен";
            sideProxyText.Foreground = Res(prun ? "Text" : "Muted");
        }

        // 4. FunPay в боковой панели
        if (sideFpDot != null && sideFpText != null)
        {
            bool fpConnected = !string.IsNullOrWhiteSpace(fpClient.MyUsername);
            bool hasKey = !string.IsNullOrWhiteSpace(core.Cfg.GoldenKey);
            sideFpDot.Fill = Res(fpConnected ? "OkBrush" : (hasKey ? "WarnBrush" : "Muted"));
            sideFpText.Text = fpConnected
                ? $"FunPay: {fpClient.MyUsername}"
                : (hasKey ? "FunPay: подключение…" : "FunPay: нет ключа");
            sideFpText.Foreground = Res(fpConnected ? "Text" : "Muted");
        }
    }

    void OrdersSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (btnClearOrderSearch != null)
            btnClearOrderSearch.Visibility = string.IsNullOrWhiteSpace(orderSearchBox?.Text) ? Visibility.Collapsed : Visibility.Visible;
        RebuildFilteredOrderCards();
    }

    void ClearOrderSearch_Click(object sender, RoutedEventArgs e)
    {
        if (orderSearchBox != null) orderSearchBox.Text = "";
    }

    async void OrdersRefresh_Click(object sender, RoutedEventArgs e) => await PollOrdersAsync(manual: true);

    void OrdersTest_Click(object sender, RoutedEventArgs e)
    {
        var id = "TEST" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 100000);
        testOrders.Add(new OrderDto
        {
            Id = id,
            Buyer = "TestBuyer",
            Desc = "Тестовый заказ · Steam · 5.000.000.000$ + 120 LVL",
            Amount = "5 млрд $",
            AmountUsd = 5_000_000_000,
            Price = 180,
            Currency = "₽",
            Level = 120,
            LevelText = "120 LVL",
            Platform = "Steam",
            Edition = "Enhanced",
            Step = "wait",
            StatusText = "Готов к старту",
            ElapsedSec = 0,
            Creds = "test_login test_pass123",
            LastMsg = "test_login test_pass123",
            IsTest = true,
        });
        RefreshMergedOrders();
    }

    void OrdersFilter_Changed(object sender, RoutedEventArgs e) => RebuildFilteredOrderCards();

    async Task PollOrdersAsync(bool manual = false)
    {
        if (pollInFlight) return;
        if (string.IsNullOrWhiteSpace(core.Cfg.GoldenKey))
        {
            RefreshMergedOrders();
            return;
        }
        pollInFlight = true;
        try
        {
            var fetched = await fpClient.FetchOrdersAsync(core.Cfg.GoldenKey, localOrderState);
            if (OrderAiParser.IsConfigured(core.Cfg))
                await EnrichOrdersWithAiAsync(fetched);
            ordersConnDot.Fill = Res("OkBrush");
            ordersConnStatus.Text = $"Подключено · {fpClient.MyUsername} (FunPay)" +
                (OrderAiParser.IsConfigured(core.Cfg) ? $" · ИИ: {core.Cfg.AiProvider}" : "");
            if (manual)
            {
                ordersConnHint.Text = $"✔ Подключено как {fpClient.MyUsername}.";
                ordersConnHint.Foreground = Res("OkBrush");
            }
            ApplyOrdersList(fetched);
            UpdateSidebarAndKpis();
            if (core.Cfg.AiChatAutoReply && OrderAiParser.IsConfigured(core.Cfg) &&
                (DateTime.UtcNow - lastAiChatPollUtc).TotalSeconds >= 4)
            {
                lastAiChatPollUtc = DateTime.UtcNow;
                await ProcessAiBuyerChatsAsync(fetched);
            }
        }
        catch (Exception ex)
        {
            ordersConnDot.Fill = Res("ErrBrush");
            ordersConnStatus.Text = $"Ошибка FunPay: {ex.Message}";
            if (manual)
            {
                ordersConnHint.Text = "✖ " + ex.Message;
                ordersConnHint.Foreground = Res("ErrBrush");
            }
            RefreshMergedOrders();
        }
        finally
        {
            pollInFlight = false;
        }
    }

    void RefreshMergedOrders() => ApplyOrdersList(latestOrders.Where(x => !x.IsTest).ToList());

    void ApplyOrdersList(List<OrderDto> realOrders)
    {
        var merged = new List<OrderDto>(realOrders);
        merged.AddRange(testOrders.Where(t => !localOrderState.HiddenIds.Contains(t.Id)));

        bool notifySound = false;
        if (initialOrdersLoaded)
        {
            foreach (var d in merged)
            {
                if (!knownOrderIds.Contains(d.Id) && d.Step != "done")
                    notifySound = true;
                var prev = latestOrders.FirstOrDefault(x => x.Id == d.Id);
                if (prev != null && string.IsNullOrEmpty(prev.Code) && !string.IsNullOrEmpty(d.Code))
                    notifySound = true;
            }
        }
        foreach (var d in merged) knownOrderIds.Add(d.Id);
        initialOrdersLoaded = true;

        latestOrders.Clear();
        latestOrders.AddRange(merged);

        var activeCount = latestOrders.Count(o => o.Step != "done" && o.FunPayStatus == "PAID");
        ordersBadgeText.Text = activeCount.ToString();
        ordersBadge.Visibility = activeCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        RebuildFilteredOrderCards();
        UpdateSidebarAndKpis();
        if (notifySound && core.Cfg.SoundNotifications)
        {
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }
    }

    void RebuildFilteredOrderCards()
    {
        bool showDone = chkShowDoneOrders.IsChecked == true;
        var q = (orderSearchBox?.Text ?? "").Trim();
        var filtered = latestOrders
            .Where(o => showDone || (o.Step != "done" && o.FunPayStatus == "PAID"))
            .Where(o => string.IsNullOrEmpty(q)
                     || (o.Buyer ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.Id ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.Desc ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.Platform ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.Edition ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.Amount ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (o.StatusText ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        ordersEmptyCard.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool noKey = string.IsNullOrWhiteSpace(core.Cfg.GoldenKey) && testOrders.Count == 0;
        if (btnEmptyOpenSettings != null)
            btnEmptyOpenSettings.Visibility = noKey ? Visibility.Visible : Visibility.Collapsed;

        if (noKey)
        {
            ordersEmptyTitle.Text = "golden_key не задан";
            ordersEmptySub.Text = "Открой «Настройки → FunPay и Система», вставь cookie golden_key и нажми «Проверить вход».";
        }
        else if (!string.IsNullOrEmpty(q))
        {
            ordersEmptyTitle.Text = "По запросу ничего не найдено";
            ordersEmptySub.Text = $"Нет заказов, подходящих под «{q}». Очисти строку поиска или включи «Показывать выполненные».";
        }
        else
        {
            ordersEmptyTitle.Text = "Очередь заказов пуста";
            ordersEmptySub.Text = "Когда покупатель оплатит заказ GTA на FunPay, карточка с суммой, уровнем, платформой и кнопками появится здесь автоматически.";
        }

        var ids = filtered.Select(x => x.Id).ToHashSet();
        for (int i = orderCards.Count - 1; i >= 0; i--)
        {
            if (!ids.Contains(orderCards[i].Id))
                orderCards.RemoveAt(i);
        }

        for (int i = 0; i < filtered.Count; i++)
        {
            var dto = filtered[i];
            bool isManual = localOrderState.ManualChats != null &&
                ((fpClient.TryGetNumericChatId(dto.ChatNode, out var mcid) && localOrderState.ManualChats.ContainsKey(mcid)) ||
                 localOrderState.ManualChats.Values.Any(u => string.Equals(u, dto.Buyer, StringComparison.OrdinalIgnoreCase)));
            int existingIdx = -1;
            for (int j = 0; j < orderCards.Count; j++)
            {
                if (orderCards[j].Id == dto.Id) { existingIdx = j; break; }
            }
            if (existingIdx >= 0)
            {
                orderCards[existingIdx].UpdateFrom(dto, core.Cfg.CargoUnitPrice, isManual);
                if (existingIdx != i) orderCards.Move(existingIdx, i);
            }
            else
            {
                var vm = new OrderCardVM();
                vm.UpdateFrom(dto, core.Cfg.CargoUnitPrice, isManual);
                orderCards.Insert(i, vm);
            }
        }
    }

    async Task ProcessAiBuyerChatsAsync(List<OrderDto> currentOrders, bool forceCheckTopRead = false, long forceSpecificChatId = 0)
    {
        if (aiChatBusy) return;
        if (!forceCheckTopRead && forceSpecificChatId <= 0 && (!core.Cfg.AiChatAutoReply || !OrderAiParser.IsConfigured(core.Cfg))) return;
        aiChatBusy = true;
        try
        {
            localOrderState.AiRepliedMsgIds ??= new();
            localOrderState.AiOwnSentMsgIds ??= new();
            localOrderState.ManualChats ??= new();
            localOrderState.ManualResumeAfterMsgId ??= new();
            localOrderState.KnownGtaChats ??= new();
            bool hadBaseline = aiChatBaselineReady;
            var bookmarks = await fpClient.FetchChatBookmarksAsync();
            var candidates = FunPayDirectClient.SelectChatCandidates(
                bookmarks, seenChatNodeMsgIds, localOrderState.AiRepliedMsgIds, ref aiChatBaselineReady, forceCheckTopRead);

            if (forceSpecificChatId > 0 && candidates.All(c => c.ChatId != forceSpecificChatId))
            {
                var foundBm = bookmarks.FirstOrDefault(b => b.ChatId == forceSpecificChatId)
                              ?? new ChatBookmarkDto { ChatId = forceSpecificChatId, Username = "Покупатель", NodeMsgId = 0 };
                candidates.Insert(0, foundBm);
            }

            if (!hadBaseline && aiChatBaselineReady && !forceCheckTopRead && forceSpecificChatId <= 0)
            {
                int unreadCount = bookmarks.Count(b => b.Unread);
                AppendLog($"[ИИ-чат] Инициализация: отслеживаю {bookmarks.Count} чатов (непрочитанных сейчас: {unreadCount}).");
            }

            if (candidates.Count == 0)
            {
                if (aiChatStatus != null)
                {
                    aiChatStatus.Text = $"ИИ-чат активен · новых входящих нет ({DateTime.Now:HH:mm:ss})";
                    aiChatStatus.Foreground = Res("Muted");
                }
                return;
            }

            foreach (var chat in candidates)
            {
                if (!forceCheckTopRead && forceSpecificChatId <= 0 && !core.Cfg.AiChatAutoReply) break;

                if (localOrderState.ManualChats.ContainsKey(chat.ChatId))
                {
                    if (chat.NodeMsgId > 0) localOrderState.AiRepliedMsgIds.Add(chat.NodeMsgId);
                    SaveLocalOrdersState();
                    if (forceCheckTopRead)
                        AppendLog($"[ИИ-чат {chat.Username}] Пропущено (чат на ручном управлении).");
                    continue;
                }

                var nowUtc = DateTimeOffset.UtcNow;
                var msgs = await fpClient.FetchChatHistoryByIdAsync(chat.ChatId);
                var recent = FunPayDirectClient.FilterMessagesByWindow(msgs, TimeSpan.FromHours(24), nowUtc, fallbackCount: 18);
                var lastMsg = recent.LastOrDefault();
                if (lastMsg == null)
                {
                    AppendLog($"[ИИ-чат {chat.Username}] Пустая история чата ({chat.ChatId}) — повторю на следующем опросе.");
                    continue;
                }

                var activeOrder = currentOrders.FirstOrDefault(o =>
                    o.FunPayStatus == "PAID" &&
                    ((fpClient.TryGetNumericChatId(o.ChatNode, out var orderChatId) && orderChatId == chat.ChatId) ||
                     string.Equals(o.Buyer, chat.Username, StringComparison.OrdinalIgnoreCase)));

                var myLots = await fpClient.FetchMyLotsAsync();
                var viewing = await fpClient.FetchChatViewingAsync(chat.ChatId);
                FunPayLotPageInfo fetchedLotPage = null;
                if (viewing.LookingKind == "lots" && !string.IsNullOrEmpty(viewing.LookingOfferId))
                {
                    try
                    {
                        fetchedLotPage = await fpClient.FetchLotPageInfoAsync(viewing.LookingOfferId);
                    }
                    catch { }
                }

                localOrderState.KnownGtaChats.TryGetValue(chat.ChatId, out var knownLotCtx);
                var (matched, matchReason, lotContext) = FunPayDirectClient.EvaluateViewingLotMatch(
                    viewing,
                    myLots,
                    core.Cfg.AiChatAllowedLots,
                    activeOrder,
                    recent.Select(m => m.Text),
                    fetchedLotPage,
                    fpClient.MyUserId,
                    knownLotCtx);

                // Не засоряем список ручных чатов чужими играми (аренда Dota 2, дизайн и т.д.)
                if (!matched)
                {
                    if (!string.IsNullOrWhiteSpace(viewing.LookingLink))
                        localOrderState.KnownGtaChats.Remove(chat.ChatId);
                    if (chat.NodeMsgId > 0) localOrderState.AiRepliedMsgIds.Add(chat.NodeMsgId);
                    SaveLocalOrdersState();
                    if (forceCheckTopRead || !string.IsNullOrWhiteSpace(viewing.LookingLink))
                        AppendLog($"[ИИ-чат {chat.Username}] Пропущено ({matchReason})");
                    continue;
                }
                localOrderState.KnownGtaChats[chat.ChatId] = lotContext;

                if (core.Cfg.AiChatAutoPauseOnManual)
                {
                    long resumeAfter = localOrderState.ManualResumeAfterMsgId.TryGetValue(chat.ChatId, out var ra) ? ra : 0;
                    var (shouldPause, _) = FunPayDirectClient.ShouldAutoPauseForManualReply(
                        recent, fpClient.MyUserId, resumeAfter, referenceNowUtc: nowUtc, maxManualAge: TimeSpan.FromMinutes(25));
                    if (shouldPause)
                    {
                        localOrderState.ManualChats[chat.ChatId] = chat.Username;
                        if (chat.NodeMsgId > 0) localOrderState.AiRepliedMsgIds.Add(chat.NodeMsgId);
                        SaveLocalOrdersState();
                        UpdateAiChatQuickControls();
                        RebuildFilteredOrderCards();
                        AppendLog($"[ИИ-чат {chat.Username}] Обнаружен твой ручной ответ — ИИ поставлен на паузу в этом чате (данные заказа продолжают записываться).");
                        continue;
                    }
                }

                var maxPendingAge = (forceCheckTopRead || forceSpecificChatId > 0) ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(45);
                var pendingBuyerMsgs = FunPayDirectClient.FindPendingBuyerMessages(
                    recent,
                    fpClient.MyUserId,
                    localOrderState.AiRepliedMsgIds,
                    localOrderState.AiOwnSentMsgIds,
                    maxPendingAge,
                    nowUtc);

                void MarkTurnHandled()
                {
                    if (chat.NodeMsgId > 0) localOrderState.AiRepliedMsgIds.Add(chat.NodeMsgId);
                    foreach (var pm in pendingBuyerMsgs)
                        localOrderState.AiRepliedMsgIds.Add(pm.Id);
                }

                if (pendingBuyerMsgs.Count == 0)
                {
                    if (chat.NodeMsgId > 0) localOrderState.AiRepliedMsgIds.Add(chat.NodeMsgId);
                    SaveLocalOrdersState();
                    if (forceCheckTopRead)
                        AppendLog($"[ИИ-чат {chat.Username}] Пропущено (нет новых неотвеченных вопросов покупателя).");
                    continue;
                }

                var combinedBuyerText = string.Join("\n", pendingBuyerMsgs
                    .Select(m => (m.Text ?? "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s)));
                var lastBuyerLine = string.IsNullOrWhiteSpace(combinedBuyerText) ? chat.LastMsg : combinedBuyerText;
                if (activeOrder == null && OrderAiParser.IsOffTopicOrInjection(lastBuyerLine))
                {
                    MarkTurnHandled();
                    SaveLocalOrdersState();
                    AppendLog($"[ИИ-чат {chat.Username}] Пропущено (оффтоп/фильтр): {lastBuyerLine}");
                    continue;
                }
                if (OrderAiParser.IsPromptInjection(lastBuyerLine))
                {
                    MarkTurnHandled();
                    SaveLocalOrdersState();
                    AppendLog($"[ИИ-чат {chat.Username}] Пропущено (инъекция): {lastBuyerLine}");
                    continue;
                }

                var pendingIds = pendingBuyerMsgs.Select(m => m.Id).ToHashSet();
                var filteredHistory = recent.Where(m =>
                    pendingIds.Contains(m.Id) ||
                    m.Author == fpClient.MyUserId ||
                    m.Author == 0 ||
                    !OrderAiParser.IsPromptInjection(m.Text));
                var transcript = FunPayDirectClient.BuildTranscript(filteredHistory, fpClient.MyUserId, maxChars: 12000);

                bool gtaCmdMentioned = recent.Any(m =>
                    (m.Text ?? "").Contains("!гта", StringComparison.OrdinalIgnoreCase));
                var sellerCatalog = FunPayDirectClient.BuildSellerGtaCatalog(myLots, core.Cfg.AiChatAllowedLots);

                var decision = await OrderAiParser.GenerateBuyerReplyAsync(
                    core.Cfg,
                    chat.Username,
                    lotContext,
                    activeOrder?.Desc ?? "",
                    transcript,
                    lastBuyerLine,
                    gtaCmdMentioned,
                    sellerCatalog);

                MarkTurnHandled();

                if (decision.ShouldReply && !string.IsNullOrWhiteSpace(decision.Reply))
                {
                    var sentMsgId = await fpClient.SendChatMessageByIdAsync(chat.ChatId, decision.Reply);
                    if (sentMsgId > 0)
                    {
                        localOrderState.AiOwnSentMsgIds.Add(sentMsgId);
                        localOrderState.AiRepliedMsgIds.Add(sentMsgId);
                    }
                    SaveLocalOrdersState();
                    AppendLog($"[ИИ-чат {chat.Username}] ({matchReason}) → Ответ: {decision.Reply}");
                    if (aiChatStatus != null)
                    {
                        aiChatStatus.Text = $"ИИ-чат: ответил {chat.Username} ({DateTime.Now:HH:mm:ss})";
                        aiChatStatus.Foreground = Res("OkBrush");
                    }
                }
                else
                {
                    SaveLocalOrdersState();
                    AppendLog($"[ИИ-чат {chat.Username}] Без ответа ({decision.Reason}): {lastBuyerLine}");
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[ИИ-чат ошибка] {ex.Message}");
            if (aiChatStatus != null)
            {
                aiChatStatus.Text = $"ИИ-чат ✖ {ex.Message}";
                aiChatStatus.Foreground = Res("WarnBrush");
            }
        }
        finally
        {
            aiChatBusy = false;
        }
    }

    async void OrderStart_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        var ed = !string.IsNullOrEmpty(vm.EditionId) ? core.GetEdition(vm.EditionId) : null;
        if (core.Cfg.AutoSwapFiles)
        {
            if (vm.EditionId == null || vm.TargetPlatform == null)
            {
                MessageBox.Show(this, "Покупатель ещё не указал платформу и редакцию.", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (ed == null)
            {
                MessageBox.Show(this, $"Редакция «{vm.EditionDisplay}» ещё не настроена на этом ПК (вкладка «Настройка»).", "GTA Switcher", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var pl = vm.TargetPlatform ?? Pl;

        if (Core.GameProcesses().Any() &&
            MessageBox.Show(this, "Сейчас запущена GTA. Закрыть игру принудительно и подготовить запуск?", "Запуск заказа",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        if (vm.EditionId != null)
            (vm.EditionId == "legacy" ? rbLeg : rbEnh).IsChecked = true;
        (pl switch { Platform.Rockstar => rbRockstar, Platform.Epic => rbEpic, _ => rbSteam }).IsChecked = true;

        vm.ActionBusy = true;
        bool launched = false;
        try
        {
            await RunBusy(() => Task.Run(() =>
            {
                if (Core.GameProcesses().Any()) core.KillGame();
                core.LaunchForOrder(ed, pl);
                launched = true;
            }));
            if (launched)
            {
                localOrderState.StartedIds.Add(vm.Id);
                SaveLocalOrdersState();
                var dto = latestOrders.FirstOrDefault(x => x.Id == vm.Id);
                if (dto != null)
                {
                    dto.Started = true;
                    if (dto.Step != "done" && dto.Step != "code") dto.StatusText = "В работе";
                }
                RebuildFilteredOrderCards();
            }
        }
        finally
        {
            vm.ActionBusy = false;
        }
    }

    async void OrderRequestCode_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        vm.ActionBusy = true;
        try
        {
            if (vm.IsTest)
            {
                var td = testOrders.FirstOrDefault(x => x.Id == vm.Id);
                if (td != null)
                {
                    td.CodeRequests++;
                    td.Step = "code";
                    td.StatusText = "Ждём код";
                    td.Code = "";
                    AppendLog($"[#{vm.Id} ТЕСТ] Отправлено клиенту: {(td.CodeRequests == 1 ? EffectiveAskCode1 : EffectiveAskCode2)}");
                    RefreshMergedOrders();
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(2500);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (td.Step == "code" && string.IsNullOrEmpty(td.Code))
                            {
                                td.Code = Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
                                td.StatusText = "Код получен!";
                                RefreshMergedOrders();
                            }
                        });
                    });
                }
                return;
            }

            var text = vm.CodeRequests >= 1 ? EffectiveAskCode2 : EffectiveAskCode1;
            await fpClient.SendChatMessageAsync(vm.ChatNode, text);
            AppendLog($"[#{vm.Id} {vm.Buyer}] Запрос кода (#{vm.CodeRequests + 1}): {text}");
            await PollOrdersAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось отправить запрос кода: " + ex.Message, "FunPay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            vm.ActionBusy = false;
        }
    }

    async void OrderDone_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        if (MessageBox.Show(this,
                $"Отметить заказ #{vm.Id} ({vm.Buyer}) выполненным?\n\nПрограмма отправит покупателю сообщение о завершении и правила вывода.",
                "Завершить заказ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        vm.ActionBusy = true;
        try
        {
            if (vm.IsTest)
            {
                var td = testOrders.FirstOrDefault(x => x.Id == vm.Id);
                if (td != null)
                {
                    td.Step = "done";
                    td.StatusText = "Выполнен";
                    RefreshMergedOrders();
                }
                return;
            }

            await fpClient.SendChatMessageAsync(vm.ChatNode, EffectiveDoneOrder);
            AppendLog($"[#{vm.Id} {vm.Buyer}] Отправлено сообщение о выполнении.");
            await PollOrdersAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось отправить сообщение: " + ex.Message, "FunPay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            vm.ActionBusy = false;
        }
    }

    async void OrderOpenChat_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;

        if (!vm.IsTest && (string.IsNullOrWhiteSpace(core.Cfg.GoldenKey) || string.IsNullOrWhiteSpace(vm.ChatNode)))
        {
            MessageBox.Show(this, "Чат заказа недоступен (проверь подключение FunPay).", "Чат FunPay", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Window
        {
            Title = $"Чат заказа #{vm.Id} — {vm.Buyer}",
            Width = 650,
            Height = 560,
            MinWidth = 500,
            MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = Res("Bg"),
            Foreground = Res("Text"),
        };

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var headerBtns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(headerBtns, Dock.Right);

        var btnToggleModalAi = new Button
        {
            Style = (Style)FindResource("Small"),
            Content = vm.IsManualChat ? "▶ Вернуть ИИ" : "✋ Пауза ИИ",
            Margin = new Thickness(0, 0, 8, 0),
            Visibility = vm.IsTest ? Visibility.Collapsed : Visibility.Visible,
        };
        var btnRefreshChat = new Button { Style = (Style)FindResource("Small"), Content = "🔄 Обновить", Margin = new Thickness(0, 0, 8, 0) };
        var btnOpenBrowser = new Button { Style = (Style)FindResource("Small"), Content = "Заказ ↗", Visibility = vm.OrderUrlVisibility };
        headerBtns.Children.Add(btnToggleModalAi);
        headerBtns.Children.Add(btnRefreshChat);
        headerBtns.Children.Add(btnOpenBrowser);
        header.Children.Add(headerBtns);
        header.Children.Add(new TextBlock
        {
            Text = $"{vm.Buyer} · {vm.AmountDisplay} · {vm.PlatformDisplay} {vm.EditionDisplay}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var historyBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12.8,
            Background = Res("Surface"),
            BorderBrush = Res("Border"),
            Padding = new Thickness(12, 10, 12, 10),
            Text = "Загружаю сообщения…",
        };
        Grid.SetRow(historyBox, 1);
        root.Children.Add(historyBox);

        var quickWrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
        (string label, string msg)[] quickReplies =
        {
            ("Сейчас захожу", "Привет! Сейчас захожу на аккаунт, в игру пока не заходи, пожалуйста."),
            ("Свежий код", EffectiveAskCode1),
            ("Неверный логин/пароль", "Перепроверь, пожалуйста, логин и пароль (и тот ли это лаунчер, где куплена игра) — не даёт войти."),
            ("Ещё пару минут", "Подожди ещё пару минут, пожалуйста, заканчиваю прокачку."),
        };

        var inputDock = new DockPanel();
        var btnSend = new Button
        {
            Style = (Style)FindResource("Primary"),
            Content = "Отправить",
            Padding = new Thickness(16, 8, 16, 8),
            FontSize = 13,
            Margin = new Thickness(8, 0, 0, 0),
        };
        DockPanel.SetDock(btnSend, Dock.Right);
        var msgInput = new TextBox
        {
            FontSize = 13,
            AcceptsReturn = false,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        inputDock.Children.Add(btnSend);
        inputDock.Children.Add(msgInput);

        foreach (var (lbl, qtxt) in quickReplies)
        {
            var qb = new Button
            {
                Style = (Style)FindResource("Small"),
                Content = lbl,
                Margin = new Thickness(0, 0, 6, 5),
                Padding = new Thickness(9, 4, 9, 4),
            };
            var captured = qtxt;
            qb.Click += (_, _) => { msgInput.Text = captured; msgInput.Focus(); msgInput.CaretIndex = msgInput.Text.Length; };
            quickWrap.Children.Add(qb);
        }
        Grid.SetRow(quickWrap, 2);
        root.Children.Add(quickWrap);
        Grid.SetRow(inputDock, 3);
        root.Children.Add(inputDock);

        async Task LoadChatAsync()
        {
            if (vm.IsTest)
            {
                historyBox.Text = $"[Система] Покупатель {vm.Buyer} оплатил тестовый заказ #{vm.Id}\r\n[{vm.Buyer}] {vm.Creds}";
                historyBox.ScrollToEnd();
                return;
            }
            try
            {
                var dict = await fpClient.FetchChatHistoriesAsync(new List<string> { vm.ChatNode });
                if (!dict.TryGetValue(vm.ChatNode, out var msgs) || msgs.Count == 0)
                {
                    historyBox.Text = "(Сообщений пока нет)";
                    return;
                }
                var lines = msgs.TakeLast(50).Select(m =>
                {
                    var time = m.SentAtUtc.HasValue ? m.SentAtUtc.Value.ToOffset(TimeSpan.FromHours(3)).ToString("HH:mm") + " " : "";
                    var who = m.Author == 0 ? "Система"
                            : m.Author == fpClient.MyUserId ? (m.ByBot ? "Вы (бот/софт)" : "Вы")
                            : vm.Buyer;
                    return $"[{time}{who}]\r\n{m.Text}";
                });
                historyBox.Text = string.Join("\r\n\r\n", lines);
                historyBox.ScrollToEnd();
            }
            catch (Exception ex)
            {
                historyBox.Text = "Ошибка загрузки чата: " + ex.Message;
            }
        }

        async Task SendNowAsync()
        {
            var text = (msgInput.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;
            btnSend.IsEnabled = false;
            try
            {
                if (vm.IsTest)
                {
                    historyBox.AppendText($"\r\n\r\n[Вы]\r\n{text}");
                    historyBox.ScrollToEnd();
                    msgInput.Clear();
                    return;
                }
                await fpClient.SendChatMessageAsync(vm.ChatNode, text);
                if (core.Cfg.AiChatAutoPauseOnManual && fpClient.TryGetNumericChatId(vm.ChatNode, out var cid) && cid > 0)
                {
                    localOrderState.ManualChats[cid] = vm.Buyer;
                    SaveLocalOrdersState();
                    UpdateAiChatQuickControls();
                    RebuildFilteredOrderCards();
                }
                AppendLog($"[#{vm.Id} {vm.Buyer}] Отправлено из окна чата: {text}");
                msgInput.Clear();
                await LoadChatAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, "Не удалось отправить: " + ex.Message, "Чат FunPay", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                btnSend.IsEnabled = true;
            }
        }

        btnToggleModalAi.Click += async (_, _) =>
        {
            btnToggleModalAi.IsEnabled = false;
            try
            {
                if (!fpClient.TryGetNumericChatId(vm.ChatNode, out var mcid) && !string.IsNullOrEmpty(vm.ChatNode))
                {
                    await fpClient.FetchChatHistoriesAsync(new List<string> { vm.ChatNode });
                    fpClient.TryGetNumericChatId(vm.ChatNode, out mcid);
                }
                if (mcid > 0)
                {
                    if (localOrderState.ManualChats.ContainsKey(mcid))
                    {
                        await ResumeAiForChatAsync(mcid, vm.Buyer, triggerImmediateCheck: true);
                        btnToggleModalAi.Content = "✋ Пауза ИИ";
                    }
                    else
                    {
                        localOrderState.ManualChats[mcid] = vm.Buyer;
                        SaveLocalOrdersState();
                        UpdateAiChatQuickControls();
                        RebuildFilteredOrderCards();
                        btnToggleModalAi.Content = "▶ Вернуть ИИ";
                    }
                }
            }
            finally
            {
                btnToggleModalAi.IsEnabled = true;
            }
        };
        btnRefreshChat.Click += async (_, _) => await LoadChatAsync();
        btnOpenBrowser.Click += (_, _) => OrderOpenUrl_Click(sender, e);
        btnSend.Click += async (_, _) => await SendNowAsync();
        msgInput.KeyDown += async (_, ke) =>
        {
            if (ke.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                ke.Handled = true;
                await SendNowAsync();
            }
        };

        dlg.Content = root;
        dlg.Loaded += async (_, _) => await LoadChatAsync();
        dlg.ShowDialog();
    }

    void OrderHide_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        localOrderState.HiddenIds.Add(vm.Id);
        SaveLocalOrdersState();
        testOrders.RemoveAll(t => t.Id == vm.Id);
        RefreshMergedOrders();
    }

    void OrderOpenUrl_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm || string.IsNullOrWhiteSpace(vm.OrderUrl)) return;
        try { Process.Start(new ProcessStartInfo(vm.OrderUrl) { UseShellExecute = true }); } catch { }
    }

    void OrderCopyLogin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        var (login, _) = vm.SplitCreds();
        if (!string.IsNullOrEmpty(login)) Clipboard.SetText(login);
    }

    void OrderCopyPass_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        var (_, pass) = vm.SplitCreds();
        if (!string.IsNullOrEmpty(pass)) Clipboard.SetText(pass);
    }

    void OrderCopyCreds_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm || string.IsNullOrWhiteSpace(vm.Creds)) return;
        Clipboard.SetText(vm.Creds);
    }

    void OrderCopyCode_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm || string.IsNullOrWhiteSpace(vm.Code)) return;
        Clipboard.SetText(vm.Code);
    }

    void OrderCopyCargo_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm || string.IsNullOrWhiteSpace(vm.CargoUnitsRaw)) return;
        Clipboard.SetText(vm.CargoUnitsRaw);
    }

    void OrderLaunchCherax_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            core.LaunchCherax();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cherax", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void OrderLaunchFarmBot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            core.LaunchFarmBot();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "FarmBot ULTRA", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void OrderAiReparse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OrderCardVM vm) return;
        if (!OrderAiParser.IsConfigured(core.Cfg))
        {
            MessageBox.Show(this, "Сначала настрой ИИ-парсер в «Настройки → Нейросеть и CLIProxyAPI».", "ИИ-парсер", MessageBoxButton.OK, MessageBoxImage.Information);
            OpenAiProviderSettings_Click(sender, e);
            return;
        }
        var dto = latestOrders.FirstOrDefault(x => x.Id == vm.Id);
        if (dto == null) return;
        vm.ActionBusy = true;
        try
        {
            var ai = await OrderAiParser.ParseOrderAsync(core.Cfg, dto.Id, dto.Desc, dto.ChatTranscript, forceRefresh: true);
            if (ai != null) ApplyAiToOrder(dto, ai);
            RebuildFilteredOrderCards();
        }
        catch (Exception ex)
        {
            AppendLog($"[#{dto.Id}] Ошибка ИИ-парсера: {ex.Message}");
            MessageBox.Show(this, "Ошибка ИИ-парсера: " + ex.Message, "ИИ-парсер", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            vm.ActionBusy = false;
        }
    }

    readonly HashSet<string> loggedAiOrderSnapshots = new();

    async Task EnrichOrdersWithAiAsync(List<OrderDto> orders)
    {
        // ИИ-парсер заказов работает ВСЕГДА (даже когда автоответчик в чате на паузе или ты ответил вручную!)
        var active = orders.Where(o => o.FunPayStatus == "PAID" && o.Step != "done").Take(10).ToList();
        if (active.Count == 0) return;

        await Task.WhenAll(active.Select(async o =>
        {
            try
            {
                var ai = await OrderAiParser.ParseOrderAsync(core.Cfg, o.Id, o.Desc, o.ChatTranscript);
                if (ai != null)
                {
                    ApplyAiToOrder(o, ai);
                    var snap = $"{o.Id}|{o.Platform}|{o.Edition}|{o.LevelText}|{o.AiLogin}|{!string.IsNullOrEmpty(o.AiPassword)}|{o.Code}";
                    if ((!string.IsNullOrEmpty(o.Platform) || !string.IsNullOrEmpty(o.AiLogin)) && loggedAiOrderSnapshots.Add(snap))
                    {
                        var parts = new List<string>();
                        if (!string.IsNullOrEmpty(o.Platform)) parts.Add(o.Platform);
                        if (!string.IsNullOrEmpty(o.Edition)) parts.Add(o.Edition);
                        parts.Add(o.LevelText);
                        if (!string.IsNullOrEmpty(o.AiLogin)) parts.Add($"логин: {o.AiLogin}");
                        if (!string.IsNullOrEmpty(o.AiPassword)) parts.Add("пароль: ✔");
                        if (!string.IsNullOrEmpty(o.Code)) parts.Add($"код: {o.Code}");
                        Dispatcher.BeginInvoke(() => AppendLog($"[#{o.Id} {o.Buyer}] 🤖 ИИ записал данные заказа: {string.Join(" · ", parts)}"));
                    }
                }
            }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(() => AppendLog($"[#{o.Id}] ИИ-парсер: {ex.Message}"));
            }
        }));
    }

    static void ApplyAiToOrder(OrderDto o, AiParsedOrder ai)
    {
        if (ai == null) return;
        o.AiParsed = true;
        if (!string.IsNullOrWhiteSpace(ai.Platform)) o.Platform = ai.Platform;
        if (!string.IsNullOrWhiteSpace(ai.Edition)) o.Edition = ai.Edition;
        if (ai.LevelNotNeeded)
        {
            o.Level = 0;
            o.LevelText = "Не нужен";
        }
        else if (ai.Level.HasValue)
        {
            o.Level = ai.Level.Value;
            o.LevelText = $"{ai.Level.Value} LVL";
        }
        else
        {
            // Сбрасываем возможный ложный уровень из цифр логина/пароля, если нейросеть подтвердила, что уровень не указан
            o.Level = null;
            o.LevelText = "Уточняется";
        }
        if (!string.IsNullOrWhiteSpace(ai.Login)) o.AiLogin = ai.Login;
        if (!string.IsNullOrWhiteSpace(ai.Password)) o.AiPassword = ai.Password;
        if (!string.IsNullOrWhiteSpace(o.AiLogin) && !string.IsNullOrWhiteSpace(o.AiPassword))
            o.Creds = $"{o.AiLogin} {o.AiPassword}";
        else if (!string.IsNullOrWhiteSpace(o.AiLogin) && string.IsNullOrWhiteSpace(o.Creds))
            o.Creds = o.AiLogin;

        if (!string.IsNullOrWhiteSpace(ai.Code)) o.Code = ai.Code;
        if (ai.AmountUsd.HasValue && ai.AmountUsd.Value > 0 && o.AmountUsd == null)
        {
            o.AmountUsd = ai.AmountUsd.Value;
            if (string.IsNullOrWhiteSpace(o.Amount))
                o.Amount = FunPayDirectClient.FormatUsdPublic(ai.AmountUsd.Value);
        }
        FunPayDirectClient.RefreshOrderStepAndStatus(o);
    }
}
