using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowsTweaks
{
    public partial class MainWindow : Window
    {
        private readonly TweakEngine tweakEngine;
        private readonly Dictionary<int, Action> contentLoaders;

        public MainWindow()
        {
            tweakEngine = new TweakEngine();

            contentLoaders = new Dictionary<int, Action>
            {
                { 0, LoadPerformanceContent },
                { 1, LoadPrivacyContent },
                { 2, LoadNetworkContent },
                { 3, LoadAppearanceContent },
                { 4, LoadServicesContent },
                { 5, LoadAdministrationContent },
                { 6, LoadUtilitiesContent }
            };

            InitializeComponent();
            NavigationList.SelectedIndex = 0;
            LoadPerformanceContent();

            Loaded += async (s, e) => await CheckAppliedTweaksStateAsync();
        }

        /// <summary>
        /// При запуске сверяет «применённые» твики с реальным состоянием системы.
        /// Если Windows (обновление, политика) или другая программа сбросила настройку,
        /// твик возвращается в «ожидает применения» — кнопка «Применить» вернёт его.
        /// </summary>
        private async System.Threading.Tasks.Task CheckAppliedTweaksStateAsync()
        {
            try
            {
                var drifted = await System.Threading.Tasks.Task.Run(() => tweakEngine.FindDriftedTweaks());
                if (drifted.Count == 0) return;

                tweakEngine.ResetToPending(drifted);

                var names = new System.Text.StringBuilder();
                foreach (var key in drifted)
                    names.AppendLine("  •  " + tweakEngine.GetDescription(key));

                ThemedDialog.Show(
                    "Эти твики были применены раньше, но сейчас в системе не действуют\n" +
                    "(настройку сбросило обновление Windows, политика или другая программа):\n\n" +
                    names +
                    "\nОни снова отмечены как ожидающие — нажмите «Применить», чтобы вернуть их.",
                    "Состояние твиков изменилось",
                    DialogIcon.Warning, this);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Проверка состояния твиков: " + ex.Message);
            }
        }

        private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
            }
            else
            {
                DragMove();
            }
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState.Minimized;

        private void BtnMaximize_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;

        private void BtnClose_Click(object sender, RoutedEventArgs e)
            => Close();

        private void NavigationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (contentLoaders == null || NavigationList.SelectedIndex < 0)
                return;

            searchText = "";   // запрос поиска не переносим на другую страницу

            if (contentLoaders.ContainsKey(NavigationList.SelectedIndex))
                contentLoaders[NavigationList.SelectedIndex]();
        }

    }
}
