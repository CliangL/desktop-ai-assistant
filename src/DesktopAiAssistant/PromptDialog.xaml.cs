using System.Windows;

namespace DesktopAiAssistant;

public partial class PromptDialog : Window
{
    public PromptDialog(string title, string prompt, string initialValue, bool isEnglish)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        ValueBox.Text = initialValue;
        if (isEnglish)
        {
            CancelButton.Content = "Cancel";
            OkButton.Content = "OK";
        }

        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    public string Value => ValueBox.Text.Trim();

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
