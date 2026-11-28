using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GTASwitch;

public sealed class CliProxyManager
{
    const int MaxLogLines = 500;

    readonly string dir;
    readonly object logLock = new();
    readonly Queue<string> logLines = new();
    Process ownedProcess;

    public event Action<string> OutputLine;

    public string Dir => dir;
    public string ConfigPath => Path.Combine(dir, "config.yaml");

    public string ActiveConfigPath
    {
        get
        {
            var exe = FindExe();
            if (!string.IsNullOrEmpty(exe))
            {
                var d = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(d))
                {
                    var cfg = Path.Combine(d, "config.yaml");
                    if (File.Exists(cfg)) return cfg;
                }
            }
            return ConfigPath;
        }
    }

    public CliProxyManager(string root)
    {
        dir = Path.Combine(root, "CLIProxyAPI");
    }

    static IEnumerable<Process> EnumProxyProcesses() =>
        Process.GetProcessesByName("cli-proxy-api")
            .Concat(Process.GetProcessesByName("CLIProxyAPI"));

    static string FindRunningExe()
    {
        foreach (var p in EnumProxyProcesses())
        {
            try
            {
                if (p.HasExited) continue;
                var path = p.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    return path;
            }
            catch { }
        }
        return null;
    }

    public string FindExe()
    {
        var running = FindRunningExe();
        if (running != null) return running;

        if (Directory.Exists(dir))
        {
            foreach (var name in new[] { "cli-proxy-api.exe", "CLIProxyAPI.exe" })
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }
            var nested = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories)
                .FirstOrDefault(f => !Path.GetFileName(f).Contains("unins", StringComparison.OrdinalIgnoreCase));
            if (nested != null) return nested;
        }

        var externalDirs = new[]
        {
            @"C:\Tools\CLIProxyAPI",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CLIProxyAPI"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLIProxyAPI"),
        };
        foreach (var extDir in externalDirs)
        {
            if (string.IsNullOrWhiteSpace(extDir) || !Directory.Exists(extDir)) continue;
            foreach (var name in new[] { "cli-proxy-api.exe", "CLIProxyAPI.exe" })
            {
                var p = Path.Combine(extDir, name);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    public bool IsInstalled => FindExe() != null;

    public bool IsManaged
    {
        get
        {
            try { return ownedProcess != null && !ownedProcess.HasExited; }
            catch { return false; }
        }
    }

    public bool IsExternal => IsRunning && !IsManaged;

    public bool IsRunning
    {
        get
        {
            if (IsManaged) return true;
            if (EnumProxyProcesses().Any()) return true;

            try
            {
                var (port, _, _) = ReadLocalProxySettings();
                using var tcp = new TcpClient();
                var ar = tcp.BeginConnect("127.0.0.1", port, null, null);
                return ar.AsyncWaitHandle.WaitOne(150) && tcp.Connected;
            }
            catch
            {
                return false;
            }
        }
    }

    public string GetLogSnapshot()
    {
        lock (logLock)
            return string.Join(Environment.NewLine, logLines);
    }

    public void ClearLogs()
    {
        lock (logLock)
            logLines.Clear();
    }

    void AppendConsoleLine(string line)
    {
        if (line == null) return;
        lock (logLock)
        {
            if (logLines.Count >= MaxLogLines)
                logLines.Dequeue();
            logLines.Enqueue(line);
        }
        try { OutputLine?.Invoke(line); } catch { }
    }

    static int LeadingSpaces(string line)
    {
        int n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }

    static string UnquoteYaml(string val)
    {
        val = (val ?? "").Trim();
        var hashIdx = -1;
        bool inQuotes = false;
        char qChar = '\0';
        for (int i = 0; i < val.Length; i++)
        {
            char c = val[i];
            if ((c == '"' || c == '\'') && (i == 0 || val[i - 1] != '\\'))
            {
                if (!inQuotes) { inQuotes = true; qChar = c; }
                else if (c == qChar) inQuotes = false;
            }
            else if (c == '#' && !inQuotes && (i == 0 || char.IsWhiteSpace(val[i - 1])))
            {
                hashIdx = i;
                break;
            }
        }
        if (hashIdx >= 0) val = val[..hashIdx].Trim();
        if (val.Length >= 2 && ((val[0] == '"' && val[^1] == '"') || (val[0] == '\'' && val[^1] == '\'')))
            val = val[1..^1];
        return val.Trim();
    }

    static string ParseInlineArrayFirst(string rawVal)
    {
        var m = Regex.Match(rawVal ?? "", @"\[(.*?)\]");
        if (!m.Success) return "";
        foreach (var item in m.Groups[1].Value.Split(','))
        {
            var cleaned = UnquoteYaml(item);
            if (!string.IsNullOrWhiteSpace(cleaned)) return cleaned;
        }
        return "";
    }

    public static (int port, string apiKey) ParseConfigYaml(string yaml)
    {
        int port = 8317;
        string accessKey = "";
        string legacyKey = "";
        if (string.IsNullOrWhiteSpace(yaml)) return (port, "");

        string topSection = "";
        bool inAccessApiKeys = false;
        int accessApiKeysIndent = -1;
        bool inLegacyApiKeys = false;
        int legacyApiKeysIndent = -1;

        foreach (var rawLine in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;

            int indent = LeadingSpaces(rawLine);

            if (inAccessApiKeys && indent <= accessApiKeysIndent && !trimmed.StartsWith("-"))
                inAccessApiKeys = false;
            if (inLegacyApiKeys && indent <= legacyApiKeysIndent && !trimmed.StartsWith("-"))
                inLegacyApiKeys = false;

            if (indent == 0 && !trimmed.StartsWith("-"))
            {
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed[..colon].Trim();
                    var val = trimmed[(colon + 1)..].Trim();
                    topSection = key;

                    if (key.Equals("port", StringComparison.OrdinalIgnoreCase))
                    {
                        var pStr = UnquoteYaml(val);
                        if (int.TryParse(pStr, out var p) && p > 0 && p <= 65535) port = p;
                    }
                    else if (key.Equals("api-keys", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.StartsWith("["))
                        {
                            var k = ParseInlineArrayFirst(val);
                            if (!string.IsNullOrEmpty(k) && string.IsNullOrEmpty(legacyKey)) legacyKey = k;
                        }
                        else if (string.IsNullOrEmpty(val) || val.StartsWith("#"))
                        {
                            inLegacyApiKeys = true;
                            legacyApiKeysIndent = 0;
                        }
                    }
                }
                continue;
            }

            if (topSection.Equals("server", StringComparison.OrdinalIgnoreCase) && indent > 0)
            {
                var mPort = Regex.Match(trimmed, @"^port\s*:\s*(.+)$", RegexOptions.IgnoreCase);
                if (mPort.Success)
                {
                    var pStr = UnquoteYaml(mPort.Groups[1].Value);
                    if (int.TryParse(pStr, out var p) && p > 0 && p <= 65535) port = p;
                }
            }

            if (topSection.Equals("access", StringComparison.OrdinalIgnoreCase) && indent > 0 && !trimmed.StartsWith("-"))
            {
                var mKeys = Regex.Match(trimmed, @"^api-keys\s*:\s*(.*)$", RegexOptions.IgnoreCase);
                if (mKeys.Success)
                {
                    var val = mKeys.Groups[1].Value.Trim();
                    if (val.StartsWith("["))
                    {
                        var k = ParseInlineArrayFirst(val);
                        if (!string.IsNullOrEmpty(k) && string.IsNullOrEmpty(accessKey)) accessKey = k;
                    }
                    else
                    {
                        inAccessApiKeys = true;
                        accessApiKeysIndent = indent;
                    }
                    continue;
                }
            }

            if (inAccessApiKeys && trimmed.StartsWith("-"))
            {
                var candidate = trimmed[1..].Trim();
                if (!candidate.Contains(':'))
                {
                    var k = UnquoteYaml(candidate);
                    if (!string.IsNullOrEmpty(k) && string.IsNullOrEmpty(accessKey)) accessKey = k;
                }
            }
            else if (inLegacyApiKeys && trimmed.StartsWith("-"))
            {
                var candidate = trimmed[1..].Trim();
                if (Regex.IsMatch(candidate, @"^(claude|gemini|codex|vertex|openai|keys)\s*:", RegexOptions.IgnoreCase))
                {
                    inLegacyApiKeys = false;
                }
                else if (!candidate.Contains(':'))
                {
                    var k = UnquoteYaml(candidate);
                    if (!string.IsNullOrEmpty(k) && string.IsNullOrEmpty(legacyKey)) legacyKey = k;
                }
            }
        }

        return (port, !string.IsNullOrEmpty(accessKey) ? accessKey : legacyKey);
    }

    public (int port, string apiKey, string configPath) ReadLocalProxySettings()
    {
        var cfg = ActiveConfigPath;
        if (string.IsNullOrWhiteSpace(cfg) || !File.Exists(cfg))
            return (8317, "", cfg ?? ConfigPath);
        try
        {
            var yaml = File.ReadAllText(cfg, Encoding.UTF8);
            var (port, key) = ParseConfigYaml(yaml);
            return (port, key, cfg);
        }
        catch
        {
            return (8317, "", cfg);
        }
    }

    public static string NormalizeProxyUrl(string raw)
    {
        var s = (raw ?? "").Trim().Trim('"', '\'').Trim();
        if (string.IsNullOrEmpty(s)) return "";

        if (Regex.IsMatch(s, @"^(https?|socks5h?)://", RegexOptions.IgnoreCase))
            return s;

        if (!s.Contains("://", StringComparison.Ordinal) && !s.Contains('@'))
        {
            var parts = s.Split(':');
            if (parts.Length == 4 && int.TryParse(parts[1], out var p) && p > 0 && p <= 65535 &&
                !string.IsNullOrWhiteSpace(parts[0]) && !string.IsNullOrWhiteSpace(parts[2]))
            {
                return $"socks5://{parts[2]}:{parts[3]}@{parts[0]}:{parts[1]}";
            }
        }

        return "socks5://" + s;
    }

    public static string MaskProxyForLog(string rawProxyUrl)
    {
        if (string.IsNullOrWhiteSpace(rawProxyUrl)) return "(прямое подключение)";
        return Regex.Replace(
            rawProxyUrl.Trim(),
            @"^((?:https?|socks5h?)://)([^:@/\s]+):([^@/\s]*)@",
            "$1$2:***@",
            RegexOptions.IgnoreCase);
    }

    public static string ParseProxyUrlFromYaml(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return "";
        string topSection = "";
        string topProxy = "";
        string reqProxy = "";

        foreach (var rawLine in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;

            int indent = LeadingSpaces(rawLine);
            if (indent == 0 && !trimmed.StartsWith("-"))
            {
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed[..colon].Trim();
                    var val = trimmed[(colon + 1)..].Trim();
                    topSection = key;
                    if (key.Equals("proxy-url", StringComparison.OrdinalIgnoreCase))
                        topProxy = UnquoteYaml(val);
                }
                continue;
            }

            if (topSection.Equals("requests", StringComparison.OrdinalIgnoreCase) && indent > 0 && !trimmed.StartsWith("-"))
            {
                var m = Regex.Match(trimmed, @"^proxy-url\s*:\s*(.*)$", RegexOptions.IgnoreCase);
                if (m.Success)
                    reqProxy = UnquoteYaml(m.Groups[1].Value);
            }
        }

        return !string.IsNullOrEmpty(reqProxy) ? reqProxy : topProxy;
    }

    public static string UpdateProxyUrlInYaml(string yaml, string proxyUrl)
    {
        var eol = yaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var hasTrailingNewline = yaml.EndsWith("\n", StringComparison.Ordinal);
        var lines = yaml.Replace("\r\n", "\n").Split('\n').ToList();
        if (hasTrailingNewline && lines.Count > 0 && lines[^1] == "")
            lines.RemoveAt(lines.Count - 1);

        var escaped = (proxyUrl ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        // 1. Check top-level uncommented proxy-url first
        for (int i = 0; i < lines.Count; i++)
        {
            var raw = lines[i];
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;
            if (LeadingSpaces(raw) == 0 && Regex.IsMatch(trimmed, @"^proxy-url\s*:", RegexOptions.IgnoreCase))
            {
                lines[i] = $"proxy-url: \"{escaped}\"";
                return string.Join(eol, lines) + (hasTrailingNewline || lines.Count > 0 ? eol : "");
            }
        }

        // 2. Check requests: section
        int requestsHeaderIdx = -1;
        int requestsSectionEnd = lines.Count;
        int requestsChildIdx = -1;
        string topSection = "";
        for (int i = 0; i < lines.Count; i++)
        {
            var raw = lines[i];
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;
            int indent = LeadingSpaces(raw);
            if (indent == 0 && !trimmed.StartsWith("-"))
            {
                if (requestsHeaderIdx >= 0)
                {
                    requestsSectionEnd = i;
                    break;
                }
                var colon = trimmed.IndexOf(':');
                topSection = colon > 0 ? trimmed[..colon].Trim() : "";
                if (topSection.Equals("requests", StringComparison.OrdinalIgnoreCase))
                    requestsHeaderIdx = i;
                continue;
            }
            if (requestsHeaderIdx >= 0 && indent > 0 && !trimmed.StartsWith("-"))
            {
                if (Regex.IsMatch(trimmed, @"^proxy-url\s*:", RegexOptions.IgnoreCase))
                {
                    requestsChildIdx = i;
                    break;
                }
            }
        }

        if (requestsChildIdx >= 0)
        {
            var indentStr = new string(' ', Math.Max(2, LeadingSpaces(lines[requestsChildIdx])));
            lines[requestsChildIdx] = $"{indentStr}proxy-url: \"{escaped}\"";
        }
        else if (requestsHeaderIdx >= 0)
        {
            lines.Insert(Math.Min(requestsHeaderIdx + 1, requestsSectionEnd), $"  proxy-url: \"{escaped}\"");
        }
        else
        {
            bool isV8 = lines.Any(l => LeadingSpaces(l) == 0 && Regex.IsMatch(l.Trim(), @"^config-version\s*:", RegexOptions.IgnoreCase));
            if (isV8)
            {
                lines.Add("requests:");
                lines.Add($"  proxy-url: \"{escaped}\"");
            }
            else
            {
                lines.Add($"proxy-url: \"{escaped}\"");
            }
        }

        return string.Join(eol, lines) + eol;
    }

    public string ReadUpstreamProxyUrl()
    {
        var cfg = ActiveConfigPath;
        if (string.IsNullOrWhiteSpace(cfg) || !File.Exists(cfg)) return "";
        try
        {
            return ParseProxyUrlFromYaml(File.ReadAllText(cfg, Encoding.UTF8));
        }
        catch
        {
            return "";
        }
    }

    public bool ApplyUpstreamProxyUrl(string rawProxyUrl, out string normalized, out string cfgPath, out bool changed)
    {
        normalized = NormalizeProxyUrl(rawProxyUrl);
        cfgPath = ActiveConfigPath;
        changed = false;
        if (string.IsNullOrWhiteSpace(cfgPath)) return false;

        if (string.Equals(cfgPath, ConfigPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(cfgPath))
            EnsureDefaultConfig();

        if (!File.Exists(cfgPath)) return false;

        var oldYaml = File.ReadAllText(cfgPath, Encoding.UTF8);
        var oldVal = ParseProxyUrlFromYaml(oldYaml);
        var newYaml = UpdateProxyUrlInYaml(oldYaml, normalized);
        if (!string.Equals(oldYaml, newYaml, StringComparison.Ordinal))
        {
            File.WriteAllText(cfgPath, newYaml, new UTF8Encoding(false));
            changed = !string.Equals(oldVal, normalized, StringComparison.Ordinal);
        }
        return true;
    }

    public static async Task<(bool ok, string ip, string country, string error)> TestProxyAsync(string rawProxyUrl, CancellationToken ct = default)
    {
        var normalized = NormalizeProxyUrl(rawProxyUrl);
        if (string.IsNullOrEmpty(normalized))
            return (false, "", "", "Укажи адрес прокси (например socks5://user:pass@ip:port или ip:port:user:pass).");

        Uri uri;
        try
        {
            uri = new Uri(normalized, UriKind.Absolute);
        }
        catch (Exception ex)
        {
            return (false, "", "", "Некорректный адрес прокси: " + ex.Message);
        }

        var cleanBuilder = new UriBuilder(uri) { UserName = "", Password = "" };
        var webProxy = new WebProxy(cleanBuilder.Uri);
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var idx = uri.UserInfo.IndexOf(':');
            if (idx >= 0)
            {
                webProxy.Credentials = new NetworkCredential(
                    Uri.UnescapeDataString(uri.UserInfo[..idx]),
                    Uri.UnescapeDataString(uri.UserInfo[(idx + 1)..]));
            }
            else
            {
                webProxy.Credentials = new NetworkCredential(Uri.UnescapeDataString(uri.UserInfo), "");
            }
        }

        using var handler = new SocketsHttpHandler
        {
            Proxy = webProxy,
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "GTASwitch-ProxyCheck/1.0");

        try
        {
            var json = await http.GetStringAsync("https://ipwho.is/", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("ip", out var ipEl) && ipEl.ValueKind == JsonValueKind.String)
            {
                var ip = ipEl.GetString() ?? "";
                var cc = r.TryGetProperty("country_code", out var ccEl) ? ccEl.GetString() ?? "" : "";
                var cn = r.TryGetProperty("country", out var cnEl) ? cnEl.GetString() ?? "" : "";
                var countryLabel = !string.IsNullOrWhiteSpace(cc) && !string.IsNullOrWhiteSpace(cn) ? $"{cn} ({cc})" : (!string.IsNullOrWhiteSpace(cc) ? cc : cn);
                if (!string.IsNullOrWhiteSpace(ip))
                    return (true, ip, countryLabel, "");
            }
        }
        catch
        {
            // fallback to ipify below
        }

        try
        {
            var json2 = await http.GetStringAsync("https://api.ipify.org?format=json", ct).ConfigureAwait(false);
            using var doc2 = JsonDocument.Parse(json2);
            var ip2 = doc2.RootElement.TryGetProperty("ip", out var ipEl2) ? ipEl2.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(ip2))
                return (true, ip2, "", "");
            return (false, "", "", "Прокси ответил пустым IP.");
        }
        catch (Exception ex)
        {
            return (false, "", "", ex.Message);
        }
    }

    public void EnsureDefaultConfig()
    {
        Directory.CreateDirectory(dir);
        if (File.Exists(ConfigPath)) return;

        var yaml = string.Join("\n", new[]
        {
            "config-version: 8",
            "server:",
            "  host: \"127.0.0.1\"",
            "  port: 8317",
            "access:",
            "  api-keys:",
            "    - \"gtaswitch-local\"",
            "oauth:",
            "  auth-dir: \"~/.cli-proxy-api\"",
            "",
        });
        File.WriteAllText(ConfigPath, yaml, new UTF8Encoding(false));
    }

    public async Task<string> InstallAsync(Action<string> onStatus = null)
    {
        onStatus?.Invoke("Ищу последний релиз CLIProxyAPI на GitHub…");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "GTASwitch");

        var releaseJson = await http.GetStringAsync("https://api.github.com/repos/router-for-me/CLIProxyAPI/releases/latest").ConfigureAwait(false);
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "latest" : "latest";

        string dlUrl = null;
        string assetName = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var url = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? "" : "";
                if (name.Contains("windows", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("amd64", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    dlUrl = url;
                    assetName = name;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(dlUrl))
            throw new Exception("Не найден Windows amd64 архив в релизе CLIProxyAPI.");

        Stop();
        Directory.CreateDirectory(dir);
        var tmpZip = Path.Combine(Path.GetTempPath(), $"cliproxy_{Guid.NewGuid():N}.zip");
        try
        {
            onStatus?.Invoke($"Скачиваю {assetName} ({tag})…");
            using (var resp = await http.GetAsync(dlUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(tmpZip);
                await resp.Content.CopyToAsync(fs).ConfigureAwait(false);
            }

            onStatus?.Invoke("Распаковываю CLIProxyAPI…");
            using var archive = ZipFile.OpenRead(tmpZip);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                var dest = Path.GetFullPath(Path.Combine(dir, rel));
                if (!dest.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) continue;
                if (Path.GetFileName(dest).Equals("config.yaml", StringComparison.OrdinalIgnoreCase) && File.Exists(dest))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                entry.ExtractToFile(dest, overwrite: true);
            }
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
        }

        EnsureDefaultConfig();
        return tag;
    }

    public void RunOAuthLogin(string flag)
    {
        var exe = FindExe() ?? throw new Exception("Сначала установи CLIProxyAPI кнопкой «⬇ Установить».");
        var cfg = ActiveConfigPath;
        if (string.Equals(cfg, ConfigPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(cfg))
            EnsureDefaultConfig();

        var workDir = Path.GetDirectoryName(exe) ?? dir;
        var cmdArgs = $"/c \"\"{exe}\" --config \"{cfg}\" {flag} & echo. & echo Готово. Закрой окно и нажми «Запустить». & pause\"";
        Process.Start(new ProcessStartInfo("cmd.exe", cmdArgs)
        {
            WorkingDirectory = workDir,
            UseShellExecute = true,
        });
    }

    public void Start(bool showConsole = false)
    {
        if (IsRunning) return;
        var exe = FindExe() ?? throw new Exception("CLIProxyAPI не установлен. Нажми «⬇ Установить».");
        var cfg = ActiveConfigPath;
        if (string.Equals(cfg, ConfigPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(cfg))
            EnsureDefaultConfig();

        StartHeadlessCore(exe, cfg);
    }

    public void RestartHeadless()
    {
        var exe = FindExe() ?? throw new Exception("CLIProxyAPI не найден.");
        var cfg = ActiveConfigPath;
        if (string.Equals(cfg, ConfigPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(cfg))
            EnsureDefaultConfig();

        Stop();
        Thread.Sleep(250);
        StartHeadlessCore(exe, cfg);
    }

    void StartHeadlessCore(string exe, string cfg)
    {
        var workDir = Path.GetDirectoryName(exe) ?? dir;
        AppendConsoleLine($"[GTASwitch] Запуск {exe} --config \"{cfg}\"");
        var p = new Process
        {
            StartInfo = new ProcessStartInfo(exe)
            {
                Arguments = $"--config \"{cfg}\"",
                WorkingDirectory = workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
            EnableRaisingEvents = true,
        };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) AppendConsoleLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendConsoleLine("[ERR] " + e.Data); };
        p.Exited += (_, _) => AppendConsoleLine("[GTASwitch] Процесс CLIProxyAPI завершён.");
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        ownedProcess = p;
    }

    public void Stop()
    {
        try
        {
            if (ownedProcess != null && !ownedProcess.HasExited)
                ownedProcess.Kill(entireProcessTree: true);
        }
        catch { }
        ownedProcess = null;

        foreach (var p in EnumProxyProcesses())
        {
            try { p.Kill(entireProcessTree: true); } catch { }
        }
    }

    public void StopOwned()
    {
        try
        {
            if (ownedProcess != null && !ownedProcess.HasExited)
                ownedProcess.Kill(entireProcessTree: true);
        }
        catch { }
        ownedProcess = null;
    }
}
