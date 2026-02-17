using CommunityToolkit.Mvvm.ComponentModel;
using UABEANext4.Interfaces;

namespace VRChatWorldUtilsPlugin.ViewModels.Dialogs;

public partial class NamedStringEditDialogViewModel : ObservableObject, IDialogAware<string?>
{
    [ObservableProperty]
    private string _description;

    [ObservableProperty]
    private string _fieldName;

    [ObservableProperty]
    private string _value;

    [ObservableProperty]
    private string _valueWatermark;

    [ObservableProperty]
    private string _confirmButtonText;

    public string Title { get; }
    public int Width => 560;
    public int Height => 220;
    public bool IsModal => true;

    public event Action<string?>? RequestClose;

    public NamedStringEditDialogViewModel(
        string title,
        string description,
        string fieldName,
        string value,
        string valueWatermark = "Enter value...",
        string confirmButtonText = "OK")
    {
        Title = title;
        Description = description;
        FieldName = fieldName;
        Value = value;
        ValueWatermark = valueWatermark;
        ConfirmButtonText = confirmButtonText;
    }

    public void BtnOk_Click()
    {
        RequestClose?.Invoke(Value);
    }

    public void BtnCancel_Click()
    {
        RequestClose?.Invoke(null);
    }
}
