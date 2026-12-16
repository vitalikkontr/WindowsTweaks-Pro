using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace WindowsTweaks
{
    public partial class TweakEngine
    {
        private const int DefaultCommandTimeoutMs = 60000;

        static TweakEngine()
        {
            // Нужно для разбора вывода консольных утилит в OEM-кодировке (CP866/CP1251...)
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static bool IsAdministrator()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // ЗАПУСК ПРОЦЕССОВ
        // ═══════════════════════════════════════════════════════════════

        private sealed class CommandResult
        {
            public int ExitCode;
            public string Output = "";
        }

        /// <summary>
        /// Запускает процесс без окна, ждёт завершения, возвращает код выхода и вывод.
        /// Программа уже работает от администратора (manifest), поэтому runas не нужен —
        /// а без него можно читать код возврата и текст ошибки.
        /// </summary>
        private static CommandResult RunProcess(string fileName, string arguments, int timeoutMs = DefaultCommandTimeoutMs)
        {
            Encoding oem;
            try { oem = Encoding.GetEncoding((int)GetOEMCP()); }
            catch { oem = Encoding.UTF8; }

            var psi = new ProcessStartInfo
            {
                FileName               = fileName,
                Arguments              = arguments,
                UseShellExecute        = false,
                CreateNoWindow         = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding  = oem
            };

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Не удалось запустить {fileName}");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                throw new TimeoutException($"Команда выполнялась слишком долго: {fileName} {arguments}");
            }

            process.WaitForExit(); // дожидаемся закрытия потоков вывода

            return new CommandResult
            {
                ExitCode = process.ExitCode,
                Output   = (stdout.Result + Environment.NewLine + stderr.Result).Trim()
            };
        }

        /// <summary>
        /// Выполняет команду через cmd.exe. Любой ненулевой код возврата — ошибка,
        /// кроме перечисленных в allowedExitCodes (например, «ключ/служба не найдены»).
        /// </summary>
        private void ExecuteCommand(string command, params int[] allowedExitCodes)
        {
            if (IsCapturing) return;   // пробный прогон: команды не выполняются

            CommandResult result;
            try
            {
                result = RunProcess("cmd.exe", "/c " + command);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new OperationCanceledException("Операция отменена пользователем (UAC)");
            }

            if (result.ExitCode != 0 && Array.IndexOf(allowedExitCodes, result.ExitCode) < 0)
            {
                string details = string.IsNullOrWhiteSpace(result.Output) ? "" : $"\n{Shorten(result.Output)}";
                throw new InvalidOperationException(
                    $"Команда завершилась с кодом {result.ExitCode}: {command}{details}");
            }
        }

        /// <summary>Выполняет PowerShell-скрипт (через -EncodedCommand — без проблем с кавычками).</summary>
        private void RunPowerShell(string script, int timeoutMs = 120000)
        {
            if (IsCapturing) return;   // пробный прогон: скрипты не выполняются

            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(
                "$ErrorActionPreference='Stop'; " + script));

            var result = RunProcess("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs);

            if (result.ExitCode != 0)
                throw new InvalidOperationException(
                    "PowerShell: " + (string.IsNullOrWhiteSpace(result.Output) ? $"код {result.ExitCode}" : Shorten(result.Output)));
        }

        private static string Shorten(string text, int max = 400)
        {
            text = text.Replace("\r", "").Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        // ═══════════════════════════════════════════════════════════════
        // СЛУЖБЫ
        // ═══════════════════════════════════════════════════════════════

        private const int ErrorServiceDoesNotExist = 1060;

        /// <summary>Тип запуска: auto, delayed-auto, demand, disabled. Несуществующая служба — не ошибка.</summary>
        private void SetServiceStart(string service, string startType)
        {
            if (InterceptServiceStart(service, startType)) return;
            ExecuteCommand($"sc config {service} start= {startType}", ErrorServiceDoesNotExist);
        }

        /// <summary>Как SetServiceStart, но службу, которую уже отключил другой твик, не «оживляет».</summary>
        private void SetServiceStartUnlessDisabled(string service, string startType)
        {
            if (IsServiceDisabled(service)) return;
            SetServiceStart(service, startType);
        }

        /// <summary>Остановка «по возможности»: служба может быть уже остановлена или иметь зависимые службы.</summary>
        private void StopService(string service)
        {
            if (InterceptServiceRun(service)) return;
            try { ExecuteCommand($"sc stop {service}", ErrorServiceDoesNotExist, 1062); }
            catch (TimeoutException) { throw; }
            catch (Exception) { /* после перезагрузки служба всё равно не запустится */ }
        }

        private void StartService(string service)
        {
            if (InterceptServiceRun(service)) return;
            try { ExecuteCommand($"sc start {service}", ErrorServiceDoesNotExist, 1056); }
            catch (TimeoutException) { throw; }
            catch (Exception) { }
        }

        // ═══════════════════════════════════════════════════════════════
        // ТОЧКА ВОССТАНОВЛЕНИЯ
        // ═══════════════════════════════════════════════════════════════

        public void CreateRestorePoint(string description)
        {
            const string restoreKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
            const string frequencyValue = "SystemRestorePointCreationFrequency";

            // Windows по умолчанию не даёт создавать точки чаще, чем раз в 24 часа
            // (в этом случае Checkpoint-Computer молча ничего не делает). Снимаем лимит на время вызова.
            object previousFrequency = null;
            bool frequencyChanged = false;
            try
            {
                using var key = Registry.LocalMachine.CreateSubKey(restoreKey, true);
                if (key != null)
                {
                    previousFrequency = key.GetValue(frequencyValue);
                    key.SetValue(frequencyValue, 0, RegistryValueKind.DWord);
                    frequencyChanged = true;
                }
            }
            catch { }

            try
            {
                string safeDescription = description.Replace("'", "''");
                RunPowerShell(
                    "Enable-ComputerRestore -Drive ($env:SystemDrive + '\\'); " +
                    $"Checkpoint-Computer -Description '{safeDescription}' -RestorePointType 'MODIFY_SETTINGS'",
                    180000);
            }
            catch (Exception ex)
            {
                throw new Exception($"Ошибка создания точки восстановления: {ex.Message}");
            }
            finally
            {
                if (frequencyChanged)
                {
                    try
                    {
                        using var key = Registry.LocalMachine.OpenSubKey(restoreKey, true);
                        if (previousFrequency == null) key?.DeleteValue(frequencyValue, false);
                        else key?.SetValue(frequencyValue, previousFrequency, RegistryValueKind.DWord);
                    }
                    catch { }
                }
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // РЕЕСТР
        // ═══════════════════════════════════════════════════════════════

        private static RegistryKey GetBaseKey(string root) => root switch
        {
            "HKEY_LOCAL_MACHINE"  => Registry.LocalMachine,
            "HKEY_CURRENT_USER"   => Registry.CurrentUser,
            "HKEY_CLASSES_ROOT"   => Registry.ClassesRoot,
            "HKEY_USERS"          => Registry.Users,
            "HKEY_CURRENT_CONFIG" => Registry.CurrentConfig,
            _ => throw new ArgumentException($"Неверный корневой ключ реестра: {root}")
        };

        private static void SplitKeyPath(string keyPath, out RegistryKey baseKey, out string subKeyPath)
        {
            string[] parts = keyPath.Split('\\');
            baseKey = GetBaseKey(parts[0]);
            subKeyPath = string.Join("\\", parts.Skip(1));
        }

        private void SetRegistryValue(string keyPath, string valueName, object value, RegistryValueKind valueKind)
        {
            if (InterceptRegistry(keyPath, valueName, value, valueKind, delete: false)) return;

            try
            {
                SplitKeyPath(keyPath, out var baseKey, out var subKeyPath);

                using RegistryKey key = baseKey.CreateSubKey(subKeyPath, true);
                if (key == null)
                    throw new Exception($"Не удалось создать или открыть ключ: {subKeyPath}");
                key.SetValue(valueName, value, valueKind);
            }
            catch (UnauthorizedAccessException)
            {
                throw new UnauthorizedAccessException($"Недостаточно прав для записи в реестр (ключ защищён системой или нет прав администратора): {keyPath}");
            }
            catch (System.Security.SecurityException)
            {
                throw new UnauthorizedAccessException($"Недостаточно прав для записи в реестр: {keyPath}");
            }
            catch (Exception ex)
            {
                throw new Exception($"Ошибка записи в реестр ({keyPath}\\{valueName}): {ex.Message}");
            }
        }

        private void DeleteRegistryValue(string keyPath, string valueName)
        {
            if (InterceptRegistry(keyPath, valueName, null, RegistryValueKind.Unknown, delete: true)) return;

            try
            {
                SplitKeyPath(keyPath, out var baseKey, out var subKeyPath);

                using RegistryKey key = baseKey.OpenSubKey(subKeyPath, true);
                key?.DeleteValue(valueName, false);
            }
            catch (UnauthorizedAccessException)
            {
                throw new UnauthorizedAccessException($"Недостаточно прав для удаления значения в реестре: {keyPath}");
            }
            catch (System.Security.SecurityException)
            {
                throw new UnauthorizedAccessException($"Недостаточно прав для удаления значения в реестре: {keyPath}");
            }
            catch (Exception ex)
            {
                throw new Exception($"Ошибка удаления значения в реестре ({keyPath}\\{valueName}): {ex.Message}");
            }
        }

        /// <summary>Удаляет ключ целиком (если он существует).</summary>
        private void DeleteRegistryKeyTree(string keyPath)
        {
            if (IsCapturing) return;

            try
            {
                SplitKeyPath(keyPath, out var baseKey, out var subKeyPath);
                baseKey.DeleteSubKeyTree(subKeyPath, false);
            }
            catch (Exception ex)
            {
                throw new Exception($"Ошибка удаления ключа реестра ({keyPath}): {ex.Message}");
            }
        }

        /// <summary>Записывает значение в КАЖДЫЙ подключ (например, в параметры всех сетевых адаптеров).</summary>
        private void SetValueInAllSubKeys(string parentPath, string valueName, object value, RegistryValueKind kind, string subKeyPrefix = "")
        {
            SplitKeyPath(parentPath, out var baseKey, out var subPath);
            using var parent = baseKey.OpenSubKey(subPath, false);
            if (parent == null)
                throw new Exception($"Ключ не найден: {parentPath}");

            foreach (string name in parent.GetSubKeyNames())
            {
                if (subKeyPrefix.Length > 0 && !name.StartsWith(subKeyPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (InterceptRegistry(parentPath + "\\" + name, valueName, value, kind, delete: false)) continue;

                using var child = baseKey.OpenSubKey(subPath + "\\" + name, true);
                child?.SetValue(valueName, value, kind);
            }
        }

        private void DeleteValueInAllSubKeys(string parentPath, string valueName, string subKeyPrefix = "")
        {
            SplitKeyPath(parentPath, out var baseKey, out var subPath);
            using var parent = baseKey.OpenSubKey(subPath, false);
            if (parent == null) return;

            foreach (string name in parent.GetSubKeyNames())
            {
                if (subKeyPrefix.Length > 0 && !name.StartsWith(subKeyPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (InterceptRegistry(parentPath + "\\" + name, valueName, null, RegistryValueKind.Unknown, delete: true)) continue;

                using var child = baseKey.OpenSubKey(subPath + "\\" + name, true);
                child?.DeleteValue(valueName, false);
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // УВЕДОМЛЕНИЕ СИСТЕМЫ ОБ ИЗМЕНЕНИЯХ
        // ═══════════════════════════════════════════════════════════════

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
            uint flags, uint timeout, out UIntPtr result);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        /// <summary>
        /// Сообщает запущенным программам и Проводнику, что настройки изменились
        /// (тема, переменные окружения, политики) — без перезапуска Проводника.
        /// </summary>
        public static void NotifySystemSettingsChanged()
        {
            const uint WM_SETTINGCHANGE = 0x001A;
            const uint SMTO_ABORTIFHUNG = 0x0002;
            var broadcast = new IntPtr(0xFFFF);

            foreach (string area in new[] { "ImmersiveColorSet", "Environment", "Policy" })
            {
                try { SendMessageTimeout(broadcast, WM_SETTINGCHANGE, UIntPtr.Zero, area, SMTO_ABORTIFHUNG, 1500, out _); }
                catch { }
            }

            try { SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); }
            catch { }
        }

        private static bool PowerSchemeExists(string guid)
        {
            if (IsCapturing) return false;

            var result = RunProcess("powercfg", "/list");
            return result.Output.IndexOf(guid, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

        /// <summary>Объём установленной физической памяти (а не лимит, доступный сборщику мусора .NET).</summary>
        private static long GetTotalPhysicalMemoryMb()
        {
            try
            {
                var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref status))
                    return (long)(status.ullTotalPhys / (1024 * 1024));
            }
            catch { }
            return 8192;
        }

        /// <summary>Системный диск (обычно «C:»).</summary>
        private static string SystemDrive
            => (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\');

        private static string TempFolderPath => SystemDrive + @"\Temp";

        /// <summary>Создаёт папку; в пробном прогоне ничего не делает.</summary>
        private static void EnsureDirectory(string path)
        {
            if (IsCapturing) return;
            System.IO.Directory.CreateDirectory(path);
        }
    }
}
