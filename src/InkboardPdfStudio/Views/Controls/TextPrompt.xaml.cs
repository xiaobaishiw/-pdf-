using System.Windows;

namespace InkboardPdfStudio.Views.Controls;

public partial class TextPrompt : Window
{
    private readonly Func<string, string?> _validate;
    public string Value => ValueField.Text.Trim();

    public TextPrompt(DependencyObject parent, string title, string description, string value, string action, Func<string, string?> validate)
    {
        InitializeComponent();
        Owner = GetWindow(parent);
        Title = Heading.Text = title;
        Hint.Text = description;
        ValueField.Text = value;
        Confirm.Content = action;
        _validate = validate;
        Loaded += (_, _) => { ValueField.Focus(); ValueField.SelectAll(); };
    }

    private void Submit(object sender, RoutedEventArgs e)
    {
        if (_validate(Value) is { } error)
        {
            ErrorLabel.Text = error;
            ValueField.Focus();
            return;
        }
        DialogResult = true;
    }
}
