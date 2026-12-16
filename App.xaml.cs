using System.Configuration;
using System.Data;
using System.Windows;
using System.Windows.Controls;

namespace WpfApp1
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private void CopyTextMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && ItemsControl.ItemsControlFromItemContainer(item) is ContextMenu menu &&
                menu.PlacementTarget is TextBlock textBlock)
                Clipboard.SetText(textBlock.Text);
        }
    }

}
