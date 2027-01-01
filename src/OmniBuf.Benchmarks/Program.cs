using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avro.Generic;
using Avro.IO;
using Google.FlatBuffers;
using Google.Protobuf;
using MessagePack;
using Omnibuf.Bench;
using OmniBuf;
using OmniBuf.ConformanceRunner;

namespace OmniBuf.Benchmarks;

public static class Program
{
    private static byte[]? s_sinkBytes;
    private static string? s_sinkString;
    private static ulong s_sinkChecksum;

    public static int Main(string[] args)
    {
        bool smokeMode = args.Contains("--smoke");
        string outPath = ResolveOutputPath(args);

        PeerUpdate protoPeer = CreateSampleProtoPeerUpdate();
        AnnotatedPeerUpdate annotatedPeer = CreateSampleAnnotatedPeerUpdate();
        MpPeerUpdate mpPeer = CreateSampleMessagePackPeerUpdate();
        JsonPeerUpdate jsonPeer = CreateSampleJsonPeerUpdate();
        FlatPeerUpdate flatPeer = CreateSampleFlatPeerUpdate();
        CapnpPeerUpdate capnpPeer = CreateSampleCapnpPeerUpdate();
        GenericRecord avroPeer = CompetitorCodecs.CreateAvroRecord();

        var fbBuilder = new FlatBufferBuilder(1024);
        var avroWriter = new GenericDatumWriter<GenericRecord>(CompetitorCodecs.PeerAvroSchema);
        var avroReader = new GenericDatumReader<GenericRecord>(CompetitorCodecs.PeerAvroSchema, CompetitorCodecs.PeerAvroSchema);
        using var avroEncodeBuf = new MemoryStream(512);
        var avroEncoder = new BinaryEncoder(avroEncodeBuf);

        byte[] omnibufWire = protoPeer.MarshalOmniBuf();
        byte[] annotatedWire = OmniBufSerializer.Marshal(annotatedPeer);
        byte[] protobufWire = protoPeer.ToByteArray();
        byte[] msgpackWire = MessagePackSerializer.Serialize(mpPeer);
        byte[] jsonWire = JsonSerializer.SerializeToUtf8Bytes(jsonPeer, WorkloadJsonContext.Default.JsonPeerUpdate);
        byte[] flatWire = CompetitorCodecs.EncodeFlatBuffers(fbBuilder, flatPeer);
        byte[] capnpWire = CompetitorCodecs.EncodeCapnp(capnpPeer, defaultSegmentWords: 72);
        byte[] avroWire = CompetitorCodecs.EncodeAvro(avroEncodeBuf, avroEncoder, avroWriter, avroPeer);

        if (omnibufWire.Length != 366)
        {
            throw new InvalidOperationException($"Expected OmniBuf wire size 366B, got {omnibufWire.Length}B");
        }

        if (!annotatedWire.AsSpan().SequenceEqual(omnibufWire))
        {
            throw new InvalidOperationException("AnnotatedPeerUpdate wire bytes diverged from generated PeerUpdate wire bytes");
        }

        if (protobufWire.Length != 341)
        {
            throw new InvalidOperationException($"Expected Google.Protobuf wire size 341B, got {protobufWire.Length}B");
        }

        if (flatWire.Length != 600)
        {
            throw new InvalidOperationException($"Expected FlatBuffers wire size 600B, got {flatWire.Length}B");
        }

        if (capnpWire.Length != 560)
        {
            throw new InvalidOperationException($"Expected Cap'n Proto wire size 560B, got {capnpWire.Length}B");
        }

        // Apache.Avro BinaryEncoder writes positive array block counts without optional
        // block byte-size prefixes (309B, matching omnibuf-es avsc; hamba/avro writes 313B).
        if (avroWire.Length != 309)
        {
            throw new InvalidOperationException($"Expected Avro wire size 309B, got {avroWire.Length}B");
        }

        VerifyRoundTripsAndChecksums(
            omnibufWire,
            protobufWire,
            msgpackWire,
            jsonWire,
            flatWire,
            capnpWire,
            avroWire,
            fbBuilder,
            avroEncodeBuf,
            avroEncoder,
            avroWriter,
            avroReader);

        // Stress Category 5 inputs: >16 KiB nested sub-message and array element shifts.
        string largeDc = new('d', 20_480);
        string largeNeighborRouter = new('n', 18_432);
        PeerUpdate shiftProtoPeer = CreateLargeNestedProtoPeer(largeDc, largeNeighborRouter);
        AnnotatedPeerUpdate shiftAnnotatedPeer = CreateLargeNestedAnnotatedPeer(largeDc, largeNeighborRouter);
        MpPeerUpdate shiftMpPeer = CreateLargeNestedMpPeer(largeDc, largeNeighborRouter);
        JsonPeerUpdate shiftJsonPeer = CreateLargeNestedJsonPeer(largeDc, largeNeighborRouter);
        FlatPeerUpdate shiftFlatPeer = CreateLargeNestedFlatPeer(largeDc, largeNeighborRouter);
        CapnpPeerUpdate shiftCapnpPeer = CreateLargeNestedCapnpPeer(largeDc, largeNeighborRouter);
        GenericRecord shiftAvroPeer = CompetitorCodecs.CreateAvroRecord(dcOverride: largeDc, firstNeighborRouterOverride: largeNeighborRouter);

        var largeFbBuilder = new FlatBufferBuilder(65_536);
        using var largeAvroBuf = new MemoryStream(40_960);
        var largeAvroEncoder = new BinaryEncoder(largeAvroBuf);

        byte[] shiftOmnibufWire = shiftProtoPeer.MarshalOmniBuf();
        byte[] shiftAnnotatedWire = OmniBufSerializer.Marshal(shiftAnnotatedPeer);
        byte[] shiftProtobufWire = shiftProtoPeer.ToByteArray();
        byte[] shiftMsgpackWire = MessagePackSerializer.Serialize(shiftMpPeer);
        byte[] shiftJsonWire = JsonSerializer.SerializeToUtf8Bytes(shiftJsonPeer, WorkloadJsonContext.Default.JsonPeerUpdate);
        byte[] shiftFlatWire = CompetitorCodecs.EncodeFlatBuffers(largeFbBuilder, shiftFlatPeer);
        byte[] shiftCapnpWire = CompetitorCodecs.EncodeCapnp(shiftCapnpPeer, defaultSegmentWords: 5000);
        byte[] shiftAvroWire = CompetitorCodecs.EncodeAvro(largeAvroBuf, largeAvroEncoder, avroWriter, shiftAvroPeer);

        if (!shiftAnnotatedWire.AsSpan().SequenceEqual(shiftOmnibufWire))
        {
            throw new InvalidOperationException("Large nested AnnotatedPeerUpdate wire bytes diverged from generated PeerUpdate");
        }

        VerifyRoundTripsAndChecksums(
            shiftOmnibufWire,
            shiftProtobufWire,
            shiftMsgpackWire,
            shiftJsonWire,
            shiftFlatWire,
            shiftCapnpWire,
            shiftAvroWire,
            largeFbBuilder,
            largeAvroBuf,
            largeAvroEncoder,
            avroWriter,
            avroReader);

        // Stress Category 6 inputs: 32 trailing neighbors after location, growing location.datacenter > 16 KiB.
        string grownDc = new('g', 20_480);
        PeerUpdate growBaseProto = Create32NeighborProtoPeer();
        MpPeerUpdate growBaseMp = Create32NeighborMpPeer();
        JsonPeerUpdate growBaseJson = Create32NeighborJsonPeer();
        FlatPeerUpdate growBaseFlat = Create32NeighborFlatPeer();
        CapnpPeerUpdate growBaseCapnp = Create32NeighborCapnpPeer();
        GenericRecord growBaseAvro = CompetitorCodecs.CreateAvroRecord(neighborRepeat: 8);

        var growFbBuilder = new FlatBufferBuilder(32_768);
        using var growAvroBuf = new MemoryStream(32_768);
        var growAvroEncoder = new BinaryEncoder(growAvroBuf);

        byte[] growOmnibufWire = growBaseProto.MarshalOmniBuf();
        byte[] growProtobufWire = growBaseProto.ToByteArray();
        byte[] growMsgpackWire = MessagePackSerializer.Serialize(growBaseMp);
        byte[] growJsonWire = JsonSerializer.SerializeToUtf8Bytes(growBaseJson, WorkloadJsonContext.Default.JsonPeerUpdate);
        byte[] growFlatWire = CompetitorCodecs.EncodeFlatBuffers(growFbBuilder, growBaseFlat);
        byte[] growCapnpWire = CompetitorCodecs.EncodeCapnp(growBaseCapnp, defaultSegmentWords: 512);
        byte[] growAvroWire = CompetitorCodecs.EncodeAvro(growAvroBuf, growAvroEncoder, avroWriter, growBaseAvro);

        VerifyEmbeddedGrowthParity(
            growOmnibufWire,
            growProtobufWire,
            growMsgpackWire,
            growJsonWire,
            growFlatWire,
            growCapnpWire,
            growAvroWire,
            grownDc,
            growFbBuilder,
            growAvroBuf,
            growAvroEncoder,
            avroWriter,
            avroReader);

        using var avroDecodeMs = new MemoryStream(avroWire, 0, avroWire.Length, writable: false);
        var avroDecodeDec = new BinaryDecoder(avroDecodeMs);
        using var avroLookupMs = new MemoryStream(avroWire, 0, avroWire.Length, writable: false);
        var avroLookupDec = new BinaryDecoder(avroLookupMs);
        using var avroGrowDecodeMs = new MemoryStream(growAvroWire, 0, growAvroWire.Length, writable: false);
        var avroGrowDecodeDec = new BinaryDecoder(avroGrowDecodeMs);

        string runtimeDesc = $".NET {Environment.Version}";
        string platform = GetNormalizedPlatform();
        string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string cpu = DetectCpuModel();

        Console.WriteLine($"OmniBuf C# Benchmark Suite{(smokeMode ? " [SMOKE]" : string.Empty)} ({runtimeDesc}, {platform}/{arch}, {cpu})");
        Console.WriteLine(
            $"Wire sizes: OmniBuf={omnibufWire.Length}B, Google.Protobuf={protobufWire.Length}B, FlatBuffers={flatWire.Length}B, Cap'n Proto={capnpWire.Length}B, Avro={avroWire.Length}B, MessagePack={msgpackWire.Length}B, JSON={jsonWire.Length}B");
        Console.WriteLine();

        var encodeCategory = new BenchCategory
        {
            Id = "encode",
            Title = "Full Message Encode Speed",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: omnibufWire.Length,
                        Highlight: true,
                        Baseline: true,
                        Action: () => ConsumeBytes(protoPeer.MarshalOmniBuf())),
                    new ContenderSpec(
                        "OmniBuf ([OmniBufField])",
                        WireBytes: annotatedWire.Length,
                        Highlight: true,
                        Baseline: false,
                        Action: () => ConsumeBytes(OmniBufSerializer.Marshal(annotatedPeer))),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: protobufWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(protoPeer.ToByteArray())),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: flatWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeFlatBuffers(fbBuilder, flatPeer))),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: capnpWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeCapnp(capnpPeer, defaultSegmentWords: 72))),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: avroWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeAvro(avroEncodeBuf, avroEncoder, avroWriter, avroPeer))),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: msgpackWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(MessagePackSerializer.Serialize(mpPeer))),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: jsonWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(JsonSerializer.SerializeToUtf8Bytes(jsonPeer, WorkloadJsonContext.Default.JsonPeerUpdate))),
                },
                smokeMode),
        };
        PrintCategory(encodeCategory);

        var decodeCategory = new BenchCategory
        {
            Id = "decode",
            Title = "Full Message Decode Speed",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: null,
                        Highlight: true,
                        Baseline: true,
                        Action: () => ConsumeChecksum(ChecksumProtoPeer(PeerUpdate.ParseOmniBuf(omnibufWire)))),
                    new ContenderSpec(
                        "OmniBuf ([OmniBufField])",
                        WireBytes: null,
                        Highlight: true,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumAnnotatedPeer(OmniBufSerializer.Unmarshal<AnnotatedPeerUpdate>(omnibufWire)))),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumProtoPeer(PeerUpdate.Parser.ParseFrom(protobufWire)))),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumFlatPeer(CompetitorCodecs.DecodeFlatBuffers(flatWire)))),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumCapnpPeer(CompetitorCodecs.DecodeCapnp(capnpWire)))),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumAvroRecord(CompetitorCodecs.DecodeAvro(avroReader, avroDecodeMs, avroDecodeDec)))),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumMpPeer(MessagePackSerializer.Deserialize<MpPeerUpdate>(msgpackWire)))),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeChecksum(ChecksumJsonPeer(JsonSerializer.Deserialize(jsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!))),
                },
                smokeMode),
        };
        PrintCategory(decodeCategory);

        var lookupCategory = new BenchCategory
        {
            Id = "lookup_city",
            Title = "Read a Single Nested Field",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: null,
                        Highlight: true,
                        Baseline: true,
                        Action: () => ConsumeString(new OpaquePeerUpdate(omnibufWire).GetLocationCity())),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(CompetitorCodecs.LookupFlatBuffersCity(flatWire))),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(CompetitorCodecs.LookupCapnpCity(capnpWire))),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(CompetitorCodecs.LookupAvroCity(avroLookupMs, avroLookupDec))),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(PeerUpdate.Parser.ParseFrom(protobufWire).Location.City)),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(MessagePackSerializer.Deserialize<MpPeerUpdate>(msgpackWire).Location!.City)),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeString(JsonSerializer.Deserialize(jsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!.Location!.City)),
                },
                smokeMode),
        };
        PrintCategory(lookupCategory);

        var mutateCategory = new BenchCategory
        {
            Id = "mutate_sequence",
            Title = "Selective Single-Field Mutation",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: null,
                        Highlight: true,
                        Baseline: true,
                        Action: () =>
                        {
                            var op = new OpaquePeerUpdate(omnibufWire);
                            if (op.GetLocationCity() == "Frankfurt")
                            {
                                op.Sequence = op.Sequence + 1UL;
                            }

                            ConsumeBytes(op.MarshalOmniBuf());
                        }),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            FlatPeerUpdate m = CompetitorCodecs.DecodeFlatBuffers(flatWire);
                            if (m.Location!.City == "Frankfurt")
                            {
                                m.Sequence = m.Sequence + 1UL;
                            }

                            ConsumeBytes(CompetitorCodecs.EncodeFlatBuffers(fbBuilder, m));
                        }),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            CapnpPeerUpdate m = CompetitorCodecs.DecodeCapnp(capnpWire);
                            if (m.Location!.City == "Frankfurt")
                            {
                                m.Sequence = m.Sequence + 1UL;
                            }

                            ConsumeBytes(CompetitorCodecs.EncodeCapnp(m, defaultSegmentWords: 72));
                        }),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            GenericRecord m = CompetitorCodecs.DecodeAvro(avroReader, avroDecodeMs, avroDecodeDec);
                            var loc = (GenericRecord)m.GetValue(8);
                            if ((string)loc.GetValue(2) == "Frankfurt")
                            {
                                m.Add(10, (long)m.GetValue(10) + 1L);
                            }

                            ConsumeBytes(CompetitorCodecs.EncodeAvro(avroEncodeBuf, avroEncoder, avroWriter, m));
                        }),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            PeerUpdate m = PeerUpdate.Parser.ParseFrom(protobufWire);
                            if (m.Location.City == "Frankfurt")
                            {
                                m.Sequence = m.Sequence + 1UL;
                            }

                            ConsumeBytes(m.ToByteArray());
                        }),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            MpPeerUpdate m = MessagePackSerializer.Deserialize<MpPeerUpdate>(msgpackWire);
                            if (m.Location!.City == "Frankfurt")
                            {
                                m.Sequence = m.Sequence + 1UL;
                            }

                            ConsumeBytes(MessagePackSerializer.Serialize(m));
                        }),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            JsonPeerUpdate m = JsonSerializer.Deserialize(jsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!;
                            if (m.Location!.City == "Frankfurt")
                            {
                                m.Sequence = m.Sequence + 1UL;
                            }

                            ConsumeBytes(JsonSerializer.SerializeToUtf8Bytes(m, WorkloadJsonContext.Default.JsonPeerUpdate));
                        }),
                },
                smokeMode),
        };
        PrintCategory(mutateCategory);

        var encodeShiftCategory = new BenchCategory
        {
            Id = "encode_nested_shift",
            Title = "Large Embedded Message Encode",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: shiftOmnibufWire.Length,
                        Highlight: true,
                        Baseline: true,
                        Action: () => ConsumeBytes(shiftProtoPeer.MarshalOmniBuf())),
                    new ContenderSpec(
                        "OmniBuf ([OmniBufField])",
                        WireBytes: shiftAnnotatedWire.Length,
                        Highlight: true,
                        Baseline: false,
                        Action: () => ConsumeBytes(OmniBufSerializer.Marshal(shiftAnnotatedPeer))),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: shiftProtobufWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(shiftProtoPeer.ToByteArray())),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: shiftFlatWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeFlatBuffers(largeFbBuilder, shiftFlatPeer))),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: shiftCapnpWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeCapnp(shiftCapnpPeer, defaultSegmentWords: 5000))),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: shiftAvroWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(CompetitorCodecs.EncodeAvro(largeAvroBuf, largeAvroEncoder, avroWriter, shiftAvroPeer))),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: shiftMsgpackWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(MessagePackSerializer.Serialize(shiftMpPeer))),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: shiftJsonWire.Length,
                        Highlight: false,
                        Baseline: false,
                        Action: () => ConsumeBytes(JsonSerializer.SerializeToUtf8Bytes(shiftJsonPeer, WorkloadJsonContext.Default.JsonPeerUpdate))),
                },
                smokeMode),
        };
        PrintCategory(encodeShiftCategory);

        var mutateEmbeddedGrowCategory = new BenchCategory
        {
            Id = "mutate_embedded_grow",
            Title = "Embedded Message Growth",
            Unit = "ns",
            Results = MeasureCategory(
                new[]
                {
                    new ContenderSpec(
                        "OmniBuf (Generated)",
                        WireBytes: null,
                        Highlight: true,
                        Baseline: true,
                        Action: () =>
                        {
                            var op = new OpaquePeerUpdate(growOmnibufWire);
                            OpaqueLocation loc = op.Location!;
                            op.SetLocation(new Location
                            {
                                Region = loc.Region,
                                Datacenter = grownDc,
                                City = loc.City,
                                Rack = loc.Rack,
                                Latitude = loc.Latitude,
                                Longitude = loc.Longitude,
                            });
                            ConsumeBytes(op.MarshalOmniBuf());
                        }),
                    new ContenderSpec(
                        "FlatBuffers",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            FlatPeerUpdate m = CompetitorCodecs.DecodeFlatBuffers(growFlatWire);
                            m.Location!.Datacenter = grownDc;
                            ConsumeBytes(CompetitorCodecs.EncodeFlatBuffers(growFbBuilder, m));
                        }),
                    new ContenderSpec(
                        "Cap'n Proto",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            CapnpPeerUpdate m = CompetitorCodecs.DecodeCapnp(growCapnpWire);
                            m.Location!.Datacenter = grownDc;
                            ConsumeBytes(CompetitorCodecs.EncodeCapnp(m, defaultSegmentWords: 3200));
                        }),
                    new ContenderSpec(
                        "Avro (Raw Binary)",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            GenericRecord m = CompetitorCodecs.DecodeAvro(avroReader, avroGrowDecodeMs, avroGrowDecodeDec);
                            var loc = (GenericRecord)m.GetValue(8);
                            loc.Add(1, grownDc);
                            ConsumeBytes(CompetitorCodecs.EncodeAvro(growAvroBuf, growAvroEncoder, avroWriter, m));
                        }),
                    new ContenderSpec(
                        "Google.Protobuf",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            PeerUpdate m = PeerUpdate.Parser.ParseFrom(growProtobufWire);
                            m.Location.Datacenter = grownDc;
                            ConsumeBytes(m.ToByteArray());
                        }),
                    new ContenderSpec(
                        "MessagePack-CSharp",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            MpPeerUpdate m = MessagePackSerializer.Deserialize<MpPeerUpdate>(growMsgpackWire);
                            m.Location!.Datacenter = grownDc;
                            ConsumeBytes(MessagePackSerializer.Serialize(m));
                        }),
                    new ContenderSpec(
                        "System.Text.Json",
                        WireBytes: null,
                        Highlight: false,
                        Baseline: false,
                        Action: () =>
                        {
                            JsonPeerUpdate m = JsonSerializer.Deserialize(growJsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!;
                            m.Location!.Datacenter = grownDc;
                            ConsumeBytes(JsonSerializer.SerializeToUtf8Bytes(m, WorkloadJsonContext.Default.JsonPeerUpdate));
                        }),
                },
                smokeMode),
        };
        PrintCategory(mutateEmbeddedGrowCategory);

        if (Volatile.Read(ref s_sinkBytes) is null
            || Volatile.Read(ref s_sinkString) is null
            || Volatile.Read(ref s_sinkChecksum) == 0UL)
        {
            throw new InvalidOperationException("Benchmark consumer sinks were unexpectedly empty");
        }

        if (smokeMode && !HasExplicitOutPath(args))
        {
            Console.WriteLine("Smoke verification passed across all 6 categories (skipped writing testdata/benchmarks.json).");
            return 0;
        }

        var report = new BenchReport
        {
            Language = "csharp",
            Runtime = runtimeDesc,
            Platform = platform,
            Arch = arch,
            Cpu = cpu,
            Workload = "PeerUpdate",
            Categories = new List<BenchCategory>
            {
                encodeCategory,
                decodeCategory,
                lookupCategory,
                mutateCategory,
                encodeShiftCategory,
                mutateEmbeddedGrowCategory,
            },
        };

        string? dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var reportJsonContext = new ReportJsonContext(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        string jsonOut = JsonSerializer.Serialize(report, reportJsonContext.BenchReport) + "\n";
        File.WriteAllText(outPath, jsonOut);
        Console.WriteLine($"Wrote benchmark report to {outPath}");
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ConsumeBytes(byte[] bytes) => Volatile.Write(ref s_sinkBytes, bytes);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ConsumeString(string value) => Volatile.Write(ref s_sinkString, value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ConsumeChecksum(ulong checksum) => Volatile.Write(ref s_sinkChecksum, checksum);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumProtoPeer(PeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            Neighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumAnnotatedPeer(AnnotatedPeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            AnnotatedNeighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumMpPeer(MpPeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            MpNeighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumJsonPeer(JsonPeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            JsonNeighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumFlatPeer(FlatPeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            FlatNeighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumCapnpPeer(CapnpPeerUpdate m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, m.Asn);
        h = MixString(h, m.RouterId);
        h = Mix(h, m.Active ? 1UL : 0UL);
        h = Mix(h, m.UptimeSec);
        h = Mix(h, unchecked((ulong)(long)m.RssiDbm));
        h = Mix(h, BitConverter.DoubleToUInt64Bits(m.CpuLoad));
        for (int i = 0; i < m.Tags.Count; i++)
        {
            h = MixString(h, m.Tags[i]);
        }

        for (int i = 0; i < m.Prefixes.Count; i++)
        {
            h = Mix(h, m.Prefixes[i]);
        }

        if (m.Location is { } loc)
        {
            h = MixString(h, loc.Region);
            h = MixString(h, loc.Datacenter);
            h = MixString(h, loc.City);
            h = Mix(h, loc.Rack);
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Latitude));
            h = Mix(h, BitConverter.SingleToUInt32Bits(loc.Longitude));
        }

        for (int i = 0; i < m.Neighbors.Count; i++)
        {
            CapnpNeighbor n = m.Neighbors[i];
            h = Mix(h, n.PeerAsn);
            h = MixString(h, n.Router);
            h = Mix(h, n.LatencyUs);
            h = Mix(h, n.Established ? 1UL : 0UL);
        }

        h = Mix(h, m.Sequence);
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ChecksumAvroRecord(GenericRecord m)
    {
        ulong h = 14695981039346656037UL;
        h = Mix(h, unchecked((uint)(int)m.GetValue(0)));
        h = MixString(h, (string)m.GetValue(1));
        h = Mix(h, (bool)m.GetValue(2) ? 1UL : 0UL);
        h = Mix(h, unchecked((ulong)(long)m.GetValue(3)));
        h = Mix(h, unchecked((ulong)(long)(int)m.GetValue(4)));
        h = Mix(h, BitConverter.DoubleToUInt64Bits((double)m.GetValue(5)));

        object[] tags = (object[])m.GetValue(6);
        for (int i = 0; i < tags.Length; i++)
        {
            h = MixString(h, (string)tags[i]);
        }

        object[] prefixes = (object[])m.GetValue(7);
        for (int i = 0; i < prefixes.Length; i++)
        {
            h = Mix(h, unchecked((uint)(int)prefixes[i]));
        }

        if (m.GetValue(8) is GenericRecord loc)
        {
            h = MixString(h, (string)loc.GetValue(0));
            h = MixString(h, (string)loc.GetValue(1));
            h = MixString(h, (string)loc.GetValue(2));
            h = Mix(h, unchecked((uint)(int)loc.GetValue(3)));
            h = Mix(h, BitConverter.SingleToUInt32Bits((float)loc.GetValue(4)));
            h = Mix(h, BitConverter.SingleToUInt32Bits((float)loc.GetValue(5)));
        }

        object[] neighbors = (object[])m.GetValue(9);
        for (int i = 0; i < neighbors.Length; i++)
        {
            var n = (GenericRecord)neighbors[i];
            h = Mix(h, unchecked((uint)(int)n.GetValue(0)));
            h = MixString(h, (string)n.GetValue(1));
            h = Mix(h, unchecked((uint)(int)n.GetValue(2)));
            h = Mix(h, (bool)n.GetValue(3) ? 1UL : 0UL);
        }

        h = Mix(h, unchecked((ulong)(long)m.GetValue(10)));
        return h;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong h, ulong v) => unchecked((h ^ v) * 1099511628211UL);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong MixString(ulong h, string s)
    {
        h = Mix(h, (ulong)s.Length);
        if (s.Length > 0)
        {
            h = Mix(h, s[0]);
            h = Mix(h, s[^1]);
        }

        return h;
    }

    private sealed record ContenderSpec(
        string Name,
        long? WireBytes,
        bool Highlight,
        bool Baseline,
        Action Action);

    private static List<BenchRow> MeasureCategory(IReadOnlyList<ContenderSpec> specs, bool smokeMode)
    {
        var rows = new List<BenchRow>(specs.Count);
        foreach (ContenderSpec spec in specs)
        {
            (double nsPerOp, long bytesPerOp) = RunTimedBenchmark(spec.Action, smokeMode);
            long roundedNs = Math.Max(1L, (long)Math.Round(nsPerOp));
            long opsPerSec = (long)Math.Round(1_000_000_000.0 / nsPerOp);
            rows.Add(new BenchRow
            {
                Name = spec.Name,
                NsPerOp = roundedNs,
                OpsPerSec = opsPerSec,
                BytesPerOp = bytesPerOp > 0 ? bytesPerOp : null,
                WireBytes = spec.WireBytes,
                Highlight = spec.Highlight ? true : null,
                Baseline = spec.Baseline ? true : null,
            });
        }

        rows.Sort((a, b) => a.NsPerOp.CompareTo(b.NsPerOp));
        return rows;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (double NsPerOp, long BytesPerOp) RunTimedBenchmark(Action action, bool smokeMode)
    {
        double ticksToNs = 1_000_000_000.0 / Stopwatch.Frequency;

        // Phase 1: RyuJIT Tier-0 -> Tier-1 Dynamic PGO warmup.
        long warmupTicks1 = (long)(Stopwatch.Frequency * (smokeMode ? 0.01 : 0.40));
        long start = Stopwatch.GetTimestamp();
        int batch = smokeMode ? 16 : 256;
        while (Stopwatch.GetTimestamp() - start < warmupTicks1)
        {
            for (int i = 0; i < batch; i++)
            {
                action();
            }
        }

        if (!smokeMode)
        {
            // Allow background Tier-1 Dynamic PGO recompilation thread to install optimized code.
            Thread.Sleep(25);
        }

        // Phase 2: Post-tier-up warmup + batch calibration.
        long warmupTicks2 = (long)(Stopwatch.Frequency * (smokeMode ? 0.005 : 0.10));
        long calStart = Stopwatch.GetTimestamp();
        long calOps = 0;
        while (Stopwatch.GetTimestamp() - calStart < warmupTicks2)
        {
            for (int i = 0; i < batch; i++)
            {
                action();
            }

            calOps += batch;
        }

        long calElapsed = Math.Max(1L, Stopwatch.GetTimestamp() - calStart);
        double trialSeconds = smokeMode ? 0.01 : 0.18;
        double estOpsPerTrial = calOps * ((Stopwatch.Frequency * trialSeconds) / calElapsed);
        int trialIterations = (int)Math.Clamp(estOpsPerTrial, smokeMode ? 64 : 1_000, 5_000_000);

        // Measure exact per-operation allocation on the current thread after JIT tier-up.
        action();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        const int allocProbes = 64;
        for (int i = 0; i < allocProbes; i++)
        {
            action();
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long bytesPerOp = Math.Max(0L, (long)Math.Round((allocAfter - allocBefore) / (double)allocProbes));

        // Phase 3: Timed trials after clean GC, taking median ns/op.
        int trials = smokeMode ? 3 : 5;
        var trialNs = new double[trials];
        for (int t = 0; t < trials; t++)
        {
            if (!smokeMode)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < trialIterations; i++)
            {
                action();
            }

            long t1 = Stopwatch.GetTimestamp();
            trialNs[t] = ((t1 - t0) * ticksToNs) / trialIterations;
        }

        Array.Sort(trialNs);
        return (trialNs[trials / 2], bytesPerOp);
    }

    private static void PrintCategory(BenchCategory category)
    {
        Console.WriteLine($"=== {category.Title} ({category.Id}) ===");
        foreach (BenchRow r in category.Results)
        {
            string wireInfo = r.WireBytes is { } wb ? $", wire={wb}B" : string.Empty;
            string allocInfo = r.BytesPerOp is { } bp ? $", alloc={bp}B/op" : ", alloc=0B/op";
            Console.WriteLine($"  {r.Name,-26} {r.NsPerOp,6} ns/op  ({r.OpsPerSec,10:N0} ops/s{allocInfo}{wireInfo})");
        }

        Console.WriteLine();
    }

    private static void VerifyRoundTripsAndChecksums(
        byte[] omnibufWire,
        byte[] protobufWire,
        byte[] msgpackWire,
        byte[] jsonWire,
        byte[] flatWire,
        byte[] capnpWire,
        byte[] avroWire,
        FlatBufferBuilder fbBuilder,
        MemoryStream avroEncodeBuf,
        BinaryEncoder avroEncoder,
        GenericDatumWriter<GenericRecord> avroWriter,
        GenericDatumReader<GenericRecord> avroReader)
    {
        PeerUpdate decodedGen = PeerUpdate.ParseOmniBuf(omnibufWire);
        AnnotatedPeerUpdate decodedAnn = OmniBufSerializer.Unmarshal<AnnotatedPeerUpdate>(omnibufWire);
        PeerUpdate decodedPb = PeerUpdate.Parser.ParseFrom(protobufWire);
        MpPeerUpdate decodedMp = MessagePackSerializer.Deserialize<MpPeerUpdate>(msgpackWire);
        JsonPeerUpdate decodedJson = JsonSerializer.Deserialize(jsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!;
        FlatPeerUpdate decodedFlat = CompetitorCodecs.DecodeFlatBuffers(flatWire);
        CapnpPeerUpdate decodedCapnp = CompetitorCodecs.DecodeCapnp(capnpWire);
        using var avroReadMs = new MemoryStream(avroWire, 0, avroWire.Length, writable: false);
        var avroReadDec = new BinaryDecoder(avroReadMs);
        GenericRecord decodedAvro = CompetitorCodecs.DecodeAvro(avroReader, avroReadMs, avroReadDec);

        ulong csGen = ChecksumProtoPeer(decodedGen);
        ulong csAnn = ChecksumAnnotatedPeer(decodedAnn);
        ulong csPb = ChecksumProtoPeer(decodedPb);
        ulong csMp = ChecksumMpPeer(decodedMp);
        ulong csJson = ChecksumJsonPeer(decodedJson);
        ulong csFlat = ChecksumFlatPeer(decodedFlat);
        ulong csCapnp = ChecksumCapnpPeer(decodedCapnp);
        ulong csAvro = ChecksumAvroRecord(decodedAvro);

        if (csGen != csAnn
            || csGen != csPb
            || csGen != csMp
            || csGen != csJson
            || csGen != csFlat
            || csGen != csCapnp
            || csGen != csAvro)
        {
            throw new InvalidOperationException(
                $"11-field decode checksum mismatch across codecs: gen={csGen}, ann={csAnn}, pb={csPb}, mp={csMp}, json={csJson}, fb={csFlat}, capnp={csCapnp}, avro={csAvro}");
        }

        string city = new OpaquePeerUpdate(omnibufWire).GetLocationCity();
        string flatCity = CompetitorCodecs.LookupFlatBuffersCity(flatWire);
        string capnpCity = CompetitorCodecs.LookupCapnpCity(capnpWire);
        string avroCity1 = CompetitorCodecs.LookupAvroCity(avroReadMs, avroReadDec);
        string avroCity2 = CompetitorCodecs.LookupAvroCity(avroReadMs, avroReadDec);
        if (decodedGen.Asn != 64512
            || city != "Frankfurt"
            || flatCity != "Frankfurt"
            || capnpCity != "Frankfurt"
            || avroCity1 != "Frankfurt"
            || avroCity2 != "Frankfurt")
        {
            throw new InvalidOperationException(
                $"City lookup verification failed: omni='{city}', fb='{flatCity}', capnp='{capnpCity}', avro='{avroCity1}'/'{avroCity2}'");
        }

        var opaque = new OpaquePeerUpdate(omnibufWire);
        opaque.Sequence = opaque.Sequence + 1UL;
        byte[] spliced = opaque.MarshalOmniBuf();
        PeerUpdate splicedDecoded = PeerUpdate.ParseOmniBuf(spliced);
        if (splicedDecoded.Sequence != 9876543211UL || splicedDecoded.Location.City != "Frankfurt")
        {
            throw new InvalidOperationException("OpaquePeerUpdate splice verification failed");
        }

        ulong expectedMutChecksum = ChecksumProtoPeer(splicedDecoded);

        decodedFlat.Sequence += 1UL;
        ulong csFlatMut = ChecksumFlatPeer(CompetitorCodecs.DecodeFlatBuffers(CompetitorCodecs.EncodeFlatBuffers(fbBuilder, decodedFlat)));

        decodedCapnp.Sequence += 1UL;
        ulong csCapnpMut = ChecksumCapnpPeer(CompetitorCodecs.DecodeCapnp(CompetitorCodecs.EncodeCapnp(decodedCapnp, defaultSegmentWords: 5000)));

        decodedAvro.Add(10, (long)decodedAvro.GetValue(10) + 1L);
        byte[] avroMutBytes = CompetitorCodecs.EncodeAvro(avroEncodeBuf, avroEncoder, avroWriter, decodedAvro);
        using var avroMutMs = new MemoryStream(avroMutBytes, 0, avroMutBytes.Length, writable: false);
        var avroMutDec = new BinaryDecoder(avroMutMs);
        ulong csAvroMut = ChecksumAvroRecord(CompetitorCodecs.DecodeAvro(avroReader, avroMutMs, avroMutDec));

        if (csFlatMut != expectedMutChecksum || csCapnpMut != expectedMutChecksum || csAvroMut != expectedMutChecksum)
        {
            throw new InvalidOperationException(
                $"Sequence mutation checksum mismatch: expected={expectedMutChecksum}, fb={csFlatMut}, capnp={csCapnpMut}, avro={csAvroMut}");
        }
    }

    private static void VerifyEmbeddedGrowthParity(
        byte[] growOmnibufWire,
        byte[] growProtobufWire,
        byte[] growMsgpackWire,
        byte[] growJsonWire,
        byte[] growFlatWire,
        byte[] growCapnpWire,
        byte[] growAvroWire,
        string grownDc,
        FlatBufferBuilder growFbBuilder,
        MemoryStream growAvroBuf,
        BinaryEncoder growAvroEncoder,
        GenericDatumWriter<GenericRecord> avroWriter,
        GenericDatumReader<GenericRecord> avroReader)
    {
        var op = new OpaquePeerUpdate(growOmnibufWire);
        OpaqueLocation loc = op.Location!;
        op.SetLocation(new Location
        {
            Region = loc.Region,
            Datacenter = grownDc,
            City = loc.City,
            Rack = loc.Rack,
            Latitude = loc.Latitude,
            Longitude = loc.Longitude,
        });
        PeerUpdate splicedOmni = PeerUpdate.ParseOmniBuf(op.MarshalOmniBuf());

        PeerUpdate pb = PeerUpdate.Parser.ParseFrom(growProtobufWire);
        pb.Location.Datacenter = grownDc;
        PeerUpdate roundPb = PeerUpdate.Parser.ParseFrom(pb.ToByteArray());

        MpPeerUpdate mp = MessagePackSerializer.Deserialize<MpPeerUpdate>(growMsgpackWire);
        mp.Location!.Datacenter = grownDc;
        MpPeerUpdate roundMp = MessagePackSerializer.Deserialize<MpPeerUpdate>(MessagePackSerializer.Serialize(mp));

        JsonPeerUpdate js = JsonSerializer.Deserialize(growJsonWire, WorkloadJsonContext.Default.JsonPeerUpdate)!;
        js.Location!.Datacenter = grownDc;
        JsonPeerUpdate roundJs = JsonSerializer.Deserialize(
            JsonSerializer.SerializeToUtf8Bytes(js, WorkloadJsonContext.Default.JsonPeerUpdate),
            WorkloadJsonContext.Default.JsonPeerUpdate)!;

        FlatPeerUpdate fb = CompetitorCodecs.DecodeFlatBuffers(growFlatWire);
        fb.Location!.Datacenter = grownDc;
        FlatPeerUpdate roundFb = CompetitorCodecs.DecodeFlatBuffers(CompetitorCodecs.EncodeFlatBuffers(growFbBuilder, fb));

        CapnpPeerUpdate cp = CompetitorCodecs.DecodeCapnp(growCapnpWire);
        cp.Location!.Datacenter = grownDc;
        CapnpPeerUpdate roundCp = CompetitorCodecs.DecodeCapnp(CompetitorCodecs.EncodeCapnp(cp, defaultSegmentWords: 3200));

        using var avroInMs = new MemoryStream(growAvroWire, 0, growAvroWire.Length, writable: false);
        var avroInDec = new BinaryDecoder(avroInMs);
        GenericRecord av = CompetitorCodecs.DecodeAvro(avroReader, avroInMs, avroInDec);
        ((GenericRecord)av.GetValue(8)).Add(1, grownDc);
        byte[] avOut = CompetitorCodecs.EncodeAvro(growAvroBuf, growAvroEncoder, avroWriter, av);
        using var avroOutMs = new MemoryStream(avOut, 0, avOut.Length, writable: false);
        var avroOutDec = new BinaryDecoder(avroOutMs);
        GenericRecord roundAv = CompetitorCodecs.DecodeAvro(avroReader, avroOutMs, avroOutDec);

        ulong csOmni = ChecksumProtoPeer(splicedOmni);
        if (splicedOmni.Neighbors.Count != 32
            || splicedOmni.Location.Datacenter.Length != 20_480
            || csOmni != ChecksumProtoPeer(roundPb)
            || csOmni != ChecksumMpPeer(roundMp)
            || csOmni != ChecksumJsonPeer(roundJs)
            || csOmni != ChecksumFlatPeer(roundFb)
            || csOmni != ChecksumCapnpPeer(roundCp)
            || csOmni != ChecksumAvroRecord(roundAv))
        {
            throw new InvalidOperationException("Embedded growth checksum parity verification failed");
        }
    }

    private static bool HasExplicitOutPath(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] is "--out" or "-o")
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveOutputPath(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] is "--out" or "-o")
            {
                return Path.GetFullPath(args[i + 1]);
            }
        }

        string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "OmniBuf.sln");
        if (File.Exists(cwdCandidate))
        {
            return Path.Combine(Directory.GetCurrentDirectory(), "testdata", "benchmarks.json");
        }

        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OmniBuf.sln")))
            {
                return Path.Combine(dir.FullName, "testdata", "benchmarks.json");
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine("testdata", "benchmarks.json"));
    }

    private static string GetNormalizedPlatform()
    {
        if (OperatingSystem.IsMacOS())
        {
            return "darwin";
        }

        if (OperatingSystem.IsLinux())
        {
            return "linux";
        }

        if (OperatingSystem.IsWindows())
        {
            return "windows";
        }

        return Environment.OSVersion.Platform.ToString().ToLowerInvariant();
    }

    private static string DetectCpuModel()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo("sysctl", "-n machdep.cpu.brand_string")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                };
                using Process? p = Process.Start(psi);
                if (p is not null)
                {
                    string s = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(2000);
                    if (!string.IsNullOrEmpty(s))
                    {
                        return s;
                    }
                }
            }
            else if (OperatingSystem.IsLinux() && File.Exists("/proc/cpuinfo"))
            {
                foreach (string line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (line.StartsWith("model name", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = line.IndexOf(':');
                        if (idx >= 0)
                        {
                            return line[(idx + 1)..].Trim();
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore probe failure and fall back to architecture label.
        }

        return RuntimeInformation.ProcessArchitecture.ToString();
    }

    private static PeerUpdate CreateLargeNestedProtoPeer(string largeDc, string largeNeighborRouter)
    {
        PeerUpdate p = CreateSampleProtoPeerUpdate();
        p.Location.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static AnnotatedPeerUpdate CreateLargeNestedAnnotatedPeer(string largeDc, string largeNeighborRouter)
    {
        AnnotatedPeerUpdate p = CreateSampleAnnotatedPeerUpdate();
        p.Location!.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static MpPeerUpdate CreateLargeNestedMpPeer(string largeDc, string largeNeighborRouter)
    {
        MpPeerUpdate p = CreateSampleMessagePackPeerUpdate();
        p.Location!.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static JsonPeerUpdate CreateLargeNestedJsonPeer(string largeDc, string largeNeighborRouter)
    {
        JsonPeerUpdate p = CreateSampleJsonPeerUpdate();
        p.Location!.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static FlatPeerUpdate CreateLargeNestedFlatPeer(string largeDc, string largeNeighborRouter)
    {
        FlatPeerUpdate p = CreateSampleFlatPeerUpdate();
        p.Location!.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static CapnpPeerUpdate CreateLargeNestedCapnpPeer(string largeDc, string largeNeighborRouter)
    {
        CapnpPeerUpdate p = CreateSampleCapnpPeerUpdate();
        p.Location!.Datacenter = largeDc;
        p.Neighbors[0].Router = largeNeighborRouter;
        return p;
    }

    private static PeerUpdate Create32NeighborProtoPeer()
    {
        PeerUpdate p = CreateSampleProtoPeerUpdate();
        Neighbor[] seed = p.Neighbors.ToArray();
        p.Neighbors.Clear();
        for (int rep = 0; rep < 8; rep++)
        {
            foreach (Neighbor n in seed)
            {
                p.Neighbors.Add(n.Clone());
            }
        }

        return p;
    }

    private static MpPeerUpdate Create32NeighborMpPeer()
    {
        MpPeerUpdate p = CreateSampleMessagePackPeerUpdate();
        MpNeighbor[] seed = p.Neighbors.ToArray();
        p.Neighbors.Clear();
        for (int rep = 0; rep < 8; rep++)
        {
            foreach (MpNeighbor n in seed)
            {
                p.Neighbors.Add(new MpNeighbor
                {
                    PeerAsn = n.PeerAsn,
                    Router = n.Router,
                    LatencyUs = n.LatencyUs,
                    Established = n.Established,
                });
            }
        }

        return p;
    }

    private static JsonPeerUpdate Create32NeighborJsonPeer()
    {
        JsonPeerUpdate p = CreateSampleJsonPeerUpdate();
        JsonNeighbor[] seed = p.Neighbors.ToArray();
        p.Neighbors.Clear();
        for (int rep = 0; rep < 8; rep++)
        {
            foreach (JsonNeighbor n in seed)
            {
                p.Neighbors.Add(new JsonNeighbor
                {
                    PeerAsn = n.PeerAsn,
                    Router = n.Router,
                    LatencyUs = n.LatencyUs,
                    Established = n.Established,
                });
            }
        }

        return p;
    }

    private static FlatPeerUpdate Create32NeighborFlatPeer()
    {
        FlatPeerUpdate p = CreateSampleFlatPeerUpdate();
        FlatNeighbor[] seed = p.Neighbors.ToArray();
        p.Neighbors.Clear();
        for (int rep = 0; rep < 8; rep++)
        {
            foreach (FlatNeighbor n in seed)
            {
                p.Neighbors.Add(new FlatNeighbor
                {
                    PeerAsn = n.PeerAsn,
                    Router = n.Router,
                    LatencyUs = n.LatencyUs,
                    Established = n.Established,
                });
            }
        }

        return p;
    }

    private static CapnpPeerUpdate Create32NeighborCapnpPeer()
    {
        CapnpPeerUpdate p = CreateSampleCapnpPeerUpdate();
        CapnpNeighbor[] seed = p.Neighbors.ToArray();
        p.Neighbors.Clear();
        for (int rep = 0; rep < 8; rep++)
        {
            foreach (CapnpNeighbor n in seed)
            {
                p.Neighbors.Add(new CapnpNeighbor
                {
                    PeerAsn = n.PeerAsn,
                    Router = n.Router,
                    LatencyUs = n.LatencyUs,
                    Established = n.Established,
                });
            }
        }

        return p;
    }

    private static readonly string[] SamplePeerTags = ["tier1", "ebgp", "eu-central", "ixp-de-cix"];
    private static readonly uint[] SamplePeerPrefixes = [167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040];

    private static PeerUpdate CreateSampleProtoPeerUpdate()
    {
        var p = new PeerUpdate
        {
            Asn = 64512,
            RouterId = "edge-rtr-fra01.core.backbone.net",
            Active = true,
            UptimeSec = 1849203,
            RssiDbm = -62,
            CpuLoad = 0.42875,
            Location = new Location
            {
                Region = "eu-central-1",
                Datacenter = "FRA-Equinix-FR5",
                City = "Frankfurt",
                Rack = 42,
                Latitude = 50.1109f,
                Longitude = 8.6821f,
            },
            Sequence = 9876543210UL,
        };
        p.Tags.AddRange(SamplePeerTags);
        p.Prefixes.AddRange(SamplePeerPrefixes);
        p.Neighbors.Add(new Neighbor { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true });
        p.Neighbors.Add(new Neighbor { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true });
        p.Neighbors.Add(new Neighbor { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true });
        p.Neighbors.Add(new Neighbor { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false });
        return p;
    }

    private static AnnotatedPeerUpdate CreateSampleAnnotatedPeerUpdate() => new()
    {
        Asn = 64512,
        RouterId = "edge-rtr-fra01.core.backbone.net",
        Active = true,
        UptimeSec = 1849203,
        RssiDbm = -62,
        CpuLoad = 0.42875,
        Tags = new List<string> { "tier1", "ebgp", "eu-central", "ixp-de-cix" },
        Prefixes = new List<uint> { 167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040 },
        Location = new AnnotatedLocation
        {
            Region = "eu-central-1",
            Datacenter = "FRA-Equinix-FR5",
            City = "Frankfurt",
            Rack = 42,
            Latitude = 50.1109f,
            Longitude = 8.6821f,
        },
        Neighbors = new List<AnnotatedNeighbor>
        {
            new() { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true },
            new() { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true },
            new() { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true },
            new() { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false },
        },
        Sequence = 9876543210UL,
    };

    private static MpPeerUpdate CreateSampleMessagePackPeerUpdate() => new()
    {
        Asn = 64512,
        RouterId = "edge-rtr-fra01.core.backbone.net",
        Active = true,
        UptimeSec = 1849203,
        RssiDbm = -62,
        CpuLoad = 0.42875,
        Tags = new List<string> { "tier1", "ebgp", "eu-central", "ixp-de-cix" },
        Prefixes = new List<uint> { 167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040 },
        Location = new MpLocation
        {
            Region = "eu-central-1",
            Datacenter = "FRA-Equinix-FR5",
            City = "Frankfurt",
            Rack = 42,
            Latitude = 50.1109f,
            Longitude = 8.6821f,
        },
        Neighbors = new List<MpNeighbor>
        {
            new() { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true },
            new() { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true },
            new() { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true },
            new() { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false },
        },
        Sequence = 9876543210UL,
    };

    private static JsonPeerUpdate CreateSampleJsonPeerUpdate() => new()
    {
        Asn = 64512,
        RouterId = "edge-rtr-fra01.core.backbone.net",
        Active = true,
        UptimeSec = 1849203,
        RssiDbm = -62,
        CpuLoad = 0.42875,
        Tags = new List<string> { "tier1", "ebgp", "eu-central", "ixp-de-cix" },
        Prefixes = new List<uint> { 167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040 },
        Location = new JsonLocation
        {
            Region = "eu-central-1",
            Datacenter = "FRA-Equinix-FR5",
            City = "Frankfurt",
            Rack = 42,
            Latitude = 50.1109f,
            Longitude = 8.6821f,
        },
        Neighbors = new List<JsonNeighbor>
        {
            new() { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true },
            new() { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true },
            new() { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true },
            new() { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false },
        },
        Sequence = 9876543210UL,
    };

    private static FlatPeerUpdate CreateSampleFlatPeerUpdate() => new()
    {
        Asn = 64512,
        RouterId = "edge-rtr-fra01.core.backbone.net",
        Active = true,
        UptimeSec = 1849203,
        RssiDbm = -62,
        CpuLoad = 0.42875,
        Tags = new List<string> { "tier1", "ebgp", "eu-central", "ixp-de-cix" },
        Prefixes = new List<uint> { 167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040 },
        Location = new FlatLocation
        {
            Region = "eu-central-1",
            Datacenter = "FRA-Equinix-FR5",
            City = "Frankfurt",
            Rack = 42,
            Latitude = 50.1109f,
            Longitude = 8.6821f,
        },
        Neighbors = new List<FlatNeighbor>
        {
            new() { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true },
            new() { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true },
            new() { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true },
            new() { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false },
        },
        Sequence = 9876543210UL,
    };

    private static CapnpPeerUpdate CreateSampleCapnpPeerUpdate() => new()
    {
        Asn = 64512,
        RouterId = "edge-rtr-fra01.core.backbone.net",
        Active = true,
        UptimeSec = 1849203,
        RssiDbm = -62,
        CpuLoad = 0.42875,
        Tags = new List<string> { "tier1", "ebgp", "eu-central", "ixp-de-cix" },
        Prefixes = new List<uint> { 167772160, 172032000, 3232235520, 2886729728, 134744072, 134743040 },
        Location = new CapnpLocation
        {
            Region = "eu-central-1",
            Datacenter = "FRA-Equinix-FR5",
            City = "Frankfurt",
            Rack = 42,
            Latitude = 50.1109f,
            Longitude = 8.6821f,
        },
        Neighbors = new List<CapnpNeighbor>
        {
            new() { PeerAsn = 3356, Router = "ae0.fra1.level3.net", LatencyUs = 850, Established = true },
            new() { PeerAsn = 1299, Router = "ffm-b5-link.telia.net", LatencyUs = 920, Established = true },
            new() { PeerAsn = 174, Router = "be2040.ccr41.fra03.atlas.cogentco.com", LatencyUs = 1120, Established = true },
            new() { PeerAsn = 2914, Router = "ae-12.r24.frnkge08.de.bb.gin.ntt.net", LatencyUs = 980, Established = false },
        },
        Sequence = 9876543210UL,
    };
}

[MessagePackObject]
public sealed class MpLocation
{
    [Key("region")]
    public string Region { get; set; } = string.Empty;

    [Key("datacenter")]
    public string Datacenter { get; set; } = string.Empty;

    [Key("city")]
    public string City { get; set; } = string.Empty;

    [Key("rack")]
    public uint Rack { get; set; }

    [Key("latitude")]
    public float Latitude { get; set; }

    [Key("longitude")]
    public float Longitude { get; set; }
}

[MessagePackObject]
public sealed class MpNeighbor
{
    [Key("peer_asn")]
    public uint PeerAsn { get; set; }

    [Key("router")]
    public string Router { get; set; } = string.Empty;

    [Key("latency_us")]
    public uint LatencyUs { get; set; }

    [Key("established")]
    public bool Established { get; set; }
}

[MessagePackObject]
public sealed class MpPeerUpdate
{
    [Key("asn")]
    public uint Asn { get; set; }

    [Key("router_id")]
    public string RouterId { get; set; } = string.Empty;

    [Key("active")]
    public bool Active { get; set; }

    [Key("uptime_sec")]
    public ulong UptimeSec { get; set; }

    [Key("rssi_dbm")]
    public int RssiDbm { get; set; }

    [Key("cpu_load")]
    public double CpuLoad { get; set; }

    [Key("tags")]
    public List<string> Tags { get; set; } = new();

    [Key("prefixes")]
    public List<uint> Prefixes { get; set; } = new();

    [Key("location")]
    public MpLocation? Location { get; set; }

    [Key("neighbors")]
    public List<MpNeighbor> Neighbors { get; set; } = new();

    [Key("sequence")]
    public ulong Sequence { get; set; }
}

public sealed class JsonLocation
{
    [JsonPropertyName("region")]
    public string Region { get; set; } = string.Empty;

    [JsonPropertyName("datacenter")]
    public string Datacenter { get; set; } = string.Empty;

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("rack")]
    public uint Rack { get; set; }

    [JsonPropertyName("latitude")]
    public float Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public float Longitude { get; set; }
}

public sealed class JsonNeighbor
{
    [JsonPropertyName("peer_asn")]
    public uint PeerAsn { get; set; }

    [JsonPropertyName("router")]
    public string Router { get; set; } = string.Empty;

    [JsonPropertyName("latency_us")]
    public uint LatencyUs { get; set; }

    [JsonPropertyName("established")]
    public bool Established { get; set; }
}

public sealed class JsonPeerUpdate
{
    [JsonPropertyName("asn")]
    public uint Asn { get; set; }

    [JsonPropertyName("router_id")]
    public string RouterId { get; set; } = string.Empty;

    [JsonPropertyName("active")]
    public bool Active { get; set; }

    [JsonPropertyName("uptime_sec")]
    public ulong UptimeSec { get; set; }

    [JsonPropertyName("rssi_dbm")]
    public int RssiDbm { get; set; }

    [JsonPropertyName("cpu_load")]
    public double CpuLoad { get; set; }

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("prefixes")]
    public List<uint> Prefixes { get; set; } = new();

    [JsonPropertyName("location")]
    public JsonLocation? Location { get; set; }

    [JsonPropertyName("neighbors")]
    public List<JsonNeighbor> Neighbors { get; set; } = new();

    [JsonPropertyName("sequence")]
    public ulong Sequence { get; set; }
}

public sealed class BenchRow
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("nsPerOp")]
    public required long NsPerOp { get; init; }

    [JsonPropertyName("opsPerSec")]
    public required long OpsPerSec { get; init; }

    [JsonPropertyName("bytesPerOp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? BytesPerOp { get; init; }

    [JsonPropertyName("wireBytes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? WireBytes { get; init; }

    [JsonPropertyName("highlight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Highlight { get; init; }

    [JsonPropertyName("baseline")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Baseline { get; init; }
}

public sealed class BenchCategory
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("unit")]
    public required string Unit { get; init; }

    [JsonPropertyName("results")]
    public required List<BenchRow> Results { get; init; }
}

public sealed class BenchReport
{
    [JsonPropertyName("language")]
    public required string Language { get; init; }

    [JsonPropertyName("runtime")]
    public required string Runtime { get; init; }

    [JsonPropertyName("platform")]
    public required string Platform { get; init; }

    [JsonPropertyName("arch")]
    public required string Arch { get; init; }

    [JsonPropertyName("cpu")]
    public required string Cpu { get; init; }

    [JsonPropertyName("workload")]
    public required string Workload { get; init; }

    [JsonPropertyName("categories")]
    public required List<BenchCategory> Categories { get; init; }
}

[JsonSerializable(typeof(JsonPeerUpdate))]
internal sealed partial class WorkloadJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BenchReport))]
internal sealed partial class ReportJsonContext : JsonSerializerContext
{
}
