using AssetsTools.NET;
using AssetsTools.NET.Extra;
using System.IO.Compression;
using UABEANext4.AssetWorkspace;

namespace VRChatWorldUtilsPlugin;

internal static class Utils
{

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

    public static byte[] ReadByteArrayField(AssetTypeValueField dataField)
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

    public static byte[] DecompressGzip(byte[]? compressedBytes)
    {
        if (compressedBytes == null || compressedBytes.Length == 0)
            throw new InvalidOperationException("Compressed payload is empty.");

        try
        {
            using var input = new MemoryStream(compressedBytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);

            byte[] decompressedBytes = output.ToArray();
            if (decompressedBytes.Length == 0)
                throw new InvalidOperationException("Decompressed payload is empty.");

            return decompressedBytes;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to decompress gzip payload: {ex.Message}", ex);
        }
    }

    #region MonoBehaviour Class Name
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
    #endregion


    #region CRC
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public static uint ComputeBundleRuntimeCrc(AssetBundleFile bundleFile)
    {
        AssetBundleFile? tempUnpackedBundle = null;
        try
        {
            var crcSourceBundle = bundleFile;
            if (bundleFile.DataIsCompressed)
            {
                tempUnpackedBundle = BundleHelper.UnpackBundle(bundleFile, freeOriginalStream: false);
                crcSourceBundle = tempUnpackedBundle;
            }

            long dataLength = crcSourceBundle.BlockAndDirInfo.BlockInfos.Sum(b => (long)b.DecompressedSize);
            var reader = crcSourceBundle.DataReader;
            long originalPos = reader.Position;
            try
            {
                reader.Position = 0;
                uint state = 0xFFFFFFFF;

                const int chunkSize = 0x8000;
                long consumed = 0;
                while (consumed < dataLength)
                {
                    int toRead = (int)Math.Min(chunkSize, dataLength - consumed);
                    byte[] bytes = reader.ReadBytes(toRead);
                    if (bytes.Length != toRead)
                        throw new InvalidOperationException($"Unexpected end of bundle data stream at 0x{consumed:X}.");

                    state = Crc32Feed(state, bytes);
                    consumed += toRead;
                }

                return ~state;
            }
            finally
            {
                reader.Position = originalPos;
            }
        }
        finally
        {
            tempUnpackedBundle?.Close();
        }
    }


    private static uint[] BuildCrc32Table()
    {
        const uint poly = 0xEDB88320;
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
                c = (c & 1) != 0 ? (c >> 1) ^ poly : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint Crc32Feed(uint crc, byte[] data)
    {
        for (int i = 0; i < data.Length; i++)
            crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }
    #endregion
}
