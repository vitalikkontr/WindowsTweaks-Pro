using System;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsTweaks
{
    public partial class App : Application
    {
        private System.Threading.Mutex singleInstanceMutex;
        private bool ownsMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Режим командной строки (--apply, --revert, --status...): окно не создаётся, результат — в коде выхода
            if (TweakCli.IsCliRequest(e.Args))
            {
                singleInstanceMutex = new System.Threading.Mutex(true, @"Global\WindowsTweaksPro_SingleInstance", out ownsMutex);
                int exitCode = ownsMutex ? TweakCli.Run(e.Args) : 4;
                if (ownsMutex)
                {
                    try { singleInstanceMutex.ReleaseMutex(); } catch { }
                }
                Environment.Exit(exitCode);
                return;
            }

            base.OnStartup(e);

            // Два экземпляра одновременно портили бы общий файл состояния и применяли бы твики наперегонки
            singleInstanceMutex = new System.Threading.Mutex(true, @"Global\WindowsTweaksPro_SingleInstance", out ownsMutex);
            if (!ownsMutex)
            {
                MessageBox.Show("WindowsTweaks Pro уже запущена.", "WindowsTweaks Pro",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            TaskScheduler.UnobservedTaskException += (s, ev) => { LogException(ev.Exception); ev.SetObserved(); };

            if (!TweakEngine.IsAdministrator())
            {
                MessageBox.Show(
                    "Программа запущена без прав администратора.\n\n" +
                    "Большинство твиков (службы, реестр HKLM, powercfg) не сработают.\n" +
                    "Закройте программу и запустите её от имени администратора.",
                    "Нет прав администратора", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            ShowWelcomeMessage();
        }

        private void ShowWelcomeMessage()
        {
            bool isFirstRun = !System.IO.File.Exists(
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "WindowsTweaks",
                    "first_run.flag"
                )
            );

            if (isFirstRun)
            {
                // Сначала создаём флаг — независимо от ответа пользователя
                try
                {
                    string appDataPath = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "WindowsTweaks"
                    );
                    System.IO.Directory.CreateDirectory(appDataPath);
                    System.IO.File.WriteAllText(
                        System.IO.Path.Combine(appDataPath, "first_run.flag"),
                        DateTime.Now.ToString()
                    );
                }
                catch { }

                MessageBox.Show(
                    "Добро пожаловать в WindowsTweaks Pro!\n\n" +
                    "ВАЖНАЯ ИНФОРМАЦИЯ:\n\n" +
                    "✓  Программа запускается с правами администратора\n" +
                    "   для корректной работы всех функций\n\n" +
                    "✓  Все изменения применяются напрямую к системе Windows\n\n" +
                    "✓  Рекомендуется создать точку восстановления\n" +
                    "   перед применением твиков\n\n" +
                    "Разработчик: Виталий Николаевич (vitalikkontr)",
                    "WindowsTweaks Pro — Первый запуск",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception exception)
            {
                LogException(exception);
                MessageBox.Show(
                    $"Произошла критическая ошибка:\n\n{exception.Message}\n\n" +
                    "Приложение будет закрыто. Информация сохранена в лог-файл.",
                    "Критическая ошибка",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            LogException(e.Exception);
            MessageBox.Show(
                $"Произошла ошибка:\n\n{e.Exception.Message}\n\n" +
                "Информация сохранена в лог-файл.",
                "Ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            e.Handled = true;
        }

        private void LogException(Exception exception)
        {
            try
            {
                string logPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "WindowsTweaks",
                    "Logs"
                );
                System.IO.Directory.CreateDirectory(logPath);

                string logFile = System.IO.Path.Combine(
                    logPath,
                    $"error_{DateTime.Now:yyyyMMdd}.log"
                );

                string separator = new string('=', 60);
                string logEntry = $"\n{separator}\n" +
                                  $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n" +
                                  $"Ошибка: {exception.Message}\n" +
                                  $"StackTrace:\n{exception.StackTrace}\n" +
                                  $"{separator}\n";

                System.IO.File.AppendAllText(logFile, logEntry);
            }
            catch { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (ownsMutex) singleInstanceMutex?.ReleaseMutex(); } catch { }
            singleInstanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
