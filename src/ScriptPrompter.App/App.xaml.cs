using System.Windows;
using System.Windows.Threading;

namespace ScriptPrompter.App;

public partial class App : Application
{
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
