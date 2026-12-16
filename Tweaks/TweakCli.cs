using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace WindowsTweaks
{
    /// <summary>
    /// Работа без интерфейса — для скриптов, SetupComplete.cmd и кастомных образов Windows.
    ///   WindowsTweaks.exe --apply preset:creative --silent
    ///   WindowsTweaks.exe --apply профиль.json [--restore-point]
    ///   WindowsTweaks.exe --revert профиль.json
    ///   WindowsTweaks.exe --status [профиль.json]    WindowsTweaks.exe --list    WindowsTweaks.exe --presets
    /// Код выхода: 0 — успешно, 1 — часть твиков не применилась, 2 — ошибка параметров,
    /// 3 — нет прав администратора, 4 — программа уже запущена.
    /// Консоль получает только ASCII (кодировка консоли непредсказуема), подробности — в журнале %AppData%\WindowsTweaks\Logs.
    /// </summary>
    internal static class TweakCli
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string fileName, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        public static bool IsCliRequest(string[] args)
            => args != null && args.Any(a => a.StartsWith("--", StringComparison.Ordinal));

        private const string Usage =
            "WindowsTweaks Pro - command line\r\n" +
            "  --apply <profile.json|preset:name>   apply tweaks\r\n" +
            "  --revert <profile.json|preset:name>  revert tweaks\r\n" +
            "  --status [profile.json|preset:name]  show recorded/actual state\r\n" +
            "  --list                               list all tweak keys\r\n" +
            "  --presets                            list built-in presets\r\n" +
            "  --restore-point                      (with --apply) create a restore point first\r\n" +
            "  --silent                             no console output (log file is still written)\r\n" +
            "Exit codes: 0 ok, 1 some tweaks failed, 2 bad arguments, 3 not administrator, 4 already running";

        public static int Run(string[] args)
        {
            bool silent = args.Contains("--silent", StringComparer.OrdinalIgnoreCase);
            var console = silent ? null : OpenParentConsole();
            var log = new StringBuilder();

            void Say(string line)
            {
                console?.WriteLine(line);
                log.AppendLine(line);
            }

            try
            {
                return Execute(args, Say, log);
            }
            catch (Exception ex)
            {
                Say("ERROR  " + ex.GetType().Name);
                log.AppendLine(ex.ToString());
                return 1;
            }
            finally
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "WindowsTweaks", "Logs");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, $"cli_{DateTime.Now:yyyyMMdd_HHmmss}.log"), log.ToString(), Encoding.UTF8);
                }
                catch { }
                console?.Dispose();
            }
        }

        private static int Execute(string[] args, Action<string> say, StringBuilder log)
        {
            string Value(string option)
            {
                int i = Array.FindIndex(args, a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
                return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
            }
            bool Has(string option) => args.Contains(option, StringComparer.OrdinalIgnoreCase);

            if (Has("--help") || Has("-?"))
            {
                say(Usage);
                return 0;
            }

            if (Has("--presets"))
            {
                foreach (var p in TweakUi.Presets)
                    say($"{p.Id,-10} {p.Keys.Length} tweaks");
                return 0;
            }

            if (Has("--list"))
            {
                foreach (var e in TweakUi.All)
                    say($"{e.Key,-34} page={e.Page} risk={e.Risk}{(e.MinBuild > 0 ? " minbuild=" + e.MinBuild : "")}");
                return 0;
            }

            bool apply  = Has("--apply");
            bool revert = Has("--revert");
            bool status = Has("--status");

            if (!apply && !revert && !status)
            {
                say("ERROR  no command given");
                say(Usage);
                return 2;
            }

            var engine = new TweakEngine();

            // ───── --status ─────
            if (status)
            {
                List<string> keys;
                string spec = Value("--status");
                if (spec == null) keys = TweakUi.All.Select(e => e.Key).ToList();
                else if (!TweakProfile.TryResolve(spec, out keys, out _, out string statusError))
                {
                    say("ERROR  " + statusError);
                    return 2;
                }

                foreach (string key in keys)
                {
                    if (!engine.HasTweak(key)) { say($"{key,-34} unknown"); continue; }
                    bool? actual = engine.DetectTweakState(key);
                    say($"{key,-34} recorded={(engine.IsTweakApplied(key) ? "yes" : "no ")} actual={(actual == null ? "?" : actual.Value ? "yes" : "no")}");
                }
                return 0;
            }

            // ───── --apply / --revert ─────
            string profileSpec = Value(apply ? "--apply" : "--revert");
            if (!TweakProfile.TryResolve(profileSpec, out var requested, out string profileName, out string error))
            {
                say("ERROR  " + error);
                return 2;
            }

            if (!TweakEngine.IsAdministrator())
            {
                say("ERROR  administrator rights are required");
                return 3;
            }

            var todo = new List<string>();
            foreach (string key in requested.Distinct())
            {
                if (!engine.HasTweak(key))        { say($"SKIP   {key}  (unknown tweak)"); continue; }
                if (!TweakUi.IsSupported(key))    { say($"SKIP   {key}  (needs Windows build {TweakUi.Get(key).MinBuild}, this is {TweakUi.OsBuild})"); continue; }

                bool applied = engine.IsTweakApplied(key);
                if (apply && applied && !engine.IsOneShot(key)) { say($"SKIP   {key}  (already applied)"); continue; }
                if (revert && !applied)                         { say($"SKIP   {key}  (not applied)"); continue; }
                todo.Add(key);
            }

            say($"INFO   {(apply ? "apply" : "revert")} '{profileName}': {todo.Count} tweak(s)");

            if (apply && todo.Count > 0 && Has("--restore-point"))
            {
                try { engine.CreateRestorePoint("WindowsTweaks - CLI"); say("OK     restore point created"); }
                catch (Exception ex) { say("WARN   restore point failed"); log.AppendLine(ex.Message); }
            }

            if (todo.Count == 0)
                return 0;

            // Task.Run: у приложения есть контекст синхронизации WPF — без него ожидание не зависнет
            if (apply) Task.Run(() => engine.ApplySelectedTweaksAsync(todo)).GetAwaiter().GetResult();
            else       Task.Run(() => engine.RevertSelectedTweaksAsync(todo)).GetAwaiter().GetResult();

            foreach (string key in engine.GetLastSucceededKeys()) say("OK     " + key);
            foreach (string key in engine.GetLastFailedKeys())    say("FAIL   " + key);
            foreach (string failure in engine.GetLastFailures())  log.AppendLine("FAIL   " + failure);

            int failed = engine.GetLastFailedKeys().Count;
            say($"DONE   ok={engine.GetLastSucceededKeys().Count} failed={failed} restart={(engine.LastOperationNeedsRestart ? "recommended" : "no")}");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>Подключается к консоли родительского процесса (cmd/PowerShell), если приложение запущено из неё.</summary>
        private static StreamWriter OpenParentConsole()
        {
            try
            {
                AttachConsole(-1);   // ATTACH_PARENT_PROCESS
                const uint GenericWrite = 0x40000000, ShareWrite = 2, OpenExisting = 3;
                IntPtr handle = CreateFile("CONOUT$", GenericWrite, ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return null;

                var stream = new FileStream(new SafeFileHandle(handle, true), FileAccess.Write);
                return new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch { return null; }
        }
    }
}
