using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin.Views.Dialogs;

public class NamedStringEditDialogView : UserControl
{
    public NamedStringEditDialogView()
    {
        Background = Application.Current?.FindResource("DockThemeBackgroundBrush") as Avalonia.Media.IBrush;

        var root = new Grid
        {
            Margin = new Thickness(12),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*")
        };

        var desc = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap
        };
        desc.Bind(TextBlock.TextProperty, new Binding("Description"));
        Grid.SetRow(desc, 0);

        var fieldName = new TextBlock
        {
            Margin = new Thickness(0, 12, 0, 4)
        };
        fieldName.Bind(TextBlock.TextProperty, new Binding("FieldName"));
        Grid.SetRow(fieldName, 1);

        var input = new TextBox
        {
            Height = 32,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        input.Bind(TextBox.TextProperty, new Binding("Value", BindingMode.TwoWay));
        input.Bind(TextBox.WatermarkProperty, new Binding("ValueWatermark"));
        Grid.SetRow(input, 2);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Spacing = 8,
            Margin = new Thickness(0, 16, 0, 0)
        };

        var okBtn = new Button
        {
            Width = 80,
            Height = 28,
            IsDefault = true
        };
        okBtn.Bind(Button.ContentProperty, new Binding("ConfirmButtonText"));
        okBtn.Click += (_, _) => (DataContext as NamedStringEditDialogViewModel)?.BtnOk_Click();

        var cancelBtn = new Button
        {
            Content = "Cancel",
            Width = 80,
            Height = 28,
            IsCancel = true
        };
        cancelBtn.Click += (_, _) => (DataContext as NamedStringEditDialogViewModel)?.BtnCancel_Click();

        buttons.Children.Add(okBtn);
        buttons.Children.Add(cancelBtn);
        Grid.SetRow(buttons, 3);

        root.Children.Add(desc);
        root.Children.Add(fieldName);
        root.Children.Add(input);
        root.Children.Add(buttons);

        Content = root;
    }
}
