using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace WindowsTweaks
{
    public partial class TweakEngine
    {
        private const string UltimatePowerSchemeGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        private const string BalancedPowerSchemeGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

        private Dictionary<string, TweakAction> InitializeTweakActions()
        {
            var tweaks = new Dictionary<string, TweakAction>
            {
                // ═══════════════════════════════════════════════
                // ПРОИЗВОДИТЕЛЬНОСТЬ
                // ═══════════════════════════════════════════════

                ["DisableVisualEffects"] = new TweakAction(
                    "Отключение визуальных эффектов Windows",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 0, RegistryValueKind.DWord)
                ),

                ["DisableSearchIndexing"] = new TweakAction(
                    "Отключение индексирования поиска (реестр)",
                    () => {
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableRemovableDriveIndexing", 1, RegistryValueKind.DWord);
                        StopService("WSearch");
                        SetServiceStart("WSearch", "disabled");
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "PreventIndexingLowDiskSpaceMB");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableRemovableDriveIndexing");
                        // По умолчанию WSearch — «Автоматически (отложенный запуск)»
                        SetServiceStart("WSearch", "delayed-auto");
                        StartService("WSearch");
                    }
                ),

                ["DisableSuperfetch"] = new TweakAction(
                    "Отключение службы SuperFetch/SysMain",
                    () => {
                        StopService("SysMain");
                        SetServiceStart("SysMain", "disabled");
                    },
                    () => {
                        SetServiceStart("SysMain", "auto");
                        StartService("SysMain");
                    }
                ),

                ["OptimizePageFile"] = new TweakAction(
                    "Оптимизация размера файла подкачки (фиксированный размер по объёму ОЗУ)",
                    () => {
                        // Фиксированный файл подкачки, размер зависит от ОЗУ: не фрагментируется
                        // и не «пухнет» во время рендера/работы с большими файлами.
                        long ram = GetTotalPhysicalMemoryMb();
                        long initial = Math.Min(Math.Max(4096, ram / 2), 16384);
                        long maximum = Math.Min(Math.Max(8192, ram), 32768);
                        if (initial > maximum) initial = maximum;

                        RunPowerShell("$cs = Get-CimInstance Win32_ComputerSystem; $cs.AutomaticManagedPagefile = $false; Set-CimInstance -InputObject $cs");
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles",
                            new string[] { $"{SystemDrive}\\pagefile.sys {initial} {maximum}" }, RegistryValueKind.MultiString);
                    },
                    () => {
                        // Возвращаем управление размером файла подкачки системе.
                        // ВАЖНО: нельзя просто удалить PagingFiles — тогда в системе не останется файла подкачки.
                        RunPowerShell("$cs = Get-CimInstance Win32_ComputerSystem; $cs.AutomaticManagedPagefile = $true; Set-CimInstance -InputObject $cs");
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles",
                            new string[] { "?:\\pagefile.sys" }, RegistryValueKind.MultiString);
                    }
                ),

                ["DisableHibernation"] = new TweakAction(
                    "Отключение режима гибернации (удаление hiberfil.sys)",
                    () => ExecuteCommand("powercfg -h off"),
                    () => ExecuteCommand("powercfg -h on")
                ),

                ["DisableScheduledDefrag"] = new TweakAction(
                    "Отключение дефрагментации по расписанию",
                    () => ExecuteCommand("schtasks /Change /TN \"\\Microsoft\\Windows\\Defrag\\ScheduledDefrag\" /DISABLE"),
                    () => ExecuteCommand("schtasks /Change /TN \"\\Microsoft\\Windows\\Defrag\\ScheduledDefrag\" /ENABLE")
                ),

                ["IncreaseDNSCache"] = new TweakAction(
                    "Увеличение кэша DNS",
                    () => {
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "CacheHashTableBucketSize", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "CacheHashTableSize", 384, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "MaxCacheEntryTtlLimit", 86400, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "CacheHashTableBucketSize");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "CacheHashTableSize");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "MaxCacheEntryTtlLimit");
                    }
                ),

                ["DisableDefender"] = new TweakAction(
                    "Отключение Windows Defender",
                    () => {
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1, RegistryValueKind.DWord);
                        try
                        {
                            SetServiceStart("WinDefend", "disabled");
                        }
                        catch (InvalidOperationException)
                        {
                            DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware");
                            throw new InvalidOperationException(
                                "Windows не позволяет изменить службу WinDefend — включена «Защита от подделки» (Tamper Protection). " +
                                "Отключите её: Безопасность Windows → Защита от вирусов и угроз → Параметры → Защита от подделки, и повторите.");
                        }
                        StopService("WinDefend");
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware");
                        // Если Tamper Protection была включена, служба и не менялась — ошибку здесь игнорируем
                        try { SetServiceStart("WinDefend", "auto"); } catch (InvalidOperationException) { }
                        StartService("WinDefend");
                    }
                ),

                ["DisableStartupDelay"] = new TweakAction(
                    "Отключить задержку запуска программ при старте",
                    // Параметр Serialize читается из HKCU (в HKLM он не действует)
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, RegistryValueKind.DWord),
                    () => {
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                        // Значение, которое писали прошлые версии программы
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                    }
                ),

                ["DisableBackgroundApps"] = new TweakAction(
                    "Отключить фоновые приложения",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, RegistryValueKind.DWord);
                        // 2 = запретить всем приложениям работать в фоне (политика, действует и на Windows 11)
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2, RegistryValueKind.DWord);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0, RegistryValueKind.DWord);
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground");
                    }
                ),

                ["DisableGameBar"] = new TweakAction(
                    "Отключить Xbox Game Bar",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 1, RegistryValueKind.DWord);
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
                    }
                ),

                ["DisableTransparency"] = new TweakAction(
                    "Отключить прозрачность интерфейса",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1, RegistryValueKind.DWord)
                ),

                // НОВЫЕ ТВИКИ ПРОИЗВОДИТЕЛЬНОСТИ

                ["DelayedServicesStart"] = new TweakAction(
                    "Отложенный запуск служб для ускорения старта",
                    () => {
                        // Только службы, которые по умолчанию стартуют автоматически.
                        // (wuauserv и BITS по умолчанию «вручную» — перевод их в auto только замедлил бы загрузку)
                        SetServiceStartUnlessDisabled("DiagTrack", "delayed-auto");
                        SetServiceStartUnlessDisabled("Spooler", "delayed-auto");
                        SetServiceStartUnlessDisabled("SysMain", "delayed-auto");
                    },
                    () => {
                        SetServiceStart("DiagTrack", "auto");
                        SetServiceStart("Spooler", "auto");
                        SetServiceStart("SysMain", "auto");
                    }
                ),

                ["DisableReservedStorage"] = new TweakAction(
                    "Отключение зарезервированного хранилища Windows",
                    // Значение реестра ShippedWithReserves только отражает состояние — менять нужно через DISM
                    () => ExecuteCommand("DISM /Online /Set-ReservedStorageState /State:Disabled"),
                    () => ExecuteCommand("DISM /Online /Set-ReservedStorageState /State:Enabled")
                ),

                ["EnableUltimatePowerPlan"] = new TweakAction(
                    "Включение скрытой схемы питания (максимальная производительность)",
                    () => {
                        // UltimatePowerSchemeGuid – скрытый системный шаблон (источник),
                        // копия создаётся с нашим постоянным GUID, отличным от источника.
                        const string customSchemeGuid = "7b3c1f2a-9d4e-4c8b-a6f1-2e5d8c9b0a14";

                        if (!PowerSchemeExists(customSchemeGuid))
                            ExecuteCommand($"powercfg /duplicatescheme {UltimatePowerSchemeGuid} {customSchemeGuid}");

                        ExecuteCommand($"powercfg /setactive {customSchemeGuid}");
                    },
                    () => {
                        const string customSchemeGuid = "7b3c1f2a-9d4e-4c8b-a6f1-2e5d8c9b0a14";

                        // Возвращаем «Сбалансированную» схему и удаляем только нашу копию
                        ExecuteCommand($"powercfg /setactive {BalancedPowerSchemeGuid}");

                        if (PowerSchemeExists(customSchemeGuid))
                            ExecuteCommand($"powercfg /delete {customSchemeGuid}");
                    }
                ),

                ["DisableScreenOff"] = new TweakAction(
                    "Отключение автоотключения экрана (питание от сети)",
                    () => ExecuteCommand("powercfg -change -monitor-timeout-ac 0"),
                    () => ExecuteCommand("powercfg -change -monitor-timeout-ac 10")
                ),

                ["DisableDiskSleep"] = new TweakAction(
                    "Отключение автоотключения дисков",
                    () => ExecuteCommand("powercfg -change -disk-timeout-ac 0"),
                    () => ExecuteCommand("powercfg -change -disk-timeout-ac 20")
                ),

                ["MoveTempFolder"] = new TweakAction(
                    "Перенос папки Temp в корень диска C:\\Temp",
                    () => {
                        EnsureDirectory(TempFolderPath);

                        // Пользовательская переменная (HKCU) имеет приоритет над системной (HKLM),
                        // поэтому менять нужно обе — setx /M менял только системную и для пользователя ничего не давал.
                        string machineEnv = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
                        string userEnv = @"HKEY_CURRENT_USER\Environment";
                        foreach (string name in new[] { "TEMP", "TMP" })
                        {
                            SetRegistryValue(machineEnv, name, TempFolderPath, RegistryValueKind.ExpandString);
                            SetRegistryValue(userEnv, name, TempFolderPath, RegistryValueKind.ExpandString);
                        }
                    },
                    () => {
                        string machineEnv = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
                        string userEnv = @"HKEY_CURRENT_USER\Environment";
                        foreach (string name in new[] { "TEMP", "TMP" })
                        {
                            SetRegistryValue(machineEnv, name, @"%SystemRoot%\TEMP", RegistryValueKind.ExpandString);
                            SetRegistryValue(userEnv, name, @"%USERPROFILE%\AppData\Local\Temp", RegistryValueKind.ExpandString);
                        }
                    }
                ),

                // ═══════════════════════════════════════════════
                // ПРОГРАММЫ И ПРОВОДНИК (или КОНТЕКСТНОЕ МЕНЮ)
                // ═══════════════════════════════════════════════

                ["EmptyFolderMenu"] = new TweakAction(
                    "Пункт ПКМ 'Удалить содержимое папки'",
                    () => {
                        string shellPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Directory\shell\EmptyFolder";
                        SetRegistryValue(shellPath, "", "Удалить содержимое папки", RegistryValueKind.String);
                        SetRegistryValue(shellPath, "Icon", "imageres.dll,257", RegistryValueKind.String);

                        // Без подтверждения. Всё выполняется только если cd в папку удался
                        // (иначе del сработал бы в чужой папке). Пути в кавычках: пробелы, скобки и & не мешают.
                        string command = "cmd.exe /s /c \"cd /d \"%1\" && (del /s /f /q *.* >nul & rd /s /q .)\"";
                        SetRegistryValue(shellPath + @"\command", "", command, RegistryValueKind.String);
                    },
                    () => DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Directory\shell\EmptyFolder")
                ),
                // ═══════════════════════════════════════════════
                // СИСТЕМНЫЕ УТИЛИТЫ / ИНТЕРФЕЙС
                // ═══════════════════════════════════════════════

                ["EnableClassicPhotoViewer"] = new TweakAction(
                    "Включить классический Просмотр фотографий Windows",
                    () => {
                        const string viewerDll = "%ProgramFiles%\\Windows Photo Viewer\\photoviewer.dll";
                        string caps = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities";
                        string[] imageExts = { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tiff", ".tif" };

                        // ОБЯЗАТЕЛЬНО: собственные классы WindowsTweaks.PhotoViewer.* — системные PhotoViewer.FileAssoc.* уже есть в Windows
                        // и защищены TrustedInstaller (запись в них даёт «Недостаточно прав»)
                        var classes = new Dictionary<string, string>
                        {
                            ["WindowsTweaks.PhotoViewer.Tiff"] = "{FFE2A43C-56B9-4bf5-9A79-CC6D4285608A}",
                            ["WindowsTweaks.PhotoViewer.Wdp"]  = "{60fd46de-f830-4894-a628-6fa81bc0190d}"
                        };
                        foreach (var cls in classes)
                        {
                            string open = $@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{cls.Key}\shell\open";
                            SetRegistryValue(open + @"\command", "",
                                "%SystemRoot%\\System32\\rundll32.exe \"%ProgramFiles%\\Windows Photo Viewer\\PhotoViewer.dll\", ImageView_Fullscreen %1",
                                RegistryValueKind.ExpandString);
                            SetRegistryValue(open + @"\DropTarget", "Clsid", cls.Value, RegistryValueKind.String);
                            try { SetRegistryValue(open, "MuiVerb", "@" + viewerDll + ",-3043", RegistryValueKind.ExpandString); } catch { }
                        }

                        // Пункт в меню «Открыть с помощью» для каждого расширения
                        foreach (string ext in imageExts)
                        {
                            try { SetRegistryValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{ext}\OpenWithProgids", "WindowsTweaks.PhotoViewer.Tiff", new byte[0], RegistryValueKind.None); }
                            catch { }
                        }

                        // НЕОБЯЗАТЕЛЬНО: раздел Microsoft\Windows Photo Viewer на ряде сборок защищён TrustedInstaller —
                        // он нужен только для строки в «Приложениях по умолчанию»
                        try
                        {
                            foreach (string ext in imageExts)
                                SetRegistryValue(caps + @"\FileAssociations", ext, "WindowsTweaks.PhotoViewer.Tiff", RegistryValueKind.String);
                            SetRegistryValue(caps + @"\FileAssociations", ".wdp", "WindowsTweaks.PhotoViewer.Wdp", RegistryValueKind.String);
                            SetRegistryValue(caps + @"\FileAssociations", ".jxr", "WindowsTweaks.PhotoViewer.Wdp", RegistryValueKind.String);
                            SetRegistryValue(caps, "ApplicationName", "@" + viewerDll + ",-3009", RegistryValueKind.ExpandString);
                            SetRegistryValue(caps, "ApplicationDescription", "@" + viewerDll + ",-3069", RegistryValueKind.ExpandString);
                            SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\RegisteredApplications", "Windows Photo Viewer",
                                @"SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities", RegistryValueKind.String);
                        }
                        catch { }
                    },
                    () => {
                        foreach (string ext in new[] { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tiff", ".tif" })
                        {
                            try { DeleteRegistryValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{ext}\OpenWithProgids", "WindowsTweaks.PhotoViewer.Tiff"); }
                            catch { }
                        }
                        try
                        {
                            DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities");
                            DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\RegisteredApplications", "Windows Photo Viewer");
                        }
                        catch { }
                        DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\WindowsTweaks.PhotoViewer.Tiff");
                        DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\WindowsTweaks.PhotoViewer.Wdp");
                    }
                ),

                // ═══════════════════════════════════════════════
                // КОНФИДЕНЦИАЛЬНОСТЬ
                // ═══════════════════════════════════════════════

                ["DisableTelemetry"] = new TweakAction(
                    "Отключение телеметрии Windows",
                    () => {
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, RegistryValueKind.DWord);
                        StopService("DiagTrack");
                        SetServiceStart("DiagTrack", "disabled");
                    },
                    () => {
                        // Раньше здесь записывалось 3 (полная телеметрия) — это не состояние «по умолчанию».
                        // Снимаем политику, и Windows возвращается к своим настройкам.
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
                        SetServiceStart("DiagTrack", "auto");
                        StartService("DiagTrack");
                    }
                ),

                ["DisableStartMenuAds"] = new TweakAction(
                    "Отключение рекламы в меню Пуск",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 1, RegistryValueKind.DWord)
                ),

                ["DisableCortana"] = new TweakAction(
                    "Отключение Cortana",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana")
                ),

                ["DisableLocationTracking"] = new TweakAction(
                    "Отключение отслеживания местоположения",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny", RegistryValueKind.String),
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Allow", RegistryValueKind.String)
                ),

                ["DisableWindowsTips"] = new TweakAction(
                    "Отключение советов Windows",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 1, RegistryValueKind.DWord)
                ),

                ["DisableAdvertisingID"] = new TweakAction(
                    "Отключение рекламного ID",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueKind.DWord)
                ),

                ["BlockDiagnosticData"] = new TweakAction(
                    "Блокировка сбора диагностических данных",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry")
                ),

                ["DisableCloudSync"] = new TweakAction(
                    "Отключение облачной синхронизации",
                    () => {
                        // Настоящая политика «Не синхронизировать» (параметр SyncPolicy в HKCU ни на что не влиял)
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSync", 2, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSyncUserOverride", 1, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSync");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSyncUserOverride");
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\SettingSync", "SyncPolicy"); // след прошлых версий
                    }
                ),

                ["DisableActivityHistory"] = new TweakAction(
                    "Отключить историю действий",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities")
                ),

                ["DisableWebSearch"] = new TweakAction(
                    "Отключить веб-поиск в меню Пуск",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions")
                ),

                ["DisableAppSuggestions"] = new TweakAction(
                    "Отключить предложения приложений",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "PreInstalledAppsEnabled", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "PreInstalledAppsEnabled", 1, RegistryValueKind.DWord);
                    }
                ),

                // ═══════════════════════════════════════════════
                // СИСТЕМНЫЕ УТИЛИТЫ / ИНТЕРФЕЙС
                // ═══════════════════════════════════════════════

                // НОВЫЕ ТВИКИ КОНФИДЕНЦИАЛЬНОСТИ

                ["DisableGameModeNotifications"] = new TweakAction(
                    "Отключение уведомлений игрового режима",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "ShowStartupPanel", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "GamePanelStartupTipIndex", 3, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AllowAutoGameMode", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "ShowStartupPanel");
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "GamePanelStartupTipIndex");
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AllowAutoGameMode");
                    }
                ),

                ["MinimizeSystemReports"] = new TweakAction(
                    "Минимизация системных отчётов (снижение нагрузки на диск)",
                    () => {
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "DontSendAdditionalData", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting\Consent", "DefaultConsent", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "DontSendAdditionalData");
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Windows Error Reporting\Consent", "DefaultConsent", 1, RegistryValueKind.DWord);
                    }
                ),

                ["DisableAudioDucking"] = new TweakAction(
                    "Отключение автоприглушения звука при использовании микрофона",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 3, RegistryValueKind.DWord),
                    // По умолчанию в Windows: 1 = «уменьшить громкость других звуков на 80%»
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 1, RegistryValueKind.DWord)
                ),

                // ═══════════════════════════════════════════════
                // СЕТЬ
                // ═══════════════════════════════════════════════

                ["DisableIPv6"] = new TweakAction(
                    "Отключение IPv6",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0xFF, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents")
                ),

                ["OptimizeTCPIP"] = new TweakAction(
                    "Оптимизация TCP/IP",
                    () => {
                        ExecuteCommand("netsh int tcp set global autotuninglevel=normal");
                        ExecuteCommand("netsh int tcp set global rss=enabled");
                        ExecuteCommand("netsh int tcp set global rsc=enabled");
                        ExecuteCommand("netsh int tcp set heuristics disabled");
                    },
                    () => {
                        // Значения по умолчанию Windows 10/11
                        ExecuteCommand("netsh int tcp set global autotuninglevel=normal");
                        ExecuteCommand("netsh int tcp set global rss=enabled");
                        ExecuteCommand("netsh int tcp set global rsc=enabled");
                        ExecuteCommand("netsh int tcp set heuristics enabled");
                    }
                ),

                // Одноразовые действия — не сохраняют состояние, выполняются немедленно
                ["FlushDNSCache"] = new TweakAction(
                    "Очистка кэша DNS",
                    () => ExecuteCommand("ipconfig /flushdns"),
                    () => { /* Одноразовое действие — откат не требуется */ },
                    isOneShot: true
                ),

                ["ResetNetworkAdapters"] = new TweakAction(
                    "Сброс сетевых адаптеров",
                    () => {
                        ExecuteCommand("netsh winsock reset");
                        ExecuteCommand("netsh int ip reset");
                        // Требует перезагрузки для вступления в силу
                    },
                    () => { /* Одноразовое действие — откат не требуется */ },
                    isOneShot: true
                ),

                ["DisableMeteredConnection"] = new TweakAction(
                    "Отключение лимитированного подключения",
                    () => {
                        // Ethernet по умолчанию уже «без лимита» (1), а Wi-Fi — «лимитированный» (2)
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\DefaultMediaCost", "Ethernet", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\DefaultMediaCost", "WiFi", 1, RegistryValueKind.DWord);
                    },
                    () => {
                        // Раньше откат ставил Ethernet=2, то есть ДЕЛАЛ Ethernet лимитированным
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\DefaultMediaCost", "Ethernet", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\DefaultMediaCost", "WiFi", 2, RegistryValueKind.DWord);
                    }
                ),

                ["OptimizeQoS"] = new TweakAction(
                    "Оптимизация настроек QoS",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", 0, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit")
                ),

                ["DisableNetBIOS"] = new TweakAction(
                    "Отключить NetBIOS через TCP/IP (безопасность)",
                    // Настоящее отключение — параметр NetbiosOptions=2 у каждого сетевого адаптера
                    // (NodeType=2 лишь переключал режим разрешения имён и NetBIOS не отключал)
                    () => SetValueInAllSubKeys(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces", "NetbiosOptions", 2, RegistryValueKind.DWord, "Tcpip_"),
                    () => {
                        SetValueInAllSubKeys(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces", "NetbiosOptions", 0, RegistryValueKind.DWord, "Tcpip_");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\NetBT\Parameters", "NodeType"); // след прошлых версий
                    }
                ),

                ["DisableLLMNR"] = new TweakAction(
                    "Отключить LLMNR (безопасность)",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast")
                ),

                ["OptimizeMTU"] = new TweakAction(
                    "Сбросить MTU физических адаптеров до стандартных 1500",
                    // Имя адаптера больше не зашито как "Ethernet"; VPN/туннели не трогаем — у них MTU намеренно меньше.
                    () => RunPowerShell(
                        "Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { " +
                        "Set-NetIPInterface -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -NlMtuBytes 1500 }"),
                    // Раньше откат ставил 1492 — это МЕНЬШЕ стандартного значения и ухудшало работу сети.
                    () => { /* 1500 и есть значение по умолчанию — откатывать нечего */ }
                ),

                // ═══════════════════════════════════════════════
                // ВНЕШНИЙ ВИД
                // ═══════════════════════════════════════════════

                ["EnableDarkTheme"] = new TweakAction(
                    "Включение темной темы Windows",
                    // Перезапуск Проводника больше не нужен: после применения система рассылает WM_SETTINGCHANGE.
                    // (Прежнее «taskkill explorer & start explorer» из программы с правами администратора
                    //  запускало Проводник тоже с правами администратора.)
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1, RegistryValueKind.DWord);
                    }
                ),

                ["ShowFileExtensions"] = new TweakAction(
                    "Показывать расширения файлов",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1, RegistryValueKind.DWord)
                ),

                ["ShowHiddenFiles"] = new TweakAction(
                    "Показывать скрытые файлы и папки",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 2, RegistryValueKind.DWord)
                ),

                ["ClassicContextMenu"] = new TweakAction(
                    "Классическое контекстное меню (Windows 11)",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32",
                            "", "", RegistryValueKind.String);
                    },
                    () => {
                        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}"); }
                        catch { }
                    }
                ),

                ["DisableTaskbarGrouping"] = new TweakAction(
                    "Отключение группировки кнопок на панели задач",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarGlomLevel", 2, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarGlomLevel", 0, RegistryValueKind.DWord)
                ),

                ["SmallTaskbarIcons"] = new TweakAction(
                    "Использовать мелкие значки на панели задач",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarSmallIcons", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarSmallIcons", 0, RegistryValueKind.DWord)
                ),

                ["RemoveTaskbarWidgets"] = new TweakAction(
                    "Убрать виджеты с панели задач (Windows 11)",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 1, RegistryValueKind.DWord)
                ),

                ["ShowFullPath"] = new TweakAction(
                    "Показывать полный путь в заголовке Проводника",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 0, RegistryValueKind.DWord)
                ),

                ["DisableShakeToMinimize"] = new TweakAction(
                    "Отключить встряхивание окна для сворачивания",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking", 0, RegistryValueKind.DWord)
                ),

                ["EnableSecondsInClock"] = new TweakAction(
                    "Показывать секунды в системных часах",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", 0, RegistryValueKind.DWord)
                ),

                ["DisableLockScreen"] = new TweakAction(
                    "Отключить экран блокировки",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", 1, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen")
                ),

                // НОВЫЕ ТВИКИ ВНЕШНЕГО ВИДА

                ["DisableWallpaperCompression"] = new TweakAction(
                    "Отключение сжатия обоев (сохранение исходного качества)",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "JPEGImportQuality", 100, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "JPEGImportQuality")
                ),

                ["DisableStickyKeys"] = new TweakAction(
                    "Отключение залипания клавиш",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\StickyKeys", "Flags", "506", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\Keyboard Response", "Flags", "122", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\ToggleKeys", "Flags", "58", RegistryValueKind.String);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\StickyKeys", "Flags", "510", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\Keyboard Response", "Flags", "126", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Accessibility\ToggleKeys", "Flags", "62", RegistryValueKind.String);
                    }
                ),

                // ═══════════════════════════════════════════════
                // СЛУЖБЫ WINDOWS
                // ═══════════════════════════════════════════════

                ["DisableWindowsUpdate"] = new TweakAction(
                    "Отключение Windows Update (осторожно!)",
                    () => {
                        StopService("wuauserv");
                        SetServiceStart("wuauserv", "disabled");
                    },
                    () => {
                        // По умолчанию wuauserv — «Вручную (запуск по триггеру)», а не «Автоматически»
                        SetServiceStart("wuauserv", "demand");
                        StartService("wuauserv");
                    }
                ),

                ["DisableWindowsSearch"] = new TweakAction(
                    "Отключение службы Windows Search",
                    () => {
                        StopService("WSearch");
                        SetServiceStart("WSearch", "disabled");
                    },
                    () => {
                        SetServiceStart("WSearch", "delayed-auto");
                        StartService("WSearch");
                    }
                ),

                ["DisablePrintSpooler"] = new TweakAction(
                    "Отключение службы печати (Print Spooler)",
                    () => {
                        StopService("Spooler");
                        SetServiceStart("Spooler", "disabled");
                    },
                    () => {
                        SetServiceStart("Spooler", "auto");
                        StartService("Spooler");
                    }
                ),

                ["DisableFax"] = new TweakAction(
                    "Отключение службы факса",
                    () => {
                        StopService("Fax");
                        SetServiceStart("Fax", "disabled");
                    },
                    () => {
                        SetServiceStart("Fax", "demand");
                    }
                ),

                ["DisableBluetooth"] = new TweakAction(
                    "Отключение службы Bluetooth",
                    () => {
                        StopService("bthserv");
                        SetServiceStart("bthserv", "disabled");
                    },
                    () => {
                        SetServiceStart("bthserv", "demand");
                        StartService("bthserv");
                    }
                ),

                ["DisableDiagnostic"] = new TweakAction(
                    "Отключение служб диагностики",
                    () => {
                        StopService("DiagTrack");
                        SetServiceStart("DiagTrack", "disabled");
                        StopService("diagnosticshub.standardcollector.service");
                        SetServiceStart("diagnosticshub.standardcollector.service", "disabled");
                    },
                    () => {
                        SetServiceStart("DiagTrack", "auto");
                        StartService("DiagTrack");
                        SetServiceStart("diagnosticshub.standardcollector.service", "demand");
                    }
                ),

                ["DisableRemoteRegistry"] = new TweakAction(
                    "Отключить службу удаленного реестра",
                    () => {
                        StopService("RemoteRegistry");
                        SetServiceStart("RemoteRegistry", "disabled");
                    },
                    () => {
                        SetServiceStart("RemoteRegistry", "demand");
                    }
                ),

                ["DisableHomeGroup"] = new TweakAction(
                    "Отключить службы домашней группы",
                    () => {
                        StopService("HomeGroupListener");
                        SetServiceStart("HomeGroupListener", "disabled");
                        StopService("HomeGroupProvider");
                        SetServiceStart("HomeGroupProvider", "disabled");
                    },
                    () => {
                        SetServiceStart("HomeGroupListener", "demand");
                        SetServiceStart("HomeGroupProvider", "demand");
                    }
                ),

                ["DisableErrorReporting"] = new TweakAction(
                    "Отключить службу отчетов об ошибках Windows",
                    () => {
                        StopService("WerSvc");
                        SetServiceStart("WerSvc", "disabled");
                    },
                    () => {
                        SetServiceStart("WerSvc", "demand");
                    }
                ),

                // ═══ НОВЫЕ ТВИКИ: ПРОИЗВОДИТЕЛЬНОСТЬ ═══

                ["EnableHAGS"] = new TweakAction(
                    "Аппаратное ускорение GPU (HAGS) — для игр",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1, RegistryValueKind.DWord)
                ),

                ["DisableHPET"] = new TweakAction(
                    "Не принудительно использовать HPET (сброс параметра useplatformclock)",
                    // Если параметра нет, bcdedit возвращает код 1 — это нормально (HPET и так не форсируется)
                    () => ExecuteCommand("bcdedit /deletevalue useplatformclock", 1),
                    // Раньше откат делал «bcdedit /set useplatformclock true» — это ПРИНУДИТЕЛЬНО включало HPET
                    // и ухудшало задержки. Состояние по умолчанию — параметр отсутствует, откатывать нечего.
                    () => { }
                ),

                ["EnableTRIM"] = new TweakAction(
                    "Принудительно включить TRIM для SSD",
                    () => ExecuteCommand("fsutil behavior set disabledeletenotify 0"),
                    // Раньше откат ОТКЛЮЧАЛ TRIM (disabledeletenotify 1) — это вредит SSD.
                    // По умолчанию TRIM включён, поэтому откат ничего не меняет.
                    () => { }
                ),

                ["DisableMouseAcceleration"] = new TweakAction(
                    "Отключить ускорение мыши (линейный ввод)",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseSpeed", "0", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold1", "0", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold2", "0", RegistryValueKind.String);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseSpeed", "1", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold1", "6", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseThreshold2", "10", RegistryValueKind.String);
                    }
                ),

                ["SetHighCpuPriority"] = new TweakAction(
                    "Приоритет CPU для активного приложения (Win32PrioritySeparation)",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2, RegistryValueKind.DWord)
                ),

                // ═══ НОВЫЕ ТВИКИ: КОНФИДЕНЦИАЛЬНОСТЬ ═══

                ["DisableBiometrics"] = new TweakAction(
                    "Отключить службу биометрии Windows (Windows Hello)",
                    () => {
                        StopService("WbioSrvc");
                        SetServiceStart("WbioSrvc", "disabled");
                    },
                    () => {
                        // По умолчанию WbioSrvc — «Вручную»
                        SetServiceStart("WbioSrvc", "demand");
                        StartService("WbioSrvc");
                    }
                ),

                ["DisableCameraAccess"] = new TweakAction(
                    "Запретить приложениям доступ к камере",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam", "Value", "Deny", RegistryValueKind.String),
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam", "Value", "Allow", RegistryValueKind.String)
                ),

                ["DisableMicrophoneAccess"] = new TweakAction(
                    "Запретить приложениям доступ к микрофону",
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone", "Value", "Deny", RegistryValueKind.String),
                    () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone", "Value", "Allow", RegistryValueKind.String)
                ),

                ["ClearRecentOnExit"] = new TweakAction(
                    "Очищать историю последних файлов при выходе",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "ClearRecentDocsOnExit", 1, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecentDocsHistory", 1, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "ClearRecentDocsOnExit");
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecentDocsHistory");
                    }
                ),

                ["DisableNotificationCenter"] = new TweakAction(
                    "Отключить Центр уведомлений (Action Center)",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1, RegistryValueKind.DWord),
                    () => DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter")
                ),

                // ═══ НОВЫЕ ТВИКИ: СЕТЬ ═══

                ["EnableECN"] = new TweakAction(
                    "Включить ECN (Explicit Congestion Notification) — снижает потери пакетов",
                    () => ExecuteCommand("netsh int tcp set global ecncapability=enabled"),
                    () => ExecuteCommand("netsh int tcp set global ecncapability=disabled")
                ),

                ["DisableNagle"] = new TweakAction(
                    "Отключить алгоритм Nagle (снижение пинга в играх)",
                    () => {
                        // Эти параметры читаются только из ключа КАЖДОГО адаптера;
                        // запись в общий ключ Parameters не действует.
                        string interfaces = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                        SetValueInAllSubKeys(interfaces, "TcpAckFrequency", 1, RegistryValueKind.DWord);
                        SetValueInAllSubKeys(interfaces, "TCPNoDelay", 1, RegistryValueKind.DWord);
                    },
                    () => {
                        string interfaces = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                        DeleteValueInAllSubKeys(interfaces, "TcpAckFrequency");
                        DeleteValueInAllSubKeys(interfaces, "TCPNoDelay");
                        // След прошлых версий программы
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpAckFrequency");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TCPNoDelay");
                    }
                ),

                // ═══ НОВЫЕ ТВИКИ: ВНЕШНИЙ ВИД ═══

                ["DisableWindowAnimations"] = new TweakAction(
                    "Отключить анимацию открытия/закрытия окон",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Desktop\WindowMetrics", "MinAnimate", "1", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 1, RegistryValueKind.DWord);
                    }
                ),

                ["ShowMenuBar"] = new TweakAction(
                    "Всегда показывать строку меню в Проводнике",
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "AlwaysShowMenus", 1, RegistryValueKind.DWord),
                    () => SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "AlwaysShowMenus", 0, RegistryValueKind.DWord)
                ),

                ["DisableSearchHighlights"] = new TweakAction(
                    "Отключить динамические обои и подсветку поиска (Win11)",
                    () => {
                        SetRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, RegistryValueKind.DWord);
                        SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "EnableDynamicContentInWSB", 0, RegistryValueKind.DWord);
                    },
                    () => {
                        DeleteRegistryValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled");
                        DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "EnableDynamicContentInWSB");
                    }
                ),

                ["EnableNumLockOnStartup"] = new TweakAction(
                    "Включать NumLock при запуске Windows",
                    () => {
                        SetRegistryValue(@"HKEY_USERS\.DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", RegistryValueKind.String);
                    },
                    () => {
                        SetRegistryValue(@"HKEY_USERS\.DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "0", RegistryValueKind.String);
                        SetRegistryValue(@"HKEY_CURRENT_USER\Control Panel\Keyboard", "InitialKeyboardIndicators", "0", RegistryValueKind.String);
                    }
                ),
                ["RestoreCmdHereContext"] = new TweakAction(
                    "Восстановление запуска командной строки из папки",
                    () => {
                        // Встроенный пункт принадлежит TrustedInstaller — «reg delete» из программы
                        // завершался отказом в доступе, а ошибка не замечалась. Добавляем собственный пункт.
                        foreach (string root in new[] { @"Directory\shell", @"Directory\Background\shell" })
                        {
                            string key = $@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{root}\OpenCmdHere";
                            SetRegistryValue(key, "", "Открыть окно команд здесь", RegistryValueKind.String);
                            SetRegistryValue(key, "Icon", "cmd.exe", RegistryValueKind.String);
                            SetRegistryValue(key + @"\command", "", "cmd.exe /s /k pushd \"%V\"", RegistryValueKind.String);
                        }
                    },
                    () => {
                        DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Directory\shell\OpenCmdHere");
                        DeleteRegistryKeyTree(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Directory\Background\shell\OpenCmdHere");
                    }
                ),
            };

            AddExtraTweaks(tweaks);   // пакет 2 — см. TweakCatalog.Extra.cs
            ApplyFixes(tweaks);       // исправления — см. TweakCatalog.Fixes.cs
            return tweaks;
        }

    }
}
