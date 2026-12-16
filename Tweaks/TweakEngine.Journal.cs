using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace WindowsTweaks
{
    /// <summary>
    /// Журнал изменений. Перед каждой записью в реестр и сменой типа запуска службы запоминается
    /// исходное значение. Это даёт:
    ///  1) откат к тому, что БЫЛО до твика, а не к «значениям по умолчанию»;
    ///  2) откат изменений, если твик упал на середине;
    ///  3) проверку фактического состояния — «пробный прогон» Apply без записи в систему,
    ///     чтобы заметить, что Windows (обновление, политика) сбросила настройку.
    /// Каталог твиков менять не нужно: журнал подключается в низкоуровневых операциях.
    /// </summary>
    public partial class TweakEngine
    {
        // ═══════════════════════════════════════════════════════════════
        // КОНТЕКСТ ОПЕРАЦИИ (на поток)
        // ═══════════════════════════════════════════════════════════════

        private enum OpMode { Normal, Capture }

        private sealed class OpContext
        {
            public OpMode Mode;
            public TweakJournal Journal;          // Normal: сюда пишем исходные значения
            public HashSet<string> Suppressed;    // Normal: цели, которые сейчас трогать нельзя (их держит более поздний твик)
            public List<Intent> Intents;          // Capture: что Apply СОБИРАЛСЯ записать
        }

        [ThreadStatic] private static OpContext ctx;

        private static bool IsCapturing => ctx != null && ctx.Mode == OpMode.Capture;

        private static void RunInContext(OpContext context, Action action)
        {
            var previous = ctx;
            ctx = context;
            try { action(); }
            finally { ctx = previous; }
        }

        // ═══════════════════════════════════════════════════════════════
        // ТИПЫ ЖУРНАЛА
        // ═══════════════════════════════════════════════════════════════

        /// <summary>Исходное состояние одной цели: значения реестра или типа запуска службы.</summary>
        internal sealed class JournalEntry
        {
            public string Target { get; set; } = "";   // reg:<путь>|<имя>  или  svc:<служба>
            public string Type { get; set; } = "";     // "reg" | "svc"
            public string KeyPath { get; set; }
            public string ValueName { get; set; }
            public string Service { get; set; }
            public bool Existed { get; set; }          // значение/служба существовали до изменения
            public string Kind { get; set; }           // RegistryValueKind
            public string Text { get; set; }           // DWord/QWord/String/ExpandString; Binary — base64
            public string[] Items { get; set; }        // MultiString
            public string StartType { get; set; }      // auto | delayed-auto | demand | disabled | other
        }

        private sealed class TweakJournal
        {
            private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            public List<JournalEntry> Entries { get; } = new List<JournalEntry>();

            /// <summary>Запоминает исходное значение цели только при первом обращении.</summary>
            public void Record(string target, Func<JournalEntry> capture)
            {
                if (!seen.Add(target)) return;
                try { Entries.Add(capture()); }
                catch { seen.Remove(target); }
            }
        }

        /// <summary>Намерение Apply (в режиме пробного прогона): «записать вот это».</summary>
        private sealed class Intent
        {
            public string Target = "";
            public bool IsService;
            public string KeyPath = "", ValueName = "", Service = "", StartType = "";
            public object Value;
            public RegistryValueKind Kind;
            public bool Delete;

            public static Intent ForRegistry(string keyPath, string valueName, object value, RegistryValueKind kind, bool delete)
                => new Intent
                {
                    Target = RegTarget(keyPath, valueName), KeyPath = keyPath, ValueName = valueName ?? "",
                    Value = value, Kind = kind, Delete = delete
                };

            public static Intent ForService(string service, string startType)
                => new Intent { Target = SvcTarget(service), IsService = true, Service = service, StartType = startType };

            public bool Matches() => IsService ? MatchesService() : MatchesRegistry();

            private bool MatchesRegistry()
            {
                SplitKeyPath(KeyPath, out var baseKey, out var sub);
                using var key = baseKey.OpenSubKey(sub, false);
                bool exists = key != null && key.GetValueNames().Contains(ValueName, StringComparer.OrdinalIgnoreCase);

                if (Delete) return !exists;
                if (!exists) return false;
                if (Kind == RegistryValueKind.None) return true;

                object actual = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                return ValuesEqual(Value, actual, Kind);
            }

            private bool MatchesService()
            {
                using var key = Registry.LocalMachine.OpenSubKey(ServicesKeyPath + Service, false);
                if (key == null) return true;   // такой службы нет — менять нечего
                return string.Equals(ReadServiceStartType(key), StartType, StringComparison.OrdinalIgnoreCase);
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // ПЕРЕХВАТ НИЗКОУРОВНЕВЫХ ОПЕРАЦИЙ (true — саму операцию выполнять НЕ нужно)
        // ═══════════════════════════════════════════════════════════════

        private const string ServicesKeyPath = @"SYSTEM\CurrentControlSet\Services\";

        private static string RegTarget(string keyPath, string valueName)
            => "reg:" + keyPath.ToLowerInvariant() + "|" + (valueName ?? "").ToLowerInvariant();

        private static string SvcTarget(string service) => "svc:" + service.ToLowerInvariant();

        private static bool InterceptRegistry(string keyPath, string valueName, object value, RegistryValueKind kind, bool delete)
        {
            var c = ctx;
            if (c == null) return false;

            if (c.Mode == OpMode.Capture)
            {
                c.Intents.Add(Intent.ForRegistry(keyPath, valueName, value, kind, delete));
                return true;
            }

            string target = RegTarget(keyPath, valueName);
            if (c.Suppressed != null && c.Suppressed.Contains(target)) return true;

            c.Journal?.Record(target, () => CaptureRegistry(keyPath, valueName));
            return false;
        }

        private static bool InterceptServiceStart(string service, string startType)
        {
            var c = ctx;
            if (c == null) return false;

            if (c.Mode == OpMode.Capture)
            {
                c.Intents.Add(Intent.ForService(service, startType));
                return true;
            }

            string target = SvcTarget(service);
            if (c.Suppressed != null && c.Suppressed.Contains(target)) return true;

            c.Journal?.Record(target, () => CaptureService(service));
            return false;
        }

        /// <summary>Остановка/запуск службы: в пробном прогоне не выполняется, а службу, которую держит другой твик, не трогаем.</summary>
        private static bool InterceptServiceRun(string service)
        {
            var c = ctx;
            if (c == null) return false;
            if (c.Mode == OpMode.Capture) return true;
            return c.Suppressed != null && c.Suppressed.Contains(SvcTarget(service));
        }

        // ═══════════════════════════════════════════════════════════════
        // СНИМОК И ВОССТАНОВЛЕНИЕ
        // ═══════════════════════════════════════════════════════════════

        private static JournalEntry CaptureRegistry(string keyPath, string valueName)
        {
            var e = new JournalEntry
            {
                Type = "reg", KeyPath = keyPath, ValueName = valueName ?? "",
                Target = RegTarget(keyPath, valueName)
            };

            SplitKeyPath(keyPath, out var baseKey, out var sub);
            using var key = baseKey.OpenSubKey(sub, false);
            if (key == null || !key.GetValueNames().Contains(e.ValueName, StringComparer.OrdinalIgnoreCase))
                return e;   // Existed = false

            var kind = key.GetValueKind(e.ValueName);
            object value = key.GetValue(e.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

            e.Existed = true;
            e.Kind = kind.ToString();
            switch (kind)
            {
                case RegistryValueKind.DWord:
                case RegistryValueKind.QWord:
                    e.Text = Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                    break;
                case RegistryValueKind.MultiString:
                    e.Items = (string[])value;
                    break;
                case RegistryValueKind.Binary:
                case RegistryValueKind.None:
                    e.Text = Convert.ToBase64String((byte[])value);
                    break;
                default:
                    e.Text = Convert.ToString(value, CultureInfo.InvariantCulture);
                    break;
            }
            return e;
        }

        private static void RestoreRegistry(JournalEntry e)
        {
            SplitKeyPath(e.KeyPath, out var baseKey, out var sub);

            if (!e.Existed)
            {
                using var existing = baseKey.OpenSubKey(sub, true);
                existing?.DeleteValue(e.ValueName, false);
                return;
            }

            var kind = Enum.Parse<RegistryValueKind>(e.Kind);
            using var key = baseKey.CreateSubKey(sub, true);
            if (key == null) throw new InvalidOperationException($"Не удалось открыть ключ: {e.KeyPath}");

            switch (kind)
            {
                case RegistryValueKind.DWord:
                    key.SetValue(e.ValueName, unchecked((int)long.Parse(e.Text, CultureInfo.InvariantCulture)), kind);
                    break;
                case RegistryValueKind.QWord:
                    key.SetValue(e.ValueName, long.Parse(e.Text, CultureInfo.InvariantCulture), kind);
                    break;
                case RegistryValueKind.MultiString:
                    key.SetValue(e.ValueName, e.Items ?? Array.Empty<string>(), kind);
                    break;
                case RegistryValueKind.Binary:
                case RegistryValueKind.None:
                    key.SetValue(e.ValueName, Convert.FromBase64String(e.Text ?? ""), kind);
                    break;
                default:
                    key.SetValue(e.ValueName, e.Text ?? "", kind);
                    break;
            }
        }

        private static string ReadServiceStartType(RegistryKey serviceKey)
        {
            object start = serviceKey.GetValue("Start");
            if (start == null) return "other";

            int delayed = serviceKey.GetValue("DelayedAutostart") is int d ? d : 0;
            return Convert.ToInt32(start, CultureInfo.InvariantCulture) switch
            {
                2 => delayed == 1 ? "delayed-auto" : "auto",
                3 => "demand",
                4 => "disabled",
                _ => "other"        // boot/system-драйверы не трогаем
            };
        }

        private static JournalEntry CaptureService(string service)
        {
            var e = new JournalEntry { Type = "svc", Service = service, Target = SvcTarget(service) };
            using var key = Registry.LocalMachine.OpenSubKey(ServicesKeyPath + service, false);
            if (key == null) return e;   // Existed = false

            e.Existed = true;
            e.StartType = ReadServiceStartType(key);
            return e;
        }

        private static bool IsServiceDisabled(string service)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(ServicesKeyPath + service, false);
                return key != null && string.Equals(ReadServiceStartType(key), "disabled", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        private void RestoreService(JournalEntry e)
        {
            if (!e.Existed || string.IsNullOrEmpty(e.StartType) || e.StartType == "other") return;

            ExecuteCommand($"sc config {e.Service} start= {e.StartType}", ErrorServiceDoesNotExist);
            if (e.StartType == "disabled")
                StopService(e.Service);
        }

        /// <summary>Возвращает исходные значения в обратном порядке записи. Цели из skip пропускает.</summary>
        private void RestoreEntries(IEnumerable<JournalEntry> entries, HashSet<string> skip)
        {
            string firstError = null;
            foreach (var e in entries.Reverse())
            {
                if (skip != null && skip.Contains(e.Target)) continue;
                try
                {
                    if (e.Type == "svc") RestoreService(e);
                    else RestoreRegistry(e);
                }
                catch (Exception ex)
                {
                    firstError ??= ex.Message;
                }
            }
            if (firstError != null)
                throw new InvalidOperationException(firstError);
        }

        // ═══════════════════════════════════════════════════════════════
        // НЕСКОЛЬКО ТВИКОВ НА ОДНОЙ ЦЕЛИ
        // ═══════════════════════════════════════════════════════════════
        // Пример: «Отключить индексирование» и «Отключить Windows Search» оба меняют службу WSearch.
        // Если снимать более РАННИЙ твик, пока применён более ПОЗДНИЙ, цель трогать нельзя:
        // исходное значение «передаётся по цепочке» позднему твику и вернётся при его откате.

        private void PlanHandOver(string key, List<JournalEntry> own,
            out HashSet<string> suppressed, out List<(JournalEntry later, JournalEntry from)> transfers)
        {
            suppressed = new HashSet<string>();
            transfers = new List<(JournalEntry, JournalEntry)>();

            int index = appliedTweaks.IndexOf(key);
            if (index < 0) return;

            foreach (var entry in own)
            {
                for (int i = index + 1; i < appliedTweaks.Count; i++)
                {
                    if (!snapshots.TryGetValue(appliedTweaks[i], out var laterList)) continue;
                    var later = laterList.FirstOrDefault(x => x.Target == entry.Target);
                    if (later == null) continue;

                    suppressed.Add(entry.Target);
                    transfers.Add((later, entry));
                    break;
                }
            }
        }

        private static void CopyOriginal(JournalEntry from, JournalEntry to)
        {
            to.Existed = from.Existed;
            to.Kind = from.Kind;
            to.Text = from.Text;
            to.Items = from.Items;
            to.StartType = from.StartType;
        }

        /// <summary>Цели, которыми после этого твика завладели более поздние твики (вызывать под lock).</summary>
        private HashSet<string> TargetsOwnedByLaterTweaks(string key)
        {
            var set = new HashSet<string>();
            int index = appliedTweaks.IndexOf(key);
            if (index < 0) return set;

            for (int i = index + 1; i < appliedTweaks.Count; i++)
                if (snapshots.TryGetValue(appliedTweaks[i], out var list))
                    foreach (var e in list) set.Add(e.Target);
            return set;
        }

        // ═══════════════════════════════════════════════════════════════
        // ПРОВЕРКА ФАКТИЧЕСКОГО СОСТОЯНИЯ
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// true — твик действует в системе, false — нет (например, Windows сбросила настройку),
        /// null — определить нельзя (твик целиком состоит из команд powercfg/DISM/netsh и т.п.).
        /// </summary>
        public bool? DetectTweakState(string tweakKey)
        {
            if (!tweakActions.TryGetValue(tweakKey, out var action)) return null;

            HashSet<string> ignore;
            lock (sync) ignore = TargetsOwnedByLaterTweaks(tweakKey);
            return DetectCore(action, ignore);
        }

        private bool? DetectCore(TweakAction action, HashSet<string> ignore)
        {
            if (action.IsActive != null)
            {
                try { return action.IsActive(); } catch { return null; }
            }
            if (action.IsOneShot) return null;

            var context = new OpContext { Mode = OpMode.Capture, Intents = new List<Intent>() };
            try { RunInContext(context, action.Apply); }
            catch { return null; }

            var relevant = context.Intents.Where(i => ignore == null || !ignore.Contains(i.Target)).ToList();
            if (relevant.Count == 0) return null;

            try { return relevant.All(i => i.Matches()); }
            catch { return null; }
        }

        /// <summary>Твики, записанные как применённые, но фактически не действующие (сброшены Windows, программой или вручную).</summary>
        public List<string> FindDriftedTweaks()
        {
            var drifted = new List<string>();
            foreach (var key in GetAppliedTweaks())
            {
                if (!tweakActions.TryGetValue(key, out var action) || action.IsOneShot) continue;
                if (DetectTweakState(key) == false) drifted.Add(key);
            }
            return drifted;
        }

        /// <summary>
        /// Переводит твики в «ожидают применения»: учёт применённых и снимок удаляются,
        /// галочка остаётся — кнопка «Применить» вернёт твик.
        /// </summary>
        public void ResetToPending(IEnumerable<string> tweakKeys)
        {
            lock (sync)
            {
                foreach (var key in tweakKeys.ToList())
                {
                    appliedTweaks.Remove(key);
                    snapshots.Remove(key);
                    enabledTweaks.Add(key);
                }
            }
            SaveState();
        }

        public bool HasSnapshot(string tweakKey) { lock (sync) return snapshots.ContainsKey(tweakKey); }

        // ═══════════════════════════════════════════════════════════════
        // РЕЗЕРВНАЯ КОПИЯ РЕЕСТРА (.reg)
        // ═══════════════════════════════════════════════════════════════
        // Перед применением выгружаем в один файл все ключи, которых коснутся твики. Это независимая от
        // программы страховка: файл можно просто запустить (двойной щелчок) и вернуть значения вручную.

        /// <summary>Лучшая попытка: любая ошибка копии не мешает применению твиков.</summary>
        private void TryBackupRegistry(IEnumerable<string> tweakKeys)
        {
            string tempDir = null;
            try
            {
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in tweakKeys)
                {
                    if (!tweakActions.TryGetValue(key, out var action) || action.IsOneShot) continue;

                    var context = new OpContext { Mode = OpMode.Capture, Intents = new List<Intent>() };
                    try { RunInContext(context, action.Apply); }
                    catch { continue; }

                    foreach (var intent in context.Intents)
                        paths.Add(intent.IsService ? @"HKEY_LOCAL_MACHINE\" + ServicesKeyPath + intent.Service : intent.KeyPath);
                }
                if (paths.Count == 0 || paths.Count > 250) return;

                tempDir = Path.Combine(Path.GetTempPath(), "wt_regbackup_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);

                var parts = new List<string>();
                int index = 0;
                foreach (string path in paths)
                {
                    string file = Path.Combine(tempDir, (++index) + ".reg");
                    try
                    {
                        var result = RunProcess("reg", $"export \"{path}\" \"{file}\" /y", 15000);
                        if (result.ExitCode == 0 && File.Exists(file)) parts.Add(file);   // ключа может не быть — это нормально
                    }
                    catch { }
                }
                if (parts.Count == 0) return;

                // reg.exe пишет UTF-16; склеиваем в один файл с единственным заголовком
                var merged = new StringBuilder();
                for (int i = 0; i < parts.Count; i++)
                {
                    string text = File.ReadAllText(parts[i], Encoding.Unicode);
                    if (i > 0)
                    {
                        int firstBreak = text.IndexOf('\n');
                        text = firstBreak >= 0 ? text.Substring(firstBreak + 1) : "";
                    }
                    merged.Append(text.TrimEnd()).Append("\r\n\r\n");
                }

                string backups = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsTweaks", "Backups");
                Directory.CreateDirectory(backups);
                File.WriteAllText(Path.Combine(backups, $"registry_{DateTime.Now:yyyyMMdd_HHmmss}.reg"),
                    merged.ToString(), new UnicodeEncoding(false, true));

                // Храним последние 20 копий
                foreach (var old in new DirectoryInfo(backups).GetFiles("registry_*.reg")
                             .OrderByDescending(f => f.CreationTimeUtc).Skip(20))
                {
                    try { old.Delete(); } catch { }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Резервная копия реестра: " + ex.Message);
            }
            finally
            {
                try { if (tempDir != null) Directory.Delete(tempDir, true); } catch { }
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // СРАВНЕНИЕ ЗНАЧЕНИЙ РЕЕСТРА
        // ═══════════════════════════════════════════════════════════════

        private static bool ValuesEqual(object expected, object actual, RegistryValueKind kind)
        {
            try
            {
                switch (kind)
                {
                    case RegistryValueKind.DWord:
                        return actual is int ai &&
                               unchecked((uint)Convert.ToInt64(expected, CultureInfo.InvariantCulture)) == unchecked((uint)ai);
                    case RegistryValueKind.QWord:
                        return actual is long al && Convert.ToInt64(expected, CultureInfo.InvariantCulture) == al;
                    case RegistryValueKind.String:
                    case RegistryValueKind.ExpandString:
                        return actual is string s &&
                               string.Equals(s, Convert.ToString(expected, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
                    case RegistryValueKind.MultiString:
                        return actual is string[] arr && expected is string[] exp && arr.SequenceEqual(exp, StringComparer.OrdinalIgnoreCase);   // Windows может переписать регистр (путь pagefile.sys)
                    case RegistryValueKind.Binary:
                        return actual is byte[] b && expected is byte[] eb && b.SequenceEqual(eb);
                    default:
                        return true;
                }
            }
            catch { return false; }
        }

        // ═══════════════════════════════════════════════════════════════
        // ХРАНЕНИЕ СНИМКОВ
        // ═══════════════════════════════════════════════════════════════

        private static readonly JsonSerializerOptions SnapshotJsonOptions = new JsonSerializerOptions { WriteIndented = true };

        private void LoadSnapshots()
        {
            try
            {
                if (!File.Exists(snapshotPath)) return;

                var loaded = JsonSerializer.Deserialize<Dictionary<string, List<JournalEntry>>>(File.ReadAllText(snapshotPath));
                if (loaded == null) return;

                snapshots.Clear();
                foreach (var pair in loaded)
                    if (pair.Value != null && appliedTweaks.Contains(pair.Key))
                        snapshots[pair.Key] = pair.Value;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Не удалось прочитать снимки твиков: {ex.Message}");
            }
        }

        private void SaveSnapshots()
        {
            try
            {
                Dictionary<string, List<JournalEntry>> copy;
                lock (sync) copy = snapshots.ToDictionary(p => p.Key, p => p.Value.ToList());

                Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath));
                string tmp = snapshotPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(copy, SnapshotJsonOptions));
                File.Move(tmp, snapshotPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Не удалось сохранить снимки твиков: {ex.Message}");
            }
        }
    }
}
