using System.Diagnostics;
using System.Text;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using OmniBuf.Tests.ClosedEnum;
using OmniBuf.Tests.DefaultsAndClosed;
using OmniBuf.Tests.Editions2023;
using OmniBuf.Tests.Editions2023Implicit;
using OmniBuf.Tests.Editions2024;
using OmniBuf.Tests.Editions2026;
using OmniBuf.Tests.Rejected;
using Xunit;

namespace OmniBuf.Tests;

public sealed class EditionsTests
{
    [Fact]
    public void Edition2023_AbsentVsExplicitZero_RoundTripsAcrossPluginReflectionAndOpaque()
    {
        var empty = new Ed2023Record();
        byte[] emptyPlugin = empty.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] emptyRefl = OmniBufProtobuf.Marshal(empty, new MarshalOptions { Deterministic = true });
        Assert.Equal(emptyPlugin, emptyRefl);

        // Explicit zero/false/empty values must produce distinct wire bytes from absent fields
        var explicitZeros = new Ed2023Record
        {
            ExpI32 = 0,
            ExpDbl = 0.0,
            ExpBool = false,
            ExpStr = string.Empty,
            ExpBytes = ByteString.Empty,
            ExpStatus = Ed2023Status.Unspecified,
        };
        byte[] zerosPlugin = explicitZeros.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] zerosRefl = OmniBufProtobuf.Marshal(explicitZeros, new MarshalOptions { Deterministic = true });
        Assert.Equal(zerosPlugin, zerosRefl);
        Assert.NotEqual(emptyPlugin, zerosPlugin);
        Assert.True(zerosPlugin.Length > emptyPlugin.Length);

        // Verify WireBoolFalse tag is emitted for explicit false (field 3) and absent when unset
        Assert.False(OmniBufOpaque.LocateFieldMask(
            emptyPlugin,
            3u,
            (ushort)((1 << (byte)OmniBufWireType.BoolFalse) | (1 << (byte)OmniBufWireType.BoolTrue)),
            out _,
            out _));
        Assert.True(OmniBufOpaque.LocateFieldMask(
            zerosPlugin,
            3u,
            (ushort)((1 << (byte)OmniBufWireType.BoolFalse) | (1 << (byte)OmniBufWireType.BoolTrue)),
            out _,
            out OmniBufWireType boolWt));
        Assert.Equal(OmniBufWireType.BoolFalse, boolWt);

        // Verify Has* round-trips on fresh ParseOmniBuf, UnmarshalOmniBuf, and OmniBufProtobuf.Unmarshal
        Ed2023Record parsedEmptyPlugin = Ed2023Record.ParseOmniBuf(emptyPlugin);
        Ed2023Record parsedEmptyRefl = OmniBufProtobuf.Unmarshal<Ed2023Record>(emptyPlugin);
        foreach (Ed2023Record rec in new[] { parsedEmptyPlugin, parsedEmptyRefl })
        {
            Assert.False(rec.HasExpI32);
            Assert.False(rec.HasExpDbl);
            Assert.False(rec.HasExpBool);
            Assert.False(rec.HasExpStr);
            Assert.False(rec.HasExpBytes);
            Assert.False(rec.HasExpStatus);
        }

        Ed2023Record parsedZerosPlugin = Ed2023Record.ParseOmniBuf(zerosPlugin);
        Ed2023Record parsedZerosRefl = OmniBufProtobuf.Unmarshal<Ed2023Record>(zerosPlugin);
        foreach (Ed2023Record rec in new[] { parsedZerosPlugin, parsedZerosRefl })
        {
            Assert.True(rec.HasExpI32);
            Assert.Equal(0, rec.ExpI32);
            Assert.True(rec.HasExpDbl);
            Assert.Equal(0.0, rec.ExpDbl);
            Assert.True(rec.HasExpBool);
            Assert.False(rec.ExpBool);
            Assert.True(rec.HasExpStr);
            Assert.Equal(string.Empty, rec.ExpStr);
            Assert.True(rec.HasExpBytes);
            Assert.Equal(ByteString.Empty, rec.ExpBytes);
            Assert.True(rec.HasExpStatus);
            Assert.Equal(Ed2023Status.Unspecified, rec.ExpStatus);
        }

        // Reused instance must clear explicit presence when unmarshaling absent fields
        parsedZerosPlugin.UnmarshalOmniBuf(emptyPlugin);
        Assert.False(parsedZerosPlugin.HasExpI32);
        Assert.False(parsedZerosPlugin.HasExpDbl);
        Assert.False(parsedZerosPlugin.HasExpBool);
        Assert.False(parsedZerosPlugin.HasExpStr);
        Assert.False(parsedZerosPlugin.HasExpBytes);
        Assert.False(parsedZerosPlugin.HasExpStatus);

        OmniBufProtobuf.Unmarshal(emptyPlugin, parsedZerosRefl);
        Assert.False(parsedZerosRefl.HasExpI32);
        Assert.False(parsedZerosRefl.HasExpBool);
        Assert.False(parsedZerosRefl.HasExpStr);
        Assert.False(parsedZerosRefl.HasExpBytes);
        Assert.False(parsedZerosRefl.HasExpStatus);

        // Opaque view: absent vs present-zero reads, explicit zero writes, and clearing
        var opEmpty = new OpaqueEd2023Record(emptyPlugin);
        Assert.False(opEmpty.HasExpI32);
        Assert.False(opEmpty.HasExpDbl);
        Assert.False(opEmpty.HasExpBool);
        Assert.False(opEmpty.HasExpStr);
        Assert.False(opEmpty.HasExpBytes);
        Assert.False(opEmpty.HasExpStatus);

        var opZeros = new OpaqueEd2023Record(zerosPlugin);
        Assert.True(opZeros.HasExpI32);
        Assert.Equal(0, opZeros.ExpI32);
        Assert.True(opZeros.HasExpDbl);
        Assert.Equal(0.0, opZeros.ExpDbl);
        Assert.True(opZeros.HasExpBool);
        Assert.False(opZeros.ExpBool);
        Assert.True(opZeros.HasExpStr);
        Assert.Equal(string.Empty, opZeros.ExpStr);
        Assert.True(opZeros.HasExpBytes);
        Assert.Empty(opZeros.ExpBytes);
        Assert.True(opZeros.HasExpStatus);
        Assert.Equal(Ed2023Status.Unspecified, opZeros.ExpStatus);

        // Set explicit zeros on opaque constructed from empty bytes and marshal
        opEmpty.ExpI32 = 0;
        opEmpty.ExpDbl = 0.0;
        opEmpty.ExpBool = false;
        opEmpty.ExpStr = string.Empty;
        opEmpty.ExpBytes = Array.Empty<byte>();
        opEmpty.ExpStatus = Ed2023Status.Unspecified;
        Assert.True(opEmpty.HasExpI32);
        Assert.True(opEmpty.HasExpBool);
        Assert.True(opEmpty.HasExpStr);
        Assert.True(opEmpty.HasExpBytes);
        Assert.True(opEmpty.HasExpStatus);

        Ed2023Record fromOpSet = Ed2023Record.ParseOmniBuf(opEmpty.MarshalOmniBuf());
        Assert.True(fromOpSet.HasExpI32);
        Assert.True(fromOpSet.HasExpDbl);
        Assert.True(fromOpSet.HasExpBool);
        Assert.False(fromOpSet.ExpBool);
        Assert.True(fromOpSet.HasExpStr);
        Assert.True(fromOpSet.HasExpBytes);
        Assert.True(fromOpSet.HasExpStatus);

        // Clear explicit zeros on opaque and splice back to absent
        opZeros.ClearExpI32();
        opZeros.ClearExpDbl();
        opZeros.ClearExpBool();
        opZeros.ClearExpStr();
        opZeros.ClearExpBytes();
        opZeros.ClearExpStatus();
        Assert.False(opZeros.HasExpI32);
        Assert.False(opZeros.HasExpBool);
        Assert.False(opZeros.HasExpStr);
        Assert.False(opZeros.HasExpBytes);
        Assert.False(opZeros.HasExpStatus);
        Assert.Empty(opZeros.GetExpBytesSpan().ToArray());

        Ed2023Record fromOpCleared = Ed2023Record.ParseOmniBuf(opZeros.MarshalOmniBuf());
        Assert.False(fromOpCleared.HasExpI32);
        Assert.False(fromOpCleared.HasExpDbl);
        Assert.False(fromOpCleared.HasExpBool);
        Assert.False(fromOpCleared.HasExpStr);
        Assert.False(fromOpCleared.HasExpBytes);
        Assert.False(fromOpCleared.HasExpStatus);
    }

    [Fact]
    public void Edition2023_DelimitedRepeatedMapsOpenEnumsOneofAndOpaqueSplice_MatchByteForByte()
    {
        var record = new Ed2023Record
        {
            ExpI32 = -42,
            ExpDbl = 3.5,
            ExpBool = true,
            ExpStr = "editions-2023",
            ExpBytes = ByteString.CopyFrom(0x01, 0x02, 0x03),
            ExpStatus = (Ed2023Status)777,
            ImpI32 = 0,
            ImpBool = false,
            ImpStr = "implicit-str",
            ChildLen = new Ed2023Child { Id = 10, Label = "length-prefixed", Active = false },
            ChildDelim = new Ed2023Child { Id = 20, Label = "delimited-singular", Active = true },
            Nested = new Ed2023Record.Types.NestedDetail { Code = 0, Note = "nested-implicit" },
            OneofDelim = new Ed2023Child { Id = 30, Label = "oneof-delimited", Active = false },
        };
        record.RepPacked.AddRange(new[] { -1, 0, 5 });
        record.RepExpanded.AddRange(new[] { 10, 20, 30 });
        record.RepChildLen.Add(new Ed2023Child { Id = 1, Label = "len-0" });
        record.RepChildDelim.Add(new Ed2023Child { Id = 2, Label = "delim-0", Active = false });
        record.RepChildDelim.Add(new Ed2023Child { Id = 3, Label = "delim-1", Active = true });
        record.MapStrI32["alpha"] = 1;
        record.MapStrI32["beta"] = -2;
        record.MapStrChild["first"] = new Ed2023Child { Id = 100, Label = "map-child" };

        var opts = new MarshalOptions { Deterministic = true, SelfDescribing = true };
        byte[] pluginBytes = record.MarshalOmniBuf(opts);
        byte[] reflBytes = OmniBufProtobuf.Marshal(record, opts);
        Assert.Equal(pluginBytes, reflBytes);

        // Verify blind decode resolves delimited child and map value schema names
        Dictionary<string, object?> blind = OmniBufBlind.DecodeBlind(pluginBytes);
        Assert.Equal("delimited-singular", Assert.IsType<Dictionary<string, object?>>(blind["child_delim"])["label"]);
        var repDelimBlind = Assert.IsType<List<object?>>(blind["rep_child_delim"]);
        Assert.Equal("delim-1", Assert.IsType<Dictionary<string, object?>>(repDelimBlind[1])["label"]);
        var mapChildBlind = Assert.IsType<Dictionary<string, object?>>(blind["map_str_child"]);
        Assert.Equal("map-child", Assert.IsType<Dictionary<string, object?>>(mapChildBlind["first"])["label"]);

        Ed2023Record parsedPlugin = Ed2023Record.ParseOmniBuf(pluginBytes);
        Ed2023Record parsedRefl = OmniBufProtobuf.Unmarshal<Ed2023Record>(pluginBytes);
        Assert.Equal(record, parsedPlugin);
        Assert.Equal(record, parsedRefl);

        // Unknown open enum value (777) and negative unknown value (-9) must round-trip
        Assert.Equal((Ed2023Status)777, parsedPlugin.ExpStatus);
        Assert.Equal((Ed2023Status)777, parsedRefl.ExpStatus);
        Assert.True(parsedPlugin.ChildLen.HasActive);
        Assert.False(parsedPlugin.ChildLen.Active);
        Assert.True(parsedPlugin.ChildDelim.HasActive);
        Assert.True(parsedPlugin.ChildDelim.Active);
        Assert.True(parsedPlugin.Nested.HasCode);
        Assert.Equal(0, parsedPlugin.Nested.Code);
        Assert.Equal(Ed2023Record.ChoiceOneofCase.OneofDelim, parsedPlugin.ChoiceCase);
        Assert.Equal("oneof-delimited", parsedPlugin.OneofDelim.Label);

        var negEnumRecord = new Ed2023Record { ExpStatus = (Ed2023Status)(-9) };
        byte[] negWire = negEnumRecord.MarshalOmniBuf();
        Assert.Equal(negWire, OmniBufProtobuf.Marshal(negEnumRecord));
        Assert.Equal((Ed2023Status)(-9), Ed2023Record.ParseOmniBuf(negWire).ExpStatus);
        Assert.Equal((Ed2023Status)(-9), OmniBufProtobuf.Unmarshal<Ed2023Record>(negWire).ExpStatus);
        Assert.Equal((Ed2023Status)(-9), new OpaqueEd2023Record(negWire).ExpStatus);

        // Oneof active zero/false/empty and branch switching on OpaqueEd2023Record
        var oneofZero = new Ed2023Record { OneofBool = false };
        byte[] oneofZeroBytes = oneofZero.MarshalOmniBuf();
        Assert.Equal(oneofZeroBytes, OmniBufProtobuf.Marshal(oneofZero));
        Assert.Equal(Ed2023Record.ChoiceOneofCase.OneofBool, Ed2023Record.ParseOmniBuf(oneofZeroBytes).ChoiceCase);
        Assert.Equal(Ed2023Record.ChoiceOneofCase.OneofBool, OmniBufProtobuf.Unmarshal<Ed2023Record>(oneofZeroBytes).ChoiceCase);

        var op = new OpaqueEd2023Record(pluginBytes);
        Assert.Equal((Ed2023Status)777, op.ExpStatus);
        Assert.Equal("delimited-singular", op.ChildDelim!.Label);
        Assert.Equal(2, op.RepChildDelim.Count);
        Assert.Equal("delim-0", op.RepChildDelim[0].Label);
        Assert.NotNull(op.OneofDelim);
        Assert.Equal("oneof-delimited", op.OneofDelim.Label);
        op.ChildDelim.Label = "delimited-spliced";
        op.RepChildDelim[1].Label = "delim-1-spliced";
        op.OneofStr = string.Empty;
        Assert.Null(op.OneofDelim);
        Assert.True(op.HasOneofStr);

        byte[] spliced = op.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        Ed2023Record afterSplice = Ed2023Record.ParseOmniBuf(spliced);
        Assert.Equal("delimited-spliced", afterSplice.ChildDelim.Label);
        Assert.Equal("delim-1-spliced", afterSplice.RepChildDelim[1].Label);
        Assert.Equal(Ed2023Record.ChoiceOneofCase.OneofStr, afterSplice.ChoiceCase);
        Assert.Equal(string.Empty, afterSplice.OneofStr);
    }

    [Fact]
    public void Edition2023_FileLevelImplicitExpandedLegacyJsonAndDelimited_InheritAndOverrideCleanly()
    {
        var env = new Ed2023ImpEnvelope
        {
            ImpDefaultI32 = 0,
            ImpDefaultBool = false,
            ImpDefaultStr = string.Empty,
            ExpOverrideI32 = 0,
            DelimDefaultChild = new Ed2023ImpChild { Count = 0, Tag = string.Empty },
            LenOverrideChild = new Ed2023ImpChild { Count = 7 },
        };
        env.Nums.AddRange(new[] { 1, 2, 3 });
        env.RepDelimChildren.Add(new Ed2023ImpChild { Count = 5, Tag = "elem" });
        env.MapDelimChildren["k"] = new Ed2023ImpChild { Count = 9, Tag = "mapped" };

        var opts = new MarshalOptions { Deterministic = true, SelfDescribing = true };
        byte[] pluginBytes = env.MarshalOmniBuf(opts);
        byte[] reflBytes = OmniBufProtobuf.Marshal(env, opts);
        Assert.Equal(pluginBytes, reflBytes);

        Ed2023ImpEnvelope parsedPlugin = Ed2023ImpEnvelope.ParseOmniBuf(pluginBytes);
        Ed2023ImpEnvelope parsedRefl = OmniBufProtobuf.Unmarshal<Ed2023ImpEnvelope>(pluginBytes);
        Assert.Equal(env, parsedPlugin);
        Assert.Equal(env, parsedRefl);

        // ExpOverrideI32 was explicitly set to 0; ExpOverrideBool was left absent
        Assert.True(parsedPlugin.HasExpOverrideI32);
        Assert.Equal(0, parsedPlugin.ExpOverrideI32);
        Assert.False(parsedPlugin.HasExpOverrideBool);

        // Nested child Tag overrode file IMPLICIT back to EXPLICIT
        Assert.True(parsedPlugin.DelimDefaultChild.HasTag);
        Assert.Equal(string.Empty, parsedPlugin.DelimDefaultChild.Tag);
        Assert.False(parsedPlugin.LenOverrideChild.HasTag);
        Assert.Equal("mapped", parsedPlugin.MapDelimChildren["k"].Tag);

        // Verify Opaque view and SpanView read inherited delimited fields
        var op = new OpaqueEd2023ImpEnvelope(pluginBytes);
        Assert.True(op.HasExpOverrideI32);
        Assert.False(op.HasExpOverrideBool);
        Assert.Equal(0, op.DelimDefaultChild!.Count);
        Assert.True(op.DelimDefaultChild.HasTag);
        Assert.Equal(9, op.MapDelimChildren["k"].Count);

        Ed2023ImpEnvelopeSpanView spanView = op.AsSpanView();
        Assert.True(spanView.TryGetDelimDefaultChild(out Ed2023ImpChildSpanView childView));
        Assert.Equal(0, childView.Count);
    }

    [Fact]
    public void Edition2024_StrictVisibilityExportLocalAndCustomFieldOptions_RoundTripAcrossTiers()
    {
        var env = new Ed2024Envelope
        {
            Id = 0,
            Enabled = false,
            Name = "ed2024",
            Mode = (Ed2024Mode)99,
            MetaDelim = new Ed2024LocalMeta { Version = 2, Owner = "core" },
            Boxed = 0,
            Code = 0,
        };
        env.History.Add(new Ed2024LocalMeta { Version = 1, Owner = "init" });
        env.Scores.AddRange(new[] { 10, -5, 0 });
        env.Counters["hits"] = 42;

        var opts = new MarshalOptions { Deterministic = true, SelfDescribing = true };
        byte[] pluginBytes = env.MarshalOmniBuf(opts);
        byte[] reflBytes = OmniBufProtobuf.Marshal(env, opts);
        Assert.Equal(pluginBytes, reflBytes);

        Ed2024Envelope parsedPlugin = Ed2024Envelope.ParseOmniBuf(pluginBytes);
        Ed2024Envelope parsedRefl = OmniBufProtobuf.Unmarshal<Ed2024Envelope>(pluginBytes);
        Assert.Equal(env, parsedPlugin);
        Assert.Equal(env, parsedRefl);
        Assert.True(parsedPlugin.HasId);
        Assert.Equal(0, parsedPlugin.Id);
        Assert.True(parsedPlugin.HasEnabled);
        Assert.False(parsedPlugin.Enabled);
        Assert.Equal((Ed2024Mode)99, parsedPlugin.Mode);
        Assert.Equal(0, parsedPlugin.Boxed);
        Assert.Equal(Ed2024Envelope.PayloadOneofCase.Code, parsedPlugin.PayloadCase);

        var op = new OpaqueEd2024Envelope(pluginBytes);
        Assert.True(op.HasId);
        Assert.True(op.HasEnabled);
        Assert.False(op.Enabled);
        Assert.Equal("core", op.MetaDelim!.Owner);
        op.ClearEnabled();
        op.Text = "switched";
        Ed2024Envelope spliced = Ed2024Envelope.ParseOmniBuf(op.MarshalOmniBuf());
        Assert.False(spliced.HasEnabled);
        Assert.Equal(Ed2024Envelope.PayloadOneofCase.Text, spliced.PayloadCase);
        Assert.Equal("switched", spliced.Text);
    }

    [Fact]
    public void Edition2026_NullableReferenceTypesLimitsAndDelimited_RoundTripAcrossTiers()
    {
        var payload = new Ed2026Payload
        {
            Seq = 0,
            Flag = false,
            Label = string.Empty,
            Raw = ByteString.Empty,
            Tier = (Ed2026Tier)123,
            ImpCounter = 0,
            Primary = new Ed2026Item { Key = 1, Value = "primary" },
            SecondaryDelim = new Ed2026Item { Key = 2, Value = "secondary-delim" },
            Note = string.Empty,
            VWrap = string.Empty,
        };
        payload.ItemsDelim.Add(new Ed2026Item { Key = 3, Value = "delim-item" });
        payload.Lookup["main"] = new Ed2026Item { Key = 4, Value = "lookup-item" };

        var opts = new MarshalOptions { Deterministic = true, SelfDescribing = true };
        byte[] pluginBytes = payload.MarshalOmniBuf(opts);
        byte[] reflBytes = OmniBufProtobuf.Marshal(payload, opts);
        Assert.Equal(pluginBytes, reflBytes);

        Ed2026Payload parsedPlugin = Ed2026Payload.ParseOmniBuf(pluginBytes);
        Ed2026Payload parsedRefl = OmniBufProtobuf.Unmarshal<Ed2026Payload>(pluginBytes);
        Assert.Equal(payload, parsedPlugin);
        Assert.Equal(payload, parsedRefl);

        Assert.True(parsedPlugin.HasSeq);
        Assert.Equal(0, parsedPlugin.Seq);
        Assert.True(parsedPlugin.HasFlag);
        Assert.False(parsedPlugin.Flag);
        Assert.True(parsedPlugin.HasLabel);
        Assert.Equal(string.Empty, parsedPlugin.Label);
        Assert.True(parsedPlugin.HasRaw);
        Assert.Equal(ByteString.Empty, parsedPlugin.Raw);
        Assert.Equal((Ed2026Tier)123, parsedPlugin.Tier);
        Assert.Equal("secondary-delim", parsedPlugin.SecondaryDelim!.Value);
        Assert.Equal(string.Empty, parsedPlugin.Note);
        Assert.Equal(Ed2026Payload.VariantOneofCase.VWrap, parsedPlugin.VariantCase);
        Assert.Equal(string.Empty, parsedPlugin.VWrap);

        // Also test switching oneof to message branch with nullable reference types enabled
        payload.VItem = new Ed2026Item { Key = 5, Value = "oneof-item" };
        byte[] msgArmPlugin = payload.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] msgArmRefl = OmniBufProtobuf.Marshal(payload, new MarshalOptions { Deterministic = true });
        Assert.Equal(msgArmPlugin, msgArmRefl);
        Ed2026Payload parsedMsgArm = Ed2026Payload.ParseOmniBuf(msgArmPlugin);
        Assert.Equal(Ed2026Payload.VariantOneofCase.VItem, parsedMsgArm.VariantCase);
        Assert.Equal("oneof-item", parsedMsgArm.VItem!.Value);

        // Opaque view on Edition 2026 payload
        var op = new OpaqueEd2026Payload(pluginBytes);
        Assert.True(op.HasSeq);
        Assert.True(op.HasFlag);
        Assert.False(op.Flag);
        Assert.Equal("secondary-delim", op.SecondaryDelim!.Value);
        op.SecondaryDelim.Value = "spliced-2026";
        op.ClearFlag();
        Ed2026Payload afterOp = Ed2026Payload.ParseOmniBuf(op.MarshalOmniBuf());
        Assert.False(afterOp.HasFlag);
        Assert.Equal("spliced-2026", afterOp.SecondaryDelim!.Value);
    }

    [Fact]
    public void Edition2023_ClosedEnums_LocalNestedImportedRepeatedMapAndUnknownValues_RoundTripAcrossTiers()
    {
        // Absent closed enums resolve to first declared enumerator (including non-zero first values) or explicit default
        var empty = new DefaultsAndClosedRecord();
        byte[] emptyPlugin = empty.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] emptyRefl = OmniBufProtobuf.Marshal(empty, new MarshalOptions { Deterministic = true });
        Assert.Equal(emptyPlugin, emptyRefl);

        DefaultsAndClosedRecord parsedEmptyPlugin = DefaultsAndClosedRecord.ParseOmniBuf(emptyPlugin);
        DefaultsAndClosedRecord parsedEmptyRefl = OmniBufProtobuf.Unmarshal<DefaultsAndClosedRecord>(emptyPlugin);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedEmptyPlugin, parsedEmptyRefl })
        {
            Assert.False(rec.HasLocalDefaultFirst);
            Assert.Equal(LocalClosedPriority.Low, rec.LocalDefaultFirst);
            Assert.Equal(2, (int)rec.LocalDefaultFirst);
            Assert.False(rec.HasLocalExplicit);
            Assert.Equal(LocalClosedPriority.Neg, rec.LocalExplicit);
            Assert.Equal(-7, (int)rec.LocalExplicit);
            Assert.False(rec.HasNestedDefaultFirst);
            Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Base, rec.NestedDefaultFirst);
            Assert.Equal(10, (int)rec.NestedDefaultFirst);
            Assert.False(rec.HasNestedExplicit);
            Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Alt, rec.NestedExplicit);
            Assert.False(rec.HasImportedDefaultFirst);
            Assert.Equal(ImportedClosedNonZero.Alpha, rec.ImportedDefaultFirst);
            Assert.Equal(5, (int)rec.ImportedDefaultFirst);
            Assert.False(rec.HasImportedExplicit);
            Assert.Equal(ImportedClosedNonZero.Neg, rec.ImportedExplicit);
            Assert.False(rec.HasImportedZeroExplicit);
            Assert.Equal(ImportedClosedZero.On, rec.ImportedZeroExplicit);
            Assert.False(rec.HasOneofClosedFirst);
            Assert.Equal(ImportedClosedNonZero.Alpha, rec.OneofClosedFirst);
            Assert.False(rec.HasOneofClosedExplicit);
            Assert.Equal(LocalClosedPriority.High, rec.OneofClosedExplicit);
        }

        // Opaque (unindexed first read AND indexed subsequent reads) and SpanView must resolve absent closed enums identically
        var opEmpty = new OpaqueDefaultsAndClosedRecord(emptyPlugin);
        Assert.False(opEmpty.HasLocalDefaultFirst);
        Assert.Equal(LocalClosedPriority.Low, opEmpty.LocalDefaultFirst);
        Assert.Equal(LocalClosedPriority.Neg, opEmpty.LocalExplicit);
        Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Base, opEmpty.NestedDefaultFirst);
        Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Alt, opEmpty.NestedExplicit);
        Assert.Equal(ImportedClosedNonZero.Alpha, opEmpty.ImportedDefaultFirst);
        Assert.Equal(ImportedClosedNonZero.Neg, opEmpty.ImportedExplicit);
        Assert.Equal(ImportedClosedZero.On, opEmpty.ImportedZeroExplicit);
        Assert.Equal(ImportedClosedNonZero.Alpha, opEmpty.OneofClosedFirst);
        Assert.Equal(LocalClosedPriority.High, opEmpty.OneofClosedExplicit);
        // Re-read after index build
        Assert.Equal(LocalClosedPriority.Low, opEmpty.LocalDefaultFirst);
        Assert.Equal(ImportedClosedNonZero.Alpha, opEmpty.ImportedDefaultFirst);

        DefaultsAndClosedRecordSpanView spanEmpty = opEmpty.AsSpanView();
        Assert.Equal(LocalClosedPriority.Low, spanEmpty.LocalDefaultFirst);
        Assert.Equal(LocalClosedPriority.Neg, spanEmpty.LocalExplicit);
        Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Base, spanEmpty.NestedDefaultFirst);
        Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Alt, spanEmpty.NestedExplicit);
        Assert.Equal(ImportedClosedNonZero.Alpha, spanEmpty.ImportedDefaultFirst);
        Assert.Equal(ImportedClosedNonZero.Neg, spanEmpty.ImportedExplicit);
        Assert.Equal(ImportedClosedZero.On, spanEmpty.ImportedZeroExplicit);
        Assert.Equal(ImportedClosedNonZero.Alpha, spanEmpty.OneofClosedFirst);
        Assert.Equal(LocalClosedPriority.High, spanEmpty.OneofClosedExplicit);

        // Populate with known values, explicit zero (undeclared on non-zero enums), positive unknown, and negative unknown values
        var populated = new DefaultsAndClosedRecord
        {
            LocalDefaultFirst = (LocalClosedPriority)0,
            LocalExplicit = (LocalClosedPriority)777,
            NestedDefaultFirst = (DefaultsAndClosedRecord.Types.NestedClosedMode)(-99),
            NestedExplicit = DefaultsAndClosedRecord.Types.NestedClosedMode.Alt,
            ImportedDefaultFirst = ImportedClosedNonZero.Alpha,
            ImportedExplicit = (ImportedClosedNonZero)int.MinValue,
            ImportedZeroExplicit = ImportedClosedZero.Unspecified,
            OneofClosedFirst = (ImportedClosedNonZero)(-42),
        };
        populated.RepLocalClosed.AddRange(new[]
        {
            LocalClosedPriority.Low,
            (LocalClosedPriority)0,
            LocalClosedPriority.Neg,
            (LocalClosedPriority)999,
            (LocalClosedPriority)(-12345),
        });
        populated.RepImportedClosed.AddRange(new[]
        {
            ImportedClosedNonZero.Alpha,
            (ImportedClosedNonZero)0,
            ImportedClosedNonZero.Neg,
            (ImportedClosedNonZero)404,
            (ImportedClosedNonZero)(-500),
        });
        populated.MapStrClosed["known"] = ImportedClosedZero.On;
        populated.MapStrClosed["zero"] = ImportedClosedZero.Unspecified;
        populated.MapStrClosed["unknown_pos"] = (ImportedClosedZero)333;
        populated.MapStrClosed["unknown_neg"] = (ImportedClosedZero)(-88);
        populated.MapI32NestedClosed[1] = DefaultsAndClosedRecord.Types.NestedClosedMapVal.Active;
        populated.MapI32NestedClosed[2] = DefaultsAndClosedRecord.Types.NestedClosedMapVal.Neg;
        populated.MapI32NestedClosed[3] = (DefaultsAndClosedRecord.Types.NestedClosedMapVal)555;
        populated.MapI32NestedClosed[4] = (DefaultsAndClosedRecord.Types.NestedClosedMapVal)(-77);

        var opts = new MarshalOptions { Deterministic = true, SelfDescribing = true };
        byte[] popPlugin = populated.MarshalOmniBuf(opts);
        byte[] popRefl = OmniBufProtobuf.Marshal(populated, opts);
        Assert.Equal(popPlugin, popRefl);

        // Verify closed enums encode as WireSint on the wire
        Assert.True(OmniBufOpaque.LocateField(popPlugin, 1u, out _, out OmniBufWireType localWt));
        Assert.Equal(OmniBufWireType.Sint, localWt);
        Assert.True(OmniBufOpaque.LocateField(popPlugin, 5u, out _, out OmniBufWireType importedWt));
        Assert.Equal(OmniBufWireType.Sint, importedWt);

        DefaultsAndClosedRecord parsedPopPlugin = DefaultsAndClosedRecord.ParseOmniBuf(popPlugin);
        DefaultsAndClosedRecord parsedPopRefl = OmniBufProtobuf.Unmarshal<DefaultsAndClosedRecord>(popPlugin);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedPopPlugin, parsedPopRefl })
        {
            Assert.Equal(populated, rec);
            Assert.True(rec.HasLocalDefaultFirst);
            Assert.Equal((LocalClosedPriority)0, rec.LocalDefaultFirst);
            Assert.True(rec.HasLocalExplicit);
            Assert.Equal((LocalClosedPriority)777, rec.LocalExplicit);
            Assert.True(rec.HasNestedDefaultFirst);
            Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMode)(-99), rec.NestedDefaultFirst);
            Assert.True(rec.HasNestedExplicit);
            Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Alt, rec.NestedExplicit);
            Assert.True(rec.HasImportedDefaultFirst);
            Assert.Equal(ImportedClosedNonZero.Alpha, rec.ImportedDefaultFirst);
            Assert.True(rec.HasImportedExplicit);
            Assert.Equal((ImportedClosedNonZero)int.MinValue, rec.ImportedExplicit);
            Assert.True(rec.HasImportedZeroExplicit);
            Assert.Equal(ImportedClosedZero.Unspecified, rec.ImportedZeroExplicit);
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.OneofClosedFirst, rec.ChoiceCase);
            Assert.Equal((ImportedClosedNonZero)(-42), rec.OneofClosedFirst);
            Assert.Equal(populated.RepLocalClosed, rec.RepLocalClosed);
            Assert.Equal(populated.RepImportedClosed, rec.RepImportedClosed);
            Assert.Equal((ImportedClosedZero)333, rec.MapStrClosed["unknown_pos"]);
            Assert.Equal((ImportedClosedZero)(-88), rec.MapStrClosed["unknown_neg"]);
            Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMapVal)555, rec.MapI32NestedClosed[3]);
            Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMapVal)(-77), rec.MapI32NestedClosed[4]);
        }

        // Opaque read, mutation, clear, and splice on closed enums
        var opPop = new OpaqueDefaultsAndClosedRecord(popPlugin);
        Assert.True(opPop.HasLocalDefaultFirst);
        Assert.Equal((LocalClosedPriority)0, opPop.LocalDefaultFirst);
        Assert.Equal((LocalClosedPriority)777, opPop.LocalExplicit);
        Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMode)(-99), opPop.NestedDefaultFirst);
        Assert.Equal((ImportedClosedNonZero)int.MinValue, opPop.ImportedExplicit);
        Assert.Equal((ImportedClosedNonZero)(-42), opPop.OneofClosedFirst);
        Assert.Equal((LocalClosedPriority)(-12345), opPop.RepLocalClosed[4]);
        Assert.Equal((ImportedClosedZero)(-88), opPop.MapStrClosed["unknown_neg"]);
        Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMapVal)(-77), opPop.MapI32NestedClosed[4]);

        DefaultsAndClosedRecordSpanView spanPop = opPop.AsSpanView();
        Assert.Equal((LocalClosedPriority)0, spanPop.LocalDefaultFirst);
        Assert.Equal((DefaultsAndClosedRecord.Types.NestedClosedMode)(-99), spanPop.NestedDefaultFirst);
        Assert.Equal((ImportedClosedNonZero)int.MinValue, spanPop.ImportedExplicit);
        Assert.Equal((ImportedClosedNonZero)(-42), spanPop.OneofClosedFirst);

        opPop.ClearLocalDefaultFirst();
        opPop.ClearImportedExplicit();
        opPop.ClearOneofClosedFirst();
        Assert.False(opPop.HasLocalDefaultFirst);
        Assert.Equal(LocalClosedPriority.Low, opPop.LocalDefaultFirst);
        Assert.False(opPop.HasImportedExplicit);
        Assert.Equal(ImportedClosedNonZero.Neg, opPop.ImportedExplicit);
        Assert.False(opPop.HasOneofClosedFirst);
        Assert.Equal(ImportedClosedNonZero.Alpha, opPop.OneofClosedFirst);

        DefaultsAndClosedRecord afterOpClear = DefaultsAndClosedRecord.ParseOmniBuf(opPop.MarshalOmniBuf());
        Assert.False(afterOpClear.HasLocalDefaultFirst);
        Assert.Equal(LocalClosedPriority.Low, afterOpClear.LocalDefaultFirst);
        Assert.False(afterOpClear.HasImportedExplicit);
        Assert.Equal(ImportedClosedNonZero.Neg, afterOpClear.ImportedExplicit);
        Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.None, afterOpClear.ChoiceCase);

        // Replace mode on reused instances must clear presence and restore closed-enum defaults
        parsedPopPlugin.UnmarshalOmniBuf(emptyPlugin);
        OmniBufProtobuf.Unmarshal(emptyPlugin, parsedPopRefl);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedPopPlugin, parsedPopRefl })
        {
            Assert.False(rec.HasLocalDefaultFirst);
            Assert.Equal(LocalClosedPriority.Low, rec.LocalDefaultFirst);
            Assert.False(rec.HasLocalExplicit);
            Assert.Equal(LocalClosedPriority.Neg, rec.LocalExplicit);
            Assert.False(rec.HasNestedDefaultFirst);
            Assert.Equal(DefaultsAndClosedRecord.Types.NestedClosedMode.Base, rec.NestedDefaultFirst);
            Assert.False(rec.HasImportedDefaultFirst);
            Assert.Equal(ImportedClosedNonZero.Alpha, rec.ImportedDefaultFirst);
            Assert.False(rec.HasImportedExplicit);
            Assert.Equal(ImportedClosedNonZero.Neg, rec.ImportedExplicit);
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.None, rec.ChoiceCase);
            Assert.Empty(rec.RepLocalClosed);
            Assert.Empty(rec.MapStrClosed);
        }
    }

    [Fact]
    public void Edition2023_NonZeroDefaults_AllScalarsNegZeroInfNanEscapesAndOneofs_RoundTripAcrossTiers()
    {
        const string expectedDefaultStr = "hello\nworld\t\"quote\"\\slash\0caf\u00E9\u2603";
        byte[] expectedDefaultStrUtf8 = Encoding.UTF8.GetBytes(expectedDefaultStr);
        byte[] expectedDefaultBytes = new byte[] { 0x00, 0x01, 0xFE, 0xFF, 0x0A, 0x09, 0x5C, 0x22, 0x27, 0x61, 0x62, 0x63 };
        byte[] expectedOneofBytes = new byte[] { 0x00, 0xFF, 0xAB };
        byte[] expectedChildRaw = new byte[] { 0x00, 0xFF };
        const uint negZeroF32Bits = 0x8000_0000u;
        const ulong negZeroF64Bits = 0x8000_0000_0000_0000UL;

        // 1. Absent fields resolve to declared defaults across Tier 1, Tier 2, Opaque (unindexed + indexed), and SpanView
        var empty = new DefaultsAndClosedRecord { Child = new ChildWithDefaults() };
        byte[] emptyPlugin = empty.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] emptyRefl = OmniBufProtobuf.Marshal(empty, new MarshalOptions { Deterministic = true });
        Assert.Equal(emptyPlugin, emptyRefl);

        DefaultsAndClosedRecord parsedEmptyPlugin = DefaultsAndClosedRecord.ParseOmniBuf(emptyPlugin);
        DefaultsAndClosedRecord parsedEmptyRefl = OmniBufProtobuf.Unmarshal<DefaultsAndClosedRecord>(emptyPlugin);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedEmptyPlugin, parsedEmptyRefl })
        {
            Assert.False(rec.HasDefBool);
            Assert.True(rec.DefBool);
            Assert.False(rec.HasDefI32);
            Assert.Equal(-42, rec.DefI32);
            Assert.Equal(int.MinValue, rec.DefS32);
            Assert.Equal(123456, rec.DefSf32);
            Assert.Equal(long.MinValue, rec.DefI64);
            Assert.Equal(-9876543210L, rec.DefS64);
            Assert.Equal(long.MaxValue, rec.DefSf64);
            Assert.Equal(uint.MaxValue, rec.DefU32);
            Assert.Equal(305419896u, rec.DefF32);
            Assert.Equal(ulong.MaxValue, rec.DefU64);
            Assert.Equal(1311768467294899695UL, rec.DefF64);
            Assert.Equal(3.25f, rec.DefFlt);
            Assert.False(rec.HasDefFltNeg0);
            Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(rec.DefFltNeg0));
            Assert.True(float.IsPositiveInfinity(rec.DefFltInf));
            Assert.True(float.IsNegativeInfinity(rec.DefFltNinf));
            Assert.True(float.IsNaN(rec.DefFltNan));
            Assert.Equal(-123.456d, rec.DefDbl);
            Assert.False(rec.HasDefDblNeg0);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.DefDblNeg0));
            Assert.True(double.IsPositiveInfinity(rec.DefDblInf));
            Assert.True(double.IsNegativeInfinity(rec.DefDblNinf));
            Assert.True(double.IsNaN(rec.DefDblNan));
            Assert.False(rec.HasDefStr);
            Assert.Equal(expectedDefaultStr, rec.DefStr);
            Assert.False(rec.HasDefBytes);
            Assert.Equal(expectedDefaultBytes, rec.DefBytes.ToByteArray());

            // Fast-sequential child defaults
            Assert.NotNull(rec.Child);
            Assert.False(rec.Child.HasLabel);
            Assert.Equal("child-default", rec.Child.Label);
            Assert.False(rec.Child.HasState);
            Assert.Equal(ImportedClosedNonZero.Alpha, rec.Child.State);
            Assert.False(rec.Child.HasNegZero);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.Child.NegZero));
            Assert.False(rec.Child.HasFlag);
            Assert.True(rec.Child.Flag);
            Assert.False(rec.Child.HasRaw);
            Assert.Equal(expectedChildRaw, rec.Child.Raw.ToByteArray());
            Assert.False(rec.Child.HasRetries);
            Assert.Equal(5, rec.Child.Retries);

            // Inactive oneof branch defaults
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.None, rec.ChoiceCase);
            Assert.Equal(77, rec.OneofI32);
            Assert.True(rec.OneofBool);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.OneofNeg0));
            Assert.Equal("oneof-def", rec.OneofStr);
            Assert.Equal(expectedOneofBytes, rec.OneofBytes.ToByteArray());
        }

        // Opaque view (exercises both unindexed first read and indexed subsequent reads)
        var opEmpty = new OpaqueDefaultsAndClosedRecord(emptyPlugin);
        Assert.False(opEmpty.HasDefBool);
        Assert.True(opEmpty.DefBool);
        Assert.Equal(-42, opEmpty.DefI32);
        Assert.Equal(int.MinValue, opEmpty.DefS32);
        Assert.Equal(123456, opEmpty.DefSf32);
        Assert.Equal(long.MinValue, opEmpty.DefI64);
        Assert.Equal(-9876543210L, opEmpty.DefS64);
        Assert.Equal(long.MaxValue, opEmpty.DefSf64);
        Assert.Equal(uint.MaxValue, opEmpty.DefU32);
        Assert.Equal(305419896u, opEmpty.DefF32);
        Assert.Equal(ulong.MaxValue, opEmpty.DefU64);
        Assert.Equal(1311768467294899695UL, opEmpty.DefF64);
        Assert.Equal(3.25f, opEmpty.DefFlt);
        Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(opEmpty.DefFltNeg0));
        Assert.True(float.IsPositiveInfinity(opEmpty.DefFltInf));
        Assert.True(float.IsNegativeInfinity(opEmpty.DefFltNinf));
        Assert.True(float.IsNaN(opEmpty.DefFltNan));
        Assert.Equal(-123.456d, opEmpty.DefDbl);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(opEmpty.DefDblNeg0));
        Assert.True(double.IsPositiveInfinity(opEmpty.DefDblInf));
        Assert.True(double.IsNegativeInfinity(opEmpty.DefDblNinf));
        Assert.True(double.IsNaN(opEmpty.DefDblNan));
        Assert.Equal(expectedDefaultStr, opEmpty.DefStr);
        byte[] opDefBytesCopy = opEmpty.DefBytes;
        Assert.Equal(expectedDefaultBytes, opDefBytesCopy);
        // Mutating the returned default byte[] copy must not corrupt cached defaults
        opDefBytesCopy[0] = 0x7F;
        Assert.Equal(expectedDefaultBytes, opEmpty.DefBytes);
        Assert.Equal(expectedDefaultBytes, opEmpty.GetDefBytesSpan().ToArray());
        Assert.Equal("child-default", opEmpty.GetChildLabel());
        Assert.Equal(77, opEmpty.OneofI32);
        Assert.True(opEmpty.OneofBool);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(opEmpty.OneofNeg0));
        Assert.Equal("oneof-def", opEmpty.OneofStr);
        Assert.Equal(expectedOneofBytes, opEmpty.OneofBytes);
        Assert.Equal(expectedOneofBytes, opEmpty.GetOneofBytesSpan().ToArray());
        // Re-read first field after index build
        Assert.True(opEmpty.DefBool);

        // SpanView defaults
        DefaultsAndClosedRecordSpanView spanEmpty = opEmpty.AsSpanView();
        Assert.True(spanEmpty.DefBool);
        Assert.Equal(-42, spanEmpty.DefI32);
        Assert.Equal(int.MinValue, spanEmpty.DefS32);
        Assert.Equal(long.MinValue, spanEmpty.DefI64);
        Assert.Equal(uint.MaxValue, spanEmpty.DefU32);
        Assert.Equal(ulong.MaxValue, spanEmpty.DefU64);
        Assert.Equal(3.25f, spanEmpty.DefFlt);
        Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(spanEmpty.DefFltNeg0));
        Assert.True(float.IsPositiveInfinity(spanEmpty.DefFltInf));
        Assert.True(float.IsNegativeInfinity(spanEmpty.DefFltNinf));
        Assert.True(float.IsNaN(spanEmpty.DefFltNan));
        Assert.Equal(-123.456d, spanEmpty.DefDbl);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(spanEmpty.DefDblNeg0));
        Assert.True(double.IsPositiveInfinity(spanEmpty.DefDblInf));
        Assert.True(double.IsNegativeInfinity(spanEmpty.DefDblNinf));
        Assert.True(double.IsNaN(spanEmpty.DefDblNan));
        Assert.Equal(expectedDefaultStr, spanEmpty.DefStr);
        Assert.Equal(expectedDefaultStrUtf8, spanEmpty.GetDefStrUtf8Span().ToArray());
        Assert.Equal(expectedDefaultBytes, spanEmpty.DefBytes.ToArray());
        Assert.Equal(77, spanEmpty.OneofI32);
        Assert.True(spanEmpty.OneofBool);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(spanEmpty.OneofNeg0));
        Assert.Equal("oneof-def", spanEmpty.OneofStr);
        Assert.Equal(expectedOneofBytes, spanEmpty.OneofBytes.ToArray());
        Assert.True(spanEmpty.TryGetChild(out ChildWithDefaultsSpanView childSpan));
        Assert.Equal("child-default", childSpan.Label);
        Assert.Equal(ImportedClosedNonZero.Alpha, childSpan.State);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(childSpan.NegZero));
        Assert.True(childSpan.Flag);
        Assert.Equal(expectedChildRaw, childSpan.Raw.ToArray());
        Assert.Equal(5, childSpan.Retries);

        // 2. Present fields explicitly set to their OWN declared defaults MUST still be emitted on wire
        var equalToDefault = new DefaultsAndClosedRecord
        {
            DefBool = true,
            DefI32 = -42,
            DefFltNeg0 = -0.0f,
            DefFltInf = float.PositiveInfinity,
            DefFltNinf = float.NegativeInfinity,
            DefFltNan = float.NaN,
            DefDblNeg0 = -0.0d,
            DefDblInf = double.PositiveInfinity,
            DefDblNinf = double.NegativeInfinity,
            DefDblNan = double.NaN,
            DefStr = expectedDefaultStr,
            DefBytes = ByteString.CopyFrom(expectedDefaultBytes),
            LocalDefaultFirst = LocalClosedPriority.Low,
            OneofNeg0 = -0.0d,
            Child = new ChildWithDefaults
            {
                Label = "child-default",
                State = ImportedClosedNonZero.Alpha,
                NegZero = -0.0d,
                Flag = true,
                Raw = ByteString.CopyFrom(expectedChildRaw),
                Retries = 5,
            },
        };
        byte[] eqDefPlugin = equalToDefault.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] eqDefRefl = OmniBufProtobuf.Marshal(equalToDefault, new MarshalOptions { Deterministic = true });
        Assert.Equal(eqDefPlugin, eqDefRefl);
        Assert.True(eqDefPlugin.Length > emptyPlugin.Length);

        DefaultsAndClosedRecord parsedEqPlugin = DefaultsAndClosedRecord.ParseOmniBuf(eqDefPlugin);
        DefaultsAndClosedRecord parsedEqRefl = OmniBufProtobuf.Unmarshal<DefaultsAndClosedRecord>(eqDefPlugin);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedEqPlugin, parsedEqRefl })
        {
            Assert.True(rec.HasDefBool);
            Assert.True(rec.DefBool);
            Assert.True(rec.HasDefI32);
            Assert.Equal(-42, rec.DefI32);
            Assert.True(rec.HasDefFltNeg0);
            Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(rec.DefFltNeg0));
            Assert.True(rec.HasDefFltInf);
            Assert.True(float.IsPositiveInfinity(rec.DefFltInf));
            Assert.True(rec.HasDefFltNinf);
            Assert.True(float.IsNegativeInfinity(rec.DefFltNinf));
            Assert.True(rec.HasDefFltNan);
            Assert.True(float.IsNaN(rec.DefFltNan));
            Assert.True(rec.HasDefDblNeg0);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.DefDblNeg0));
            Assert.True(rec.HasDefDblNan);
            Assert.True(double.IsNaN(rec.DefDblNan));
            Assert.True(rec.HasDefStr);
            Assert.Equal(expectedDefaultStr, rec.DefStr);
            Assert.True(rec.HasDefBytes);
            Assert.Equal(expectedDefaultBytes, rec.DefBytes.ToByteArray());
            Assert.True(rec.HasLocalDefaultFirst);
            Assert.Equal(LocalClosedPriority.Low, rec.LocalDefaultFirst);
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.OneofNeg0, rec.ChoiceCase);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.OneofNeg0));
            Assert.True(rec.Child.HasLabel);
            Assert.True(rec.Child.HasNegZero);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.Child.NegZero));
            Assert.True(rec.Child.HasFlag);
            Assert.True(rec.Child.HasRaw);
            Assert.True(rec.Child.HasRetries);
        }

        // 3. Present fields explicitly set to 0 / +0.0 / false / "" / empty bytes override non-zero defaults
        var explicitZeros = new DefaultsAndClosedRecord
        {
            DefBool = false,
            DefI32 = 0,
            DefS32 = 0,
            DefSf32 = 0,
            DefI64 = 0,
            DefS64 = 0,
            DefSf64 = 0,
            DefU32 = 0,
            DefF32 = 0,
            DefU64 = 0,
            DefF64 = 0,
            DefFlt = 0.0f,
            DefFltNeg0 = 0.0f,
            DefFltInf = 0.0f,
            DefFltNinf = 0.0f,
            DefFltNan = 0.0f,
            DefDbl = 0.0d,
            DefDblNeg0 = 0.0d,
            DefDblInf = 0.0d,
            DefDblNinf = 0.0d,
            DefDblNan = 0.0d,
            DefStr = string.Empty,
            DefBytes = ByteString.Empty,
            OneofNeg0 = 0.0d,
            Child = new ChildWithDefaults
            {
                Label = string.Empty,
                State = (ImportedClosedNonZero)0,
                NegZero = 0.0d,
                Flag = false,
                Raw = ByteString.Empty,
                Retries = 0,
            },
        };
        byte[] zerosPlugin = explicitZeros.MarshalOmniBuf(new MarshalOptions { Deterministic = true });
        byte[] zerosRefl = OmniBufProtobuf.Marshal(explicitZeros, new MarshalOptions { Deterministic = true });
        Assert.Equal(zerosPlugin, zerosRefl);

        DefaultsAndClosedRecord parsedZerosPlugin = DefaultsAndClosedRecord.ParseOmniBuf(zerosPlugin);
        DefaultsAndClosedRecord parsedZerosRefl = OmniBufProtobuf.Unmarshal<DefaultsAndClosedRecord>(zerosPlugin);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedZerosPlugin, parsedZerosRefl })
        {
            Assert.True(rec.HasDefBool);
            Assert.False(rec.DefBool);
            Assert.True(rec.HasDefI32);
            Assert.Equal(0, rec.DefI32);
            Assert.True(rec.HasDefFltNeg0);
            Assert.Equal(0u, BitConverter.SingleToUInt32Bits(rec.DefFltNeg0));
            Assert.True(rec.HasDefDblNeg0);
            Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(rec.DefDblNeg0));
            Assert.True(rec.HasDefStr);
            Assert.Equal(string.Empty, rec.DefStr);
            Assert.True(rec.HasDefBytes);
            Assert.Empty(rec.DefBytes);
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.OneofNeg0, rec.ChoiceCase);
            Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(rec.OneofNeg0));
            Assert.True(rec.Child.HasLabel);
            Assert.Equal(string.Empty, rec.Child.Label);
            Assert.True(rec.Child.HasNegZero);
            Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(rec.Child.NegZero));
            Assert.True(rec.Child.HasFlag);
            Assert.False(rec.Child.Flag);
            Assert.True(rec.Child.HasRaw);
            Assert.Empty(rec.Child.Raw);
            Assert.True(rec.Child.HasRetries);
            Assert.Equal(0, rec.Child.Retries);
        }

        // Opaque and SpanView read explicit zeros (including +0.0 vs -0.0) and clear back to defaults
        var opZeros = new OpaqueDefaultsAndClosedRecord(zerosPlugin);
        Assert.True(opZeros.HasDefBool);
        Assert.False(opZeros.DefBool);
        Assert.Equal(0u, BitConverter.SingleToUInt32Bits(opZeros.DefFltNeg0));
        Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(opZeros.DefDblNeg0));
        Assert.Equal(string.Empty, opZeros.DefStr);
        Assert.Empty(opZeros.DefBytes);
        Assert.Empty(opZeros.GetDefBytesSpan().ToArray());
        Assert.Equal(string.Empty, opZeros.GetChildLabel());
        Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(opZeros.OneofNeg0));

        DefaultsAndClosedRecordSpanView spanZeros = opZeros.AsSpanView();
        Assert.False(spanZeros.DefBool);
        Assert.Equal(0u, BitConverter.SingleToUInt32Bits(spanZeros.DefFltNeg0));
        Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(spanZeros.DefDblNeg0));
        Assert.Equal(string.Empty, spanZeros.DefStr);
        Assert.Empty(spanZeros.GetDefStrUtf8Span().ToArray());
        Assert.Empty(spanZeros.DefBytes.ToArray());
        Assert.Equal(0UL, BitConverter.DoubleToUInt64Bits(spanZeros.OneofNeg0));

        opZeros.ClearDefBool();
        opZeros.ClearDefFltNeg0();
        opZeros.ClearDefDblNeg0();
        opZeros.ClearDefStr();
        opZeros.ClearDefBytes();
        opZeros.ClearOneofNeg0();
        Assert.False(opZeros.HasDefBool);
        Assert.True(opZeros.DefBool);
        Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(opZeros.DefFltNeg0));
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(opZeros.DefDblNeg0));
        Assert.Equal(expectedDefaultStr, opZeros.DefStr);
        Assert.Equal(expectedDefaultBytes, opZeros.DefBytes);
        Assert.Equal(expectedDefaultBytes, opZeros.GetDefBytesSpan().ToArray());
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(opZeros.OneofNeg0));

        DefaultsAndClosedRecord afterOpClear = DefaultsAndClosedRecord.ParseOmniBuf(opZeros.MarshalOmniBuf());
        Assert.False(afterOpClear.HasDefBool);
        Assert.True(afterOpClear.DefBool);
        Assert.False(afterOpClear.HasDefFltNeg0);
        Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(afterOpClear.DefFltNeg0));
        Assert.False(afterOpClear.HasDefDblNeg0);
        Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(afterOpClear.DefDblNeg0));
        Assert.False(afterOpClear.HasDefStr);
        Assert.Equal(expectedDefaultStr, afterOpClear.DefStr);
        Assert.False(afterOpClear.HasDefBytes);
        Assert.Equal(expectedDefaultBytes, afterOpClear.DefBytes.ToByteArray());
        Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.None, afterOpClear.ChoiceCase);

        // 4. Replace mode on reused instances (both general message AND fast-sequential child) resets absent fields to defaults
        parsedZerosPlugin.UnmarshalOmniBuf(emptyPlugin);
        OmniBufProtobuf.Unmarshal(emptyPlugin, parsedZerosRefl);
        foreach (DefaultsAndClosedRecord rec in new[] { parsedZerosPlugin, parsedZerosRefl })
        {
            Assert.False(rec.HasDefBool);
            Assert.True(rec.DefBool);
            Assert.False(rec.HasDefI32);
            Assert.Equal(-42, rec.DefI32);
            Assert.False(rec.HasDefFltNeg0);
            Assert.Equal(negZeroF32Bits, BitConverter.SingleToUInt32Bits(rec.DefFltNeg0));
            Assert.False(rec.HasDefDblNeg0);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.DefDblNeg0));
            Assert.False(rec.HasDefDblNan);
            Assert.True(double.IsNaN(rec.DefDblNan));
            Assert.False(rec.HasDefStr);
            Assert.Equal(expectedDefaultStr, rec.DefStr);
            Assert.False(rec.HasDefBytes);
            Assert.Equal(expectedDefaultBytes, rec.DefBytes.ToByteArray());
            Assert.Equal(DefaultsAndClosedRecord.ChoiceOneofCase.None, rec.ChoiceCase);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(rec.OneofNeg0));
        }

        // Direct replace mode on fast-sequential ChildWithDefaults
        var reusedChildPlugin = new ChildWithDefaults
        {
            Label = "override",
            State = (ImportedClosedNonZero)(-9),
            NegZero = 0.0d,
            Flag = false,
            Raw = ByteString.Empty,
            Retries = 0,
        };
        ChildWithDefaults reusedChildRefl = reusedChildPlugin.Clone();
        reusedChildPlugin.UnmarshalOmniBuf(ReadOnlySpan<byte>.Empty);
        OmniBufProtobuf.Unmarshal(ReadOnlySpan<byte>.Empty, reusedChildRefl);
        foreach (ChildWithDefaults c in new[] { reusedChildPlugin, reusedChildRefl })
        {
            Assert.False(c.HasLabel);
            Assert.Equal("child-default", c.Label);
            Assert.False(c.HasState);
            Assert.Equal(ImportedClosedNonZero.Alpha, c.State);
            Assert.False(c.HasNegZero);
            Assert.Equal(negZeroF64Bits, BitConverter.DoubleToUInt64Bits(c.NegZero));
            Assert.False(c.HasFlag);
            Assert.True(c.Flag);
            Assert.False(c.HasRaw);
            Assert.Equal(expectedChildRaw, c.Raw.ToByteArray());
            Assert.False(c.HasRetries);
            Assert.Equal(5, c.Retries);
        }
    }

    [Fact]
    public void Editions_RejectedFeatures_FailConsistentlyInBothPluginAndReflection()
    {
        // 1. LEGACY_REQUIRED field presence
        AssertRejectedInBoth(
            new LegacyRequiredMsg { ReqId = 1 },
            new[] { LegacyRequiredMsg.Descriptor.File.ToProto() },
            LegacyRequiredMsg.Descriptor.File.Name,
            "LEGACY_REQUIRED");

        // 2. utf8_validation = NONE on singular string
        AssertRejectedInBoth(
            new Utf8NoneScalarMsg { Raw = "ok" },
            new[] { Utf8NoneScalarMsg.Descriptor.File.ToProto() },
            Utf8NoneScalarMsg.Descriptor.File.Name,
            "UTF-8");

        // 3. utf8_validation = NONE on repeated string
        var utf8Rep = new Utf8NoneRepeatedMsg();
        utf8Rep.Items.Add("ok");
        AssertRejectedInBoth(
            utf8Rep,
            new[] { Utf8NoneRepeatedMsg.Descriptor.File.ToProto() },
            Utf8NoneRepeatedMsg.Descriptor.File.Name,
            "UTF-8");

        // 4. utf8_validation = NONE on map<string, int32> key
        var utf8MapKey = new Utf8NoneMapKeyMsg();
        utf8MapKey.Labels["k"] = 1;
        AssertRejectedInBoth(
            utf8MapKey,
            new[] { Utf8NoneMapKeyMsg.Descriptor.File.ToProto() },
            Utf8NoneMapKeyMsg.Descriptor.File.Name,
            "UTF-8");

        // 5. utf8_validation = NONE on map<int32, string> value
        var utf8MapVal = new Utf8NoneMapValMsg();
        utf8MapVal.Names[1] = "v";
        AssertRejectedInBoth(
            utf8MapVal,
            new[] { Utf8NoneMapValMsg.Descriptor.File.ToProto() },
            Utf8NoneMapValMsg.Descriptor.File.Name,
            "UTF-8");

        // 6. Proto2 group must remain rejected while Editions DELIMITED succeeds
        AssertRejectedInBoth(
            new Proto2GroupMsg { LegacyGroup = new Proto2GroupMsg.Types.LegacyGroup { A = 1 } },
            new[] { Proto2GroupMsg.Descriptor.File.ToProto() },
            Proto2GroupMsg.Descriptor.File.Name,
            "group");
    }

    [Fact]
    public void Editions_SyntheticInheritanceAndUnsupportedEditions_EnforcedInPluginAndReflection()
    {
        // Verify synthetic message -> nested message -> oneof -> field feature inheritance in plugin
        var inheritedFile = new FileDescriptorProto
        {
            Name = "inherited_features.proto",
            Package = "omnibuf.test.inherit",
            Syntax = "editions",
            Edition = (Edition)1002,
            Options = new Google.Protobuf.Reflection.FileOptions
            {
                Features = new FeatureSet { FieldPresence = FeatureSet.Types.FieldPresence.Implicit },
            },
        };
        var outerMsg = new DescriptorProto
        {
            Name = "OuterInherit",
            Options = new MessageOptions
            {
                Features = new FeatureSet { FieldPresence = FeatureSet.Types.FieldPresence.Explicit },
            },
        };
        outerMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "msg_explicit",
            Number = 1,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Int32,
        });
        outerMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "field_implicit",
            Number = 2,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Int32,
            Options = new FieldOptions
            {
                Features = new FeatureSet { FieldPresence = FeatureSet.Types.FieldPresence.Implicit },
            },
        });
        inheritedFile.MessageType.Add(outerMsg);

        (string? inheritErr, List<(string Name, string Content)> inheritFiles) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { inheritedFile.Name },
            new[] { inheritedFile });
        Assert.Null(inheritErr);
        Assert.Single(inheritFiles);
        Assert.Contains("this.HasMsgExplicit", inheritFiles[0].Content, StringComparison.Ordinal);
        Assert.DoesNotContain("this.HasFieldImplicit", inheritFiles[0].Content, StringComparison.Ordinal);

        // Oneof-level LEGACY_REQUIRED override must be rejected
        var oneofReqFile = new FileDescriptorProto
        {
            Name = "oneof_req.proto",
            Package = "omnibuf.test.oneofreq",
            Syntax = "editions",
            Edition = (Edition)1000,
        };
        var oneofReqMsg = new DescriptorProto { Name = "OneofReqMsg" };
        oneofReqMsg.OneofDecl.Add(new OneofDescriptorProto
        {
            Name = "pick",
            Options = new OneofOptions
            {
                Features = new FeatureSet { FieldPresence = FeatureSet.Types.FieldPresence.LegacyRequired },
            },
        });
        oneofReqMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "a",
            Number = 1,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Int32,
            OneofIndex = 0,
        });
        oneofReqFile.MessageType.Add(oneofReqMsg);

        (string? oneofErr, _) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { oneofReqFile.Name },
            new[] { oneofReqFile });
        Assert.NotNull(oneofErr);
        Assert.Contains("LEGACY_REQUIRED", oneofErr, StringComparison.OrdinalIgnoreCase);

        // Cross-file proto2 enum (implicitly CLOSED with non-zero first value) referenced by Editions succeeds
        var proto2EnumFile = new FileDescriptorProto
        {
            Name = "dep_p2_enum.proto",
            Package = "omnibuf.test.depp2",
            Syntax = "proto2",
        };
        var p2Enum = new EnumDescriptorProto { Name = "LegacyClosed" };
        p2Enum.Value.Add(new EnumValueDescriptorProto { Name = "LEGACY_CLOSED_FIRST", Number = 7 });
        proto2EnumFile.EnumType.Add(p2Enum);

        var edUsingP2Enum = new FileDescriptorProto
        {
            Name = "ed_uses_p2_enum.proto",
            Package = "omnibuf.test.edp2",
            Syntax = "editions",
            Edition = (Edition)1001,
        };
        edUsingP2Enum.Dependency.Add(proto2EnumFile.Name);
        var edMsg = new DescriptorProto { Name = "UsesLegacyEnum" };
        edMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "legacy",
            Number = 1,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Enum,
            TypeName = ".omnibuf.test.depp2.LegacyClosed",
        });
        edUsingP2Enum.MessageType.Add(edMsg);

        (string? crossP2Err, List<(string Name, string Content)> crossP2Files) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { edUsingP2Enum.Name },
            new[] { proto2EnumFile, edUsingP2Enum });
        Assert.Null(crossP2Err);
        Assert.Single(crossP2Files);
        Assert.Contains("(global::Omnibuf.Test.Depp2.LegacyClosed)(7)", crossP2Files[0].Content, StringComparison.Ordinal);

        // Editions file with utf8_validation = NONE and no string fields must succeed
        var utf8NoStrings = new FileDescriptorProto
        {
            Name = "utf8_none_no_strings.proto",
            Package = "omnibuf.test.nostr",
            Syntax = "editions",
            Edition = (Edition)1000,
            Options = new Google.Protobuf.Reflection.FileOptions
            {
                Features = new FeatureSet { Utf8Validation = FeatureSet.Types.Utf8Validation.None },
            },
        };
        var noStrMsg = new DescriptorProto { Name = "OnlyBytesAndInts" };
        noStrMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "id",
            Number = 1,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Int32,
        });
        noStrMsg.Field.Add(new FieldDescriptorProto
        {
            Name = "raw",
            Number = 2,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Bytes,
        });
        utf8NoStrings.MessageType.Add(noStrMsg);

        (string? noStrErr, List<(string Name, string Content)> noStrFiles) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { utf8NoStrings.Name },
            new[] { utf8NoStrings });
        Assert.Null(noStrErr);
        Assert.Single(noStrFiles);

        // Unused declared CLOSED enum (top-level) is allowed in both plugin and reflection
        var unusedTopClosed = new FileDescriptorProto
        {
            Name = "unused_top_closed.proto",
            Package = "omnibuf.test.unusedclosed",
            Syntax = "editions",
            Edition = (Edition)1000,
        };
        var topClosedEnum = new EnumDescriptorProto
        {
            Name = "UnusedClosed",
            Options = new EnumOptions { Features = new FeatureSet { EnumType = FeatureSet.Types.EnumType.Closed } },
        };
        topClosedEnum.Value.Add(new EnumValueDescriptorProto { Name = "UNUSED_CLOSED_ZERO", Number = 0 });
        unusedTopClosed.EnumType.Add(topClosedEnum);
        var plainMsgProto = new DescriptorProto { Name = "PlainHolder" };
        plainMsgProto.Field.Add(new FieldDescriptorProto
        {
            Name = "x",
            JsonName = "x",
            Number = 1,
            Label = FieldDescriptorProto.Types.Label.Optional,
            Type = FieldDescriptorProto.Types.Type.Int32,
        });
        unusedTopClosed.MessageType.Add(plainMsgProto);

        (string? topClosedPluginErr, List<(string Name, string Content)> topClosedFiles) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { unusedTopClosed.Name },
            new[] { unusedTopClosed });
        Assert.Null(topClosedPluginErr);
        Assert.Single(topClosedFiles);

        FileDescriptor unusedTopClosedFd = BuildSyntheticFileDescriptor(unusedTopClosed, includeEnum: typeof(ImportedClosedZero));
        byte[] topClosedWire = OmniBufProtobuf.Marshal(new SyntheticEditionMessage(unusedTopClosedFd.MessageTypes[0]) { X = 1 });
        Assert.NotEmpty(topClosedWire);

        // Editions non-zero defaults (bool, string, negative zero double, inf, -inf, nan) succeed in plugin
        foreach ((FieldDescriptorProto.Types.Type ft, string defVal, string expectedLiteral) in new[]
        {
            (FieldDescriptorProto.Types.Type.Bool, "true", "true"),
            (FieldDescriptorProto.Types.Type.String, "abc", "\"abc\""),
            (FieldDescriptorProto.Types.Type.Double, "-0.0", "-0.0d"),
            (FieldDescriptorProto.Types.Type.Float, "-0.0", "-0.0f"),
            (FieldDescriptorProto.Types.Type.Double, "inf", "double.PositiveInfinity"),
            (FieldDescriptorProto.Types.Type.Double, "-inf", "double.NegativeInfinity"),
            (FieldDescriptorProto.Types.Type.Double, "nan", "double.NaN"),
        })
        {
            var customDefFile = new FileDescriptorProto
            {
                Name = $"ok_def_{ft}_{defVal.Replace("-", "neg", StringComparison.Ordinal)}.proto",
                Package = "omnibuf.test.okdef",
                Syntax = "editions",
                Edition = (Edition)1002,
            };
            var customDefMsg = new DescriptorProto { Name = "OkDefMsg" };
            customDefMsg.Field.Add(new FieldDescriptorProto
            {
                Name = "v",
                JsonName = "v",
                Number = 1,
                Label = FieldDescriptorProto.Types.Label.Optional,
                Type = ft,
                DefaultValue = defVal,
            });
            customDefFile.MessageType.Add(customDefMsg);

            (string? defErr, List<(string Name, string Content)> defFiles) = OmniBuf.ProtocGen.Program.GenerateCode(
                new[] { customDefFile.Name },
                new[] { customDefFile });
            Assert.Null(defErr);
            Assert.Single(defFiles);
            Assert.Contains(expectedLiteral, defFiles[0].Content, StringComparison.Ordinal);
        }

        // Unsupported editions (0, 1003, 9999) rejected in BOTH plugin AND OmniBufProtobuf
        int reflectionUnsupportedChecked = 0;
        foreach (Edition badEdition in new[] { Edition.Unknown, (Edition)1003, (Edition)9999 })
        {
            var badFile = new FileDescriptorProto
            {
                Name = $"bad_ed_{(int)badEdition}.proto",
                Package = "omnibuf.test.baded",
                Syntax = "editions",
                Edition = badEdition,
            };
            var badMsgProto = new DescriptorProto { Name = "BadEditionMsg" };
            badMsgProto.Field.Add(new FieldDescriptorProto
            {
                Name = "x",
                JsonName = "x",
                Number = 1,
                Label = FieldDescriptorProto.Types.Label.Optional,
                Type = FieldDescriptorProto.Types.Type.Int32,
            });
            badFile.MessageType.Add(badMsgProto);

            (string? plugErr, _) = OmniBuf.ProtocGen.Program.GenerateCode(
                new[] { badFile.Name },
                new[] { badFile });
            Assert.NotNull(plugErr);
            Assert.Contains("unsupported protobuf edition", plugErr, StringComparison.OrdinalIgnoreCase);

            // Build runtime descriptor when Google.Protobuf accepts the edition enum value
            FileDescriptor? runtimeFd = null;
            try
            {
                runtimeFd = BuildSyntheticFileDescriptor(badFile, includeEnum: null);
            }
            catch (ArgumentException)
            {
                runtimeFd = null;
            }
            catch (InvalidOperationException)
            {
                runtimeFd = null;
            }
            catch (DescriptorValidationException)
            {
                runtimeFd = null;
            }

            if (runtimeFd is not null)
            {
                reflectionUnsupportedChecked++;
                var synthMsg = new SyntheticEditionMessage(runtimeFd.MessageTypes[0]) { X = 1 };
                var ex = Assert.Throws<OmniBufException>(() => OmniBufProtobuf.Marshal(synthMsg));
                Assert.Contains("unsupported protobuf edition", ex.Message, StringComparison.OrdinalIgnoreCase);

                var unmarshalEx = Assert.Throws<OmniBufException>(
                    () => OmniBufProtobuf.Unmarshal(ReadOnlySpan<byte>.Empty, new SyntheticEditionMessage(runtimeFd.MessageTypes[0])));
                Assert.Contains("unsupported protobuf edition", unmarshalEx.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.True(reflectionUnsupportedChecked > 0, "Expected at least one unsupported edition to exercise OmniBufProtobuf rejection");
    }

    [Fact]
    public void ProtocGenOmniBufCs_ResponseAdvertisesEditions2023Through2026()
    {
        // Invoke the compiled plugin binary with an empty CodeGeneratorRequest and decode response header
        string pluginDll = typeof(OmniBuf.ProtocGen.Program).Assembly.Location;
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"\"{pluginDll}\"",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var proc = Process.Start(psi);
        Assert.NotNull(proc);
        proc.StandardInput.BaseStream.Close();

        using var outMs = new MemoryStream();
        proc.StandardOutput.BaseStream.CopyTo(outMs);
        proc.WaitForExit();
        Assert.Equal(0, proc.ExitCode);

        ulong supportedFeatures = 0;
        int minEdition = -1;
        int maxEdition = -1;
        var cis = new CodedInputStream(outMs.ToArray());
        uint tag;
        while ((tag = cis.ReadTag()) != 0)
        {
            switch (WireFormat.GetTagFieldNumber(tag))
            {
                case 2:
                    supportedFeatures = cis.ReadUInt64();
                    break;
                case 3:
                    minEdition = cis.ReadInt32();
                    break;
                case 4:
                    maxEdition = cis.ReadInt32();
                    break;
                default:
                    cis.SkipLastField();
                    break;
            }
        }

        Assert.Equal(3UL, supportedFeatures);
        Assert.Equal(1000, minEdition);
        Assert.Equal(1002, maxEdition);
    }

    private static void AssertRejectedInBoth(
        IMessage message,
        IReadOnlyList<FileDescriptorProto> protoFiles,
        string targetFileName,
        string expectedSubstring)
    {
        (string? pluginErr, _) = OmniBuf.ProtocGen.Program.GenerateCode(
            new[] { targetFileName },
            protoFiles);
        Assert.NotNull(pluginErr);
        Assert.Contains(expectedSubstring, pluginErr, StringComparison.OrdinalIgnoreCase);

        var marshalEx = Assert.Throws<OmniBufException>(() => OmniBufProtobuf.Marshal(message));
        Assert.Contains(expectedSubstring, marshalEx.Message, StringComparison.OrdinalIgnoreCase);

        IMessage emptyTarget = message.Descriptor.Parser.ParseFrom(ByteString.Empty);
        var unmarshalEx = Assert.Throws<OmniBufException>(() => OmniBufProtobuf.Unmarshal(ReadOnlySpan<byte>.Empty, emptyTarget));
        Assert.Contains(expectedSubstring, unmarshalEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static FileDescriptor BuildSyntheticFileDescriptor(FileDescriptorProto fileProto, Type? includeEnum)
    {
        return FileDescriptor.FromGeneratedCode(
            fileProto.ToByteArray(),
            Array.Empty<FileDescriptor>(),
            new GeneratedClrTypeInfo(
                includeEnum is null ? null : new[] { includeEnum },
                null,
                new[]
                {
                    new GeneratedClrTypeInfo(
                        typeof(SyntheticEditionMessage),
                        SyntheticEditionMessage.Parser,
                        new[] { nameof(SyntheticEditionMessage.X) },
                        null,
                        null,
                        null,
                        null),
                }));
    }

    private sealed class SyntheticEditionMessage : IMessage<SyntheticEditionMessage>
    {
        private readonly MessageDescriptor _descriptor;
        private int _x;

        public SyntheticEditionMessage()
            : this(Ed2023Child.Descriptor)
        {
        }

        public SyntheticEditionMessage(MessageDescriptor descriptor)
        {
            _descriptor = descriptor;
        }

        public static MessageParser<SyntheticEditionMessage> Parser { get; } = new(() => new SyntheticEditionMessage());

        public int X
        {
            get => _x;
            set
            {
                _x = value;
                HasX = true;
            }
        }

        public bool HasX { get; private set; }

        public void ClearX()
        {
            _x = 0;
            HasX = false;
        }

        public MessageDescriptor Descriptor => _descriptor;

        public int CalculateSize() => 0;

        public SyntheticEditionMessage Clone() => new(_descriptor) { _x = _x, HasX = HasX };

        public bool Equals(SyntheticEditionMessage? other) => other is not null && HasX == other.HasX && _x == other._x;

        public override bool Equals(object? obj) => obj is SyntheticEditionMessage other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(HasX, _x);

        public void MergeFrom(SyntheticEditionMessage message)
        {
            if (message.HasX)
            {
                X = message.X;
            }
        }

        public void MergeFrom(CodedInputStream input)
        {
            while (input.ReadTag() != 0)
            {
                input.SkipLastField();
            }
        }

        public void WriteTo(CodedOutputStream output)
        {
        }
    }
}
