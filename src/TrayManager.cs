using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace GTASwitch;

public sealed class TrayManager : IDisposable
{
    public const string AutostartTaskName = "GTASwitch_Autostart";

    readonly System.Windows.Forms.NotifyIcon notifyIcon;
    readonly System.Windows.Forms.ContextMenuStrip menu;
    System.Drawing.Icon ownedIcon;
    bool disposed;

    public TrayManager(Action onOpen, Action onToggleCliConsole, Action onToggleAiChat, Action onExit, Action onFixRockstar1007 = null)
    {
        menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Открыть GTA Switcher", null, (_, _) => onOpen?.Invoke());
        menu.Items.Add("Вкл / пауза ИИ-чат FunPay", null, (_, _) => onToggleAiChat?.Invoke());
        menu.Items.Add("Показать / скрыть консоль CLIProxy", null, (_, _) => onToggleCliConsole?.Invoke());
        if (onFixRockstar1007 != null)
            menu.Items.Add("🛠 Фикс Rockstar (ошибка 1007)", null, (_, _) => onFixRockstar1007.Invoke());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => onExit?.Invoke());

        System.Drawing.Icon icon = null;
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                ownedIcon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                icon = ownedIcon;
            }
        }
        catch { }

        notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = "GTA Switcher — FunPay & CLIProxyAPI",
            ContextMenuStrip = menu,
            Visible = true,
        };
        notifyIcon.DoubleClick += (_, _) => onOpen?.Invoke();
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
                onOpen?.Invoke();
        };
    }

    public void ShowBalloon(string title, string text)
    {
        if (disposed) return;
        try
        {
            notifyIcon.ShowBalloonTip(3000, title, text, System.Windows.Forms.ToolTipIcon.Info);
        }
        catch { }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { notifyIcon.Visible = false; } catch { }
        try { notifyIcon.Dispose(); } catch { }
        try { menu.Dispose(); } catch { }
        try { ownedIcon?.Dispose(); } catch { }
    }

    public static string BuildSchtasksCreateArgs(string exePath)
    {
        var full = string.IsNullOrWhiteSpace(exePath) ? "GTASwitch.exe" : Path.GetFullPath(exePath);
        return $"/Create /F /SC ONLOGON /RL HIGHEST /TN \"{AutostartTaskName}\" /TR \"\\\"{full}\\\" --tray\"";
    }

    public static string BuildSchtasksDeleteArgs() =>
        $"/Delete /F /TN \"{AutostartTaskName}\"";

    public static bool IsWindowsAutostartEnabled()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{AutostartTaskName}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p == null) return false;
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static (bool ok, string error) SetWindowsAutostart(bool enable, string exePath)
    {
        try
        {
            var args = enable ? BuildSchtasksCreateArgs(exePath) : BuildSchtasksDeleteArgs();
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            });
            if (p == null) return (false, "Не удалось запустить schtasks.exe");
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(); } catch { }
                return (false, "Таймаут schtasks.exe");
            }

            if (p.ExitCode == 0 || (!enable && p.ExitCode == 1))
                return (true, "");

            var err = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            return (false, string.IsNullOrWhiteSpace(err) ? $"schtasks код {p.ExitCode}" : err.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
