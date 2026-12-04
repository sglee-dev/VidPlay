using System.Buffers.Binary;
using System.Text;
using VidPlay.Core.Online;
using Xunit;

namespace VidPlay.Tests;

public class FragmentedAudioHlsTests
{
    private static byte[] Box(string type, byte[] body)
    {
        var b = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)b.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
        body.CopyTo(b, 8);
        return b;
    }

    /// <summary>sidx v0: timescale 44100, 조각 (크기, 길이 샘플) 들.</summary>
    private static byte[] Sidx(uint firstOffset, params (int Size, uint Dur)[] refs)
    {
        var body = new byte[4 + 4 + 4 + 4 + 4 + 2 + 2 + refs.Length * 12];
        int p = 4 + 4;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(p), 44100); p += 4;
        p += 4;   // earliest pts
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(p), firstOffset); p += 4;
        p += 2;
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(p), (ushort)refs.Length); p += 2;
        foreach (var (size, dur) in refs)
        {
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(p), (uint)size);
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(p + 4), dur);
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(p + 8), 0x9000_0000);
            p += 12;
        }
        return Box("sidx", body);
    }

    private static byte[] Head(byte[] sidx, int extra = 100)
    {
        var ftyp = Box("ftyp", new byte[8]);
        var moov = Box("moov", new byte[40]);
        return ftyp.Concat(moov).Concat(sidx).Concat(new byte[extra]).ToArray();
    }

    [Fact]
    public void Parse_ReadsInitSizeAndSegments()
    {
        var sidx = Sidx(0, (1000, 441000), (2000, 220500));
        var head = Head(sidx);
        var idx = Mp4Index.Parse(head);
        Assert.NotNull(idx);
        Assert.Equal(16 + 48, idx!.InitSize);                     // ftyp + moov = 초기화 부분
        long sidxEnd = 16 + 48 + sidx.Length;
        Assert.Equal(2, idx.Segments.Count);
        Assert.Equal(sidxEnd, idx.Segments[0].Offset);             // 조각은 sidx 바로 뒤부터
        Assert.Equal(1000, idx.Segments[0].Size);
        Assert.Equal(10.0, idx.Segments[0].Duration, 6);
        Assert.Equal(sidxEnd + 1000, idx.Segments[1].Offset);
        Assert.Equal(5.0, idx.Segments[1].Duration, 6);
    }

    [Fact]
    public void Parse_HonorsFirstOffset()
    {
        var sidx = Sidx(50, (1000, 44100));
        var idx = Mp4Index.Parse(Head(sidx));
        Assert.Equal(16 + 48 + sidx.Length + 50, idx!.Segments[0].Offset);
    }

    [Fact]
    public void Parse_NullWhenNoIndexOrTruncated()
    {
        Assert.Null(Mp4Index.Parse(Box("ftyp", new byte[8]).Concat(Box("moof", new byte[8])).ToArray()));
        var head = Head(Sidx(0, (1000, 44100), (1000, 44100)), extra: 0);
        Assert.Null(Mp4Index.Parse(head.AsSpan(0, head.Length - 5)));   // sidx 가 잘림
        Assert.Null(Mp4Index.Parse(Array.Empty<byte>()));
    }

    [Fact]
    public void BuildPlaylist_WritesMapAndByteRanges()
    {
        var idx = new Mp4Index(64, new[] { new Mp4Segment(200, 1000, 10.0), new Mp4Segment(1200, 500, 4.5) });
        var pl = FragmentedAudioHls.BuildPlaylist("https://a/x?y=1&z=2", idx);
        Assert.Contains("#EXT-X-MAP:URI=\"https://a/x?y=1&z=2\",BYTERANGE=\"64@0\"", pl);
        Assert.Contains("#EXTINF:10.0,", pl.Replace("10.000", "10.0"));
        Assert.Contains("#EXT-X-BYTERANGE:1000@200", pl);
        Assert.Contains("#EXT-X-BYTERANGE:500@1200", pl);
        Assert.Contains("#EXT-X-TARGETDURATION:10", pl);
        Assert.EndsWith("#EXT-X-ENDLIST\n", pl);
    }

    [Fact]
    public void PointAudioTo_ReplacesOnlyAudioUris()
    {
        var master = "#EXTM3U\n" +
                     "#EXT-X-MEDIA:URI=\"https://old/a234\",TYPE=AUDIO,GROUP-ID=\"234\",LANGUAGE=\"ko\"\n" +
                     "#EXT-X-MEDIA:URI=\"https://old/a233\",TYPE=AUDIO,GROUP-ID=\"233\",LANGUAGE=\"ko\"\n" +
                     "#EXT-X-STREAM-INF:BANDWIDTH=1,CODECS=\"avc1.4D401F,mp4a.40.2\",AUDIO=\"234\"\n" +
                     "https://old/video\n";
        var r = FragmentedAudioHls.PointAudioTo(master, "file:///C:/t/a.m3u8");
        Assert.DoesNotContain("https://old/a23", r);
        Assert.Equal(2, r.Split("file:///C:/t/a.m3u8").Length - 1);
        Assert.Contains("https://old/video", r);
    }
}
