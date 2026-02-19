using AssetsTools.NET;
using AssetsTools.NET.Extra;
using UABEANext4.AssetWorkspace;

namespace VRChatWorldUtilsPlugin;

internal static class PluginAssetHelpers
{
    public static bool IsMonoBehaviourOfClass(Workspace workspace, AssetInst asset, string className)
    {
        if (asset.Type != AssetClassID.MonoBehaviour)
            return false;

        if (string.IsNullOrWhiteSpace(className))
            return false;

        if (!TryGetMonoBehaviourScriptIndex(asset, out var scriptIndex))
            return false;

        if (TryGetTypeTreeRootClassName(asset, scriptIndex, out var typeTreeClassName) &&
            string.Equals(typeTreeClassName, className, StringComparison.Ordinal))
        {
            return true;
        }

        if (TryGetMonoScriptClassName(workspace, asset, scriptIndex, out var monoScriptClassName) &&
            string.Equals(monoScriptClassName, className, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static IEnumerable<AssetInst> EnumerateLoadedMonoBehaviours(Workspace workspace)
    {
        foreach (var wsItem in WorkspaceItem.GetAssetsFileWorkspaceItems(workspace.RootItems))
        {
            if (wsItem.Object is not AssetsFileInstance fileInst)
                continue;

            foreach (var rawInfo in fileInst.file.AssetInfos)
            {
                var asset = rawInfo as AssetInst ?? new AssetInst(fileInst, rawInfo);
                if (asset.Type == AssetClassID.MonoBehaviour)
                    yield return asset;
            }
        }
    }

    public static BundleFileInstance GetTargetBundle(IList<AssetInst> selection)
    {
        var bundles = selection
            .Select(s => s.FileInstance.parentBundle)
            .Distinct()
            .ToList();

        if (bundles.Count == 0 || bundles[0] == null)
        {
            throw new Exception("Selection is not from a bundle file.");
        }

        if (bundles.Count != 1 || bundles.Any(b => b == null))
        {
            throw new Exception("Please select assets from exactly one bundle.");
        }

        return bundles[0];
    }

    public static byte[] ReadArrayOfByteField(AssetTypeValueField dataField)
    {
        if (dataField.IsDummy)
        {
            throw new Exception($"The given field is dummy.");
        }
        if (dataField.TemplateField.ValueType == AssetValueType.ByteArray)
        {
            return dataField.AsByteArray;
        }
        if (dataField.TemplateField.IsArray)
        {
            int count = dataField.Children.Count;
            var bytes = new byte[count];
            for (int i = 0; i < count; i++)
                bytes[i] = dataField[i].AsByte;
            return bytes;
        }

        throw new InvalidOperationException($"Unsupported field value type {dataField.TemplateField.ValueType}.");
    }

    public static void WriteByteArrayToField(AssetTypeValueField dataField, byte[] bytes)
    {
        if (dataField.TemplateField.ValueType == AssetValueType.ByteArray)
        {
            dataField.AsByteArray = bytes;
            return;
        }
        if (dataField.TemplateField.IsArray)
        {
            dataField.AsArray = new AssetTypeArrayInfo(bytes.Length);
            var children = new List<AssetTypeValueField>(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                var child = ValueBuilder.DefaultValueFieldFromArrayTemplate(dataField)
                    ?? throw new InvalidOperationException("Failed to build array child template.");
                child.AsByte = bytes[i];
                children.Add(child);
            }

            dataField.Children = children;
            return;
        }

        throw new InvalidOperationException($"Unsupported field value type {dataField.TemplateField.ValueType}.");
    }

    private static bool TryGetMonoBehaviourScriptIndex(AssetInst asset, out ushort scriptIndex)
    {
        scriptIndex = ushort.MaxValue;
        try
        {
            scriptIndex = asset.GetScriptIndex(asset.FileInstance.file);
        }
        catch
        {
            return false;
        }

        return scriptIndex != ushort.MaxValue;
    }

    private static bool TryGetTypeTreeRootClassName(AssetInst asset, ushort scriptIndex, out string className)
    {
        className = string.Empty;
        var ttType = asset.FileInstance.file.Metadata.FindTypeTreeTypeByID((int)AssetClassID.MonoBehaviour, scriptIndex);
        if (ttType == null || ttType.Nodes.Count == 0 || ttType.StringBufferBytes == null)
            return false;

        string rootTypeName = ttType.Nodes[0].GetTypeString(ttType.StringBufferBytes);
        if (string.IsNullOrEmpty(rootTypeName) || string.Equals(rootTypeName, "MonoBehaviour", StringComparison.Ordinal))
            return false;

        className = rootTypeName;
        return true;
    }

    private static bool TryGetMonoScriptClassName(Workspace workspace, AssetInst asset, ushort scriptIndex, out string className)
    {
        className = string.Empty;
        var scriptInfo = AssetHelper.GetAssetsFileScriptInfo(workspace.Manager, asset.FileInstance, scriptIndex);
        if (scriptInfo == null || string.IsNullOrEmpty(scriptInfo.ClassName))
            return false;

        className = scriptInfo.ClassName;
        return true;
    }
}
