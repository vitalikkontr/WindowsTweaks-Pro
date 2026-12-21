using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace WindowsTweaks
{
    internal enum TweakRisk { Safe, Caution, Risky }

    /// <summary>Описание твика для интерфейса: единый источник названий, подсказок, секций, рисков и тегов поиска.</summary>
    internal sealed class TweakUiEntry
    {
        public int Page;                 // 0..5 — страница, на которой показывается твик
        public string Section;           // заголовок группы (только у первого твика группы), иначе null
        public string Key;               // ключ в каталоге движка (TweakCatalog)
        public string Title;
        public string Description;
        public TweakRisk Risk;
        public int MinBuild;             // минимальная сборка Windows (0 — любая; Windows 11 = 22000)
        public string Tags;              // слова для поиска
    }

    internal sealed class TweakPreset
    {
        public readonly string Id, Name, Description;
        public readonly string[] Keys;
        public TweakPreset(string id, string name, string description, string[] keys)
        { Id = id; Name = name; Description = description; Keys = keys; }
    }

    /// <summary>
    /// Таблица твиков для интерфейса и командной строки. Файл создаётся вместе с каталогом:
    /// чтобы добавить твик, добавьте его в TweakCatalog (логика) и сюда одной строкой E(...) (как показывать).
    /// </summary>
    internal static class TweakUi
    {
        public static readonly string[] PageNames = { "Производительность", "Конфиденциальность", "Сеть", "Внешний вид", "Службы", "Администрирование", "Утилиты" };

        public static readonly string[] PageTitles =
        {
            "⚡ Оптимизация производительности",
            "🔒 Конфиденциальность и телеметрия",
            "🌐 Сетевые настройки",
            "🎨 Внешний вид и персонализация",
            "⚙️ Управление службами Windows",
            "👨‍💼 Администрирование",
            "🛠️ Системные утилиты"
        };

        public static readonly string[] PageStatuses =
        {
            "Производительность: готов к настройке",
            "Конфиденциальность: готов к настройке",
            "Сеть: готов к настройке",
            "Внешний вид: готов к настройке",
            "Службы: готов к настройке",
            "Администрирование: выберите инструмент",
            "Утилиты: выберите действие"
        };

        private static TweakUiEntry E(int page, string section, string key, string title, string description,
            TweakRisk risk, int minBuild, string tags)
            => new TweakUiEntry { Page = page, Section = section, Key = key, Title = title, Description = description,
                                  Risk = risk, MinBuild = minBuild, Tags = tags };

        public static readonly IReadOnlyList<TweakUiEntry> All = new List<TweakUiEntry>
        {
                E(0, null, "DisableVisualEffects", "Отключить визуальные эффекты Windows",
                  "Отключает анимации и эффекты Aero — ускоряет отзывчивость системы",
                  TweakRisk.Safe, 0, "анимации быстродействие"),
                E(0, null, "DisableSearchIndexing", "Отключить индексирование поиска",
                  "Снижает нагрузку на диск, отключая службу WSearch",
                  TweakRisk.Safe, 0, ""),
                E(0, null, "DisableSuperfetch", "Отключить SuperFetch/Prefetch",
                  "Освобождает ОЗУ, отключая предварительную загрузку приложений (SysMain)",
                  TweakRisk.Caution, 0, "sysmain ssd prefetch"),
                E(0, null, "OptimizePageFile", "Оптимизировать файл подкачки",
                  "Фиксированный pagefile.sys по объёму ОЗУ (4–16 ГБ начальный, 8–32 ГБ максимум). Требуется перезагрузка. Отмена возвращает автоматическое управление",
                  TweakRisk.Caution, 0, "ram озу pagefile подкачка photoshop adobe рендер"),
                E(0, null, "DisableHibernation", "Отключить спящий режим (hiberfil.sys)",
                  "Удаляет файл гибернации и освобождает место на диске (= объём ОЗУ)",
                  TweakRisk.Safe, 0, "hiberfil диск место гибернация"),
                E(0, null, "DisableScheduledDefrag", "Отключить дефрагментацию по расписанию",
                  "Рекомендуется для SSD — плановая дефрагментация не нужна",
                  TweakRisk.Caution, 0, "ssd hdd оптимизация дисков"),
                E(0, null, "IncreaseDNSCache", "Увеличить кэш DNS",
                  "Ускоряет разрешение доменных имён за счёт большего кэша",
                  TweakRisk.Safe, 0, ""),
                E(0, null, "DisableDefender", "Отключить Windows Defender (требует осторожности!)",
                  "Отключает встроенный антивирус — только если есть сторонний! Сначала выключите «Защиту от подделки» в Безопасности Windows, иначе Windows отклонит изменение",
                  TweakRisk.Risky, 0, "антивирус defender защита"),
                E(0, null, "DisableStartupDelay", "Отключить задержку запуска программ при старте",
                  "Убирает 10-секундную задержку перед запуском программ автозагрузки",
                  TweakRisk.Safe, 0, ""),
                E(0, null, "DisableBackgroundApps", "Отключить фоновые приложения",
                  "Запрещает UWP-приложениям работать в фоне",
                  TweakRisk.Safe, 0, "память фон ресурсы"),
                E(0, null, "DisableGameBar", "Отключить Xbox Game Bar",
                  "Отключает Game DVR и оверлей Game Bar — снижает нагрузку при играх",
                  TweakRisk.Safe, 0, "xbox игры запись"),
                E(0, null, "DisableTransparency", "Отключить прозрачность интерфейса",
                  "Отключает эффект Acrylic/Blur — немного ускоряет интерфейс",
                  TweakRisk.Safe, 0, ""),
                E(0, "⏱️ Загрузка и питание", "DelayedServicesStart", "Отложенный запуск служб",
                  "DiagTrack, Spooler и SysMain переводятся в режим delayed-auto — стартуют после загрузки рабочего стола",
                  TweakRisk.Caution, 0, ""),
                E(0, null, "DisableReservedStorage", "Отключение зарезервированного хранилища",
                  "Windows резервирует несколько ГБ под обновления — отключается через DISM (Windows 10 1903+)",
                  TweakRisk.Caution, 18362, ""),
                E(0, null, "EnableUltimatePowerPlan", "Включить скрытую схему питания (макс. производительность)",
                  "Активирует схему Ultimate Performance — процессор работает без ограничений частоты",
                  TweakRisk.Safe, 0, "производительность питание схема"),
                E(0, null, "DisableScreenOff", "Отключить автоотключение экрана",
                  "Экран не будет выключаться при бездействии (только при питании от сети)",
                  TweakRisk.Safe, 0, ""),
                E(0, null, "DisableDiskSleep", "Отключить автоотключение дисков",
                  "Предотвращает «засыпание» дисков: меньше износа от частых включений/отключений",
                  TweakRisk.Safe, 0, ""),
                E(0, null, "MoveTempFolder", "Перенести папку Temp в C:\\Temp",
                  "Переносит папку временных файлов в корень диска C:. Требуется перезагрузка!",
                  TweakRisk.Caution, 0, "temp временные файлы"),
                E(0, "🎮 Игровые и системные оптимизации", "EnableHAGS", "Аппаратное ускорение GPU (HAGS)",
                  "Позволяет GPU самостоятельно управлять своей очередью задач — снижает задержку в играх (Win10 2004+, требует актуального драйвера)",
                  TweakRisk.Caution, 19041, "fps видеокарта gpu"),
                E(0, null, "DisableHPET", "Не форсировать HPET (сброс useplatformclock)",
                  "Удаляет принудительное использование HPET из загрузчика. Если параметра нет — ничего не меняется. Полное отключение HPET делается в BIOS/Диспетчере устройств",
                  TweakRisk.Safe, 0, "таймер задержка"),
                E(0, null, "EnableTRIM", "Принудительно включить TRIM для SSD",
                  "TRIM сообщает SSD какие блоки можно очистить. Отмена TRIM не отключает — он должен оставаться включённым",
                  TweakRisk.Safe, 0, "ssd накопитель"),
                E(0, null, "DisableMouseAcceleration", "Отключить ускорение мыши (линейный ввод)",
                  "Убирает 'усиление' курсора при быстром движении — важно для точного прицеливания в играх и графических редакторах",
                  TweakRisk.Safe, 0, "мышь точность игры прицел"),
                E(0, null, "SetHighCpuPriority", "Приоритет CPU для активного приложения",
                  "Win32PrioritySeparation=38: активное окно получает максимальный квант времени процессора — быстрее реагирует на ввод",
                  TweakRisk.Safe, 0, "cpu приоритет планировщик"),
                E(0, "🚀 Дополнительная оптимизация", "DisableFastStartup", "Отключить быстрый запуск (Fast Startup)",
                  "Полное выключение вместо гибридного: устраняет «залипшие» драйверы и состояния после выключения, нужно для двойной загрузки. Не зависит от гибернации.",
                  TweakRisk.Safe, 0, "fast startup гибридная загрузка выключение"),
                E(0, null, "DisablePowerThrottling", "Отключить Power Throttling (урезание фоновых процессов)",
                  "Windows не будет занижать частоту CPU для фоновых процессов — полезно для рендера и экспорта в фоне. На ноутбуке от батареи расход вырастет.",
                  TweakRisk.Caution, 15063, "рендер cpu троттлинг производительность фон"),
                E(0, null, "EnableLongPaths", "Разрешить длинные пути (более 260 символов)",
                  "Снимает ограничение MAX_PATH для приложений, которые это поддерживают: проекты, кэш рендеров, node_modules.",
                  TweakRisk.Safe, 0, "путь max_path длинные имена"),
                E(0, null, "DisableNtfsLastAccess", "Не обновлять время последнего доступа к файлам (NTFS)",
                  "Меньше записей на диск при чтении файлов. Вступает в силу после перезагрузки.",
                  TweakRisk.Safe, 0, "ntfs ssd запись диск lastaccess"),
                E(0, null, "FastShutdown", "Быстрое завершение работы и зависших программ",
                  "Сокращает ожидание закрытия программ и служб до 2 секунд и закрывает зависшие приложения автоматически. Несохранённые данные в зависших окнах могут быть потеряны.",
                  TweakRisk.Caution, 0, "выключение завершение зависшие"),
                E(0, null, "FastMenus", "Убрать задержку появления меню",
                  "MenuShowDelay = 0: подменю открываются мгновенно.",
                  TweakRisk.Safe, 0, "меню задержка отзывчивость"),
                E(0, null, "MultimediaScheduler", "Приоритет мультимедиа-задач (аудио/видео)",
                  "SystemResponsiveness = 10 и отключение сетевого троттлинга мультимедиа: меньше фоновых помех при работе со звуком и видео. Эффект небольшой.",
                  TweakRisk.Safe, 0, "звук видео аудио adobe планировщик мультимедиа"),
                E(1, null, "DisableTelemetry", "Отключить телеметрию Windows",
                  "Запрещает сбор и отправку данных о работе системы в Microsoft",
                  TweakRisk.Safe, 0, "телеметрия диагностика слежка privacy"),
                E(1, null, "DisableStartMenuAds", "Отключить рекламу в меню Пуск",
                  "Убирает рекламные предложения из меню Пуск",
                  TweakRisk.Safe, 0, "реклама пуск"),
                E(1, null, "DisableCortana", "Отключить Cortana",
                  "Полностью отключает голосового помощника Cortana",
                  TweakRisk.Safe, 0, "голосовой помощник"),
                E(1, null, "DisableLocationTracking", "Отключить отслеживание местоположения",
                  "Запрещает приложениям определять ваше местоположение",
                  TweakRisk.Safe, 0, "геолокация gps слежка"),
                E(1, null, "DisableWindowsTips", "Отключить советы Windows",
                  "Убирает всплывающие подсказки и советы от Microsoft",
                  TweakRisk.Safe, 0, ""),
                E(1, null, "DisableAdvertisingID", "Отключить рекламный ID",
                  "Отключает персональный идентификатор для таргетированной рекламы",
                  TweakRisk.Safe, 0, ""),
                E(1, null, "BlockDiagnosticData", "Блокировать сбор диагностических данных",
                  "Устанавливает минимальный уровень сбора диагностики (политика)",
                  TweakRisk.Safe, 0, "телеметрия диагностика сбор данных"),
                E(1, null, "DisableCloudSync", "Отключить облачную синхронизацию",
                  "Прекращает синхронизацию настроек Windows через OneDrive/аккаунт",
                  TweakRisk.Caution, 0, ""),
                E(1, null, "DisableActivityHistory", "Отключить историю действий",
                  "Запрещает Timeline — историю открытых документов и сайтов",
                  TweakRisk.Safe, 0, "история действий timeline слежка"),
                E(1, null, "DisableWebSearch", "Отключить веб-поиск в меню Пуск",
                  "Убирает поиск в интернете из строки поиска Windows",
                  TweakRisk.Safe, 0, "bing поиск пуск"),
                E(1, null, "DisableAppSuggestions", "Отключить предложения приложений",
                  "Запрещает Windows автоматически устанавливать рекомендованные приложения",
                  TweakRisk.Safe, 0, ""),
                E(1, "🔇 Уведомления и звук", "DisableGameModeNotifications", "Отключить уведомления игрового режима",
                  "Windows уведомляет о включении игрового режима — этот твик убирает лишние уведомления",
                  TweakRisk.Safe, 0, ""),
                E(1, null, "MinimizeSystemReports", "Минимизация системных отчётов",
                  "Уменьшает объём и количество отчётов об ошибках — снижает нагрузку на HDD/SSD",
                  TweakRisk.Safe, 0, "телеметрия отчёты"),
                E(1, null, "DisableAudioDucking", "Отключить автоприглушение звука при микрофоне",
                  "Windows автоматически снижает громкость других приложений при работе микрофона — здесь это отключается",
                  TweakRisk.Safe, 0, ""),
                E(1, "🔐 Приватность устройств", "DisableBiometrics", "Отключить службу биометрии (Windows Hello)",
                  "Останавливает WbioSrvc — отпечатки и распознавание лица не работают. Если не используете Windows Hello — безопасно отключить",
                  TweakRisk.Caution, 0, ""),
                E(1, null, "DisableCameraAccess", "Запретить приложениям доступ к камере",
                  "Запрещает всем приложениям (кроме системных) использовать веб-камеру через политику CapabilityAccessManager",
                  TweakRisk.Caution, 0, ""),
                E(1, null, "DisableMicrophoneAccess", "Запретить приложениям доступ к микрофону",
                  "Запрещает всем приложениям (кроме системных) использовать микрофон через политику CapabilityAccessManager",
                  TweakRisk.Caution, 0, ""),
                E(1, null, "ClearRecentOnExit", "Очищать историю последних файлов при выходе",
                  "При каждом выходе из Windows автоматически удаляет список последних открытых документов и папок из меню Пуск и Проводника",
                  TweakRisk.Safe, 0, ""),
                E(1, null, "DisableNotificationCenter", "Отключить Центр уведомлений (Action Center)",
                  "Скрывает иконку и панель уведомлений — уведомления от приложений не накапливаются и не отвлекают",
                  TweakRisk.Caution, 0, ""),
                E(1, "🧹 Реклама, ИИ и телеметрия: дополнительно", "DisableTelemetryTasks", "Отключить задачи телеметрии и dmwappushservice",
                  "Отключает запланированные задачи Compatibility Appraiser, ProgramDataUpdater, Consolidator, UsbCeip и службу dmwappushservice.",
                  TweakRisk.Safe, 0, "телеметрия задачи планировщик слежка"),
                E(1, null, "DisableContentDeliveryExtras", "Полностью отключить рекламные предложения Windows",
                  "Отключает установку рекомендуемых приложений, советы и предложения в Пуске, Параметрах и на экране блокировки (ContentDeliveryManager).",
                  TweakRisk.Safe, 0, "реклама предложения приложения предустановленные"),
                E(1, null, "DisableCopilot", "Отключить Windows Copilot",
                  "Политика TurnOffWindowsCopilot. Действие зависит от сборки: в новых версиях Copilot — отдельное приложение.",
                  TweakRisk.Safe, 22000, "copilot ии помощник"),
                E(1, null, "DisableAIDataAnalysis", "Отключить сохранение снимков и анализ ИИ (Recall)",
                  "Политика DisableAIDataAnalysis: Windows не сохраняет снимки экрана для анализа ИИ. Актуально для сборок 24H2 и новее.",
                  TweakRisk.Safe, 26100, "recall ии снимки экрана"),
                E(1, null, "DisableStartRecommendations", "Убрать рекомендации и недавние файлы из меню Пуск",
                  "Скрывает блок «Рекомендуем» и перестаёт отслеживать открытые документы для Пуска.",
                  TweakRisk.Safe, 22000, "пуск рекомендуемое недавние"),
                E(1, null, "DisableOneDrive", "Отключить OneDrive политикой",
                  "Запрещает синхронизацию файлов OneDrive. Если вы пользуетесь OneDrive, не включайте.",
                  TweakRisk.Caution, 0, "onedrive облако синхронизация"),
                E(2, null, "DisableIPv6", "Отключить IPv6",
                  "Отключает стек IPv6 — полезно если провайдер использует только IPv4",
                  TweakRisk.Caution, 0, "ipv6 сеть"),
                E(2, null, "OptimizeTCPIP", "Оптимизировать TCP/IP",
                  "Автонастройка окна, RSS, RSC, отключение эвристик TCP",
                  TweakRisk.Caution, 0, ""),
                E(2, null, "FlushDNSCache", "Очистить кэш DNS",
                  "Сбрасывает кэш DNS-резолвера (ipconfig /flushdns)",
                  TweakRisk.Safe, 0, ""),
                E(2, null, "ResetNetworkAdapters", "Сбросить сетевые адаптеры",
                  "Выполняет полный сброс winsock и стека IP — помогает при проблемах с сетью",
                  TweakRisk.Caution, 0, ""),
                E(2, null, "DisableMeteredConnection", "Отключить лимитированное подключение",
                  "Ethernet и Wi-Fi по умолчанию — «без лимита». Ключ реестра защищён системой: на ряде сборок запись может быть отклонена",
                  TweakRisk.Caution, 0, ""),
                E(2, null, "OptimizeQoS", "Оптимизировать настройки QoS",
                  "Убирает резервирование 20% пропускной способности для QoS-служб",
                  TweakRisk.Safe, 0, "qos пропускная способность"),
                E(2, null, "DisableNetBIOS", "Отключить NetBIOS через TCP/IP (безопасность)",
                  "Снижает риски атак через NetBIOS — рекомендуется для домашней сети",
                  TweakRisk.Caution, 0, ""),
                E(2, null, "DisableLLMNR", "Отключить LLMNR (безопасность)",
                  "Отключает Link-Local Multicast Name Resolution — защита от LLMNR-спуфинга",
                  TweakRisk.Safe, 0, ""),
                E(2, null, "OptimizeMTU", "Сбросить MTU физических адаптеров до 1500",
                  "Ставит стандартный MTU=1500 на активных физических адаптерах (VPN не трогает). Откат не нужен — 1500 это значение по умолчанию",
                  TweakRisk.Safe, 0, ""),
                E(2, "⚡ Продвинутые сетевые оптимизации", "EnableECN", "Включить ECN (Explicit Congestion Notification)",
                  "ECN позволяет маршрутизаторам сигнализировать о перегрузке без потери пакетов — снижает задержку при нагруженном канале",
                  TweakRisk.Caution, 0, ""),
                E(2, null, "DisableNagle", "Отключить алгоритм Nagle (снижение пинга в играх)",
                  "Nagle объединяет мелкие пакеты для экономии трафика, но добавляет задержку. Отключение снижает пинг в онлайн-играх",
                  TweakRisk.Caution, 0, "пинг игры latency tcp задержка"),
                E(3, null, "EnableDarkTheme", "Включить темную тему",
                  "Переключает интерфейс системы и приложений в тёмный режим",
                  TweakRisk.Safe, 0, "тёмная тема оформление"),
                E(3, null, "ShowFileExtensions", "Показывать расширения файлов",
                  "Отображает .exe, .txt и другие расширения в Проводнике",
                  TweakRisk.Safe, 0, "расширения файлов"),
                E(3, null, "ShowHiddenFiles", "Показывать скрытые файлы",
                  "Делает видимыми системные и скрытые папки/файлы",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "EmptyFolderMenu", "Добавить Пункт <<Удалить содержимое папки>>",
                  "Добавляет в меню папок команду очистки всех файлов и подпапок без удаления самой папки.",
                  TweakRisk.Caution, 0, ""),
                E(3, null, "CopyMoveToMenu", "Добавить пункты «Копировать в» и «Переместить в»",
                  "Добавляет в контекстное меню файлов и папок команды копирования и перемещения в выбранную папку. В Windows 11 они видны в классическом меню («Показать дополнительные параметры»).",
                  TweakRisk.Safe, 0, "копировать переместить контекстное меню правая кнопка проводник copy move"),
                E(3, null, "ClassicContextMenu", "Классическое контекстное меню (Win11)",
                  "Возвращает старое контекстное меню из Windows 10 в Windows 11. Вступает в силу после перезапуска Проводника или перезагрузки",
                  TweakRisk.Safe, 22000, "windows 11 меню правая кнопка"),
                E(3, null, "DisableTaskbarGrouping", "Отключить группировку на панели задач",
                  "Каждое окно показывается отдельной кнопкой без группировки",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "SmallTaskbarIcons", "Мелкие значки на панели задач",
                  "Уменьшает размер иконок на панели задач",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "RemoveTaskbarWidgets", "Убрать виджеты с панели задач (Win11)",
                  "Скрывает кнопку виджетов (погода/новости) с панели задач",
                  TweakRisk.Safe, 22000, ""),
                E(3, null, "ShowFullPath", "Показывать полный путь в заголовке Проводника",
                  "В заголовке окна Проводника отображается полный путь к папке",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "DisableShakeToMinimize", "Отключить встряхивание окна для сворачивания",
                  "Отключает функцию Aero Shake (встряхивание для минимизации остальных окон)",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "EnableSecondsInClock", "Показывать секунды в системных часах",
                  "Добавляет секунды в часы на панели задач",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "DisableLockScreen", "Отключить экран блокировки",
                  "Работает в Windows Enterprise/Education; в Home и Pro политика игнорируется",
                  TweakRisk.Safe, 0, "экран блокировки"),
                E(3, "🖼️ Качество изображения и клавиатура", "EnableClassicPhotoViewer", "Включить классический Просмотр фотографий",
                  "Регистрирует классический «Просмотр фотографий». После применения выберите его в «Приложения по умолчанию» или «Открыть с помощью»",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "DisableWallpaperCompression", "Отключить сжатие обоев",
                  "По умолчанию Windows снижает качество обоев — этот твик сохраняет их в исходном качестве (JPEG 100%)",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "DisableStickyKeys", "Отключить залипание клавиш",
                  "Отключает срабатывание залипания при 5-кратном нажатии Shift и связанные уведомления",
                  TweakRisk.Safe, 0, ""),
                E(3, "🖥️ Анимации и поведение интерфейса", "DisableWindowAnimations", "Отключить анимацию открытия/закрытия окон",
                  "Убирает плавное появление и скрытие окон — интерфейс реагирует мгновенно. Хорошо сочетается с отключением визуальных эффектов",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "ShowMenuBar", "Всегда показывать строку меню в Проводнике",
                  "Возвращает классическую строку меню (Файл, Правка, Вид...) постоянно видимой без нажатия Alt",
                  TweakRisk.Safe, 0, ""),
                E(3, null, "DisableSearchHighlights", "Отключить динамическую подсветку поиска (Win11)",
                  "Убирает анимированные обои и рекламный контент из строки поиска Windows 11 — поиск становится чище и быстрее",
                  TweakRisk.Safe, 22000, ""),
                E(3, null, "EnableNumLockOnStartup", "Включать NumLock при запуске Windows",
                  "NumLock будет автоматически активирован после входа в систему — не нужно каждый раз нажимать вручную",
                  TweakRisk.Safe, 0, ""),
                E(3, "🪟 Проводник и панель задач", "TaskbarLeftAlign", "Значки панели задач слева (Win11)",
                  "Возвращает привычное выравнивание значков по левому краю.",
                  TweakRisk.Safe, 22000, "панель задач выравнивание windows 11"),
                E(3, null, "ExplorerOpenThisPC", "Открывать Проводник на «Этот компьютер»",
                  "Вместо «Быстрого доступа» Проводник открывается на списке дисков.",
                  TweakRisk.Safe, 0, "проводник запуск этот компьютер"),
                E(3, null, "CompactExplorerView", "Компактный вид Проводника (Win11)",
                  "Уменьшает расстояния между элементами в списках Проводника.",
                  TweakRisk.Safe, 22000, "проводник компактный интервалы"),
                E(3, null, "HideTaskbarSearch", "Скрыть поиск на панели задач",
                  "Убирает поле/значок поиска с панели задач. Поиск по-прежнему вызывается клавишей Win.",
                  TweakRisk.Safe, 0, "поиск панель задач"),
                E(3, null, "HideTaskViewButton", "Скрыть кнопку «Представление задач»",
                  "Убирает кнопку виртуальных рабочих столов. Win+Tab продолжает работать.",
                  TweakRisk.Safe, 0, "панель задач рабочие столы"),
                E(4, null, "DisableWindowsUpdate", "Отключить Windows Update (осторожно!)",
                  "Полностью останавливает службу обновлений — не рекомендуется надолго",
                  TweakRisk.Risky, 0, "обновления update"),
                E(4, null, "DisableWindowsSearch", "Отключить Windows Search",
                  "Отключает фоновую индексацию файлов — освобождает ресурсы диска и CPU",
                  TweakRisk.Caution, 0, ""),
                E(4, null, "DisablePrintSpooler", "Отключить печать (Print Spooler)",
                  "Если принтер не используется — отключение освобождает ресурсы",
                  TweakRisk.Caution, 0, ""),
                E(4, null, "DisableFax", "Отключить факс",
                  "Служба факса не нужна большинству пользователей",
                  TweakRisk.Safe, 0, ""),
                E(4, null, "DisableBluetooth", "Отключить Bluetooth",
                  "Отключает службу Bluetooth если адаптер не используется",
                  TweakRisk.Caution, 0, ""),
                E(4, null, "DisableDiagnostic", "Отключить диагностику",
                  "Останавливает DiagTrack и Diagnostic Hub — снижает фоновую активность",
                  TweakRisk.Caution, 0, "телеметрия diagtrack диагностика"),
                E(4, null, "DisableRemoteRegistry", "Отключить службу удаленного реестра",
                  "Предотвращает удалённый доступ к реестру системы — повышает безопасность",
                  TweakRisk.Safe, 0, ""),
                E(4, null, "DisableHomeGroup", "Отключить службы домашней группы",
                  "Службы HomeGroup устарели в Windows 10/11 — безопасно отключить",
                  TweakRisk.Safe, 0, ""),
                E(4, null, "DisableErrorReporting", "Отключить службу отчетов об ошибках Windows",
                  "Снижает нагрузку на диск: Windows не собирает дампы при сбоях приложений",
                  TweakRisk.Caution, 0, "отчёты ошибки werfault"),
                E(4, "🔄 Обновления Windows", "UpdatesNotifyOnly", "Обновления только по уведомлению (вместо отключения)",
                  "Windows сообщает о доступных обновлениях, но не скачивает и не ставит их сама. Безопаснее, чем полное отключение службы.",
                  TweakRisk.Caution, 0, "обновления уведомление update"),
                E(4, null, "ExcludeDriversFromUpdates", "Не устанавливать драйверы через Windows Update",
                  "Драйвер видеокарты не будет подменяться системой. Драйверы обновляйте вручную.",
                  TweakRisk.Safe, 0, "драйвер gpu nvidia amd видеокарта"),
                E(4, null, "NoAutoRebootAfterUpdates", "Не перезагружаться автоматически после обновлений",
                  "Пока пользователь вошёл в систему, Windows не перезагрузится сама — рендер и экспорт не прервутся.",
                  TweakRisk.Safe, 0, "перезагрузка обновления рендер"),
                E(4, null, "DisableDeliveryOptimization", "Отключить раздачу обновлений другим компьютерам",
                  "Delivery Optimization: обновления скачиваются только с серверов Microsoft, без P2P-раздачи вашего канала.",
                  TweakRisk.Safe, 0, "delivery optimization p2p раздача трафик"),
                E(4, "🛡 Безопасность", "DisableSMBv1", "Отключить устаревший протокол SMBv1",
                  "Сервер SMBv1 уязвим (WannaCry); современным системам он не нужен. Вступает в силу после перезагрузки.",
                  TweakRisk.Safe, 0, "smb сеть безопасность wannacry"),
                E(4, null, "DisableAutoRun", "Отключить автозапуск со съёмных носителей",
                  "Флешки и диски не будут запускать программы автоматически.",
                  TweakRisk.Safe, 0, "autorun флешка безопасность"),
                E(4, null, "DisableRemoteAssistance", "Отключить удалённый помощник",
                  "Запрещает подключение по Windows Remote Assistance.",
                  TweakRisk.Safe, 0, "удалённый помощник безопасность"),
                E(5, null, "RestoreCmdHereContext", "Восстановить запуск CMD из папки",
                  "Добавляет пункт «Открыть окно команд здесь» в контекстное меню папок и фона папки",
                  TweakRisk.Safe, 0, ""),
        };

        private static readonly Dictionary<string, TweakUiEntry> ByKey = All.ToDictionary(e => e.Key, StringComparer.Ordinal);

        public static readonly IReadOnlyList<TweakPreset> Presets = new List<TweakPreset>
        {
            new TweakPreset("safe", "🛡 Безопасный", "Только безопасные твики: реклама, мусорные предложения, мелкая безопасность. Не меняет службы и не ухудшает совместимость.", new[] { "DisableStartMenuAds", "DisableWindowsTips", "DisableAdvertisingID", "DisableAppSuggestions", "DisableContentDeliveryExtras", "DisableActivityHistory", "ShowFileExtensions", "DisableSMBv1", "DisableAutoRun", "DisableRemoteAssistance", "NoAutoRebootAfterUpdates", "DisableDeliveryOptimization", "DisableStartupDelay", "EnableLongPaths", "DisableStickyKeys", "DisableLLMNR" }),
            new TweakPreset("creative", "🎨 Творчество / рендер", "Для Photoshop, Adobe CC и рендера: максимум производительности, обновления не перезагрузят компьютер посреди работы и не подменят драйвер видеокарты.", new[] { "EnableUltimatePowerPlan", "DisablePowerThrottling", "DisableScreenOff", "DisableDiskSleep", "DisableScheduledDefrag", "EnableTRIM", "DisableBackgroundApps", "DisableGameBar", "SetHighCpuPriority", "DisableMouseAcceleration", "DisableWallpaperCompression", "EnableLongPaths", "DisableNtfsLastAccess", "ExcludeDriversFromUpdates", "NoAutoRebootAfterUpdates", "MultimediaScheduler", "DisableFastStartup", "OptimizePageFile" }),
            new TweakPreset("gaming", "🎮 Игровой", "Минимальные задержки и стабильный FPS: питание, HAGS, ввод, сеть.", new[] { "EnableHAGS", "EnableUltimatePowerPlan", "DisablePowerThrottling", "DisableGameBar", "DisableMouseAcceleration", "SetHighCpuPriority", "DisableNagle", "OptimizeQoS", "EnableTRIM", "DisableHPET", "MultimediaScheduler", "DisableBackgroundApps", "DisableGameModeNotifications" }),
            new TweakPreset("privacy", "🔒 Приватность", "Отключает телеметрию, рекламу, персональные предложения и сбор данных.", new[] { "DisableTelemetry", "DisableTelemetryTasks", "DisableAdvertisingID", "DisableStartMenuAds", "DisableContentDeliveryExtras", "DisableCortana", "DisableLocationTracking", "DisableWindowsTips", "DisableAppSuggestions", "DisableActivityHistory", "DisableWebSearch", "DisableCloudSync", "DisableCopilot", "DisableAIDataAnalysis", "DisableStartRecommendations", "DisableDeliveryOptimization", "BlockDiagnosticData", "DisableSearchHighlights", "MinimizeSystemReports" }),
        };

        /// <summary>Номер сборки Windows (22000 и выше — Windows 11).</summary>
        public static int OsBuild { get; } = ReadOsBuild();

        private static int ReadOsBuild()
        {
            try
            {
                var value = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", null) as string;
                if (int.TryParse(value, out int build) && build > 0) return build;
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }

        public static bool Has(string key) => ByKey.ContainsKey(key);
        public static TweakUiEntry Get(string key) => ByKey.TryGetValue(key, out var e) ? e : null;

        /// <summary>Твик работает на этой версии Windows.</summary>
        public static bool IsSupported(string key) => !ByKey.TryGetValue(key, out var e) || e.MinBuild <= OsBuild;

        public static TweakPreset FindPreset(string idOrName)
            => Presets.FirstOrDefault(p => string.Equals(p.Id, idOrName, StringComparison.OrdinalIgnoreCase));

        public static IEnumerable<TweakUiEntry> ForPage(int page) => All.Where(e => e.Page == page);

        /// <summary>Поиск по названию, описанию, ключу и тегам. Все слова запроса должны встретиться.</summary>
        public static IEnumerable<TweakUiEntry> Search(string query)
        {
            var words = (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return All;

            return All.Where(e =>
            {
                string haystack = e.Title + " " + e.Description + " " + e.Key + " " + e.Tags;
                return words.All(w => haystack.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
            });
        }

        public static string RiskIcon(string key)
        {
            switch (Get(key)?.Risk ?? TweakRisk.Safe)
            {
                case TweakRisk.Risky:   return "⛔";
                case TweakRisk.Caution: return "⚠";
                default:                return "";
            }
        }
    }
}
