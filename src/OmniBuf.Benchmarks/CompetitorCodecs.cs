using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Avro;
using Avro.Generic;
using Avro.IO;
using Capnp;
using Google.FlatBuffers;

namespace OmniBuf.Benchmarks;

public sealed class FlatLocation
{
    public string Region { get; set; } = string.Empty;

    public string Datacenter { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;

    public uint Rack { get; set; }

    public float Latitude { get; set; }

    public float Longitude { get; set; }
}

public sealed class FlatNeighbor
{
    public uint PeerAsn { get; set; }

    public string Router { get; set; } = string.Empty;

    public uint LatencyUs { get; set; }

    public bool Established { get; set; }
}

public sealed class FlatPeerUpdate
{
    public uint Asn { get; set; }

    public string RouterId { get; set; } = string.Empty;

    public bool Active { get; set; }

    public ulong UptimeSec { get; set; }

    public int RssiDbm { get; set; }

    public double CpuLoad { get; set; }

    public List<string> Tags { get; set; } = new();

    public List<uint> Prefixes { get; set; } = new();

    public FlatLocation? Location { get; set; }

    public List<FlatNeighbor> Neighbors { get; set; } = new();

    public ulong Sequence { get; set; }
}

public sealed class CapnpLocation
{
    public string Region { get; set; } = string.Empty;

    public string Datacenter { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;

    public uint Rack { get; set; }

    public float Latitude { get; set; }

    public float Longitude { get; set; }
}

public sealed class CapnpNeighbor
{
    public uint PeerAsn { get; set; }

    public string Router { get; set; } = string.Empty;

    public uint LatencyUs { get; set; }

    public bool Established { get; set; }
}

public sealed class CapnpPeerUpdate
{
    public uint Asn { get; set; }

    public string RouterId { get; set; } = string.Empty;

    public bool Active { get; set; }

    public ulong UptimeSec { get; set; }

    public int RssiDbm { get; set; }

    public double CpuLoad { get; set; }

    public List<string> Tags { get; set; } = new();

    public List<uint> Prefixes { get; set; } = new();

    public CapnpLocation? Location { get; set; }

    public List<CapnpNeighbor> Neighbors { get; set; } = new();

    public ulong Sequence { get; set; }
}

internal static class CompetitorCodecs
{
    // Canonical Avro JSON schema matching omnibuf-go/benchmarks/peer_codecs_test.go.
    private const string PeerAvroSchemaJson = """
        {
          "type": "record",
          "name": "PeerUpdate",
          "namespace": "omnibuf.bench.v1",
          "fields": [
            {"name": "asn", "type": "int"},
            {"name": "router_id", "type": "string"},
            {"name": "active", "type": "boolean"},
            {"name": "uptime_sec", "type": "long"},
            {"name": "rssi_dbm", "type": "int"},
            {"name": "cpu_load", "type": "double"},
            {"name": "tags", "type": {"type": "array", "items": "string"}},
            {"name": "prefixes", "type": {"type": "array", "items": "int"}},
            {"name": "location", "type": {
              "type": "record",
              "name": "Location",
              "fields": [
                {"name": "region", "type": "string"},
                {"name": "datacenter", "type": "string"},
                {"name": "city", "type": "string"},
                {"name": "rack", "type": "int"},
                {"name": "latitude", "type": "float"},
                {"name": "longitude", "type": "float"}
              ]
            }},
            {"name": "neighbors", "type": {"type": "array", "items": {
              "type": "record",
              "name": "Neighbor",
              "fields": [
                {"name": "peer_asn", "type": "int"},
                {"name": "router", "type": "string"},
                {"name": "latency_us", "type": "int"},
                {"name": "established", "type": "boolean"}
              ]
            }}},
            {"name": "sequence", "type": "long"}
          ]
        }
        """;

    public static readonly RecordSchema PeerAvroSchema = (RecordSchema)Schema.Parse(PeerAvroSchemaJson);
    public static readonly RecordSchema LocationAvroSchema = (RecordSchema)PeerAvroSchema["location"].Schema;
    public static readonly RecordSchema NeighborAvroSchema = (RecordSchema)((ArraySchema)PeerAvroSchema["neighbors"].Schema).ItemSchema;

    // ========================================================================
    // 1. FlatBuffers (Google.FlatBuffers)
    // ========================================================================

    public static byte[] EncodeFlatBuffers(FlatBufferBuilder builder, FlatPeerUpdate peer)
    {
        builder.Clear();

        // 1. Location strings and table
        FlatLocation loc = peer.Location ?? new FlatLocation();
        StringOffset regOff = builder.CreateString(loc.Region);
        StringOffset dcOff = builder.CreateString(loc.Datacenter);
        StringOffset cityOff = builder.CreateString(loc.City);

        builder.StartTable(6);
        builder.AddOffset(0, regOff.Value, 0);
        builder.AddOffset(1, dcOff.Value, 0);
        builder.AddOffset(2, cityOff.Value, 0);
        builder.AddUint(3, loc.Rack, 0);
        builder.AddFloat(4, loc.Latitude, 0.0);
        builder.AddFloat(5, loc.Longitude, 0.0);
        int locOff = builder.EndTable();

        // 2. Neighbor tables and vector
        int nCount = peer.Neighbors.Count;
        Span<int> neighOffs = nCount <= 64 ? stackalloc int[nCount] : new int[nCount];
        for (int i = nCount - 1; i >= 0; i--)
        {
            FlatNeighbor nb = peer.Neighbors[i];
            StringOffset rtrOff = builder.CreateString(nb.Router);
            builder.StartTable(4);
            builder.AddUint(0, nb.PeerAsn, 0);
            builder.AddOffset(1, rtrOff.Value, 0);
            builder.AddUint(2, nb.LatencyUs, 0);
            builder.AddBool(3, nb.Established, false);
            neighOffs[i] = builder.EndTable();
        }

        builder.StartVector(4, nCount, 4);
        for (int i = nCount - 1; i >= 0; i--)
        {
            builder.AddOffset(neighOffs[i]);
        }

        VectorOffset neighborsVecOff = builder.EndVector();

        // 3. Tags string vector
        int tCount = peer.Tags.Count;
        Span<int> tagOffs = tCount <= 64 ? stackalloc int[tCount] : new int[tCount];
        for (int i = tCount - 1; i >= 0; i--)
        {
            tagOffs[i] = builder.CreateString(peer.Tags[i]).Value;
        }

        builder.StartVector(4, tCount, 4);
        for (int i = tCount - 1; i >= 0; i--)
        {
            builder.AddOffset(tagOffs[i]);
        }

        VectorOffset tagsVecOff = builder.EndVector();

        // 4. Prefixes uint32 vector
        int pCount = peer.Prefixes.Count;
        builder.StartVector(4, pCount, 4);
        for (int i = pCount - 1; i >= 0; i--)
        {
            builder.AddUint(peer.Prefixes[i]);
        }

        VectorOffset prefixesVecOff = builder.EndVector();

        // 5. RouterId string and root PeerUpdate table
        StringOffset routerIdOff = builder.CreateString(peer.RouterId);

        builder.StartTable(11);
        builder.AddUint(0, peer.Asn, 0);
        builder.AddOffset(1, routerIdOff.Value, 0);
        builder.AddBool(2, peer.Active, false);
        builder.AddUlong(3, peer.UptimeSec, 0);
        builder.AddInt(4, peer.RssiDbm, 0);
        builder.AddDouble(5, peer.CpuLoad, 0.0);
        builder.AddOffset(6, tagsVecOff.Value, 0);
        builder.AddOffset(7, prefixesVecOff.Value, 0);
        builder.AddOffset(8, locOff, 0);
        builder.AddOffset(9, neighborsVecOff.Value, 0);
        builder.AddUlong(10, peer.Sequence, 0);
        int root = builder.EndTable();

        builder.Finish(root);
        return builder.SizedByteArray();
    }

    public static FlatPeerUpdate DecodeFlatBuffers(byte[] raw)
    {
        var bb = new ByteBuffer(raw);
        int rootPos = bb.GetInt(0);
        var tab = new Table(rootPos, bb);

        var result = new FlatPeerUpdate();
        int o;
        if ((o = tab.__offset(4)) != 0)
        {
            result.Asn = bb.GetUint(o + tab.bb_pos);
        }

        if ((o = tab.__offset(6)) != 0)
        {
            result.RouterId = tab.__string(o + tab.bb_pos);
        }

        if ((o = tab.__offset(8)) != 0)
        {
            result.Active = bb.Get(o + tab.bb_pos) != 0;
        }

        if ((o = tab.__offset(10)) != 0)
        {
            result.UptimeSec = bb.GetUlong(o + tab.bb_pos);
        }

        if ((o = tab.__offset(12)) != 0)
        {
            result.RssiDbm = bb.GetInt(o + tab.bb_pos);
        }

        if ((o = tab.__offset(14)) != 0)
        {
            result.CpuLoad = bb.GetDouble(o + tab.bb_pos);
        }

        if ((o = tab.__offset(16)) != 0)
        {
            int vecLen = tab.__vector_len(o);
            int vecStart = tab.__vector(o);
            var tags = new List<string>(vecLen);
            for (int i = 0; i < vecLen; i++)
            {
                tags.Add(tab.__string(vecStart + (i * 4)));
            }

            result.Tags = tags;
        }

        if ((o = tab.__offset(18)) != 0)
        {
            int vecLen = tab.__vector_len(o);
            int vecStart = tab.__vector(o);
            var prefixes = new List<uint>(vecLen);
            for (int i = 0; i < vecLen; i++)
            {
                prefixes.Add(bb.GetUint(vecStart + (i * 4)));
            }

            result.Prefixes = prefixes;
        }

        if ((o = tab.__offset(20)) != 0)
        {
            int locPos = tab.__indirect(o + tab.bb_pos);
            var locTab = new Table(locPos, bb);
            var loc = new FlatLocation();
            int lo;
            if ((lo = locTab.__offset(4)) != 0)
            {
                loc.Region = locTab.__string(lo + locTab.bb_pos);
            }

            if ((lo = locTab.__offset(6)) != 0)
            {
                loc.Datacenter = locTab.__string(lo + locTab.bb_pos);
            }

            if ((lo = locTab.__offset(8)) != 0)
            {
                loc.City = locTab.__string(lo + locTab.bb_pos);
            }

            if ((lo = locTab.__offset(10)) != 0)
            {
                loc.Rack = bb.GetUint(lo + locTab.bb_pos);
            }

            if ((lo = locTab.__offset(12)) != 0)
            {
                loc.Latitude = bb.GetFloat(lo + locTab.bb_pos);
            }

            if ((lo = locTab.__offset(14)) != 0)
            {
                loc.Longitude = bb.GetFloat(lo + locTab.bb_pos);
            }

            result.Location = loc;
        }

        if ((o = tab.__offset(22)) != 0)
        {
            int vecLen = tab.__vector_len(o);
            int vecStart = tab.__vector(o);
            var neighbors = new List<FlatNeighbor>(vecLen);
            for (int i = 0; i < vecLen; i++)
            {
                int nbPos = tab.__indirect(vecStart + (i * 4));
                var nbTab = new Table(nbPos, bb);
                var nb = new FlatNeighbor();
                int no;
                if ((no = nbTab.__offset(4)) != 0)
                {
                    nb.PeerAsn = bb.GetUint(no + nbTab.bb_pos);
                }

                if ((no = nbTab.__offset(6)) != 0)
                {
                    nb.Router = nbTab.__string(no + nbTab.bb_pos);
                }

                if ((no = nbTab.__offset(8)) != 0)
                {
                    nb.LatencyUs = bb.GetUint(no + nbTab.bb_pos);
                }

                if ((no = nbTab.__offset(10)) != 0)
                {
                    nb.Established = bb.Get(no + nbTab.bb_pos) != 0;
                }

                neighbors.Add(nb);
            }

            result.Neighbors = neighbors;
        }

        if ((o = tab.__offset(24)) != 0)
        {
            result.Sequence = bb.GetUlong(o + tab.bb_pos);
        }

        return result;
    }

    // Direct zero-copy FlatBuffers vtable offset lookup for location.city.
    public static string LookupFlatBuffersCity(byte[] raw)
    {
        ReadOnlySpan<byte> buf = raw;
        int rootPos = BinaryPrimitives.ReadInt32LittleEndian(buf);
        int vtablePos = rootPos - BinaryPrimitives.ReadInt32LittleEndian(buf[rootPos..]);
        int vtableLen = BinaryPrimitives.ReadUInt16LittleEndian(buf[vtablePos..]);
        if (20 >= vtableLen)
        {
            return string.Empty;
        }

        int locRel = BinaryPrimitives.ReadUInt16LittleEndian(buf[(vtablePos + 20)..]);
        if (locRel == 0)
        {
            return string.Empty;
        }

        int locFieldPos = rootPos + locRel;
        int locPos = locFieldPos + BinaryPrimitives.ReadInt32LittleEndian(buf[locFieldPos..]);
        int locVtablePos = locPos - BinaryPrimitives.ReadInt32LittleEndian(buf[locPos..]);
        int locVtableLen = BinaryPrimitives.ReadUInt16LittleEndian(buf[locVtablePos..]);
        if (8 >= locVtableLen)
        {
            return string.Empty;
        }

        int cityRel = BinaryPrimitives.ReadUInt16LittleEndian(buf[(locVtablePos + 8)..]);
        if (cityRel == 0)
        {
            return string.Empty;
        }

        int cityFieldPos = locPos + cityRel;
        int cityPos = cityFieldPos + BinaryPrimitives.ReadInt32LittleEndian(buf[cityFieldPos..]);
        int cityLen = BinaryPrimitives.ReadInt32LittleEndian(buf[cityPos..]);
        return Encoding.UTF8.GetString(buf.Slice(cityPos + 4, cityLen));
    }

    // ========================================================================
    // 2. Cap'n Proto (Capnp.Net.Runtime)
    // ========================================================================
    // Struct layout matching peer.capnp and omnibuf-go/benchmarks/peer_codecs_test.go:
    //   PeerUpdate: 5 data words (40B), 5 pointers
    //     bit 0:   asn (uint32)
    //     bit 32:  active (bool)
    //     bit 64:  uptime_sec (uint64)
    //     bit 128: rssi_dbm (int32)
    //     bit 192: cpu_load (float64)
    //     bit 256: sequence (uint64)
    //     ptr 0:   router_id (Text)
    //     ptr 1:   tags (List(Text))
    //     ptr 2:   prefixes (List(UInt32))
    //     ptr 3:   location (Location: 2 data words, 3 pointers)
    //     ptr 4:   neighbors (List(Neighbor): 2 data words, 1 pointer)

    private sealed class CapnpLocationWriter : SerializerState
    {
        public CapnpLocationWriter()
        {
            SetStruct(2, 3);
        }
    }

    private sealed class CapnpNeighborWriter : SerializerState
    {
        public CapnpNeighborWriter()
        {
            SetStruct(2, 1);
        }
    }

    private sealed class CapnpPeerUpdateWriter : SerializerState
    {
        public CapnpPeerUpdateWriter()
        {
            SetStruct(5, 5);
        }
    }

    public static byte[] EncodeCapnp(CapnpPeerUpdate peer, int defaultSegmentWords = 128)
    {
        var mb = MessageBuilder.Create(defaultSegmentWords);
        CapnpPeerUpdateWriter root = mb.BuildRoot<CapnpPeerUpdateWriter>();

        root.WriteData(0UL, peer.Asn);
        root.WriteData(32UL, peer.Active);
        root.WriteData(64UL, peer.UptimeSec);
        root.WriteData(128UL, peer.RssiDbm);
        root.WriteData(192UL, peer.CpuLoad);
        root.WriteData(256UL, peer.Sequence);

        root.WriteText(0, peer.RouterId);

        ListOfTextSerializer tags = root.BuildPointer<ListOfTextSerializer>(1);
        tags.Init(peer.Tags);

        ListOfPrimitivesSerializer<uint> prefixes = root.BuildPointer<ListOfPrimitivesSerializer<uint>>(2);
        prefixes.Init(peer.Prefixes);

        CapnpLocation loc = peer.Location ?? new CapnpLocation();
        CapnpLocationWriter locWriter = root.BuildPointer<CapnpLocationWriter>(3);
        locWriter.WriteData(0UL, loc.Rack);
        locWriter.WriteData(32UL, loc.Latitude);
        locWriter.WriteData(64UL, loc.Longitude);
        locWriter.WriteText(0, loc.Region);
        locWriter.WriteText(1, loc.Datacenter);
        locWriter.WriteText(2, loc.City);

        ListOfStructsSerializer<CapnpNeighborWriter> neighbors = root.BuildPointer<ListOfStructsSerializer<CapnpNeighborWriter>>(4);
        neighbors.Init(peer.Neighbors.Count);
        for (int i = 0; i < peer.Neighbors.Count; i++)
        {
            CapnpNeighbor nb = peer.Neighbors[i];
            CapnpNeighborWriter elem = neighbors[i];
            elem.WriteData(0UL, nb.PeerAsn);
            elem.WriteData(32UL, nb.LatencyUs);
            elem.WriteData(64UL, nb.Established);
            elem.WriteText(0, nb.Router);
        }

        return SerializeCapnpFrame(mb.Frame);
    }

    private static byte[] SerializeCapnpFrame(WireFrame frame)
    {
        int segCount = frame.Segments.Count;
        int headerInts = 1 + segCount;
        if ((headerInts & 1) != 0)
        {
            headerInts++;
        }

        int headerBytes = headerInts * 4;
        int dataBytes = 0;
        for (int i = 0; i < segCount; i++)
        {
            dataBytes += frame.Segments[i].Length * 8;
        }

        byte[] output = new byte[headerBytes + dataBytes];
        Span<byte> outSpan = output;
        BinaryPrimitives.WriteUInt32LittleEndian(outSpan, (uint)(segCount - 1));
        for (int i = 0; i < segCount; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(outSpan[((i + 1) * 4)..], (uint)frame.Segments[i].Length);
        }

        int offset = headerBytes;
        for (int i = 0; i < segCount; i++)
        {
            ReadOnlySpan<byte> segBytes = MemoryMarshal.AsBytes(frame.Segments[i].Span);
            segBytes.CopyTo(outSpan[offset..]);
            offset += segBytes.Length;
        }

        return output;
    }

    public static CapnpPeerUpdate DecodeCapnp(byte[] raw)
    {
        using var ms = new MemoryStream(raw, 0, raw.Length, writable: false);
        WireFrame frame = Framing.ReadSegments(ms);
        DeserializerState root = DeserializerState.CreateRoot(frame);

        var result = new CapnpPeerUpdate
        {
            Asn = root.ReadDataUInt(0UL),
            Active = root.ReadDataBool(32UL),
            UptimeSec = root.ReadDataULong(64UL),
            RssiDbm = root.ReadDataInt(128UL),
            CpuLoad = root.ReadDataDouble(192UL),
            Sequence = root.ReadDataULong(256UL),
            RouterId = root.ReadText(0) ?? string.Empty,
        };

        ListDeserializer tagsList = root.ReadList(1);
        if (tagsList is ListOfPointersDeserializer tagPtrs)
        {
            var tags = new List<string>(tagPtrs.Count);
            for (int i = 0; i < tagPtrs.Count; i++)
            {
                tags.Add(tagPtrs[i].RequireList().CastText() ?? string.Empty);
            }

            result.Tags = tags;
        }

        IReadOnlyList<uint> prefList = root.ReadList(2).CastUInt();
        var prefixes = new List<uint>(prefList.Count);
        for (int i = 0; i < prefList.Count; i++)
        {
            prefixes.Add(prefList[i]);
        }

        result.Prefixes = prefixes;

        DeserializerState locState = root.StructReadPointer(3);
        result.Location = new CapnpLocation
        {
            Rack = locState.ReadDataUInt(0UL),
            Latitude = locState.ReadDataFloat(32UL),
            Longitude = locState.ReadDataFloat(64UL),
            Region = locState.ReadText(0) ?? string.Empty,
            Datacenter = locState.ReadText(1) ?? string.Empty,
            City = locState.ReadText(2) ?? string.Empty,
        };

        ListDeserializer neighList = root.ReadList(4);
        if (neighList is ListOfStructsDeserializer neighStructs)
        {
            var neighbors = new List<CapnpNeighbor>(neighStructs.Count);
            for (int i = 0; i < neighStructs.Count; i++)
            {
                DeserializerState elem = neighStructs[i];
                neighbors.Add(new CapnpNeighbor
                {
                    PeerAsn = elem.ReadDataUInt(0UL),
                    LatencyUs = elem.ReadDataUInt(32UL),
                    Established = elem.ReadDataBool(64UL),
                    Router = elem.ReadText(0) ?? string.Empty,
                });
            }

            result.Neighbors = neighbors;
        }

        return result;
    }

    // Direct zero-copy Cap'n Proto 64-bit word pointer traversal for location.city.
    public static string LookupCapnpCity(byte[] raw)
    {
        ReadOnlySpan<byte> seg = raw.AsSpan(8);
        ulong rootPtr = BinaryPrimitives.ReadUInt64LittleEndian(seg);
        int rootOffWords = 1 + ((int)(uint)rootPtr >> 2);
        int rootDataWords = (ushort)(rootPtr >> 32);

        int locPtrPos = (rootOffWords + rootDataWords + 3) * 8;
        ulong locPtr = BinaryPrimitives.ReadUInt64LittleEndian(seg.Slice(locPtrPos, 8));
        int locOffWords = (locPtrPos >> 3) + 1 + ((int)(uint)locPtr >> 2);
        int locDataWords = (ushort)(locPtr >> 32);

        int cityPtrPos = (locOffWords + locDataWords + 2) * 8;
        ulong cityPtr = BinaryPrimitives.ReadUInt64LittleEndian(seg.Slice(cityPtrPos, 8));
        int cityOffBytes = ((cityPtrPos >> 3) + 1 + ((int)(uint)cityPtr >> 2)) * 8;
        int cityLen = (int)(cityPtr >> 35) - 1;
        if (cityLen <= 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(seg.Slice(cityOffBytes, cityLen));
    }

    // ========================================================================
    // 3. Apache Avro Raw Binary (Apache.Avro)
    // ========================================================================

    public static byte[] EncodeAvro(
        MemoryStream buffer,
        BinaryEncoder encoder,
        GenericDatumWriter<GenericRecord> writer,
        GenericRecord record)
    {
        buffer.SetLength(0);
        writer.Write(record, encoder);
        return buffer.ToArray();
    }

    public static GenericRecord DecodeAvro(
        GenericDatumReader<GenericRecord> reader,
        MemoryStream stream,
        BinaryDecoder decoder)
    {
        stream.Position = 0;
        return reader.Read(reuse: null!, decoder);
    }

    public static string LookupAvroCity(MemoryStream stream, BinaryDecoder dec)
    {
        stream.Position = 0;
        dec.SkipInt();     // asn
        dec.SkipString();  // router_id
        dec.SkipBoolean(); // active
        dec.SkipLong();    // uptime_sec
        dec.SkipInt();     // rssi_dbm
        dec.SkipDouble();  // cpu_load
        for (long count = dec.ReadArrayStart(); count != 0; count = dec.ReadArrayNext())
        {
            for (long i = 0; i < count; i++)
            {
                dec.SkipString();
            }
        }

        for (long count = dec.ReadArrayStart(); count != 0; count = dec.ReadArrayNext())
        {
            for (long i = 0; i < count; i++)
            {
                dec.SkipInt();
            }
        }

        dec.SkipString(); // location.region
        dec.SkipString(); // location.datacenter
        return dec.ReadString();
    }

    public static GenericRecord CreateAvroRecord(
        string? dcOverride = null,
        string? firstNeighborRouterOverride = null,
        int neighborRepeat = 1)
    {
        var loc = new GenericRecord(LocationAvroSchema);
        loc.Add(0, "eu-central-1");
        loc.Add(1, dcOverride ?? "FRA-Equinix-FR5");
        loc.Add(2, "Frankfurt");
        loc.Add(3, 42);
        loc.Add(4, 50.1109f);
        loc.Add(5, 8.6821f);

        (uint PeerAsn, string Router, uint LatencyUs, bool Established)[] baseNeighbors =
        [
            (3356U, firstNeighborRouterOverride ?? "ae0.fra1.level3.net", 850U, true),
            (1299U, "ffm-b5-link.telia.net", 920U, true),
            (174U, "be2040.ccr41.fra03.atlas.cogentco.com", 1120U, true),
            (2914U, "ae-12.r24.frnkge08.de.bb.gin.ntt.net", 980U, false),
        ];

        var neighbors = new object[baseNeighbors.Length * neighborRepeat];
        int idx = 0;
        for (int rep = 0; rep < neighborRepeat; rep++)
        {
            for (int i = 0; i < baseNeighbors.Length; i++)
            {
                (uint peerAsn, string router, uint latencyUs, bool established) = baseNeighbors[i];
                var nb = new GenericRecord(NeighborAvroSchema);
                nb.Add(0, unchecked((int)peerAsn));
                nb.Add(1, router);
                nb.Add(2, unchecked((int)latencyUs));
                nb.Add(3, established);
                neighbors[idx++] = nb;
            }
        }

        var rec = new GenericRecord(PeerAvroSchema);
        rec.Add(0, 64512);
        rec.Add(1, "edge-rtr-fra01.core.backbone.net");
        rec.Add(2, true);
        rec.Add(3, 1849203L);
        rec.Add(4, -62);
        rec.Add(5, 0.42875);
        rec.Add(6, new object[] { "tier1", "ebgp", "eu-central", "ixp-de-cix" });
        rec.Add(7, new object[]
        {
            unchecked((int)167772160U),
            unchecked((int)172032000U),
            unchecked((int)3232235520U),
            unchecked((int)2886729728U),
            unchecked((int)134744072U),
            unchecked((int)134743040U),
        });
        rec.Add(8, loc);
        rec.Add(9, neighbors);
        rec.Add(10, 9876543210L);
        return rec;
    }
}
