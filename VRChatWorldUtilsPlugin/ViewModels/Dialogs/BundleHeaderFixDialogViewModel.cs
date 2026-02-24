using CommunityToolkit.Mvvm.ComponentModel;
using UABEANext4.Interfaces;

namespace VRChatWorldUtilsPlugin.ViewModels.Dialogs;

public sealed class BundleHeaderFixDialogResult
{
    public uint HeaderVersion { get; }
    public string GenerationVersion { get; }
    public string UnityVersion { get; }
    public string OutputPath { get; }

    public BundleHeaderFixDialogResult(uint headerVersion, string generationVersion, string unityVersion, string outputPath)
    {
        HeaderVersion = headerVersion;
        GenerationVersion = generationVersion;
        UnityVersion = unityVersion;
        OutputPath = outputPath;
    }
}

public partial class BundleHeaderFixDialogViewModel : ObservableObject, IDialogAware<BundleHeaderFixDialogResult?>
{
    [ObservableProperty]
    private string _description;

    [ObservableProperty]
    private string _headerVersionText;

    [ObservableProperty]
    private string _generationVersion;

    [ObservableProperty]
    private string _unityVersion;

    [ObservableProperty]
    private string _outputPath;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public string Title { get; }
    public int Width => 680;
    public int Height => 275;
    public bool IsModal => true;

    public event Action<BundleHeaderFixDialogResult?>? RequestClose;

    public BundleHeaderFixDialogViewModel(
        string title,
        string sourceBundleName,
        uint defaultHeaderVersion,
        string defaultGenerationVersion,
        string defaultUnityVersion,
        string defaultOutputPath)
    {
        Title = title;
        Description = $"Source bundle: {sourceBundleName}\nConfigure values below and click OK. " +
                      "The file will be saved directly without asking for another path.";
        HeaderVersionText = defaultHeaderVersion.ToString();
        GenerationVersion = defaultGenerationVersion;
        UnityVersion = defaultUnityVersion;
        OutputPath = defaultOutputPath;
    }

    public void BtnOk_Click()
    {
        string headerVersionRaw = HeaderVersionText.Trim();
        string generationVersion = GenerationVersion.Trim();
        string unityVersion = UnityVersion.Trim();
        string outputPath = OutputPath.Trim();

        if (!uint.TryParse(headerVersionRaw, out uint headerVersion))
        {
            StatusMessage = "Header Version must be an unsigned integer (e.g. 7).";
            return;
        }

        if (string.IsNullOrWhiteSpace(generationVersion))
        {
            StatusMessage = "Version field cannot be empty.";
            return;
        }

        if (string.IsNullOrWhiteSpace(unityVersion))
        {
            StatusMessage = "Unity Version cannot be empty.";
            return;
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            StatusMessage = "Output Path cannot be empty.";
            return;
        }

        string outputFileName = Path.GetFileName(outputPath);
        if (string.IsNullOrWhiteSpace(outputFileName))
        {
            StatusMessage = "Output Path must include a file name.";
            return;
        }

        if (outputFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            StatusMessage = "Output file name contains invalid characters.";
            return;
        }

        string? outputDir = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            StatusMessage = "Output Path must include a directory.";
            return;
        }

        if (!Directory.Exists(outputDir))
        {
            StatusMessage = "Output directory does not exist.";
            return;
        }

        RequestClose?.Invoke(new BundleHeaderFixDialogResult(
            headerVersion,
            generationVersion,
            unityVersion,
            outputPath));
    }

    public void BtnCancel_Click()
    {
        RequestClose?.Invoke(null);
    }
}
