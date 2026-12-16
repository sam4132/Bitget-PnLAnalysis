using System.Windows;

namespace WpfApp1;

public partial class SyncLogWindow : Window
{
    public SyncLogWindow() => InitializeComponent();

    public void AddEntry(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => AddEntry(message));
            return;
        }
        LogTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogTextBox.ScrollToEnd();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(LogTextBox.Text);
    }
}
