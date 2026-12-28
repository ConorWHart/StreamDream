using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace StreamDream.Themes
{
    /// <summary>
    /// The "Choose a theme" popup, drawn over the whole window. Click a theme, or move with the
    /// arrow keys and press Enter. The close button, Esc or a click outside closes it.
    /// </summary>
    public partial class ThemePicker : UserControl
    {
        public event EventHandler<ThemeInfo>? ThemeChosen;
        public event EventHandler? CloseRequested;

        public ThemePicker() => InitializeComponent();

        public void Open(string currentThemeId)
        {
            // Filled on first use, so the previews cost nothing until then
            ThemeList.ItemsSource ??= ThemeCatalog.All;
            ThemeList.SelectedItem = ThemeCatalog.Find(currentThemeId);
            Visibility = Visibility.Visible;

            // Focus the current theme once the list has been laid out
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ThemeList.ItemContainerGenerator.ContainerFromItem(ThemeList.SelectedItem) is ListBoxItem item)
                {
                    item.Focus();
                }
            });
        }

        private void ThemeList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(ThemeList, source) is ListBoxItem { DataContext: ThemeInfo theme })
            {
                ThemeChosen?.Invoke(this, theme);
            }
        }

        private void ThemeList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is Key.Enter or Key.Space && ThemeList.SelectedItem is ThemeInfo theme)
            {
                e.Handled = true;
                ThemeChosen?.Invoke(this, theme);
            }
        }

        private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

        private void CloseButton_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
