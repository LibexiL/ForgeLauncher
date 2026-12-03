using System.Windows;

namespace ForgeLauncher.App.Views;

public partial class TextPromptWindow : Window
{
    private bool _isPassword;

    public TextPromptWindow()
    {
        InitializeComponent();
    }

    public static string? Prompt(Window? owner, string title, string message, string? initial, bool isPassword)
    {
        var w = new TextPromptWindow { Title = title };
        if (owner is not null) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        w.MessageText.Text = message;
        w._isPassword = isPassword;
        if (isPassword)
        {
            w.InputBox.Visibility = Visibility.Collapsed;
            w.PasswordInput.Visibility = Visibility.Visible;
            w.Loaded += (_, _) => w.PasswordInput.Focus();
        }
        else
        {
            w.InputBox.Text = initial ?? "";
            w.Loaded += (_, _) =>
            {
                w.InputBox.Focus();
                w.InputBox.SelectAll();
            };
        }

        if (w.ShowDialog() != true) return null;
        return isPassword ? w.PasswordInput.Password : w.InputBox.Text;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var value = _isPassword ? PasswordInput.Password : InputBox.Text;
        if (!_isPassword && string.IsNullOrWhiteSpace(value)) return;
        DialogResult = true;
    }
}
