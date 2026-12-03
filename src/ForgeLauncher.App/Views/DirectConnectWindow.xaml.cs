using System.Windows;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.App.Views;

public partial class DirectConnectWindow : Window
{
    private DirectConnectRequest? _result;

    public DirectConnectWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => AddressBox.Focus();
    }

    public static DirectConnectRequest? Prompt(Window? owner)
    {
        var w = new DirectConnectWindow();
        if (owner is not null) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return w.ShowDialog() == true ? w._result : null;
    }

    private void OnConnect(object sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text.Trim();
        if (address.Length == 0)
        {
            ShowError("Enter the server address.");
            return;
        }

        int? queryPort = null;
        var portText = QueryPortBox.Text.Trim();
        if (portText.Length > 0)
        {
            if (!int.TryParse(portText, out var p) || p is <= 0 or > 65535)
            {
                ShowError("The query port should be a number between 1 and 65535.");
                return;
            }
            queryPort = p;
        }

        var password = PasswordInput.Password;
        _result = new DirectConnectRequest(address, queryPort, string.IsNullOrEmpty(password) ? null : password);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
