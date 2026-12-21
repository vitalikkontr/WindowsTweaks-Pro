using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace WindowsTweaks
{
    public partial class TweakEngine
    {
        private const string BackupKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\WindowsTweaks\Backup";
        private const string AbsentKey = BackupKey + @"\Absent";
        private const string CustomUltimateSchemeGuid = "7b3c1f2a-9d4e-4c8b-a6f1-2e5d8c9b0a14";

        // ═══════════════════════════════════════════════════════════
        // ПРОГРАММЫ И ПРОВОДНИК (Пункт ПКМ 'Удалить содержимое папки)
        // ═══════════════════════════════════════════════════════════
        private void ApplyFixes(Dictionary<string, TweakAction> tweaks)
        {
            tweaks["EmptyFolderMenu"] = new TweakAction(
                "Пункт ПКМ 'Удалить содержимое папки'",
                () =>
                {
                    const string basePath = @"SOFTWARE\Classes\Directory\shell\EmptyFolder";

                    using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(
                        Microsoft.Win32.RegistryHive.LocalMachine,
                        Microsoft.Win32.RegistryView.Registry64);

                    hklm.DeleteSubKeyTree(basePath, false);

                    using (var key = hklm.CreateSubKey(basePath, true))
                    {
                        key.SetValue("", "Удалить содержимое папки");
                        key.SetValue("MUIVerb", "Удалить содержимое папки");
                        key.SetValue("Icon", "shell32.dll,-16715");
                        key.SetValue("Position", "bottom");
                    }

                    using var cmdKey = hklm.CreateSubKey(basePath + @"\command", true);
                    cmdKey.SetValue("", @"cmd.exe /s /c ""rd /s /q ""%1"" & md ""%1""""");
                },
                () =>
                {
                    try
                    {
                        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(
                            Microsoft.Win32.RegistryHive.LocalMachine,
                            Microsoft.Win32.RegistryView.Registry64);

                        hklm.DeleteSubKeyTree(@"SOFTWARE\Classes\Directory\shell\EmptyFolder", false);
                    }
                    catch { }
                }
            );

            // Пункты ПКМ «Копировать в папку...» и «Переместить в папку...» (встроенные обработчики Windows)
            const string menuHandlers = @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers";
            tweaks["CopyMoveToMenu"] = new TweakAction(
                "Пункты ПКМ 'Копировать в' и 'Переместить в'",
                () => {
                    SetRegistryValue(menuHandlers + @"\Copy To", "", "{C2FBB630-2971-11D1-A18C-00C04FD75D13}", RegistryValueKind.String);
                    SetRegistryValue(menuHandlers + @"\Move To", "", "{C2FBB631-2971-11D1-A18C-00C04FD75D13}", RegistryValueKind.String);
                },
                () => {
                    DeleteRegistryKeyTree(menuHandlers + @"\Copy To");
                    DeleteRegistryKeyTree(menuHandlers + @"\Move To");
                }
            );

            // В C:\Temp переносится только Temp текущего пользователя, системный остаётся стандартным
            const string machineEnv = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
            const string userEnv = @"HKEY_CURRENT_USER\Environment";
            tweaks["MoveTempFolder"] = new TweakAction(
                "Перенос пользовательской папки Temp в C:\\Temp",
                () => {
                    EnsureDirectory(TempFolderPath);
                    // Доступ только системе, администраторам и текущему пользователю
                    string user = $"{Environment.UserDomainName}\\{Environment.UserName}";
                    ExecuteCommand($"icacls \"{TempFolderPath}\" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F \"{user}:(OI)(CI)F\"");

                    foreach (string name in new[] { "TEMP", "TMP" })
                    {
                        // Исправляет и то, что записала прошлая версия
                        SetRegistryValue(machineEnv, name, @"%SystemRoot%\TEMP", RegistryValueKind.ExpandString);
                        SetRegistryValue(userEnv, name, TempFolderPath, RegistryValueKind.ExpandString);
                    }
                },
                () => {
                    foreach (string name in new[] { "TEMP", "TMP" })
                    {
                        SetRegistryValue(machineEnv, name, @"%SystemRoot%\TEMP", RegistryValueKind.ExpandString);
                        SetRegistryValue(userEnv, name, @"%USERPROFILE%\AppData\Local\Temp", RegistryValueKind.ExpandString);
                    }
                }
            );

            tweaks["DisableHomeGroup"] = new TweakAction(
                "Отключить службы домашней группы",
                () => {
                    foreach (string s in new[] { "HomeGroupListener", "HomeGroupProvider" })
                    {
                        if (!ServiceExists(s)) continue;
                        StopService(s);
                        SetServiceStart(s, "disabled");
                    }
                },
                () => {
                    foreach (string s in new[] { "HomeGroupListener", "HomeGroupProvider" })
                        if (ServiceExists(s)) SetServiceStart(s, "demand");
                }
            );

            tweaks["RemoveTaskbarWidgets"] = new TweakAction(
                "Убрать виджеты с панели задач (Windows 11)",
                () => SetRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, RegistryValueKind.DWord),
                () => DeleteRegistryValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests")
            );

            const string advanced = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            tweaks["SmallTaskbarIcons"] = new TweakAction(
                "Использовать мелкие значки на панели задач (только Windows 10)",
                () => {
                    if (Environment.OSVersion.Version.Build >= 22000)
                        throw new InvalidOperationException("На Windows 11 этот параметр не действует.");
                    SetRegistryValue(advanced, "TaskbarSmallIcons", 1, RegistryValueKind.DWord);
                },
                () => SetRegistryValue(advanced, "TaskbarSmallIcons", 0, RegistryValueKind.DWord)
            );

            const string memory = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            tweaks["OptimizePageFile"] = new TweakAction(
                "Фиксированный файл подкачки по объёму ОЗУ",
                () => {
                    long size = Math.Min(Math.Max(8192, GetTotalPhysicalMemoryMb() / 2), 16384);
                    RunPowerShell("$cs = Get-CimInstance Win32_ComputerSystem; $cs.AutomaticManagedPagefile = $false; Set-CimInstance -InputObject $cs");
                    SetRegistryValue(memory, "PagingFiles",
                        new string[] { $"{SystemDrive}\\pagefile.sys {size} {size}" }, RegistryValueKind.MultiString);
                },
                () => {
                    RunPowerShell("$cs = Get-CimInstance Win32_ComputerSystem; $cs.AutomaticManagedPagefile = $true; Set-CimInstance -InputObject $cs");
                    SetRegistryValue(memory, "PagingFiles", new string[] { "?:\\pagefile.sys" }, RegistryValueKind.MultiString);
                }
            );

            tweaks["EnableUltimatePowerPlan"] = new TweakAction(
                "Включение скрытой схемы питания (максимальная производительность)",
                () => {
                    const string schemes = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
                    string active = Registry.GetValue(schemes, "ActivePowerScheme", null) as string;
                    if (active != null && !active.Equals(CustomUltimateSchemeGuid, StringComparison.OrdinalIgnoreCase))
                        SetRegistryValue(BackupKey, "PowerScheme", active, RegistryValueKind.String);

                    if (!PowerSchemeExists(CustomUltimateSchemeGuid))
                        ExecuteCommand($"powercfg /duplicatescheme {UltimatePowerSchemeGuid} {CustomUltimateSchemeGuid}");
                    ExecuteCommand($"powercfg /setactive {CustomUltimateSchemeGuid}");
                },
                () => {
                    string previous = Registry.GetValue(BackupKey, "PowerScheme", null) as string;
                    if (previous == null || !PowerSchemeExists(previous)) previous = BalancedPowerSchemeGuid;
                    ExecuteCommand($"powercfg /setactive {previous}");
                    if (PowerSchemeExists(CustomUltimateSchemeGuid))
                        ExecuteCommand($"powercfg /delete {CustomUltimateSchemeGuid}");
                    DeleteRegistryValue(BackupKey, "PowerScheme");
                }
            );

            // Откат возвращает прежние значения пользователя
            const string gpu = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
            tweaks["EnableHAGS"] = new TweakAction(
                "Аппаратное ускорение GPU (HAGS) — для игр",
                () => SetWithBackup(gpu, "HwSchMode", 2, RegistryValueKind.DWord),
                () => RestoreValue(gpu, "HwSchMode", 1, RegistryValueKind.DWord)
            );

            const string priority = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\PriorityControl";
            tweaks["SetHighCpuPriority"] = new TweakAction(
                "Приоритет CPU для активного приложения (Win32PrioritySeparation)",
                () => SetWithBackup(priority, "Win32PrioritySeparation", 38, RegistryValueKind.DWord),
                () => RestoreValue(priority, "Win32PrioritySeparation", 2, RegistryValueKind.DWord)
            );

            const string mouse = @"HKEY_CURRENT_USER\Control Panel\Mouse";
            tweaks["DisableMouseAcceleration"] = new TweakAction(
                "Отключить ускорение мыши (линейный ввод)",
                () => {
                    SetWithBackup(mouse, "MouseSpeed", "0", RegistryValueKind.String);
                    SetWithBackup(mouse, "MouseThreshold1", "0", RegistryValueKind.String);
                    SetWithBackup(mouse, "MouseThreshold2", "0", RegistryValueKind.String);
                },
                () => {
                    RestoreValue(mouse, "MouseSpeed", "1", RegistryValueKind.String);
                    RestoreValue(mouse, "MouseThreshold1", "6", RegistryValueKind.String);
                    RestoreValue(mouse, "MouseThreshold2", "10", RegistryValueKind.String);
                }
            );

            // Действия без отката помечаем одноразовыми
            tweaks["DisableHPET"] = new TweakAction(
                "Сбросить параметр useplatformclock (HPET)",
                () => ExecuteCommand("bcdedit /deletevalue useplatformclock", 1),
                () => { },
                isOneShot: true
            );

            tweaks["EnableTRIM"] = new TweakAction(
                "Принудительно включить TRIM для SSD",
                () => ExecuteCommand("fsutil behavior set disabledeletenotify 0"),
                () => { },
                isOneShot: true
            );

            tweaks["OptimizeMTU"] = new TweakAction(
                "Сбросить MTU физических адаптеров до стандартных 1500",
                () => RunPowerShell(
                    "Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { " +
                    "Set-NetIPInterface -InterfaceIndex $_.ifIndex -AddressFamily IPv4 -NlMtuBytes 1500 }"),
                () => { },
                isOneShot: true
            );
        }

        private static bool ServiceExists(string name)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
                return key != null;
        }

        // Запоминает исходное значение (только при первом применении) и пишет новое
        private void SetWithBackup(string key, string name, object value, RegistryValueKind kind)
        {
            string id = key + "|" + name;
            if (Registry.GetValue(BackupKey, id, null) == null && Registry.GetValue(AbsentKey, id, null) == null)
            {
                object old = Registry.GetValue(key, name, null);
                if (old == null) SetRegistryValue(AbsentKey, id, 1, RegistryValueKind.DWord);
                else SetRegistryValue(BackupKey, id, old, kind);
            }
            SetRegistryValue(key, name, value, kind);
        }

        // fallback используется, если твик применяла прошлая версия и копии нет
        private void RestoreValue(string key, string name, object fallback, RegistryValueKind kind)
        {
            string id = key + "|" + name;
            object saved = Registry.GetValue(BackupKey, id, null);

            if (saved != null) SetRegistryValue(key, name, saved, kind);
            else if (Registry.GetValue(AbsentKey, id, null) != null) DeleteRegistryValue(key, name);
            else SetRegistryValue(key, name, fallback, kind);

            DeleteRegistryValue(BackupKey, id);
            DeleteRegistryValue(AbsentKey, id);
        }
    }
}
