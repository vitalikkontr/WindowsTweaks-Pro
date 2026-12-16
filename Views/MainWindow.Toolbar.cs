using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowsTweaks
{
    /// <summary>
    /// Страницы с твиками строятся из таблицы TweakUi: панель поиска и фильтров, пресеты,
    /// экспорт/импорт профилей, исключения Defender, бейджи риска и версии Windows.
    /// </summary>
    public partial class MainWindow
    {
        private enum TweakFilter { All, Applied, Pending, SafeOnly }

        private Panel tweakHost;                 // куда AddTweakCheckbox/AddSectionSeparator кладут карточки (null — прямо в ContentPanel)
        private int currentPage;
        private string searchText = "";
        private TweakFilter tweakFilter = TweakFilter.All;
        private readonly Dictionary<TweakFilter, Border> filterChips = new Dictionary<TweakFilter, Border>();
        private TextBox searchBox;

        // ═══════════════════════════════════════════════════════
        // СТРАНИЦА ТВИКОВ
        // ═══════════════════════════════════════════════════════

        private void LoadTweakPage(int page)
        {
            if (ContentPanel == null) return;

            currentPage = page;
            ContentPanel.Children.Clear();
            ContentPanel.Children.Add(CreateTitle(TweakUi.PageTitles[page]));
            ContentPanel.Children.Add(BuildToolbar());

            if (page == 4)
            {
                ContentPanel.Children.Add(new TextBlock
                {
                    Text = "⚠️ Внимание! Отключение служб может нарушить работу системы.",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 165, 0)),
                    Margin = new Thickness(0, 0, 0, 10),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            tweakHost = new StackPanel();
            ContentPanel.Children.Add(tweakHost);

            RenderTweakList();
            StatusText.Text = TweakUi.PageStatuses[page];
        }

        /// <summary>Перестраивает только список карточек — панель поиска остаётся на месте, фокус не теряется.</summary>
        private void RenderTweakList()
        {
            if (tweakHost == null) return;
            tweakHost.Children.Clear();

            bool searching = !string.IsNullOrWhiteSpace(searchText);
            IEnumerable<TweakUiEntry> source = searching ? TweakUi.Search(searchText) : TweakUi.ForPage(currentPage);

            int shown = 0;
            int lastPage = -1;
            string pendingSection = null;

            foreach (var entry in source)
            {
                if (!PassesFilter(entry)) continue;

                if (searching)
                {
                    // Поиск идёт по всем страницам — группируем результаты по разделам
                    if (entry.Page != lastPage)
                    {
                        AddSectionSeparator("📂 " + TweakUi.PageNames[entry.Page]);
                        lastPage = entry.Page;
                    }
                }
                else
                {
                    // Заголовок группы показываем только если в ней есть что показать
                    if (entry.Section != null) pendingSection = entry.Section;
                    if (pendingSection != null)
                    {
                        AddSectionSeparator(pendingSection);
                        pendingSection = null;
                    }
                }

                AddTweakCheckbox(entry.Title, entry.Key, entry.Description);
                shown++;
            }

            if (shown == 0)
            {
                tweakHost.Children.Add(new TextBlock
                {
                    Text = searching
                        ? "Ничего не найдено. Попробуйте другие слова."
                        : "В этом разделе нет твиков, подходящих под выбранный фильтр.",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(168, 196, 174)),
                    Margin = new Thickness(0, 10, 0, 0)
                });
            }

            if (searching)
                StatusText.Text = $"Найдено твиков: {shown}";
        }

        private bool PassesFilter(TweakUiEntry entry)
        {
            switch (tweakFilter)
            {
                case TweakFilter.Applied:
                    return tweakEngine.IsTweakApplied(entry.Key);

                case TweakFilter.Pending:
                {
                    // «Изменённые»: отмечены, но не применены — или применены, но отметка снята
                    bool enabled = tweakEngine.IsTweakEnabled(entry.Key);
                    bool applied = tweakEngine.IsTweakApplied(entry.Key);
                    return enabled != applied;
                }

                case TweakFilter.SafeOnly:
                    return entry.Risk == TweakRisk.Safe;

                default:
                    return true;
            }
        }

        // ═══════════════════════════════════════════════════════
        // ПАНЕЛЬ ИНСТРУМЕНТОВ
        // ═══════════════════════════════════════════════════════

        private UIElement BuildToolbar()
        {
            var root = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };

            // ── Строка 1: поиск и фильтры ──
            var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };

            searchBox = new TextBox
            {
                Text = searchText,
                Width = 250,
                Height = 24,
                FontSize = 12,
                Margin = new Thickness(0, 0, 8, 3),
                Padding = new Thickness(6, 2, 6, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(24, 32, 25)),
                Foreground = new SolidColorBrush(Color.FromRgb(232, 245, 236)),
                CaretBrush = new SolidColorBrush(Color.FromRgb(232, 245, 236)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(46, 125, 79)),
                BorderThickness = new Thickness(1),
                ToolTip = "Поиск по всем твикам: название, описание, ключевые слова (например: телеметрия, ssd, fps, photoshop)"
            };
            searchBox.TextChanged += (s, e) =>
            {
                searchText = searchBox.Text ?? "";
                RenderTweakList();
            };
            row1.Children.Add(searchBox);

            filterChips.Clear();
            AddFilterChip(row1, TweakFilter.All, "Все");
            AddFilterChip(row1, TweakFilter.Applied, "Применённые");
            AddFilterChip(row1, TweakFilter.Pending, "Изменённые");
            AddFilterChip(row1, TweakFilter.SafeOnly, "Только безопасные");
            UpdateFilterChips();
            root.Children.Add(row1);

            // ── Строка 2: пресеты ──
            var row2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            row2.Children.Add(MakeToolbarLabel("Пресеты:"));
            foreach (var preset in TweakUi.Presets)
            {
                var captured = preset;
                row2.Children.Add(MakeChip(captured.Name, captured.Description, () => ApplyPreset(captured)));
            }
            root.Children.Add(row2);

            // ── Строка 3: профили и сервис ──
            var row3 = new WrapPanel();
            row3.Children.Add(MakeToolbarLabel("Профиль:"));
            row3.Children.Add(MakeChip("⬆ Экспорт", "Сохранить применённые и отмеченные твики в файл .json", ExportProfile));
            row3.Children.Add(MakeChip("⬇ Импорт", "Отметить твики из файла профиля .json", ImportProfile));
            row3.Children.Add(MakeChip("☐ Снять отметки", "Снять отметки с твиков, которые ещё не применены", ClearPendingMarks));
            row3.Children.Add(MakeChip("↩ Подготовить откат всего", "Снять отметки со всех применённых твиков — затем нажмите «Отменить изменения»", MarkAllAppliedForRevert));
            row3.Children.Add(MakeChip("🛡 Исключение Defender…", "Добавить папку (рендеры, кэш, проекты) в исключения Microsoft Defender", AddDefenderExclusionFlow));
            row3.Children.Add(MakeChip("🛡 Убрать мои исключения", "Убрать из исключений Defender все папки, добавленные этой программой", RemoveDefenderExclusionsFlow));
            row3.Children.Add(MakeChip("📂 Журналы и копии", "Открыть папку с журналами, резервными копиями реестра (.reg) и снимками твиков", OpenDataFolder));
            root.Children.Add(row3);

            return root;
        }

        private TextBlock MakeToolbarLabel(string text) => new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(168, 196, 174)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 3)
        };

        private Border MakeChip(string text, string tooltip, Action onClick)
        {
            var normal = Color.FromRgb(24, 38, 42);
            var hover  = Color.FromRgb(30, 50, 56);

            var chip = new Border
            {
                Background = new SolidColorBrush(normal),
                BorderBrush = new SolidColorBrush(Color.FromRgb(40, 85, 95)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 5, 3),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tooltip,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(232, 245, 236)),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            // Tag = "selected" у выбранного фильтра — такая «пилюля» не меняет цвет при наведении
            chip.MouseEnter += (s, e) => { if (!(chip.Tag is string t && t == "selected")) chip.Background = new SolidColorBrush(hover); };
            chip.MouseLeave += (s, e) => { if (!(chip.Tag is string t && t == "selected")) chip.Background = new SolidColorBrush(normal); };
            chip.MouseLeftButtonUp += (s, e) => onClick();
            return chip;
        }

        private void AddFilterChip(Panel panel, TweakFilter filter, string text)
        {
            var chip = MakeChip(text, "Показать: " + text.ToLowerInvariant(), () =>
            {
                tweakFilter = filter;
                UpdateFilterChips();
                RenderTweakList();
            });
            filterChips[filter] = chip;
            panel.Children.Add(chip);
        }

        private void UpdateFilterChips()
        {
            foreach (var pair in filterChips)
            {
                bool selected = pair.Key == tweakFilter;
                pair.Value.Tag = selected ? "selected" : null;
                pair.Value.Background = new SolidColorBrush(selected ? Color.FromRgb(30, 80, 48) : Color.FromRgb(24, 38, 42));
                pair.Value.BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(46, 125, 79) : Color.FromRgb(40, 85, 95));
            }
        }

        // ═══════════════════════════════════════════════════════
        // БЕЙДЖИ НА КАРТОЧКЕ ТВИКА
        // ═══════════════════════════════════════════════════════

        private IEnumerable<UIElement> CreateBadges(string tweakKey)
        {
            var entry = TweakUi.Get(tweakKey);
            if (entry == null) yield break;

            if (entry.Risk == TweakRisk.Risky)
                yield return MakeBadge("⛔ риск", Color.FromRgb(224, 90, 80),
                    "Высокий риск: может ослабить защиту системы или нарушить её работу. Создайте точку восстановления.");
            else if (entry.Risk == TweakRisk.Caution)
                yield return MakeBadge("⚠ осторожно", Color.FromRgb(230, 160, 40),
                    "Может изменить поведение системы или отключить нужную вам функцию. Прочитайте описание.");

            if (entry.MinBuild >= 22000)
                yield return MakeBadge(entry.MinBuild >= 26100 ? "Win11 24H2+" : "Win11", Color.FromRgb(100, 165, 225),
                    TweakUi.IsSupported(tweakKey)
                        ? "Работает в Windows 11 (сборка " + entry.MinBuild + " и новее)"
                        : "Недоступно: нужна сборка " + entry.MinBuild + ", у вас " + TweakUi.OsBuild);

            if (tweakEngine.NeedsRestart(tweakKey))
                yield return MakeBadge("↻ перезагрузка", Color.FromRgb(150, 175, 155),
                    "Для полного эффекта нужна перезагрузка (или перезапуск Проводника)");
        }

        private static Border MakeBadge(string text, Color color, string tooltip) => new Border
        {
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(5, 0, 5, 1),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B)),
            Background = new SolidColorBrush(Color.FromArgb(35, color.R, color.G, color.B)),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = tooltip,
            Child = new TextBlock { Text = text, FontSize = 9, Foreground = new SolidColorBrush(color) }
        };

        private static string RiskPrefix(string tweakKey)
        {
            string icon = TweakUi.RiskIcon(tweakKey);
            return icon.Length == 0 ? "" : icon + " ";
        }

        // ═══════════════════════════════════════════════════════
        // ПРЕСЕТЫ
        // ═══════════════════════════════════════════════════════

        private void ApplyPreset(TweakPreset preset)
        {
            if (isBusy) return;

            var keys = preset.Keys
                .Where(k => TweakUi.Has(k) && TweakUi.IsSupported(k) && !tweakEngine.IsTweakApplied(k))
                .ToList();

            if (keys.Count == 0)
            {
                ThemedDialog.Show("Все твики этого пресета уже применены или недоступны в вашей версии Windows.",
                    "Пресет", DialogIcon.Info, this);
                return;
            }

            bool confirmed = ThemedDialog.Confirm(
                $"Пресет «{preset.Name}»\n{preset.Description}\n\n" +
                $"Будет отмечено твиков: {keys.Count}\n\n{BuildTweakList(keys, 16)}\n\n" +
                "Твики только отмечаются — применение запускается кнопкой «Применить изменения».",
                "Пресет", DialogIcon.Question, this);
            if (!confirmed) return;

            foreach (var key in keys)
                tweakEngine.EnableTweak(key);

            RefreshAllCheckboxes();
            StatusText.Text = $"Пресет «{preset.Name}»: отмечено твиков — {keys.Count}. Нажмите «Применить изменения».";
        }

        // ═══════════════════════════════════════════════════════
        // ПРОФИЛИ
        // ═══════════════════════════════════════════════════════

        private void ExportProfile()
        {
            var keys = tweakEngine.GetAppliedTweaks()
                .Union(tweakEngine.GetEnabledTweaks())
                .Where(k => !tweakEngine.IsOneShot(k))
                .ToList();

            if (keys.Count == 0)
            {
                ThemedDialog.Show("Нет применённых или отмеченных твиков для экспорта.", "Экспорт профиля", DialogIcon.Info, this);
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Экспорт профиля твиков",
                Filter = "Профиль WindowsTweaks (*.json)|*.json",
                FileName = "WindowsTweaks_profile.json",
                DefaultExt = ".json"
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                TweakProfile.Save(dialog.FileName, keys);
                StatusText.Text = $"✅ Профиль сохранён: {Path.GetFileName(dialog.FileName)}";
                ThemedDialog.Show(
                    $"Сохранено твиков: {keys.Count}\n\n{dialog.FileName}\n\n" +
                    "Применить без интерфейса (например, из скрипта или при сборке образа):\n" +
                    $"WindowsTweaks.exe --apply \"{dialog.FileName}\" --silent",
                    "Экспорт профиля", DialogIcon.Success, this);
            }
            catch (Exception ex)
            {
                ThemedDialog.Show($"Не удалось сохранить профиль:\n{ex.Message}", "Ошибка", DialogIcon.Error, this);
            }
        }

        private void ImportProfile()
        {
            if (isBusy) return;

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт профиля твиков",
                Filter = "Профиль WindowsTweaks (*.json)|*.json|Все файлы (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;

            if (!TweakProfile.TryResolve(dialog.FileName, out var requested, out string name, out string error))
            {
                ThemedDialog.Show("Не удалось прочитать профиль:\n" + error, "Импорт профиля", DialogIcon.Error, this);
                return;
            }

            var unknown     = requested.Where(k => !TweakUi.Has(k)).ToList();
            var unsupported = requested.Where(k => TweakUi.Has(k) && !TweakUi.IsSupported(k)).ToList();
            var toMark      = requested
                .Where(k => TweakUi.Has(k) && TweakUi.IsSupported(k) && !tweakEngine.IsOneShot(k) && !tweakEngine.IsTweakApplied(k))
                .ToList();

            if (toMark.Count == 0)
            {
                ThemedDialog.Show("Все твики из профиля уже применены, недоступны в вашей версии Windows или неизвестны программе.",
                    "Импорт профиля", DialogIcon.Info, this);
                return;
            }

            string notes = "";
            if (unsupported.Count > 0) notes += $"\n\nПропущено (недоступно в вашей версии Windows): {unsupported.Count}";
            if (unknown.Count > 0)     notes += $"\nПропущено (неизвестные твики): {unknown.Count}";

            bool confirmed = ThemedDialog.Confirm(
                $"Профиль «{name}»\n\nБудет отмечено твиков: {toMark.Count}\n\n{BuildTweakList(toMark, 16)}{notes}\n\n" +
                "Твики только отмечаются — применение запускается кнопкой «Применить изменения».",
                "Импорт профиля", DialogIcon.Question, this);
            if (!confirmed) return;

            foreach (var key in toMark)
                tweakEngine.EnableTweak(key);

            RefreshAllCheckboxes();
            StatusText.Text = $"Профиль «{name}»: отмечено твиков — {toMark.Count}. Нажмите «Применить изменения».";
        }

        private void ClearPendingMarks()
        {
            var pending = tweakEngine.GetEnabledButNotAppliedTweaks();
            foreach (var key in pending)
                tweakEngine.DisableTweak(key);

            RefreshAllCheckboxes();
            StatusText.Text = pending.Count == 0 ? "Нет отметок, которые можно снять." : $"Снято отметок: {pending.Count}";
        }

        private void MarkAllAppliedForRevert()
        {
            var applied = tweakEngine.GetAppliedTweaks();
            if (applied.Count == 0)
            {
                ThemedDialog.Show("Применённых твиков нет — откатывать нечего.", "Откат", DialogIcon.Info, this);
                return;
            }

            bool confirmed = ThemedDialog.Confirm(
                $"С {applied.Count} применённых твиков будет снята отметка.\n\n" +
                "Сами изменения откатятся только после нажатия кнопки «Отменить изменения».",
                "Подготовить откат", DialogIcon.Question, this);
            if (!confirmed) return;

            foreach (var key in applied)
                tweakEngine.DisableTweak(key);

            RefreshAllCheckboxes();
            StatusText.Text = "Отметки сняты. Нажмите «Отменить изменения», чтобы откатить все твики.";
        }

        // ═══════════════════════════════════════════════════════
        // ИСКЛЮЧЕНИЯ DEFENDER И ПАПКА ДАННЫХ
        // ═══════════════════════════════════════════════════════

        private async void AddDefenderExclusionFlow()
        {
            if (isBusy) return;

            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка для исключения из проверки Microsoft Defender" };
            if (dialog.ShowDialog(this) != true) return;
            string folder = dialog.FolderName;

            bool confirmed = ThemedDialog.Confirm(
                $"Добавить папку в исключения Microsoft Defender?\n\n{folder}\n\n" +
                "Файлы в ней перестанут проверяться антивирусом. Добавляйте только папки рендеров, кэша и проектов, " +
                "которым вы доверяете.",
                "Исключение Defender", DialogIcon.Warning, this);
            if (!confirmed) return;

            isBusy = true;
            try
            {
                StatusText.Text = "⏳ Добавление исключения Defender...";
                await Task.Run(() => tweakEngine.AddDefenderExclusion(folder));
                StatusText.Text = "✅ Исключение Defender добавлено";
                ThemedDialog.Show($"Папка добавлена в исключения:\n{folder}", "Исключение Defender", DialogIcon.Success, this);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ Не удалось добавить исключение Defender";
                ThemedDialog.Show($"Не удалось добавить исключение:\n{ex.Message}", "Ошибка", DialogIcon.Error, this);
            }
            finally
            {
                isBusy = false;
            }
        }

        private async void RemoveDefenderExclusionsFlow()
        {
            if (isBusy) return;

            var folders = tweakEngine.GetAppDefenderExclusions();
            if (folders.Count == 0)
            {
                ThemedDialog.Show("Программа не добавляла исключений Defender — убирать нечего.", "Исключения Defender", DialogIcon.Info, this);
                return;
            }

            bool confirmed = ThemedDialog.Confirm(
                "Будут убраны из исключений Defender папки:\n\n• " + string.Join("\n• ", folders),
                "Исключения Defender", DialogIcon.Question, this);
            if (!confirmed) return;

            isBusy = true;
            try
            {
                int removed = await Task.Run(() => tweakEngine.RemoveAppDefenderExclusions());
                StatusText.Text = $"✅ Убрано исключений Defender: {removed}";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ Не удалось убрать часть исключений";
                ThemedDialog.Show(ex.Message, "Ошибка", DialogIcon.Error, this);
            }
            finally
            {
                isBusy = false;
            }
        }

        private void OpenDataFolder()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsTweaks");
            try { Directory.CreateDirectory(dir); } catch { }
            StartProcess("explorer.exe", $"\"{dir}\"");
        }
    }
}
