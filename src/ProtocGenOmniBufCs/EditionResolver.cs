using Google.Protobuf.Reflection;

namespace OmniBuf.ProtocGen;

internal static class EditionResolver
{
    internal const int MinimumSupportedEdition = 1000;
    internal const int MaximumSupportedEdition = 1002;

    internal static bool IsEditionsFile(FileDescriptorProto file) =>
        string.Equals(file.Syntax, "editions", StringComparison.Ordinal);

    internal static bool IsSupportedEdition(Edition edition) =>
        (int)edition is >= MinimumSupportedEdition and <= MaximumSupportedEdition;

    internal static FeatureSet CreateEditionBaseline() =>
        new()
        {
            FieldPresence = FeatureSet.Types.FieldPresence.Explicit,
            EnumType = FeatureSet.Types.EnumType.Open,
            RepeatedFieldEncoding = FeatureSet.Types.RepeatedFieldEncoding.Packed,
            Utf8Validation = FeatureSet.Types.Utf8Validation.Verify,
            MessageEncoding = FeatureSet.Types.MessageEncoding.LengthPrefixed,
            JsonFormat = FeatureSet.Types.JsonFormat.Allow,
        };

    internal static string? ValidateEditionFile(FileDescriptorProto file)
    {
        if (!IsEditionsFile(file))
        {
            return null;
        }

        if (!IsSupportedEdition(file.Edition))
        {
            return $"omnibuf: unsupported protobuf edition {file.Edition} in {file.Name}";
        }

        FeatureSet fileFeatures = MergeFeatures(CreateEditionBaseline(), file.Options?.Features);
        string protoPrefix = string.IsNullOrEmpty(file.Package) ? string.Empty : "." + file.Package;

        foreach (DescriptorProto msg in file.MessageType)
        {
            string? err = ValidateEditionMessage($"{protoPrefix}.{msg.Name}", msg, fileFeatures);
            if (err is not null)
            {
                return err;
            }
        }

        return null;
    }

    internal static string? ValidateEditionMessageInFile(
        FileDescriptorProto file,
        string targetMessageFullName)
    {
        if (!IsEditionsFile(file))
        {
            return null;
        }

        if (!IsSupportedEdition(file.Edition))
        {
            return $"omnibuf: unsupported protobuf edition {file.Edition} in {file.Name}";
        }

        FeatureSet fileFeatures = MergeFeatures(CreateEditionBaseline(), file.Options?.Features);
        string protoPrefix = string.IsNullOrEmpty(file.Package) ? string.Empty : "." + file.Package;

        foreach (DescriptorProto msg in file.MessageType)
        {
            if (TryFindMessageFeatures(
                    $"{protoPrefix}.{msg.Name}",
                    msg,
                    fileFeatures,
                    targetMessageFullName,
                    out DescriptorProto? foundMsg,
                    out FeatureSet? parentFeatures))
            {
                return ValidateEditionMessage(targetMessageFullName, foundMsg!, parentFeatures!);
            }
        }

        return null;
    }

    internal static FileDescriptorProto NormalizeForCodeGen(FileDescriptorProto source)
    {
        if (!IsEditionsFile(source) || !IsSupportedEdition(source.Edition))
        {
            return source;
        }

        FileDescriptorProto file = source.Clone();
        FeatureSet fileFeatures = MergeFeatures(CreateEditionBaseline(), file.Options?.Features);
        foreach (DescriptorProto message in file.MessageType)
        {
            NormalizeMessage(message, fileFeatures);
        }

        file.Syntax = "proto3";
        return file;
    }

    private static bool TryFindMessageFeatures(
        string currentFullName,
        DescriptorProto msg,
        FeatureSet parentFeatures,
        string targetFullName,
        out DescriptorProto? foundMsg,
        out FeatureSet? foundParentFeatures)
    {
        if (string.Equals(currentFullName, targetFullName, StringComparison.Ordinal))
        {
            foundMsg = msg;
            foundParentFeatures = parentFeatures;
            return true;
        }

        FeatureSet msgFeatures = MergeFeatures(parentFeatures, msg.Options?.Features);
        foreach (DescriptorProto nested in msg.NestedType)
        {
            if (TryFindMessageFeatures(
                    $"{currentFullName}.{nested.Name}",
                    nested,
                    msgFeatures,
                    targetFullName,
                    out foundMsg,
                    out foundParentFeatures))
            {
                return true;
            }
        }

        foundMsg = null;
        foundParentFeatures = null;
        return false;
    }

    private static string? ValidateEditionMessage(
        string protoFullName,
        DescriptorProto message,
        FeatureSet parentFeatures)
    {
        FeatureSet msgFeatures = MergeFeatures(parentFeatures, message.Options?.Features);
        string displayMsgName = protoFullName.TrimStart('.');

        var mapEntryParentOverrides = new Dictionary<string, FeatureSet>(StringComparer.Ordinal);
        foreach (FieldDescriptorProto field in message.Field)
        {
            FeatureSet fieldFeatures = ResolveFieldFeatures(message, field, msgFeatures);

            if (fieldFeatures.FieldPresence is not (FeatureSet.Types.FieldPresence.Explicit or FeatureSet.Types.FieldPresence.Implicit)
                || field.Label == FieldDescriptorProto.Types.Label.Required)
            {
                return $"omnibuf: editions LEGACY_REQUIRED field presence on {displayMsgName}.{field.Name} is not supported";
            }

            if (field.Type == FieldDescriptorProto.Types.Type.String
                && fieldFeatures.Utf8Validation != FeatureSet.Types.Utf8Validation.Verify)
            {
                return $"omnibuf: editions UTF-8 validation NONE on {displayMsgName}.{field.Name} is not supported";
            }

            if (field.Label == FieldDescriptorProto.Types.Label.Repeated
                && field.Type == FieldDescriptorProto.Types.Type.Message
                && field.Options?.Features is not null)
            {
                mapEntryParentOverrides[field.TypeName] = fieldFeatures;
            }
        }

        foreach (DescriptorProto nested in message.NestedType)
        {
            string nestedFullName = $"{protoFullName}.{nested.Name}";
            FeatureSet nestedParentFeatures = nested.Options?.MapEntry == true
                && mapEntryParentOverrides.TryGetValue(nestedFullName, out FeatureSet? mapOverride)
                ? mapOverride
                : msgFeatures;
            string? err = ValidateEditionMessage(nestedFullName, nested, nestedParentFeatures);
            if (err is not null)
            {
                return err;
            }
        }

        return null;
    }

    private static void NormalizeMessage(DescriptorProto message, FeatureSet parentFeatures)
    {
        FeatureSet msgFeatures = MergeFeatures(parentFeatures, message.Options?.Features);
        bool isMapEntry = message.Options?.MapEntry == true;

        foreach (FieldDescriptorProto field in message.Field)
        {
            FeatureSet resolved = ResolveFieldFeatures(message, field, msgFeatures);
            if (field.Type == FieldDescriptorProto.Types.Type.Group)
            {
                field.Type = FieldDescriptorProto.Types.Type.Message;
            }

            if (!field.HasOneofIndex
                && field.Label != FieldDescriptorProto.Types.Label.Repeated
                && field.Type != FieldDescriptorProto.Types.Type.Message
                && !isMapEntry)
            {
                field.Proto3Optional = resolved.FieldPresence == FeatureSet.Types.FieldPresence.Explicit;
            }
        }

        foreach (DescriptorProto nested in message.NestedType)
        {
            NormalizeMessage(nested, msgFeatures);
        }
    }

    private static FeatureSet ResolveFieldFeatures(DescriptorProto message, FieldDescriptorProto field, FeatureSet msgFeatures)
    {
        FeatureSet resolved = msgFeatures.Clone();
        if (field.HasOneofIndex
            && field.OneofIndex >= 0
            && field.OneofIndex < message.OneofDecl.Count
            && message.OneofDecl[field.OneofIndex].Options?.Features is { } oneofFeatures)
        {
            resolved.MergeFrom(oneofFeatures);
        }

        if (field.Options?.Features is { } fieldFeatures)
        {
            resolved.MergeFrom(fieldFeatures);
        }

        return resolved;
    }

    private static FeatureSet MergeFeatures(FeatureSet parent, FeatureSet? child)
    {
        FeatureSet merged = parent.Clone();
        if (child is not null)
        {
            merged.MergeFrom(child);
        }

        return merged;
    }
}
