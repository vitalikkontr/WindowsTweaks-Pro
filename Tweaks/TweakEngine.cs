using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace WindowsTweaks
{
    /// <summary>
    /// Движок применения и отмены системных твиков Windows.
    /// Состояние «применённых» твиков хранится в %AppData%\WindowsTweaks\applied_tweaks.txt,
    /// исходные значения перед каждым твиком — в snapshots.json (см. TweakEngine.Journal.cs).
    /// </summary>
    public partial class TweakEngine
    {
        private readonly object sync = new object();

        private readonly HashSet<string> enabledTweaks;                 // галочка стоит
        private readonly Dictionary<string, TweakAction> tweakActions;
        private readonly List<string> appliedTweaks;                    // реально применены, в порядке применения
        private readonly List<string> lastOperationTweaks;              // успешно в последней операции
        private readonly List<string> failedTweaks;                     // текст ошибок последней операции
        private readonly List<string> lastFailedKeys;                   // ключи твиков, которые не удались
        private readonly Dictionary<string, List<JournalEntry>> snapshots =
            new Dictionary<string, List<JournalEntry>>(StringComparer.Ordinal);   // исходные значения по твикам
        private readonly string statePath;
        private readonly string snapshotPath;

        private bool lastOperationWasRevert;
        private bool lastOperationNeedsRestart;

        /// <summary>Твики, которым нужна перезагрузка (или выход из системы / перезапуск Проводника).</summary>
        private static readonly HashSet<string> RestartRecommendedTweaks = new HashSet<string>
        {
            "OptimizePageFile", "MoveTempFolder", "DisableIPv6", "DisableHPET", "ResetNetworkAdapters",
            "DisableNetBIOS", "DisableNagle", "EnableHAGS", "IncreaseDNSCache", "DisableLLMNR",
            "OptimizeQoS", "ClassicContextMenu", "RemoveTaskbarWidgets", "DisableTaskbarGrouping",
            "SmallTaskbarIcons", "DisableLockScreen", "DisableVisualEffects", "DisableMouseAcceleration",
            "DisableReservedStorage", "DisableDefender", "EnableNumLockOnStartup", "DisableStartupDelay",
            "DisableNotificationCenter", "DisableWindowAnimations",
            "DisableFastStartup", "DisableNtfsLastAccess", "DisableSMBv1", "FastShutdown",
            "TaskbarLeftAlign", "CompactExplorerView"
        };

        /// <summary>
        /// Пары твиков, которые меняют одни и те же настройки в разные стороны
        /// (последний применённый «перебивает» предыдущий).
        /// </summary>
        private static readonly (string A, string B)[] ConflictPairs =
        {
            ("DisableSearchIndexing", "DisableWindowsSearch"),
            ("DelayedServicesStart",  "DisableTelemetry"),
            ("DelayedServicesStart",  "DisableDiagnostic"),
            ("DelayedServicesStart",  "DisablePrintSpooler"),
            ("DelayedServicesStart",  "DisableSuperfetch"),
            ("DisableWindowsUpdate",  "UpdatesNotifyOnly")
        };

        public TweakEngine()
        {
            enabledTweaks       = new HashSet<string>();
            appliedTweaks       = new List<string>();
            failedTweaks        = new List<string>();
            lastFailedKeys      = new List<string>();
            lastOperationTweaks = new List<string>();
            tweakActions        = InitializeTweakActions();

            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WindowsTweaks");
            statePath    = Path.Combine(directory, "applied_tweaks.txt");
            snapshotPath = Path.Combine(directory, "snapshots.json");

            LoadAppliedTweaksState();
            LoadSnapshots();

            // Синхронизируем «галочки» с уже применёнными твиками, иначе при старте
            // все применённые твики считались бы «снятыми» и предлагались к отмене.
            foreach (var tweak in appliedTweaks)
                enabledTweaks.Add(tweak);
        }

        // ═══════════════════════════════════════════════════════════════
        // СОСТОЯНИЕ
        // ═══════════════════════════════════════════════════════════════

        public void EnableTweak(string tweakKey)  { lock (sync) enabledTweaks.Add(tweakKey); }
        public void DisableTweak(string tweakKey) { lock (sync) enabledTweaks.Remove(tweakKey); }

        public bool IsTweakApplied(string tweakKey) { lock (sync) return appliedTweaks.Contains(tweakKey); }
        public bool IsTweakEnabled(string tweakKey) { lock (sync) return enabledTweaks.Contains(tweakKey); }

        public List<string> GetAppliedTweaks() { lock (sync) return new List<string>(appliedTweaks); }

        /// <summary>Отмеченные галочкой, но ещё не применённые твики (для кнопки «Применить»).</summary>
        public List<string> GetEnabledButNotAppliedTweaks()
        {
            lock (sync)
                return enabledTweaks.Where(t => !appliedTweaks.Contains(t)).ToList();
        }

        /// <summary>Применённые твики, с которых снята галочка (для кнопки «Отменить»).</summary>
        public List<string> GetAppliedButDisabledTweaks()
        {
            lock (sync)
                return appliedTweaks.Where(t => !enabledTweaks.Contains(t)).ToList();
        }

        /// <summary>Отмеченные (или уже применённые) твики, конфликтующие с указанным.</summary>
        public List<string> GetEnabledConflicts(string tweakKey)
        {
            var result = new List<string>();
            lock (sync)
            {
                foreach (var (a, b) in ConflictPairs)
                {
                    string other = a == tweakKey ? b : b == tweakKey ? a : null;
                    if (other != null && enabledTweaks.Contains(other))
                        result.Add(GetDescription(other));
                }
            }
            return result;
        }

        public string GetDescription(string tweakKey)
            => tweakActions.TryGetValue(tweakKey, out var action) ? action.Description : tweakKey;

        public bool IsOneShot(string tweakKey)
            => tweakActions.TryGetValue(tweakKey, out var action) && action.IsOneShot;

        // Результаты последней операции — для показа пользователю
        public List<string> GetLastSucceeded() { lock (sync) return lastOperationTweaks.Select(GetDescription).ToList(); }
        public List<string> GetLastFailures()  { lock (sync) return new List<string>(failedTweaks); }
        public bool LastOperationNeedsRestart  { get { lock (sync) return lastOperationNeedsRestart; } }
        public List<string> GetLastSucceededKeys() { lock (sync) return new List<string>(lastOperationTweaks); }
        public List<string> GetLastFailedKeys()    { lock (sync) return new List<string>(lastFailedKeys); }

        public bool HasTweak(string tweakKey) => tweakActions.ContainsKey(tweakKey);
        public bool NeedsRestart(string tweakKey) => RestartRecommendedTweaks.Contains(tweakKey);

        /// <summary>Отмеченные галочкой твики (без одноразовых действий) — для экспорта профиля.</summary>
        public List<string> GetEnabledTweaks()
        {
            lock (sync)
                return enabledTweaks.Where(t => tweakActions.TryGetValue(t, out var a) && !a.IsOneShot).ToList();
        }

        // ═══════════════════════════════════════════════════════════════
        // ПРИМЕНЕНИЕ / ОТМЕНА
        // ═══════════════════════════════════════════════════════════════

        /// <summary>Применяет список твиков (кнопка «Применить»).</summary>
        public async Task ApplySelectedTweaksAsync(List<string> tweakKeys)
        {
            BeginOperation(isRevert: false);

            await Task.Run(() =>
            {
                TryBackupRegistry(tweakKeys);   // копия затрагиваемых ключей в .reg — на случай ручного отката

                foreach (var tweakKey in tweakKeys)
                {
                    if (!tweakActions.TryGetValue(tweakKey, out var action))
                    {
                        RecordFailure(tweakKey, "твик не найден в каталоге", isRevert: false);
                        continue;
                    }

                    if (!TweakUi.IsSupported(tweakKey))
                    {
                        RecordFailure(tweakKey, $"недоступно в этой версии Windows (сборка {TweakUi.OsBuild})", isRevert: false);
                        continue;
                    }

                    var journal = new TweakJournal();
                    try
                    {
                        // Исходные значения записываются в журнал прямо во время Apply
                        RunInContext(new OpContext { Mode = OpMode.Normal, Journal = journal }, action.Apply);

                        lock (sync)
                        {
                            if (action.IsOneShot)
                            {
                                enabledTweaks.Remove(tweakKey);          // одноразовое: галочка снимается сама
                            }
                            else if (!appliedTweaks.Contains(tweakKey))
                            {
                                appliedTweaks.Add(tweakKey);
                                snapshots[tweakKey] = journal.Entries;
                            }

                            lastOperationTweaks.Add(tweakKey);
                            if (RestartRecommendedTweaks.Contains(tweakKey))
                                lastOperationNeedsRestart = true;
                        }

                        SaveState();   // после КАЖДОГО твика: сбой программы не потеряет учёт
                        Debug.WriteLine($"✓ Применён твик: {tweakKey}");
                    }
                    catch (Exception ex)
                    {
                        // Твик мог упасть на середине — возвращаем всё, что успел изменить
                        string rollbackNote = TryRollback(journal);

                        string message = ex is UnauthorizedAccessException && ex.Message.Length == 0
                            ? "требуются права администратора"
                            : ex.Message;
                        RecordFailure(tweakKey, message + rollbackNote, isRevert: false);
                    }
                }
            });

            FinishOperation();
        }

        /// <summary>Отменяет список твиков (кнопка «Отменить»).</summary>
        public async Task RevertSelectedTweaksAsync(IEnumerable<string> tweaksToRevert)
        {
            BeginOperation(isRevert: true);

            // Снимаем в порядке, обратном применению: так исходные значения вернутся без «перебивания»
            List<string> keys;
            lock (sync)
                keys = tweaksToRevert.Distinct().OrderByDescending(k => appliedTweaks.IndexOf(k)).ToList();

            await Task.Run(() =>
            {
                foreach (var tweakKey in keys)
                {
                    if (!tweakActions.TryGetValue(tweakKey, out var action))
                    {
                        // Твика больше нет в каталоге — просто забываем о нём
                        lock (sync) { appliedTweaks.Remove(tweakKey); snapshots.Remove(tweakKey); }
                        SaveState();
                        continue;
                    }

                    try
                    {
                        RevertOne(tweakKey, action);

                        lock (sync)
                        {
                            appliedTweaks.Remove(tweakKey);
                            snapshots.Remove(tweakKey);
                            lastOperationTweaks.Add(tweakKey);
                            if (RestartRecommendedTweaks.Contains(tweakKey))
                                lastOperationNeedsRestart = true;
                        }

                        SaveState();
                        Debug.WriteLine($"✓ Отменён твик: {tweakKey}");
                    }
                    catch (Exception ex)
                    {
                        RecordFailure(tweakKey, ex.Message, isRevert: true);
                    }
                }
            });

            FinishOperation();
        }

        /// <summary>
        /// Откат одного твика: сначала штатный Revert (команды powercfg/DISM/netsh, значения «по умолчанию»),
        /// затем поверх возвращаются исходные значения из снимка — то, что было ДО твика.
        /// У твиков, применённых старыми версиями программы, снимка нет — работает только Revert.
        /// </summary>
        private void RevertOne(string tweakKey, TweakAction action)
        {
            List<JournalEntry> own;
            HashSet<string> suppressed;
            List<(JournalEntry later, JournalEntry from)> transfers;

            lock (sync)
            {
                snapshots.TryGetValue(tweakKey, out own);
                if (own != null) PlanHandOver(tweakKey, own, out suppressed, out transfers);
                else { suppressed = new HashSet<string>(); transfers = new List<(JournalEntry, JournalEntry)>(); }
            }

            RunInContext(new OpContext { Mode = OpMode.Normal, Suppressed = suppressed }, action.Revert);

            if (own != null)
                RestoreEntries(own, suppressed);

            lock (sync)
            {
                foreach (var (later, from) in transfers)
                    CopyOriginal(from, later);
            }
        }

        private string TryRollback(TweakJournal journal)
        {
            if (journal.Entries.Count == 0) return "";
            try
            {
                RestoreEntries(journal.Entries, null);
                return " (внесённые изменения отменены)";
            }
            catch (Exception ex)
            {
                return $" (откат внесённых изменений не удался: {ex.Message})";
            }
        }

        private void BeginOperation(bool isRevert)
        {
            lock (sync)
            {
                failedTweaks.Clear();
                lastFailedKeys.Clear();
                lastOperationTweaks.Clear();
                lastOperationWasRevert = isRevert;
                lastOperationNeedsRestart = false;
            }
        }

        private void FinishOperation()
        {
            SaveState();
            LogResults();

            // Тема, переменные окружения, политики — без перезапуска Проводника
            bool anySucceeded;
            lock (sync) anySucceeded = lastOperationTweaks.Count > 0;
            if (anySucceeded)
                NotifySystemSettingsChanged();
        }

        private void RecordFailure(string tweakKey, string message, bool isRevert)
        {
            lock (sync)
            {
                failedTweaks.Add($"{GetDescription(tweakKey)}: {message}");
                lastFailedKeys.Add(tweakKey);

                // Чтобы галочка соответствовала реальному состоянию системы:
                if (isRevert) enabledTweaks.Add(tweakKey);      // отмена не удалась — твик всё ещё применён
                else          enabledTweaks.Remove(tweakKey);   // применение не удалось — галочку убираем
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // ХРАНЕНИЕ СОСТОЯНИЯ И ЛОГИ
        // ═══════════════════════════════════════════════════════════════

        private void LoadAppliedTweaksState()
        {
            try
            {
                if (!File.Exists(statePath)) return;

                var lines = File.ReadAllLines(statePath)
                                .Select(l => l.Trim())
                                .Where(l => l.Length > 0)
                                .Distinct()
                                .Where(l => tweakActions.ContainsKey(l));   // твики, удалённые из каталога, отбрасываем

                appliedTweaks.Clear();
                appliedTweaks.AddRange(lines);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Не удалось прочитать состояние твиков: {ex.Message}");
            }
        }

        private void SaveState()
        {
            SaveAppliedTweaksState();
            SaveSnapshots();
        }

        private void SaveAppliedTweaksState()
        {
            try
            {
                string directory = Path.GetDirectoryName(statePath);
                Directory.CreateDirectory(directory);

                string[] snapshot;
                lock (sync) snapshot = appliedTweaks.ToArray();

                // Пишем во временный файл и подменяем — чтобы сбой не оставил обрезанный файл
                string tmp = statePath + ".tmp";
                File.WriteAllLines(tmp, snapshot);
                File.Move(tmp, statePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Не удалось сохранить состояние твиков: {ex.Message}");
            }
        }

        private string GetOperationReport()
        {
            var result = new StringBuilder();
            result.AppendLine(lastOperationWasRevert ? "◆  РЕЗУЛЬТАТЫ ОТМЕНЫ ТВИКОВ" : "◆  РЕЗУЛЬТАТЫ ПРИМЕНЕНИЯ ТВИКОВ");
            result.AppendLine("────────────────────────────────────────────");
            result.AppendLine();

            lock (sync)
            {
                if (lastOperationTweaks.Count > 0)
                {
                    result.AppendLine($"✓  Успешно:  {lastOperationTweaks.Count}");
                    foreach (var tweak in lastOperationTweaks)
                        result.AppendLine($"   •  {GetDescription(tweak)}");
                    result.AppendLine();
                }

                if (failedTweaks.Count > 0)
                {
                    result.AppendLine($"✗  Ошибок:  {failedTweaks.Count}");
                    foreach (var failure in failedTweaks)
                        result.AppendLine($"   •  {failure}");
                    result.AppendLine();
                }
            }

            result.AppendLine("────────────────────────────────────────────");
            return result.ToString();
        }

        private void LogResults()
        {
            try
            {
                string logPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "WindowsTweaks", "Logs");
                Directory.CreateDirectory(logPath);

                string logFile = Path.Combine(logPath, $"tweaks_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                File.WriteAllText(logFile, GetOperationReport(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
