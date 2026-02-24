using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin.Views.Dialogs;

public class BundleHeaderFixDialogView : UserControl
{
    public BundleHeaderFixDialogView()
    {
        Background = Application.Current?.FindResource("DockThemeBackgroundBrush") as IBrush;

        var root = new Grid
        {
            Margin = new Thickness(12),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto")
        };

        var desc = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        desc.Bind(TextBlock.TextProperty, new Binding("Description"));
        Grid.SetRow(desc, 0);

        root.Children.Add(CreateLabeledTextBox("Header Version", "HeaderVersionText", 1));
        root.Children.Add(CreateLabeledTextBox("Version", "GenerationVersion", 2));
        root.Children.Add(CreateLabeledTextBox("Unity Version", "UnityVersion", 3));
        root.Children.Add(CreateOutputPathRow(4));

        var status = new TextBlock
        {
            Foreground = Brushes.OrangeRed,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        status.Bind(TextBlock.TextProperty, new Binding("StatusMessage"));
        Grid.SetRow(status, 5);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var okBtn = new Button
        {
            Content = "OK",
            Width = 90,
            Height = 30,
            IsDefault = true
        };
        okBtn.Click += (_, _) => (DataContext as BundleHeaderFixDialogViewModel)?.BtnOk_Click();

        var cancelBtn = new Button
        {
            Content = "Cancel",
            Width = 90,
            Height = 30,
            IsCancel = true
        };
        cancelBtn.Click += (_, _) => (DataContext as BundleHeaderFixDialogViewModel)?.BtnCancel_Click();

        buttons.Children.Add(okBtn);
        buttons.Children.Add(cancelBtn);
        Grid.SetRow(buttons, 6);

        root.Children.Add(desc);
        root.Children.Add(status);
        root.Children.Add(buttons);

        Content = root;
    }

    private static Grid CreateLabeledTextBox(string labelText, string bindingPath, int rowIndex)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,*"),
            Margin = new Thickness(0, 6, 0, 0)
        };

        var label = new TextBlock
        {
            Text = labelText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 0);

        var box = new TextBox
        {
            Height = 30,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        box.Bind(TextBox.TextProperty, new Binding(bindingPath, BindingMode.TwoWay));
        Grid.SetColumn(box, 1);

        row.Children.Add(label);
        row.Children.Add(box);
        Grid.SetRow(row, rowIndex);
        return row;
    }

    private Grid CreateOutputPathRow(int rowIndex)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,*,Auto"),
            Margin = new Thickness(0, 6, 0, 0)
        };

        var label = new TextBlock
        {
            Text = "Output Path",
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 0);

        var box = new TextBox
        {
            Height = 30,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        box.Bind(TextBox.TextProperty, new Binding("OutputPath", BindingMode.TwoWay));
        Grid.SetColumn(box, 1);

        var browseBtn = new Button
        {
            Content = "Browse",
            Height = 30,
            Width = 90,
            Margin = new Thickness(8, 0, 0, 0)
        };
        browseBtn.Click += async (_, _) =>
        {
            if (DataContext is not BundleHeaderFixDialogViewModel vm)
                return;

            var topLevel = TopLevel.GetTopLevel(this);
            var storageProvider = topLevel?.StorageProvider;
            if (storageProvider == null)
                return;

            string currentPath = vm.OutputPath?.Trim() ?? string.Empty;
            string? suggestedFileName = Path.GetFileName(currentPath);

            var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                AllowMultiple = false
            });
            if (folders.Count == 0)
                return;

            string? selectedDir = folders[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(selectedDir))
                return;

            if (string.IsNullOrWhiteSpace(suggestedFileName))
                suggestedFileName = "bundle_fixed.vrcw";

            vm.OutputPath = Path.Combine(selectedDir, suggestedFileName);
        };
        Grid.SetColumn(browseBtn, 2);

        row.Children.Add(label);
        row.Children.Add(box);
        row.Children.Add(browseBtn);
        Grid.SetRow(row, rowIndex);
        return row;
    }
}
