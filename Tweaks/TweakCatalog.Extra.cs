using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace WindowsTweaks
{
    /// <summary>
    /// Дополнительные твики (пакет 2). Логика здесь, а как их показывать — в TweakUiCatalog.cs.
    /// Почти все — записи в реестр: состояние определяется автоматически, откат возвращает исходные значения.
    /// </summary>
    public partial class TweakEngine
    {
        private const string WindowsUpdatePolicy   = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        private const string WindowsUpdateAuPolicy = WindowsUpdatePolicy + @"\AU";
        private const string ExplorerAdvancedKey   = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string ContentDeliveryKey    = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string DesktopKey            = @"HKEY_CURRENT_USER\Control Panel\Desktop";
        private const string SessionControlKey     = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control";
        private const string FileSystemKey         = SessionControlKey + @"\FileSystem";
        private const string MultimediaProfileKey  = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

        /// <summary>Значения ContentDeliveryManager, через которые Windows подсовывает рекомендации и рекламу.</summary>
        private static readonly string[] ContentDeliveryValues =
        {
            "ContentDeliveryAllowed", "OemPreInstalledAppsEnabled", "PreInstalledAppsEnabled", "PreInstalledAppsEverEnabled",
            "SilentInstalledAppsEnabled", "SoftLandingEnabled", "SubscribedContentEnabled", "SystemPaneSuggestionsEnabled",
            "SubscribedContent-310093Enabled", "SubscribedContent-338387Enabled", "SubscribedContent-338388Enabled",
            "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled",
            "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled", "SubscribedContent-88000326Enabled"
        };

        private static readonly (string Path, string Name)[] TelemetryScheduledTasks =
        {
            (@"\Microsoft\Windows\Application Experience\", "Microsoft Compatibility Appraiser"),
            (@"\Microsoft\Windows\Application Experience\", "ProgramDataUpdater"),
            (@"\Microsoft\Windows\Application Experience\", "StartupAppTask"),
            (@"\Microsoft\Windows\Customer Experience Improvement Program\", "Consolidator"),
            (@"\Microsoft\Windows\Customer Experience Improvement Program\", "UsbCeip")
        };

        private void AddExtraTweaks(Dictionary<string, TweakAction> t)
        {
            Action D(string path, string name, int value) => () => SetRegistryValue(path, name, value, RegistryValueKind.DWord);
            Action S(string path, string name, string value) => () => SetRegistryValue(path, name, value, RegistryValueKind.String);
            Action Del(string path, string name) => () => DeleteRegistryValue(path, name);
            Action Many(params Action[] actions) => () => { foreach (var action in actions) action(); };

            // ─────────────── Производительность ───────────────

            t["DisableFastStartup"] = new TweakAction(
                "Отключение быстрого запуска (Fast Startup)",
                D(SessionControlKey + @"\Session Manager\Power", "HiberbootEnabled", 0),
                D(SessionControlKey + @"\Session Manager\Power", "HiberbootEnabled", 1));

            t["DisablePowerThrottling"] = new TweakAction(
                "Отключение Power Throttling",
                D(SessionControlKey + @"\Power\PowerThrottling", "PowerThrottlingOff", 1),
                Del(SessionControlKey + @"\Power\PowerThrottling", "PowerThrottlingOff"));

            t["EnableLongPaths"] = new TweakAction(
                "Включение длинных путей (более 260 символов)",
                D(FileSystemKey, "LongPathsEnabled", 1),
                D(FileSystemKey, "LongPathsEnabled", 0));

            // 0x80000001 — «обновление времени доступа отключено», 0x80000002 — «управляется системой, включено» (по умолчанию)
            t["DisableNtfsLastAccess"] = new TweakAction(
                "Отключение обновления времени последнего доступа (NTFS)",
                D(FileSystemKey, "NtfsDisableLastAccessUpdate", unchecked((int)0x80000001)),
                D(FileSystemKey, "NtfsDisableLastAccessUpdate", unchecked((int)0x80000002)));

            t["FastShutdown"] = new TweakAction(
                "Быстрое завершение работы и зависших программ",
                Many(S(DesktopKey, "AutoEndTasks", "1"),
                     S(DesktopKey, "WaitToKillAppTimeout", "2000"),
                     S(DesktopKey, "HungAppTimeout", "2000"),
                     S(SessionControlKey, "WaitToKillServiceTimeout", "2000")),
                Many(S(DesktopKey, "AutoEndTasks", "0"),
                     S(DesktopKey, "WaitToKillAppTimeout", "20000"),
                     S(DesktopKey, "HungAppTimeout", "5000"),
                     S(SessionControlKey, "WaitToKillServiceTimeout", "5000")));

            t["FastMenus"] = new TweakAction(
                "Мгновенное появление меню",
                S(DesktopKey, "MenuShowDelay", "0"),
                S(DesktopKey, "MenuShowDelay", "400"));

            t["MultimediaScheduler"] = new TweakAction(
                "Приоритет мультимедиа-задач",
                Many(D(MultimediaProfileKey, "SystemResponsiveness", 10),
                     D(MultimediaProfileKey, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF))),
                Many(D(MultimediaProfileKey, "SystemResponsiveness", 20),
                     D(MultimediaProfileKey, "NetworkThrottlingIndex", 10)));

            // ─────────────── Конфиденциальность ───────────────

            t["DisableTelemetryTasks"] = new TweakAction(
                "Отключение задач телеметрии и dmwappushservice",
                () =>
                {
                    SetServiceStart("dmwappushservice", "disabled");
                    StopService("dmwappushservice");
                    SetTelemetryTasksEnabled(false);
                },
                () =>
                {
                    SetServiceStart("dmwappushservice", "demand");
                    SetTelemetryTasksEnabled(true);
                },
                isActive: () => IsServiceDisabled("dmwappushservice") && AreTelemetryTasksDisabled());

            t["DisableContentDeliveryExtras"] = new TweakAction(
                "Отключение рекламных предложений Windows (ContentDeliveryManager)",
                () => { foreach (string name in ContentDeliveryValues) SetRegistryValue(ContentDeliveryKey, name, 0, RegistryValueKind.DWord); },
                () => { foreach (string name in ContentDeliveryValues) SetRegistryValue(ContentDeliveryKey, name, 1, RegistryValueKind.DWord); });

            t["DisableCopilot"] = new TweakAction(
                "Отключение Windows Copilot",
                Many(D(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                     D(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1)),
                Many(Del(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot"),
                     Del(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot")));

            t["DisableAIDataAnalysis"] = new TweakAction(
                "Отключение анализа данных ИИ (Recall)",
                Many(D(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                     D(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1)),
                Many(Del(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"),
                     Del(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis")));

            t["DisableStartRecommendations"] = new TweakAction(
                "Отключение рекомендаций и недавних файлов в меню Пуск",
                Many(D(ExplorerAdvancedKey, "Start_IrisRecommendations", 0), D(ExplorerAdvancedKey, "Start_TrackDocs", 0)),
                Many(D(ExplorerAdvancedKey, "Start_IrisRecommendations", 1), D(ExplorerAdvancedKey, "Start_TrackDocs", 1)));

            t["DisableOneDrive"] = new TweakAction(
                "Отключение OneDrive политикой",
                D(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC", 1),
                Del(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC"));

            // ─────────────── Внешний вид ───────────────

            t["TaskbarLeftAlign"] = new TweakAction(
                "Значки панели задач слева",
                D(ExplorerAdvancedKey, "TaskbarAl", 0),
                D(ExplorerAdvancedKey, "TaskbarAl", 1));

            t["ExplorerOpenThisPC"] = new TweakAction(
                "Проводник открывается на «Этот компьютер»",
                D(ExplorerAdvancedKey, "LaunchTo", 1),
                Del(ExplorerAdvancedKey, "LaunchTo"));

            t["CompactExplorerView"] = new TweakAction(
                "Компактный вид Проводника",
                D(ExplorerAdvancedKey, "UseCompactMode", 1),
                D(ExplorerAdvancedKey, "UseCompactMode", 0));

            // 0 — скрыто; значение по умолчанию: 1 (значок) в Windows 11, 2 (поле) в Windows 10
            t["HideTaskbarSearch"] = new TweakAction(
                "Скрытие поиска на панели задач",
                D(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0),
                () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Search",
                    "SearchboxTaskbarMode", TweakUi.OsBuild >= 22000 ? 1 : 2, RegistryValueKind.DWord));

            t["HideTaskViewButton"] = new TweakAction(
                "Скрытие кнопки «Представление задач»",
                D(ExplorerAdvancedKey, "ShowTaskViewButton", 0),
                D(ExplorerAdvancedKey, "ShowTaskViewButton", 1));

            // ─────────────── Обновления ───────────────

            t["UpdatesNotifyOnly"] = new TweakAction(
                "Обновления Windows только по уведомлению",
                Many(D(WindowsUpdateAuPolicy, "NoAutoUpdate", 0), D(WindowsUpdateAuPolicy, "AUOptions", 2)),
                Many(Del(WindowsUpdateAuPolicy, "NoAutoUpdate"), Del(WindowsUpdateAuPolicy, "AUOptions")));

            t["ExcludeDriversFromUpdates"] = new TweakAction(
                "Запрет установки драйверов через Windows Update",
                D(WindowsUpdatePolicy, "ExcludeWUDriversInQualityUpdate", 1),
                Del(WindowsUpdatePolicy, "ExcludeWUDriversInQualityUpdate"));

            t["NoAutoRebootAfterUpdates"] = new TweakAction(
                "Запрет автоперезагрузки после обновлений при активном сеансе",
                D(WindowsUpdateAuPolicy, "NoAutoRebootWithLoggedOnUsers", 1),
                Del(WindowsUpdateAuPolicy, "NoAutoRebootWithLoggedOnUsers"));

            t["DisableDeliveryOptimization"] = new TweakAction(
                "Отключение раздачи обновлений другим компьютерам (Delivery Optimization)",
                D(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0),
                Del(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode"));

            // ─────────────── Безопасность ───────────────

            t["DisableSMBv1"] = new TweakAction(
                "Отключение протокола SMBv1",
                D(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0),
                Del(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1"));

            t["DisableAutoRun"] = new TweakAction(
                "Отключение автозапуска со съёмных носителей",
                D(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 255),
                Del(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun"));

            t["DisableRemoteAssistance"] = new TweakAction(
                "Отключение удалённого помощника",
                D(SessionControlKey + @"\Remote Assistance", "fAllowToGetHelp", 0),
                D(SessionControlKey + @"\Remote Assistance", "fAllowToGetHelp", 1));
        }

        // ═══════════════════════════════════════════════════════════════
        // ЗАДАЧИ ПЛАНИРОВЩИКА (телеметрия)
        // ═══════════════════════════════════════════════════════════════

        private static string TelemetryTaskList()
            => "@(" + string.Join(",", TelemetryScheduledTasks.Select(x => $"@('{x.Path}','{x.Name}')")) + ")";

        private void SetTelemetryTasksEnabled(bool enabled)
        {
            string cmdlet = enabled ? "Enable-ScheduledTask" : "Disable-ScheduledTask";
            // Часть задач есть не во всех версиях Windows — отсутствующие пропускаем без ошибки
            RunPowerShell("$ErrorActionPreference='SilentlyContinue'; " +
                          $"foreach($t in {TelemetryTaskList()}){{ {cmdlet} -TaskPath $t[0] -TaskName $t[1] | Out-Null }}; exit 0");
        }

        /// <summary>Все существующие задачи телеметрии отключены (состояние Disabled не зависит от языка системы).</summary>
        private static bool AreTelemetryTasksDisabled()
        {
            try
            {
                string script = $"$bad=0; foreach($t in {TelemetryTaskList()}){{ " +
                                "$x=Get-ScheduledTask -TaskPath $t[0] -TaskName $t[1] -ErrorAction SilentlyContinue; " +
                                "if($x -and $x.State -ne 'Disabled'){ $bad=1 } }; exit $bad";
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                var result = RunProcess("powershell.exe",
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", 30000);
                return result.ExitCode == 0;
            }
            catch { return false; }
        }

        // ═══════════════════════════════════════════════════════════════
        // ИСКЛЮЧЕНИЯ MICROSOFT DEFENDER ДЛЯ ПАПОК (рендер, кэш, проекты)
        // ═══════════════════════════════════════════════════════════════
        // Безопаснее, чем отключать Defender целиком: проверка остаётся, но не тормозит папки с рендерами.
        // Список добавленных программой папок хранится в файле, чтобы их можно было убрать одной кнопкой.

        private string DefenderExclusionsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsTweaks", "defender_exclusions.txt");

        public List<string> GetAppDefenderExclusions()
        {
            try
            {
                return File.Exists(DefenderExclusionsFile)
                    ? File.ReadAllLines(DefenderExclusionsFile).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList()
                    : new List<string>();
            }
            catch { return new List<string>(); }
        }

        public void AddDefenderExclusion(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                throw new DirectoryNotFoundException("Папка не найдена: " + folder);

            string full = Path.GetFullPath(folder).TrimEnd('\\');
            string windowsDir = (Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows").TrimEnd('\\');

            if (full.Length <= 2 || string.Equals(full, windowsDir, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Нельзя исключать из проверки весь диск или папку Windows.");

            RunPowerShell($"Add-MpPreference -ExclusionPath '{full.Replace("'", "''")}'");

            var list = GetAppDefenderExclusions();
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(full);
                Directory.CreateDirectory(Path.GetDirectoryName(DefenderExclusionsFile));
                File.WriteAllLines(DefenderExclusionsFile, list);
            }
        }

        /// <summary>Убирает из исключений Defender все папки, добавленные этой программой. Возвращает число убранных.</summary>
        public int RemoveAppDefenderExclusions()
        {
            var remaining = new List<string>();
            int removed = 0;
            string firstError = null;

            foreach (string folder in GetAppDefenderExclusions())
            {
                try
                {
                    RunPowerShell($"Remove-MpPreference -ExclusionPath '{folder.Replace("'", "''")}'");
                    removed++;
                }
                catch (Exception ex)
                {
                    remaining.Add(folder);
                    firstError ??= ex.Message;
                }
            }

            try
            {
                if (remaining.Count == 0) File.Delete(DefenderExclusionsFile);
                else File.WriteAllLines(DefenderExclusionsFile, remaining);
            }
            catch { }

            if (firstError != null)
                throw new InvalidOperationException($"Убрано: {removed}, не удалось: {remaining.Count}. {firstError}");
            return removed;
        }
    }
}
