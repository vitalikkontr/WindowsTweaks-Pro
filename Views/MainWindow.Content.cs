using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowsTweaks
{
    public partial class MainWindow
    {
        private void LoadPerformanceContent() => LoadTweakPage(0);

        private void LoadPrivacyContent() => LoadTweakPage(1);

        private void LoadNetworkContent() => LoadTweakPage(2);

        private void LoadAppearanceContent() => LoadTweakPage(3);

        private void LoadServicesContent() => LoadTweakPage(4);

        private void LoadAdministrationContent()
        {
            if (ContentPanel == null) return;

            ContentPanel.Children.Clear();
            tweakHost = null;

            var title = CreateTitle("👨‍💼 Администрирование");
            ContentPanel.Children.Add(title);

            // ─── Твик CMD ───
            AddTweakCheckbox("Восстановить запуск CMD из папки", "RestoreCmdHereContext",
                "Добавляет пункт «Открыть окно команд здесь» в контекстное меню папок и фона папки");

            AddSectionSeparator("🖱️ Контекстное меню «Этот компьютер»");

            // Статус + кнопки в одну строку
            AddCompactContextMenuBlock(
                ComputerContextMenu.AreToolsInstalled(),
                AddContextMenuItems_Click,
                RemoveContextMenuItems_Click,
                DiagnosticContextMenu_Click
            );

            AddSectionSeparator("🖥 Контекстное меню «Рабочего стола»");

            AddCompactContextMenuBlock(
                DesktopContextMenu.AreDesktopToolsInstalled(),
                AddDesktopContextMenuItems_Click,
                RemoveDesktopContextMenuItems_Click,
                DiagnosticDesktopContextMenu_Click
            );

            AddSectionSeparator("🚀 Быстрый запуск");

            // Сетка 3 колонки
            var grid = new System.Windows.Controls.WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 0)
            };

            grid.Children.Add(MakeQuickTile("🖥️", "Администрирование",    OpenAdministration));
            grid.Children.Add(MakeQuickTile("🛡️", "Безопасный режим",     OpenSafeMode));
            grid.Children.Add(MakeQuickTile("🔌", "Диспетчер устройств",  OpenDeviceManager));
            grid.Children.Add(MakeQuickTile("⚙️", "Панель управления",    OpenControlPanel));
            grid.Children.Add(MakeQuickTile("📦", "Программы",            OpenProgramsAndFeatures));
            grid.Children.Add(MakeQuickTile("📋", "Групп. политика",      OpenGroupPolicy));
            grid.Children.Add(MakeQuickTile("🔧", "Службы",               OpenServices));
            grid.Children.Add(MakeQuickTile("💾", "Управл. дисками",      OpenDiskManagement));
            grid.Children.Add(MakeQuickTile("👤", "Управл. компьютером",  OpenComputerManagement));
            grid.Children.Add(MakeQuickTile("🌐", "Сеть",                 OpenNetworkConnections));
            grid.Children.Add(MakeQuickTile("📊", "Монитор ресурсов",     OpenResourceMonitor));
            grid.Children.Add(MakeQuickTile("🔍", "Просмотр событий",     OpenEventViewer));

            ContentPanel.Children.Add(grid);

            StatusText.Text = "Администрирование: выберите инструмент";
        }

        // Компактный блок статус + 3 кнопки
        private void AddCompactContextMenuBlock(
            bool installed,
            RoutedEventHandler onAdd,
            RoutedEventHandler onRemove,
            RoutedEventHandler onDiag)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 6)
            };

            // Индикатор статуса
            var badge = new Border
            {
                Background      = installed
                    ? new SolidColorBrush(Color.FromRgb(18, 42, 26))
                    : new SolidColorBrush(Color.FromRgb(40, 20, 18)),
                BorderBrush     = installed
                    ? new SolidColorBrush(Color.FromRgb(46, 100, 65))
                    : new SolidColorBrush(Color.FromRgb(120, 40, 38)),
                BorderThickness = new Thickness(1),
                CornerRadius    = new CornerRadius(5),
                Padding         = new Thickness(8, 4, 8, 4),
                Margin          = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            badgeRow.Children.Add(new TextBlock
            {
                Text      = installed ? "✓" : "✕",
                FontSize  = 11,
                Foreground = installed
                    ? new SolidColorBrush(Color.FromRgb(76, 175, 120))
                    : new SolidColorBrush(Color.FromRgb(200, 80, 75)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin    = new Thickness(0, 0, 5, 0)
            });
            badgeRow.Children.Add(new TextBlock
            {
                Text      = installed ? "Установлено" : "Не установлено",
                FontSize  = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = installed
                    ? new SolidColorBrush(Color.FromRgb(76, 175, 120))
                    : new SolidColorBrush(Color.FromRgb(200, 80, 75)),
                VerticalAlignment = VerticalAlignment.Center
            });
            badge.Child = badgeRow;
            panel.Children.Add(badge);

            panel.Children.Add(MakeActionButton("+ Добавить",   ButtonKind.Add,     onAdd));
            panel.Children.Add(MakeActionButton("🗑 Удалить",    ButtonKind.Remove,  onRemove));
            panel.Children.Add(MakeActionButton("🔍 Диагностика", ButtonKind.Neutral, onDiag));

            ContentPanel.Children.Add(panel);
        }

        // Плитка быстрого запуска
        private Border MakeQuickTile(string emoji, string label, Action action)
        {
            var tile = new Border
            {
                Width           = 118,
                Height          = 52,
                Background      = new SolidColorBrush(Color.FromRgb(24, 32, 25)),
                BorderBrush     = new SolidColorBrush(Color.FromRgb(36, 51, 40)),
                BorderThickness = new Thickness(1),
                CornerRadius    = new CornerRadius(6),
                Margin          = new Thickness(0, 0, 5, 5),
                Cursor          = System.Windows.Input.Cursors.Hand
            };

            var inner = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment   = VerticalAlignment.Center
            };
            inner.Children.Add(new TextBlock
            {
                Text                = emoji,
                FontSize            = 16,
                Foreground          = new SolidColorBrush(Color.FromRgb(232, 245, 236)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin              = new Thickness(0, 0, 0, 2)
            });
            inner.Children.Add(new TextBlock
            {
                Text                = label,
                FontSize            = 9,
                Foreground          = new SolidColorBrush(Color.FromRgb(232, 245, 236)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment       = TextAlignment.Center,
                TextWrapping        = TextWrapping.Wrap,
                MaxWidth            = 106
            });
            tile.Child = inner;

            tile.MouseEnter += (s, e) =>
            {
                tile.Background  = new SolidColorBrush(Color.FromRgb(30, 48, 33));
                tile.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 175, 120));
            };
            tile.MouseLeave += (s, e) =>
            {
                tile.Background  = new SolidColorBrush(Color.FromRgb(24, 32, 25));
                tile.BorderBrush = new SolidColorBrush(Color.FromRgb(36, 51, 40));
            };
            tile.MouseLeftButtonDown += (s, e) => action?.Invoke();

            return tile;
        }

        private void LoadUtilitiesContent()
        {
            if (ContentPanel == null) return;

            ContentPanel.Children.Clear();
            tweakHost = null;

            var title = CreateTitle("🛠️ Системные утилиты");
            ContentPanel.Children.Add(title);

            AddUtilityButton("🧹", "Очистка диска",                 "Запустить Disk Cleanup",                     CleanupDisk);
            AddUtilityButton("📊", "Диспетчер задач",               "Открыть Task Manager",                       OpenTaskManager);
            AddUtilityButton("🖥️", "Системная информация",          "Открыть msinfo32",                           OpenSystemInfo);
            AddUtilityButton("📁", "Редактор реестра",              "Открыть regedit",                            OpenRegistryEditor);
            AddUtilityButton("⚡", "Управление энергопитанием",     "Открыть powercfg",                           OpenPowerConfig);
            AddUtilityButton("🔧", "Службы Windows",                "Открыть services.msc",                       OpenServices);
            AddUtilityButton("💾", "Управление дисками",            "Открыть diskmgmt",                           OpenDiskManagement);
            
            AddUtilityButton("💿", "Резервное копирование драйверов","Создать резервную копию на Рабочем столе",   BackupDrivers);

            StatusText.Text = "Утилиты: выберите действие";
        }

        // ═══════════════════════════════════════════════════════
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ UI
        // ═══════════════════════════════════════════════════════

    }
}
