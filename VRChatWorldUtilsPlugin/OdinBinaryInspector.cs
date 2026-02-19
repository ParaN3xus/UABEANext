using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace VRChatWorldUtilsPlugin;

public sealed class OdinNodeFlatEntry : INotifyPropertyChanged
{
    private string _value;
    private bool _isExpanded = true;

    public OdinNodeFlatEntry(string displayName, string kind, string value, bool isEditable = false, int literalIndex = -1)
    {
        DisplayName = displayName;
        Kind = kind;
        OriginalValue = value;
        _value = value;
        IsEditable = isEditable;
        LiteralIndex = literalIndex;
    }

    public string DisplayName { get; }
    public string Kind { get; }
    public string OriginalValue { get; }
    public string ExpandGlyph => HasChildren ? (_isExpanded ? "-" : "+") : " ";
    public string Value
    {
        get => _value;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_value, value, StringComparison.Ordinal))
                return;

            _value = value;
            OnPropertyChanged();
        }
    }

    public bool IsEditable { get; }
    public bool HasChildren { get; internal set; }
    public int Depth { get; internal set; }
    internal int ParentIndex { get; set; } = -1;
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
                return;

            _isExpanded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExpandGlyph));
        }
    }
    internal int LiteralIndex { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal static class OdinBinaryInspector
{
    public static List<OdinNodeFlatEntry> ParseBytes(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0)
            throw new InvalidOperationException("Odin binary payload is empty.");

        return Parse(bytes);
    }

    private static List<OdinNodeFlatEntry> Parse(byte[] bytes)
    {
        var entries = new List<OdinNodeFlatEntry>();

        var reader = new ByteReader(bytes);
        var typeIdToName = new Dictionary<int, string>();
        var containerStack = new Stack<ContainerFrame>();
        int literalIndex = 0;

        try
        {
            while (reader.HasRemaining)
            {
                var entry = (BinaryEntryType)reader.ReadByte();
                var depth = containerStack.Count;

                switch (entry)
                {
                    case BinaryEntryType.EndOfNode:
                    case BinaryEntryType.EndOfArray:
                        if (containerStack.Count > 0)
                            containerStack.Pop();
                        break;

                    case BinaryEntryType.EndOfStream:
                        InitializeHierarchyMetadata(entries);
                        return entries;

                    case BinaryEntryType.NamedStartOfReferenceNode:
                    case BinaryEntryType.UnnamedStartOfReferenceNode:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedStartOfReferenceNode
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(reference node)");
                        var typeName = ReadTypeEntry(reader, typeIdToName);
                        var id = reader.ReadInt32();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Reference Node",
                            $"type={typeName}, id={id.ToString(CultureInfo.InvariantCulture)}"));

                        containerStack.Push(ContainerFrame.Node());
                        break;
                    }

                    case BinaryEntryType.NamedStartOfStructNode:
                    case BinaryEntryType.UnnamedStartOfStructNode:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedStartOfStructNode
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(struct node)");
                        var typeName = ReadTypeEntry(reader, typeIdToName);

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Struct Node",
                            $"type={typeName}"));

                        containerStack.Push(ContainerFrame.Node());
                        break;
                    }

                    case BinaryEntryType.StartOfArray:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        var name = ResolveName(null, elementIndex, "(array)");
                        var length = reader.ReadInt64();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Array",
                            $"length={length.ToString(CultureInfo.InvariantCulture)}"));

                        containerStack.Push(ContainerFrame.Array());
                        break;
                    }

                    case BinaryEntryType.PrimitiveArray:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        var name = ResolveName(null, elementIndex, "(primitive array)");
                        int elementCount = reader.ReadInt32();
                        int bytesPerElement = reader.ReadInt32();
                        long byteCount = (long)elementCount * bytesPerElement;
                        if (byteCount < 0 || byteCount > int.MaxValue)
                            throw new InvalidOperationException("Primitive array byte count is out of range.");

                        var raw = reader.ReadBytesExact((int)byteCount);

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Primitive Array",
                            $"elements={elementCount.ToString(CultureInfo.InvariantCulture)}, bytesPerElement={bytesPerElement.ToString(CultureInfo.InvariantCulture)}"));

                        if (bytesPerElement > 0)
                        {
                            for (int i = 0; i < elementCount; i++)
                            {
                                int start = i * bytesPerElement;
                                string elementText = FormatPrimitiveArrayElement(raw.AsSpan(start, bytesPerElement));
                                entries.Add(new OdinNodeFlatEntry(
                                    Indent(depth + 1, $"[{i.ToString(CultureInfo.InvariantCulture)}]"),
                                    "Primitive Element",
                                    elementText,
                                    isEditable: true,
                                    literalIndex: literalIndex++));
                            }
                        }

                        break;
                    }

                    case BinaryEntryType.NamedInternalReference:
                    case BinaryEntryType.UnnamedInternalReference:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedInternalReference
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(internal ref)");
                        var value = reader.ReadInt32();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Internal Ref",
                            value.ToString(CultureInfo.InvariantCulture)));
                        break;
                    }

                    case BinaryEntryType.NamedExternalReferenceByIndex:
                    case BinaryEntryType.UnnamedExternalReferenceByIndex:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedExternalReferenceByIndex
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(external index ref)");
                        var value = reader.ReadInt32();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "External Ref (Index)",
                            value.ToString(CultureInfo.InvariantCulture)));
                        break;
                    }

                    case BinaryEntryType.NamedExternalReferenceByGuid:
                    case BinaryEntryType.UnnamedExternalReferenceByGuid:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedExternalReferenceByGuid
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(external guid ref)");
                        var value = reader.ReadGuid();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "External Ref (Guid)",
                            value.ToString("D", CultureInfo.InvariantCulture)));
                        break;
                    }

                    case BinaryEntryType.NamedExternalReferenceByString:
                    case BinaryEntryType.UnnamedExternalReferenceByString:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedExternalReferenceByString
                            ? reader.ReadStringValue()
                            : null;
                        var name = ResolveName(explicitName, elementIndex, "(external string ref)");
                        var value = reader.ReadStringValue();

                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "External Ref (String)",
                            FormatString(value)));
                        break;
                    }

                    case BinaryEntryType.NamedSByte:
                    case BinaryEntryType.UnnamedSByte:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedSByte ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(sbyte)");
                        var value = reader.ReadSByte();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedByte:
                    case BinaryEntryType.UnnamedByte:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedByte ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(byte)");
                        var value = reader.ReadByte();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedShort:
                    case BinaryEntryType.UnnamedShort:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedShort ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(short)");
                        var value = reader.ReadInt16();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedUShort:
                    case BinaryEntryType.UnnamedUShort:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedUShort ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(ushort)");
                        var value = reader.ReadUInt16();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedInt:
                    case BinaryEntryType.UnnamedInt:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedInt ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(int)");
                        var value = reader.ReadInt32();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedUInt:
                    case BinaryEntryType.UnnamedUInt:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedUInt ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(uint)");
                        var value = reader.ReadUInt32();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedLong:
                    case BinaryEntryType.UnnamedLong:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedLong ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(long)");
                        var value = reader.ReadInt64();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedULong:
                    case BinaryEntryType.UnnamedULong:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedULong ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(ulong)");
                        var value = reader.ReadUInt64();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Integer",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedFloat:
                    case BinaryEntryType.UnnamedFloat:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedFloat ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(float)");
                        var value = reader.ReadSingle();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Floating Point",
                            value.ToString("R", CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedDouble:
                    case BinaryEntryType.UnnamedDouble:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedDouble ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(double)");
                        var value = reader.ReadDouble();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Floating Point",
                            value.ToString("R", CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedDecimal:
                    case BinaryEntryType.UnnamedDecimal:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedDecimal ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(decimal)");
                        var value = reader.ReadDecimal();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Floating Point",
                            value.ToString("G", CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedChar:
                    case BinaryEntryType.UnnamedChar:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedChar ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(char)");
                        var value = reader.ReadChar();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "String",
                            value.ToString(CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedString:
                    case BinaryEntryType.UnnamedString:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedString ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(string)");
                        var value = reader.ReadStringValue();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "String",
                            value,
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedGuid:
                    case BinaryEntryType.UnnamedGuid:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedGuid ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(guid)");
                        var value = reader.ReadGuid();
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Guid",
                            value.ToString("D", CultureInfo.InvariantCulture),
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedBoolean:
                    case BinaryEntryType.UnnamedBoolean:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedBoolean ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(bool)");
                        var value = reader.ReadByte() != 0;
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, name),
                            "Boolean",
                            value ? "true" : "false",
                            isEditable: true,
                            literalIndex: literalIndex++));
                        break;
                    }

                    case BinaryEntryType.NamedNull:
                    case BinaryEntryType.UnnamedNull:
                    {
                        var elementIndex = BeginArrayElement(containerStack);
                        string? explicitName = entry == BinaryEntryType.NamedNull ? reader.ReadStringValue() : null;
                        var name = ResolveName(explicitName, elementIndex, "(null)");
                        entries.Add(new OdinNodeFlatEntry(Indent(depth, name), "Null", "(null)"));
                        break;
                    }

                    case BinaryEntryType.TypeName:
                    {
                        int typeId = reader.ReadInt32();
                        string typeName = reader.ReadStringValue();
                        typeIdToName[typeId] = typeName;
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, $"(type #{typeId.ToString(CultureInfo.InvariantCulture)})"),
                            "Type Metadata",
                            typeName));
                        break;
                    }

                    case BinaryEntryType.TypeID:
                    {
                        int typeId = reader.ReadInt32();
                        typeIdToName.TryGetValue(typeId, out var typeName);
                        entries.Add(new OdinNodeFlatEntry(
                            Indent(depth, $"(type ref #{typeId.ToString(CultureInfo.InvariantCulture)})"),
                            "Type Metadata",
                            typeName ?? "(unresolved)"));
                        break;
                    }

                    case BinaryEntryType.Invalid:
                    default:
                        throw new InvalidOperationException($"Unknown entry type byte: 0x{((byte)entry).ToString("X2", CultureInfo.InvariantCulture)}");
                }
            }

            InitializeHierarchyMetadata(entries);
            return entries;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse Odin binary stream at offset {reader.Offset.ToString(CultureInfo.InvariantCulture)}: {ex.Message}",
                ex);
        }
    }

    public static (byte[] PatchedBytes, int ModifiedCount) ApplyEditsToBytes(
        byte[]? originalBytes,
        IReadOnlyList<OdinNodeFlatEntry> entries)
    {
        return ApplyEditsCore(originalBytes, entries);
    }

    private static (byte[] PatchedBytes, int ModifiedCount) ApplyEditsCore(
        byte[]? originalBytes,
        IReadOnlyList<OdinNodeFlatEntry> entries)
    {
        if (originalBytes == null || originalBytes.Length == 0)
            throw new InvalidOperationException("Odin binary payload is empty.");

        int modifiedCount = 0;

        var changedValuesByLiteralIndex = new Dictionary<int, string>();
        foreach (var item in entries)
        {
            if (!item.IsEditable || item.LiteralIndex < 0)
                continue;

            if (!string.Equals(item.Value, item.OriginalValue, StringComparison.Ordinal))
            {
                changedValuesByLiteralIndex[item.LiteralIndex] = item.Value ?? string.Empty;
            }
        }

        if (changedValuesByLiteralIndex.Count == 0)
            return (originalBytes, 0);

        var reader = new ByteReader(originalBytes);
        var writer = new ByteWriter();
        int literalIndex = 0;

        try
        {
            while (reader.HasRemaining)
            {
                int tokenStart = reader.Offset;
                var entryType = (BinaryEntryType)reader.ReadByte();
                bool tokenWasModified = false;

                switch (entryType)
                {
                    case BinaryEntryType.EndOfNode:
                    case BinaryEntryType.EndOfArray:
                    case BinaryEntryType.EndOfStream:
                        break;

                    case BinaryEntryType.NamedStartOfReferenceNode:
                    {
                        reader.ReadStringValue();
                        ConsumeTypeEntry(reader);
                        reader.ReadInt32();
                        break;
                    }
                    case BinaryEntryType.UnnamedStartOfReferenceNode:
                    {
                        ConsumeTypeEntry(reader);
                        reader.ReadInt32();
                        break;
                    }
                    case BinaryEntryType.NamedStartOfStructNode:
                    {
                        reader.ReadStringValue();
                        ConsumeTypeEntry(reader);
                        break;
                    }
                    case BinaryEntryType.UnnamedStartOfStructNode:
                    {
                        ConsumeTypeEntry(reader);
                        break;
                    }

                    case BinaryEntryType.StartOfArray:
                        reader.ReadInt64();
                        break;

                    case BinaryEntryType.PrimitiveArray:
                    {
                        int elements = reader.ReadInt32();
                        int bytesPerElement = reader.ReadInt32();
                        long byteCount = checked((long)elements * bytesPerElement);
                        if (byteCount < 0 || byteCount > int.MaxValue)
                            throw new InvalidOperationException($"Primitive array byte count is out of range at offset {tokenStart.ToString(CultureInfo.InvariantCulture)}.");

                        byte[] raw = reader.ReadBytesExact((int)byteCount);
                        byte[]? modified = null;

                        if (bytesPerElement > 0)
                        {
                            for (int i = 0; i < elements; i++)
                            {
                                int idx = literalIndex++;
                                if (!changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                                    continue;

                                byte[] parsedBytes = ParsePrimitiveArrayElement(text, bytesPerElement);

                                modified ??= (byte[])raw.Clone();
                                Buffer.BlockCopy(parsedBytes, 0, modified, i * bytesPerElement, bytesPerElement);
                                tokenWasModified = true;
                                modifiedCount++;
                            }
                        }

                        if (tokenWasModified)
                        {
                            writer.WriteByte((byte)entryType);
                            writer.WriteInt32(elements);
                            writer.WriteInt32(bytesPerElement);
                            writer.WriteRaw(modified ?? raw);
                        }
                        break;
                    }

                    case BinaryEntryType.NamedInternalReference:
                    case BinaryEntryType.NamedExternalReferenceByIndex:
                    {
                        reader.ReadStringValue();
                        reader.ReadInt32();
                        break;
                    }
                    case BinaryEntryType.UnnamedInternalReference:
                    case BinaryEntryType.UnnamedExternalReferenceByIndex:
                        reader.ReadInt32();
                        break;
                    case BinaryEntryType.NamedExternalReferenceByGuid:
                    {
                        reader.ReadStringValue();
                        reader.ReadGuid();
                        break;
                    }
                    case BinaryEntryType.UnnamedExternalReferenceByGuid:
                        reader.ReadGuid();
                        break;
                    case BinaryEntryType.NamedExternalReferenceByString:
                    {
                        reader.ReadStringValue();
                        reader.ReadStringValue();
                        break;
                    }
                    case BinaryEntryType.UnnamedExternalReferenceByString:
                        reader.ReadStringValue();
                        break;

                    case BinaryEntryType.NamedSByte:
                    case BinaryEntryType.UnnamedSByte:
                    {
                        bool named = entryType == BinaryEntryType.NamedSByte;
                        string? name = named ? reader.ReadStringValue() : null;
                        sbyte current = reader.ReadSByte();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!sbyte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid sbyte value '{text}' at literal #{idx}.");

                            WriteNamedOptionalSByte(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedByte:
                    case BinaryEntryType.UnnamedByte:
                    {
                        bool named = entryType == BinaryEntryType.NamedByte;
                        string? name = named ? reader.ReadStringValue() : null;
                        byte current = reader.ReadByte();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid byte value '{text}' at literal #{idx}.");

                            WriteNamedOptionalByte(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedShort:
                    case BinaryEntryType.UnnamedShort:
                    {
                        bool named = entryType == BinaryEntryType.NamedShort;
                        string? name = named ? reader.ReadStringValue() : null;
                        short current = reader.ReadInt16();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid short value '{text}' at literal #{idx}.");

                            WriteNamedOptionalInt16(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedUShort:
                    case BinaryEntryType.UnnamedUShort:
                    {
                        bool named = entryType == BinaryEntryType.NamedUShort;
                        string? name = named ? reader.ReadStringValue() : null;
                        ushort current = reader.ReadUInt16();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid ushort value '{text}' at literal #{idx}.");

                            WriteNamedOptionalUInt16(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedInt:
                    case BinaryEntryType.UnnamedInt:
                    {
                        bool named = entryType == BinaryEntryType.NamedInt;
                        string? name = named ? reader.ReadStringValue() : null;
                        int current = reader.ReadInt32();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid int value '{text}' at literal #{idx}.");

                            WriteNamedOptionalInt32(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedUInt:
                    case BinaryEntryType.UnnamedUInt:
                    {
                        bool named = entryType == BinaryEntryType.NamedUInt;
                        string? name = named ? reader.ReadStringValue() : null;
                        uint current = reader.ReadUInt32();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid uint value '{text}' at literal #{idx}.");

                            WriteNamedOptionalUInt32(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedLong:
                    case BinaryEntryType.UnnamedLong:
                    {
                        bool named = entryType == BinaryEntryType.NamedLong;
                        string? name = named ? reader.ReadStringValue() : null;
                        long current = reader.ReadInt64();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid long value '{text}' at literal #{idx}.");

                            WriteNamedOptionalInt64(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedULong:
                    case BinaryEntryType.UnnamedULong:
                    {
                        bool named = entryType == BinaryEntryType.NamedULong;
                        string? name = named ? reader.ReadStringValue() : null;
                        ulong current = reader.ReadUInt64();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid ulong value '{text}' at literal #{idx}.");

                            WriteNamedOptionalUInt64(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedFloat:
                    case BinaryEntryType.UnnamedFloat:
                    {
                        bool named = entryType == BinaryEntryType.NamedFloat;
                        string? name = named ? reader.ReadStringValue() : null;
                        float current = reader.ReadSingle();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid float value '{text}' at literal #{idx}.");

                            WriteNamedOptionalSingle(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedDouble:
                    case BinaryEntryType.UnnamedDouble:
                    {
                        bool named = entryType == BinaryEntryType.NamedDouble;
                        string? name = named ? reader.ReadStringValue() : null;
                        double current = reader.ReadDouble();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid double value '{text}' at literal #{idx}.");

                            WriteNamedOptionalDouble(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedDecimal:
                    case BinaryEntryType.UnnamedDecimal:
                    {
                        bool named = entryType == BinaryEntryType.NamedDecimal;
                        string? name = named ? reader.ReadStringValue() : null;
                        decimal current = reader.ReadDecimal();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                                throw new InvalidOperationException($"Invalid decimal value '{text}' at literal #{idx}.");

                            WriteNamedOptionalDecimal(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedChar:
                    case BinaryEntryType.UnnamedChar:
                    {
                        bool named = entryType == BinaryEntryType.NamedChar;
                        string? name = named ? reader.ReadStringValue() : null;
                        char current = reader.ReadChar();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            var valueText = text ?? string.Empty;
                            if (valueText.Length != 1)
                                throw new InvalidOperationException($"Invalid char value '{valueText}' at literal #{idx}. Char values must contain exactly one character.");

                            WriteNamedOptionalChar(writer, entryType, name, valueText[0]);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedString:
                    case BinaryEntryType.UnnamedString:
                    {
                        bool named = entryType == BinaryEntryType.NamedString;
                        string? name = named ? reader.ReadStringValue() : null;
                        string current = reader.ReadStringValue();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            WriteNamedOptionalString(writer, entryType, name, text ?? string.Empty);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedGuid:
                    case BinaryEntryType.UnnamedGuid:
                    {
                        bool named = entryType == BinaryEntryType.NamedGuid;
                        string? name = named ? reader.ReadStringValue() : null;
                        Guid current = reader.ReadGuid();
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!Guid.TryParse(text, out var parsed))
                                throw new InvalidOperationException($"Invalid Guid value '{text}' at literal #{idx}.");

                            WriteNamedOptionalGuid(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedBoolean:
                    case BinaryEntryType.UnnamedBoolean:
                    {
                        bool named = entryType == BinaryEntryType.NamedBoolean;
                        string? name = named ? reader.ReadStringValue() : null;
                        bool current = reader.ReadByte() != 0;
                        int idx = literalIndex++;
                        if (changedValuesByLiteralIndex.TryGetValue(idx, out var text))
                        {
                            if (!bool.TryParse(text, out var parsed))
                                throw new InvalidOperationException($"Invalid boolean value '{text}' at literal #{idx}. Use true or false.");

                            WriteNamedOptionalBoolean(writer, entryType, name, parsed);
                            tokenWasModified = true;
                            modifiedCount++;
                        }
                        break;
                    }

                    case BinaryEntryType.NamedNull:
                    {
                        reader.ReadStringValue();
                        break;
                    }
                    case BinaryEntryType.UnnamedNull:
                        break;

                    case BinaryEntryType.TypeName:
                        reader.ReadInt32();
                        reader.ReadStringValue();
                        break;
                    case BinaryEntryType.TypeID:
                        reader.ReadInt32();
                        break;

                    case BinaryEntryType.Invalid:
                    default:
                        throw new InvalidOperationException($"Unknown entry type byte: 0x{((byte)entryType).ToString("X2", CultureInfo.InvariantCulture)}");
                }

                if (!tokenWasModified)
                {
                    writer.WriteRaw(originalBytes.AsSpan(tokenStart, reader.Offset - tokenStart));
                }

                if (entryType == BinaryEntryType.EndOfStream)
                    break;
            }

            return (writer.ToArray(), modifiedCount);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to apply edits at offset {reader.Offset.ToString(CultureInfo.InvariantCulture)}: {ex.Message}",
                ex);
        }
    }

    private static int? BeginArrayElement(Stack<ContainerFrame> containerStack)
    {
        if (containerStack.Count == 0)
            return null;

        var top = containerStack.Peek();
        if (!top.IsArray)
            return null;

        int index = top.NextArrayIndex;
        top.NextArrayIndex++;
        return index;
    }

    private static void InitializeHierarchyMetadata(IReadOnlyList<OdinNodeFlatEntry> entries)
    {
        var stack = new List<int>();
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            entry.ParentIndex = -1;
            entry.HasChildren = false;
            entry.IsExpanded = true;

            int rawDepth = CountLeadingDepth(entry.DisplayName);
            int depth = Math.Min(rawDepth, stack.Count);
            entry.Depth = depth;

            while (stack.Count > depth)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            if (depth > 0)
            {
                int parentIndex = stack[depth - 1];
                entry.ParentIndex = parentIndex;
                entries[parentIndex].HasChildren = true;
            }

            if (stack.Count == depth)
            {
                stack.Add(i);
            }
            else
            {
                stack[depth] = i;
            }
        }
    }

    private static int CountLeadingDepth(string displayName)
    {
        int leadingSpaces = 0;
        while (leadingSpaces < displayName.Length && displayName[leadingSpaces] == ' ')
        {
            leadingSpaces++;
        }

        return leadingSpaces / 2;
    }

    private static string ReadTypeEntry(ByteReader reader, Dictionary<int, string> typeIdToName)
    {
        var entry = (BinaryEntryType)reader.ReadByte();
        switch (entry)
        {
            case BinaryEntryType.TypeID:
            {
                int typeId = reader.ReadInt32();
                if (typeIdToName.TryGetValue(typeId, out var name))
                    return name;

                return $"#{typeId.ToString(CultureInfo.InvariantCulture)}";
            }
            case BinaryEntryType.TypeName:
            {
                int typeId = reader.ReadInt32();
                string typeName = reader.ReadStringValue();
                typeIdToName[typeId] = typeName;
                return typeName;
            }
            case BinaryEntryType.UnnamedNull:
                return "(null)";
            default:
                throw new InvalidOperationException($"Expected TypeID/TypeName/UnnamedNull but found {entry}.");
        }
    }

    private static void ConsumeTypeEntry(ByteReader reader)
    {
        var entry = (BinaryEntryType)reader.ReadByte();
        switch (entry)
        {
            case BinaryEntryType.TypeID:
                reader.ReadInt32();
                break;
            case BinaryEntryType.TypeName:
                reader.ReadInt32();
                reader.ReadStringValue();
                break;
            case BinaryEntryType.UnnamedNull:
                break;
            default:
                throw new InvalidOperationException($"Expected TypeID/TypeName/UnnamedNull but found {entry}.");
        }
    }

    private static void WriteNamedOptionalSByte(ByteWriter writer, BinaryEntryType entryType, string? name, sbyte value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteSByte(value);
    }

    private static void WriteNamedOptionalByte(ByteWriter writer, BinaryEntryType entryType, string? name, byte value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteByte(value);
    }

    private static void WriteNamedOptionalInt16(ByteWriter writer, BinaryEntryType entryType, string? name, short value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteInt16(value);
    }

    private static void WriteNamedOptionalUInt16(ByteWriter writer, BinaryEntryType entryType, string? name, ushort value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteUInt16(value);
    }

    private static void WriteNamedOptionalInt32(ByteWriter writer, BinaryEntryType entryType, string? name, int value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteInt32(value);
    }

    private static void WriteNamedOptionalUInt32(ByteWriter writer, BinaryEntryType entryType, string? name, uint value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteUInt32(value);
    }

    private static void WriteNamedOptionalInt64(ByteWriter writer, BinaryEntryType entryType, string? name, long value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteInt64(value);
    }

    private static void WriteNamedOptionalUInt64(ByteWriter writer, BinaryEntryType entryType, string? name, ulong value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteUInt64(value);
    }

    private static void WriteNamedOptionalSingle(ByteWriter writer, BinaryEntryType entryType, string? name, float value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteSingle(value);
    }

    private static void WriteNamedOptionalDouble(ByteWriter writer, BinaryEntryType entryType, string? name, double value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteDouble(value);
    }

    private static void WriteNamedOptionalDecimal(ByteWriter writer, BinaryEntryType entryType, string? name, decimal value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteDecimal(value);
    }

    private static void WriteNamedOptionalChar(ByteWriter writer, BinaryEntryType entryType, string? name, char value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteChar(value);
    }

    private static void WriteNamedOptionalString(ByteWriter writer, BinaryEntryType entryType, string? name, string value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteStringValue(value);
    }

    private static void WriteNamedOptionalGuid(ByteWriter writer, BinaryEntryType entryType, string? name, Guid value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteGuid(value);
    }

    private static void WriteNamedOptionalBoolean(ByteWriter writer, BinaryEntryType entryType, string? name, bool value)
    {
        writer.WriteByte((byte)entryType);
        if (name != null)
            writer.WriteStringValue(name);
        writer.WriteByte(value ? (byte)1 : (byte)0);
    }

    private static string ResolveName(string? explicitName, int? arrayIndex, string fallback)
    {
        if (!string.IsNullOrEmpty(explicitName))
            return explicitName;
        if (arrayIndex.HasValue)
            return $"[{arrayIndex.Value.ToString(CultureInfo.InvariantCulture)}]";
        return fallback;
    }

    private static string Indent(int depth, string name)
    {
        if (depth <= 0)
            return name;

        return string.Concat(new string(' ', depth * 2), name);
    }

    private static string FormatString(string value)
    {
        var normalized = value
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

        if (normalized.Length > 180)
            normalized = normalized[..180] + "...";

        return $"\"{normalized}\"";
    }

    private static string FormatPrimitiveArrayElement(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return string.Empty;

        var sb = new StringBuilder(bytes.Length * 3 - 1);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
                sb.Append(' ');
            sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    private static byte[] ParsePrimitiveArrayElement(string? text, int bytesPerElement)
    {
        if (bytesPerElement <= 0)
            throw new InvalidOperationException($"Invalid bytesPerElement: {bytesPerElement.ToString(CultureInfo.InvariantCulture)}.");

        var input = text ?? string.Empty;
        string[] tokens = input.Split(new[] { ' ', '\t', '\r', '\n', ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length > 1)
        {
            if (tokens.Length != bytesPerElement)
                throw new InvalidOperationException($"Expected {bytesPerElement.ToString(CultureInfo.InvariantCulture)} byte tokens but got {tokens.Length.ToString(CultureInfo.InvariantCulture)}.");

            var parsed = new byte[bytesPerElement];
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i];
                if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    token = token[2..];

                if (!byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed[i]))
                    throw new InvalidOperationException($"Token '{tokens[i]}' is not a valid hex byte.");
            }

            return parsed;
        }

        string compact = input
            .Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

        int expectedHexLength = bytesPerElement * 2;
        if (compact.Length != expectedHexLength)
            throw new InvalidOperationException($"Expected {expectedHexLength.ToString(CultureInfo.InvariantCulture)} hex chars but got {compact.Length.ToString(CultureInfo.InvariantCulture)}.");

        var result = new byte[bytesPerElement];
        for (int i = 0; i < bytesPerElement; i++)
        {
            string pair = compact.Substring(i * 2, 2);
            if (!byte.TryParse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result[i]))
                throw new InvalidOperationException($"Invalid hex byte '{pair}'.");
        }

        return result;
    }

    private sealed class ContainerFrame
    {
        public bool IsArray { get; init; }
        public int NextArrayIndex { get; set; }

        public static ContainerFrame Node() => new() { IsArray = false };
        public static ContainerFrame Array() => new() { IsArray = true, NextArrayIndex = 0 };
    }

    private enum BinaryEntryType : byte
    {
        Invalid = 0x0,
        NamedStartOfReferenceNode = 0x1,
        UnnamedStartOfReferenceNode = 0x2,
        NamedStartOfStructNode = 0x3,
        UnnamedStartOfStructNode = 0x4,
        EndOfNode = 0x5,
        StartOfArray = 0x6,
        EndOfArray = 0x7,
        PrimitiveArray = 0x8,
        NamedInternalReference = 0x9,
        UnnamedInternalReference = 0xA,
        NamedExternalReferenceByIndex = 0xB,
        UnnamedExternalReferenceByIndex = 0xC,
        NamedExternalReferenceByGuid = 0xD,
        UnnamedExternalReferenceByGuid = 0xE,
        NamedSByte = 0xF,
        UnnamedSByte = 0x10,
        NamedByte = 0x11,
        UnnamedByte = 0x12,
        NamedShort = 0x13,
        UnnamedShort = 0x14,
        NamedUShort = 0x15,
        UnnamedUShort = 0x16,
        NamedInt = 0x17,
        UnnamedInt = 0x18,
        NamedUInt = 0x19,
        UnnamedUInt = 0x1A,
        NamedLong = 0x1B,
        UnnamedLong = 0x1C,
        NamedULong = 0x1D,
        UnnamedULong = 0x1E,
        NamedFloat = 0x1F,
        UnnamedFloat = 0x20,
        NamedDouble = 0x21,
        UnnamedDouble = 0x22,
        NamedDecimal = 0x23,
        UnnamedDecimal = 0x24,
        NamedChar = 0x25,
        UnnamedChar = 0x26,
        NamedString = 0x27,
        UnnamedString = 0x28,
        NamedGuid = 0x29,
        UnnamedGuid = 0x2A,
        NamedBoolean = 0x2B,
        UnnamedBoolean = 0x2C,
        NamedNull = 0x2D,
        UnnamedNull = 0x2E,
        TypeName = 0x2F,
        TypeID = 0x30,
        EndOfStream = 0x31,
        NamedExternalReferenceByString = 0x32,
        UnnamedExternalReferenceByString = 0x33
    }

    private sealed class ByteReader
    {
        private readonly byte[] _data;
        private int _offset;

        public ByteReader(byte[] data)
        {
            _data = data;
            _offset = 0;
        }

        public int Offset => _offset;
        public bool HasRemaining => _offset < _data.Length;

        public byte ReadByte()
        {
            EnsureRemaining(1);
            return _data[_offset++];
        }

        public sbyte ReadSByte()
        {
            return unchecked((sbyte)ReadByte());
        }

        public short ReadInt16()
        {
            EnsureRemaining(2);
            var value = BinaryPrimitives.ReadInt16LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 2));
            _offset += 2;
            return value;
        }

        public ushort ReadUInt16()
        {
            EnsureRemaining(2);
            var value = BinaryPrimitives.ReadUInt16LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 2));
            _offset += 2;
            return value;
        }

        public int ReadInt32()
        {
            EnsureRemaining(4);
            var value = BinaryPrimitives.ReadInt32LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 4));
            _offset += 4;
            return value;
        }

        public uint ReadUInt32()
        {
            EnsureRemaining(4);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 4));
            _offset += 4;
            return value;
        }

        public long ReadInt64()
        {
            EnsureRemaining(8);
            var value = BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 8));
            _offset += 8;
            return value;
        }

        public ulong ReadUInt64()
        {
            EnsureRemaining(8);
            var value = BinaryPrimitives.ReadUInt64LittleEndian(new ReadOnlySpan<byte>(_data, _offset, 8));
            _offset += 8;
            return value;
        }

        public float ReadSingle()
        {
            return BitConverter.Int32BitsToSingle(ReadInt32());
        }

        public double ReadDouble()
        {
            return BitConverter.Int64BitsToDouble(ReadInt64());
        }

        public decimal ReadDecimal()
        {
            var bits = new[]
            {
                ReadInt32(),
                ReadInt32(),
                ReadInt32(),
                ReadInt32()
            };

            return new decimal(bits);
        }

        public char ReadChar()
        {
            return (char)ReadUInt16();
        }

        public Guid ReadGuid()
        {
            var bytes = ReadBytesExact(16);
            return new Guid(bytes);
        }

        public string ReadStringValue()
        {
            byte charSizeFlag = ReadByte();
            int length = ReadInt32();
            if (length < 0)
                throw new InvalidOperationException($"Negative string length {length.ToString(CultureInfo.InvariantCulture)}.");

            if (charSizeFlag == 0)
            {
                var bytes = ReadBytesExact(length);
                char[] chars = new char[length];
                for (int i = 0; i < length; i++)
                    chars[i] = (char)bytes[i];
                return new string(chars);
            }

            if (charSizeFlag == 1)
            {
                int byteLength = checked(length * 2);
                var bytes = ReadBytesExact(byteLength);
                return Encoding.Unicode.GetString(bytes);
            }

            throw new InvalidOperationException($"Unsupported string char size flag: {charSizeFlag.ToString(CultureInfo.InvariantCulture)}.");
        }

        public void Skip(long count)
        {
            if (count < 0)
                throw new InvalidOperationException("Cannot skip a negative byte count.");
            if (count > int.MaxValue)
                throw new InvalidOperationException("Skip count is too large for this parser.");

            EnsureRemaining((int)count);
            _offset += (int)count;
        }

        public byte[] ReadBytesExact(int count)
        {
            EnsureRemaining(count);
            var result = new byte[count];
            Buffer.BlockCopy(_data, _offset, result, 0, count);
            _offset += count;
            return result;
        }

        private void EnsureRemaining(int required)
        {
            if (required < 0)
                throw new InvalidOperationException("Required byte count cannot be negative.");
            if (_offset + required > _data.Length)
                throw new InvalidOperationException("Unexpected end of stream.");
        }
    }

    private sealed class ByteWriter
    {
        private readonly MemoryStream _stream = new();

        public void WriteRaw(ReadOnlySpan<byte> bytes)
        {
            _stream.Write(bytes);
        }

        public void WriteByte(byte value)
        {
            _stream.WriteByte(value);
        }

        public void WriteSByte(sbyte value)
        {
            unchecked
            {
                _stream.WriteByte((byte)value);
            }
        }

        public void WriteInt16(short value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteInt16LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteUInt16(ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteInt32(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteUInt32(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteInt64(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteUInt64(ulong value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
            _stream.Write(bytes);
        }

        public void WriteSingle(float value)
        {
            WriteInt32(BitConverter.SingleToInt32Bits(value));
        }

        public void WriteDouble(double value)
        {
            WriteInt64(BitConverter.DoubleToInt64Bits(value));
        }

        public void WriteDecimal(decimal value)
        {
            var bits = decimal.GetBits(value);
            WriteInt32(bits[0]);
            WriteInt32(bits[1]);
            WriteInt32(bits[2]);
            WriteInt32(bits[3]);
        }

        public void WriteChar(char value)
        {
            WriteUInt16(value);
        }

        public void WriteGuid(Guid value)
        {
            var bytes = value.ToByteArray();
            _stream.Write(bytes, 0, bytes.Length);
        }

        public void WriteStringValue(string value)
        {
            value ??= string.Empty;
            WriteByte(1);
            WriteInt32(value.Length);
            var bytes = Encoding.Unicode.GetBytes(value);
            _stream.Write(bytes, 0, bytes.Length);
        }

        public byte[] ToArray()
        {
            return _stream.ToArray();
        }
    }
}
