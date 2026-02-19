using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin.Views.Dialogs;

public class UdonSerializedAssetEditorDialogView : UserControl
{
    public UdonSerializedAssetEditorDialogView()
    {
        Background = Application.Current?.FindResource("DockThemeBackgroundBrush") as IBrush;

        var root = new Grid
        {
            Margin = new Thickness(12),
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto")
        };

        var summary = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, 8),
            FontWeight = FontWeight.SemiBold
        };
        summary.Bind(TextBlock.TextProperty, new Binding("Summary"));
        Grid.SetRow(summary, 0);

        var grid = new DataGrid
        {
            IsReadOnly = false,
            AutoGenerateColumns = false,
            CanUserResizeColumns = true,
            CanUserSortColumns = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            Background = Application.Current?.FindResource("DockThemeListBackgroundBrush") as IBrush
        };
        grid.BeginningEdit += (_, e) =>
        {
            if (e.Row?.DataContext is OdinNodeFlatEntry row && !row.IsEditable)
            {
                e.Cancel = true;
            }
        };
        grid.Bind(DataGrid.ItemsSourceProperty, new Binding("Entries"));
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Field",
            Width = new DataGridLength(2, DataGridLengthUnitType.Star),
            MinWidth = 260,
            CellTemplate = new FuncDataTemplate<OdinNodeFlatEntry>((_, _) =>
            {
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var expandButton = new Button
                {
                    Width = 22,
                    Height = 22,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    FontSize = 11
                };
                expandButton.Bind(ContentControl.ContentProperty, new Binding("ExpandGlyph"));
                expandButton.Bind(IsEnabledProperty, new Binding("HasChildren"));
                expandButton.Click += (_, _) =>
                {
                    if (expandButton.DataContext is OdinNodeFlatEntry row && row.HasChildren)
                    {
                        row.IsExpanded = !row.IsExpanded;
                    }
                };

                var nameText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center
                };
                nameText.Bind(TextBlock.TextProperty, new Binding("DisplayName"));

                panel.Children.Add(expandButton);
                panel.Children.Add(nameText);
                return panel;
            })
        });
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "Kind",
            Binding = new Binding("Kind"),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            MinWidth = 150,
            IsReadOnly = true
        });
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "Value",
            Binding = new Binding("Value", BindingMode.TwoWay),
            Width = new DataGridLength(3, DataGridLengthUnitType.Star),
            MinWidth = 320
        });
        Grid.SetRow(grid, 1);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var saveBtn = new Button
        {
            Content = "Save",
            Width = 90,
            Height = 30,
            IsDefault = true
        };
        saveBtn.Click += (_, _) => (DataContext as UdonSerializedAssetEditorDialogViewModel)?.BtnSave_Click();

        var closeBtn = new Button
        {
            Content = "Close",
            Width = 90,
            Height = 30,
            IsCancel = true
        };
        closeBtn.Click += (_, _) => (DataContext as UdonSerializedAssetEditorDialogViewModel)?.BtnClose_Click();

        var status = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = Brushes.OrangeRed,
            TextWrapping = TextWrapping.Wrap
        };
        status.Bind(TextBlock.TextProperty, new Binding("StatusMessage"));
        Grid.SetRow(status, 2);

        actions.Children.Add(saveBtn);
        actions.Children.Add(closeBtn);
        Grid.SetRow(actions, 3);

        root.Children.Add(summary);
        root.Children.Add(grid);
        root.Children.Add(status);
        root.Children.Add(actions);

        Content = root;
    }
}
