using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WindowsTweaks
{
    /// <summary>
    /// Профиль — файл .json со списком твиков. Используется для экспорта/импорта в интерфейсе
    /// и для запуска без интерфейса: WindowsTweaks.exe --apply профиль.json --silent
    /// </summary>
    internal sealed class TweakProfile
    {
        public string App { get; set; } = "WindowsTweaks Pro";
        public int Version { get; set; } = 1;
        public string Name { get; set; }
        public string Created { get; set; }
        public List<string> Tweaks { get; set; } = new List<string>();

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static void Save(string path, IEnumerable<string> keys, string name = null)
        {
            var profile = new TweakProfile
            {
                Name = name ?? Path.GetFileNameWithoutExtension(path),
                Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                Tweaks = keys.Distinct().ToList()
            };
            File.WriteAllText(path, JsonSerializer.Serialize(profile, Options));
        }

        public static TweakProfile Load(string path)
        {
            var profile = JsonSerializer.Deserialize<TweakProfile>(File.ReadAllText(path), Options);
            if (profile == null || profile.Tweaks == null)
                throw new InvalidDataException("в файле нет списка твиков");
            if (profile.App == null || profile.App.IndexOf("WindowsTweaks", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidDataException("это не профиль WindowsTweaks");
            return profile;
        }

        /// <summary>spec — «preset:имя» (встроенный пресет) или путь к файлу профиля.</summary>
        public static bool TryResolve(string spec, out List<string> keys, out string name, out string error)
        {
            keys = new List<string>();
            name = null;
            error = null;

            if (string.IsNullOrWhiteSpace(spec))
            {
                error = "profile or preset is not specified";
                return false;
            }

            if (spec.StartsWith("preset:", StringComparison.OrdinalIgnoreCase))
            {
                string id = spec.Substring("preset:".Length);
                var preset = TweakUi.FindPreset(id);
                if (preset == null)
                {
                    error = $"unknown preset '{id}' (available: {string.Join(", ", TweakUi.Presets.Select(p => p.Id))})";
                    return false;
                }
                keys = preset.Keys.ToList();
                name = preset.Id;
                return true;
            }

            if (!File.Exists(spec))
            {
                error = "profile file not found: " + spec;
                return false;
            }

            try
            {
                var profile = Load(spec);
                keys = profile.Tweaks.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList();
                name = profile.Name;
                return true;
            }
            catch (Exception ex)
            {
                error = "invalid profile: " + ex.Message;
                return false;
            }
        }
    }
}
