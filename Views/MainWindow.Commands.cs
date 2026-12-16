using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsTweaks
{
    public partial class MainWindow
    {
        private bool isBusy;
        private bool restorePointCreatedThisSession;

        private async void ApplyChanges_Click(object sender, RoutedEventArgs e)
        {
            if (isBusy) return;

            // Собираем все твики, которые включены (галочка стоит), но ещё не применены
            var tweaksToApply = tweakEngine.GetEnabledButNotAppliedTweaks();

            if (tweaksToApply.Count == 0)
            {
                ThemedDialog.Show("Нет твиков для применения.\n\n" +
                    "Поставьте галочки напротив твиков, которые хотите применить,\n" +
                    "затем нажмите эту кнопку.",
                    "Информация", DialogIcon.Info, this);
                return;
            }

            bool confirmed = ThemedDialog.Confirm(
                $"Будет применено твиков: {tweaksToApply.Count}\n\n{BuildTweakList(tweaksToApply)}",
                "Подтверждение", DialogIcon.Question, this);
            if (!confirmed) return;

            // Отдельное предупреждение для твиков с высоким риском
            var risky = tweaksToApply.Where(k => TweakUi.Get(k)?.Risk == TweakRisk.Risky).ToList();
            if (risky.Count > 0 && !ThemedDialog.Confirm(
                    "⛔ Среди выбранных есть твики с высоким риском:\n\n" + BuildTweakList(risky) +
                    "\n\nОни могут ослабить защиту системы или нарушить её работу. " +
                    "Настоятельно рекомендуется точка восстановления.\n\nПродолжить?",
                    "Высокий риск", DialogIcon.Warning, this))
                return;

            isBusy = true;
            try
            {
                // Предлагаем точку восстановления — один раз за сеанс
                if (!restorePointCreatedThisSession &&
                    ThemedDialog.Confirm(
                        "Создать точку восстановления перед применением?\n\n" +
                        "Это займёт несколько секунд и позволит откатить систему, если что-то пойдёт не так.",
                        "Точка восстановления", DialogIcon.Question, this))
                {
                    bool created = await CreateRestorePointAsync(showSuccessDialog: false);
                    if (!created && !ThemedDialog.Confirm(
                            "Точку восстановления создать не удалось.\n\nПродолжить без неё?",
                            "Продолжить?", DialogIcon.Warning, this))
                        return;
                }

                StatusText.Text = $"⏳ Применение {tweaksToApply.Count} твиков...";

                try
                {
                    await tweakEngine.ApplySelectedTweaksAsync(tweaksToApply);
                    ShowOperationResult(isRevert: false, requested: tweaksToApply.Count);
                }
                catch (Exception ex)
                {
                    StatusText.Text = "❌ Ошибка при применении изменений";
                    ThemedDialog.Show($"Произошла ошибка:\n{ex.Message}", "Ошибка", DialogIcon.Error, this);
                }

                RefreshAllCheckboxes();
            }
            finally
            {
                isBusy = false;
            }
        }

        private async void CreateRestorePoint_Click(object sender, RoutedEventArgs e)
        {
            if (isBusy) return;

            isBusy = true;
            try { await CreateRestorePointAsync(showSuccessDialog: true); }
            finally { isBusy = false; }
        }

        /// <summary>Создание точки восстановления в фоне — окно не «зависает» на время работы PowerShell.</summary>
        private async Task<bool> CreateRestorePointAsync(bool showSuccessDialog)
        {
            StatusText.Text = "⏳ Создание точки восстановления...";

            try
            {
                await Task.Run(() => tweakEngine.CreateRestorePoint("WindowsTweaks - Перед изменениями"));

                restorePointCreatedThisSession = true;
                StatusText.Text = "✅ Точка восстановления создана";

                if (showSuccessDialog)
                    ThemedDialog.Show("Точка восстановления системы успешно создана!", "Успешно", DialogIcon.Success, this);
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ Ошибка создания точки восстановления";
                ThemedDialog.Show(
                    $"Не удалось создать точку восстановления:\n{ex.Message}\n\n" +
                    "Проверьте, что защита системы включена для диска C: " +
                    "(Свойства системы → Защита системы).",
                    "Ошибка", DialogIcon.Error, this);
                return false;
            }
        }

        private string BuildTweakList(System.Collections.Generic.IEnumerable<string> keys, int max = 12)
        {
            var names = keys.Select(k => "• " + RiskPrefix(k) + tweakEngine.GetDescription(k)).ToList();
            if (names.Count > max)
            {
                int rest = names.Count - max;
                names = names.Take(max).ToList();
                names.Add($"… и ещё {rest}");
            }
            return string.Join("\n", names);
        }

        /// <summary>Показывает РЕАЛЬНЫЙ итог операции: что выполнено, что нет и почему.</summary>
        private void ShowOperationResult(bool isRevert, int requested)
        {
            var succeeded = tweakEngine.GetLastSucceeded();
            var failures  = tweakEngine.GetLastFailures();
            string verb   = isRevert ? "отменено" : "применено";

            var message = new System.Text.StringBuilder();
            if (succeeded.Count > 0)
                message.AppendLine($"Успешно {verb}: {succeeded.Count} из {requested}");

            if (failures.Count > 0)
            {
                if (message.Length > 0) message.AppendLine();
                message.AppendLine($"Не удалось: {failures.Count}");
                foreach (var failure in failures.Take(8))
                    message.AppendLine("• " + failure);
                if (failures.Count > 8)
                    message.AppendLine($"… и ещё {failures.Count - 8} (подробности — в папке Logs)");
                message.AppendLine();
                message.AppendLine("Изменения неудавшихся твиков могли быть применены частично.");
            }

            if (succeeded.Count > 0 && tweakEngine.LastOperationNeedsRestart)
            {
                message.AppendLine();
                message.AppendLine("Для части изменений нужна перезагрузка (или перезапуск Проводника).");
            }

            string title;
            DialogIcon icon;
            if (failures.Count == 0)            { title = isRevert ? "Твики отменены" : "Изменения применены"; icon = DialogIcon.Success; StatusText.Text = $"✅ Успешно {verb}: {succeeded.Count}"; }
            else if (succeeded.Count == 0)      { title = "Ошибка";                                             icon = DialogIcon.Error;   StatusText.Text = $"❌ Не удалось выполнить ни одного твика"; }
            else                                { title = "Выполнено частично";                                 icon = DialogIcon.Warning; StatusText.Text = $"⚠ {verb}: {succeeded.Count}, ошибок: {failures.Count}"; }

            ThemedDialog.Show(message.ToString().TrimEnd(), title, icon, this);
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            ThemedDialog.Show(
                "ИНСТРУКЦИЯ ПО ИСПОЛЬЗОВАНИЮ:\n\n" +
                "1. Выберите категорию настроек в левом меню\n" +
                "   (Производительность, Конфиденциальность и т.д.)\n\n" +
                "2. Отметьте нужные твики галочками\n" +
                "   Ожидайте применения через кнопку «Применить»\n\n" +
                "3. Для отмены — снимите галочку и нажмите «Отменить»\n\n" +
                "⚠ ВАЖНЫЕ РЕКОМЕНДАЦИИ:\n\n" +
                "• Создавайте точку восстановления перед изменениями!\n" +
                "• Некоторые изменения требуют перезагрузки\n" +
                "• Значки ⚠ и ⛔ у твика — степень риска, читайте подсказку\n\n" +
                "ПОИСК, ПРЕСЕТЫ, ПРОФИЛИ:\n" +
                "• Поле поиска ищет по всем разделам сразу\n" +
                "• Пресеты отмечают готовый набор твиков\n" +
                "• Профиль .json можно применить без окна:\n" +
                "  WindowsTweaks.exe --apply профиль.json --silent\n\n" +
                "Раздел «Администрирование» позволяет добавить системные\n" +
                "утилиты в контекстные меню «Этот компьютер» и Рабочего стола.\n\n" +
                "Разработчик: Виталий Николаевич (vitalikkontr)",
                "Справка — WindowsTweaks Pro",
                DialogIcon.Info, this);
        }

        private void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            string version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "3.1.2.0";

            ThemedDialog.Show(
                $"WindowsTweaks Pro Edition v{version}\n\n" +
                "Профессиональный инструмент для оптимизации\n" +
                "и настройки операционной системы Windows.\n\n" +
                "ОСНОВНЫЕ ВОЗМОЖНОСТИ:\n" +
                "• 100+ твиков для оптимизации системы\n" +
                "• Оптимизация производительности и питания\n" +
                "• Настройка конфиденциальности\n" +
                "• Управление службами Windows\n" +
                "• Мгновенное применение и отмена твиков\n" +
                "• Контекстные меню «Этот компьютер» и Рабочего стола\n\n" +
                "НОВОЕ В v3.1.2.0:\n" +
                "• +16 новых твиков (игры, приватность, сеть, UI)\n" +
                "• Отложенный запуск служб\n" +
                "• Восстановление CMD в контекстном меню\n" +
                "• Подсказки для каждого твика\n" +
                "• Поиск, фильтры, пресеты, профили и режим командной строки\n" +
                "• Откат к исходным значениям и проверка состояния твиков\n\n" +
                "Разработчик: Виталий Николаевич (vitalikkontr)\n" +
                $"Версия: {version}  |  © 2027 WindowsTweaks Pro",
                "О программе WindowsTweaks Pro",
                DialogIcon.Info, this);
        }

        // ═══════════════════════════════════════════════════════════════════
        // УТИЛИТЫ
        // ═══════════════════════════════════════════════════════════════════

        private void CleanupDisk() => StartProcess("cleanmgr.exe");
        private void OpenTaskManager() => StartProcess("taskmgr.exe");
        private void OpenSystemInfo() => StartProcess("msinfo32.exe");
        private void OpenRegistryEditor() => StartProcess("regedit.exe");
        private void OpenPowerConfig() => StartProcess("powercfg.cpl");
        private void OpenServices() => StartMmc("services.msc");
        private void OpenDiskManagement() => StartMmc("diskmgmt.msc");
        private void OpenNetworkConnections() => StartProcess("ncpa.cpl");

        private void BackupDrivers()
        {
            try
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string backupFolder = System.IO.Path.Combine(desktopPath, "DriverBackup");

                if (!System.IO.Directory.Exists(backupFolder))
                    System.IO.Directory.CreateDirectory(backupFolder);

                string installBatPath = System.IO.Path.Combine(backupFolder, "Install-all-drivers.bat");
                string installBatContent = "@echo off\r\npnputil /add-driver *.inf /install /subdirs\r\necho.\r\necho Finished.\r\necho.\r\necho Reboot after pressing button.\r\necho.\r\nshutdown /r /t 3\r\n";
                System.IO.File.WriteAllText(installBatPath, installBatContent);

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c dism /online /export-driver /destination:\"{backupFolder}\"",
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Normal
                };

                var process = System.Diagnostics.Process.Start(psi);

                if (process != null)
                {
                    StatusText.Text = "⏳ Резервное копирование драйверов... Дождитесь завершения.";

                    System.Threading.Tasks.Task.Run(() =>
                    {
                        process.WaitForExit();

                        Dispatcher.Invoke(() =>
                        {
                            if (process.ExitCode == 0)
                            {
                                StatusText.Text = $"✅ Драйверы скопированы на Рабочий стол в папку DriverBackup";
                                ThemedDialog.Show(
                                    $"Резервное копирование драйверов завершено!\n\n" +
                                    $"Папка: {backupFolder}\n\n" +
                                    $"Для восстановления драйверов запустите:\n" +
                                    $"Install-all-drivers.bat", "Успешно", DialogIcon.Info, this);

                                System.Diagnostics.Process.Start("explorer.exe", backupFolder);
                            }
                            else
                            {
                                StatusText.Text = "❌ Ошибка при создании резервной копии драйверов";
                                ThemedDialog.Show(
                                    "Не удалось создать резервную копию драйверов.\n\n" +
                                    "Убедитесь что:\n" +
                                    "• Вы запустили программу с правами администратора\n" +
                                    "• Достаточно места на диске", "Ошибка", DialogIcon.Error, this);
                            }
                        });
                    });
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                StatusText.Text = "❌ Требуются права администратора для резервного копирования драйверов";
                ThemedDialog.Show(
                    "Для резервного копирования драйверов требуются права администратора.\n\nПодтвердите запрос UAC.", "Требуются права администратора", DialogIcon.Warning, this);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ Ошибка при резервном копировании драйверов";
                ThemedDialog.Show($"Произошла ошибка:\n{ex.Message}", "Ошибка", DialogIcon.Error, this);
            }
        }

        private void StartProcess(string fileName, string arguments = "")
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
                StatusText.Text = $"✅ Запущено: {fileName}";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"❌ Ошибка запуска: {fileName}";
                ThemedDialog.Show($"Не удалось открыть: {ex.Message}", "Ошибка", DialogIcon.Error, this);
            }
        }

        private void StartMmc(string snapin)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "mmc.exe",
                    Arguments = snapin,
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
                StatusText.Text = $"✅ Запущено: {snapin}";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"❌ Ошибка запуска: {snapin}";
                ThemedDialog.Show($"Не удалось открыть: {ex.Message}", "Ошибка", DialogIcon.Error, this);
            }
        }

        // ═══════════════════════════════════════════════════════════════════
        // АДМИНИСТРАТИВНЫЕ ИНСТРУМЕНТЫ
        // ═══════════════════════════════════════════════════════════════════

        private void OpenAdministration() => StartProcess("control", "admintools");

        private void OpenSafeMode()
        {
            bool result = ThemedDialog.Confirm("Вы хотите перезагрузить компьютер в безопасном режиме?\n\n" +
                "Компьютер будет перезагружен через 5 секунд — сохраните открытые документы.\n" +
                "При следующем запуске откроется меню выбора режима загрузки.",
                "Безопасный режим", DialogIcon.Question, this);
            if (result)
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "shutdown",
                        Arguments = "/r /o /t 5",   // без /f: программы с несохранёнными данными не закрываются принудительно
                        Verb = "runas",
                        UseShellExecute = true
                    };
                    System.Diagnostics.Process.Start(psi);
                }
                catch (Exception ex)
                {
                    ThemedDialog.Show($"Не удалось перезагрузить: {ex.Message}", "Ошибка", DialogIcon.Error, this);
                }
            }
        }

        private void OpenDeviceManager() => StartMmc("devmgmt.msc");
        private void OpenControlPanel() => StartProcess("control");
        private void OpenProgramsAndFeatures() => StartProcess("appwiz.cpl");

        private void OpenGroupPolicy()
        {
            // mmc.exe сам не бросает исключение, если оснастки нет, — проверяем файл заранее
            if (System.IO.File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "gpedit.msc")))
            {
                StartMmc("gpedit.msc");
            }
            else
            {
                ThemedDialog.Show("Редактор групповой политики недоступен в данной версии Windows.\n\n" +
                    "Он доступен только в Pro, Enterprise и Education версиях Windows.",
                    "Недоступно", DialogIcon.Info, this);
            }
        }

        private void OpenComputerManagement() => StartMmc("compmgmt.msc");
        private void OpenResourceMonitor() => StartProcess("resmon.exe");
        private void OpenEventViewer() => StartMmc("eventvwr.msc");

        // ═══════════════════════════════════════════════════════════════════
        // ОБРАБОТЧИКИ КОНТЕКСТНОГО МЕНЮ "ЭТОТ КОМПЬЮТЕР"
        // ═══════════════════════════════════════════════════════════════════


        private async void RevertChanges_Click(object sender, RoutedEventArgs e)
        {
            if (isBusy) return;

            // Отменяем только те твики, которые ПРИМЕНЕНЫ, но галочка с них СНЯТА
            var tweaksToRevert = tweakEngine.GetAppliedButDisabledTweaks();

            if (tweaksToRevert.Count == 0)
            {
                ThemedDialog.Show("Нет твиков для отмены.\n\n" +
                    "Снимите галочки с тех твиков, которые хотите отменить,\n" +
                    "затем нажмите эту кнопку.",
                    "Информация", DialogIcon.Info, this);
                return;
            }

            bool result = ThemedDialog.Confirm($"⚠️ Будет отменено твиков: {tweaksToRevert.Count}\n\n" +
                $"{BuildTweakList(tweaksToRevert)}\n\n" +
                "Твики с установленными галочками останутся активными.\n" +
                "Некоторые изменения могут потребовать перезагрузки.",
                "Подтверждение отмены твиков", DialogIcon.Question, this);
            if (!result) return;

            isBusy = true;
            try
            {
                StatusText.Text = $"⏳ Отмена {tweaksToRevert.Count} твиков...";

                try
                {
                    await tweakEngine.RevertSelectedTweaksAsync(tweaksToRevert);
                    ShowOperationResult(isRevert: true, requested: tweaksToRevert.Count);
                }
                catch (Exception ex)
                {
                    StatusText.Text = "❌ Ошибка при отмене твиков";
                    ThemedDialog.Show(
                        $"{ex.Message}\n\n" +
                        "Попробуйте запустить программу\n" +
                        "от имени администратора.", "Ошибка при отмене", DialogIcon.Error, this);
                }

                RefreshAllCheckboxes();
            }
            finally
            {
                isBusy = false;
            }
        }

        private void RefreshAllCheckboxes()
        {
            try
            {
                if (NavigationList.SelectedIndex >= 0 && contentLoaders.ContainsKey(NavigationList.SelectedIndex))
                    contentLoaders[NavigationList.SelectedIndex]();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ошибка обновления: {ex.Message}");
            }
        }
    }
}
