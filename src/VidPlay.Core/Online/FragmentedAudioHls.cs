using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VidPlay.Core.Online;

/// <summary>MP4 의 조각 색인(sidx) 한 칸: 파일 안 위치 · 크기 · 길이(초).</summary>
public sealed record Mp4Segment(long Offset, int Size, double Duration);

/// <summary>조각 MP4(fMP4) 머리: 초기화 부분(ftyp+moov) 크기와 조각 목록.</summary>
public sealed record Mp4Index(long InitSize, IReadOnlyList<Mp4Segment> Segments)
{
    /// <summary>
    /// 파일 앞부분(ftyp · moov · sidx 가 들어 있을 만큼)에서 sidx 를 읽는다. 없거나 잘렸으면 null.
    /// 유튜브 DASH 소리 파일(m4a, itag 140 등)은 ftyp → moov → sidx → (moof · mdat)… 순서다.
    /// </summary>
    public static Mp4Index? Parse(ReadOnlySpan<byte> head)
    {
        long pos = 0;
        while (pos + 8 <= head.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(head[(int)pos..]);
            var type = Encoding.ASCII.GetString(head.Slice((int)pos + 4, 4));
            int header = 8;
            if (size == 1)
            {
                if (pos + 16 > head.Length) return null;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head[((int)pos + 8)..]);
                header = 16;
            }
            if (size < header) return null;
            if (type == "sidx")
            {
                if (pos + size > head.Length) return null;   // 색인이 잘림
                return ParseSidx(head.Slice((int)pos + header, (int)size - header), initSize: pos, sidxEnd: pos + size);
            }
            if (type is "moof" or "mdat") return null;      // 색인 없이 조각이 시작됨
            pos += size;
        }
        return null;
    }

    private static Mp4Index? ParseSidx(ReadOnlySpan<byte> b, long initSize, long sidxEnd)
    {
        if (b.Length < 12) return null;
        int version = b[0];
        int p = 4;           // version + flags
        p += 4;              // reference_ID
        uint timescale = BinaryPrimitives.ReadUInt32BigEndian(b[p..]); p += 4;
        if (timescale == 0) return null;
        long firstOffset;
        if (version == 0)
        {
            if (b.Length < p + 8) return null;
            p += 4;          // earliest_presentation_time
            firstOffset = BinaryPrimitives.ReadUInt32BigEndian(b[p..]); p += 4;
        }
        else
        {
            if (b.Length < p + 16) return null;
            p += 8;
            firstOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(b[p..]); p += 8;
        }
        if (b.Length < p + 4) return null;
        p += 2;              // reserved
        int count = BinaryPrimitives.ReadUInt16BigEndian(b[p..]); p += 2;
        if (b.Length < p + count * 12) return null;
        var segs = new List<Mp4Segment>(count);
        long off = sidxEnd + firstOffset;
        for (int i = 0; i < count; i++)
        {
            uint refWord = BinaryPrimitives.ReadUInt32BigEndian(b[p..]);
            if ((refWord & 0x8000_0000) != 0) return null;   // 색인 안의 색인(계층 sidx)은 쓰지 않는다
            int size = (int)(refWord & 0x7FFF_FFFF);
            uint dur = BinaryPrimitives.ReadUInt32BigEndian(b[(p + 4)..]);
            segs.Add(new Mp4Segment(off, size, (double)dur / timescale));
            off += size;
            p += 12;
        }
        return segs.Count == 0 ? null : new Mp4Index(initSize, segs);
    }
}

/// <summary>
/// 유튜브 HLS 의 소리를 '이어진 원본 소리 파일(m4a)' 로 바꾸는 도구.
/// 유튜브 HLS 소리는 조각마다 ID3 시각이 붙은 날 AAC(packed audio)인데, libvlc 3 이 첫 조각을 읽을 때 앞 몇 프레임을
/// 놓친 채 시각을 매겨 두 번째 조각으로 넘어가는 순간(재생 3~9초) 0.12~0.14초를 빈 소리로 메우거나(끊김) 늘이고 줄여(잡음) 맞췄다.
/// 같은 소리를 fMP4 HLS(EXT-X-MAP + 바이트 구간)로 주면 시각이 조각마다 정확히 적혀 있어 맞출 일이 없다.
/// </summary>
public static partial class FragmentedAudioHls
{
    /// <summary>m4a 주소와 색인으로 소리용 fMP4 HLS 목록(media playlist)을 만든다.</summary>
    public static string BuildPlaylist(string url, Mp4Index index)
    {
        var inv = CultureInfo.InvariantCulture;
        int target = (int)Math.Ceiling(index.Segments.Max(s => s.Duration));
        var sb = new StringBuilder();
        sb.Append("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-INDEPENDENT-SEGMENTS\n");
        sb.Append("#EXT-X-TARGETDURATION:").Append(Math.Max(1, target)).Append('\n');
        sb.Append("#EXT-X-MAP:URI=\"").Append(url).Append("\",BYTERANGE=\"").Append(index.InitSize).Append("@0\"\n");
        foreach (var s in index.Segments)
        {
            sb.Append("#EXTINF:").Append(s.Duration.ToString("0.000###", inv)).Append(",\n");
            sb.Append("#EXT-X-BYTERANGE:").Append(s.Size).Append('@').Append(s.Offset).Append('\n');
            sb.Append(url).Append('\n');
        }
        sb.Append("#EXT-X-ENDLIST\n");
        return sb.ToString();
    }

    [GeneratedRegex(@"URI=""[^""]*""")] private static partial Regex UriRx();

    /// <summary>master 목록의 소리 트랙(TYPE=AUDIO) 주소를 모두 newUri 로 바꾼다. 소리 트랙이 없으면 그대로.</summary>
    public static string PointAudioTo(string master, string newUri) =>
        string.Join('\n', master.Split('\n').Select(l =>
            l.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal) && l.Contains("TYPE=AUDIO", StringComparison.Ordinal)
                ? UriRx().Replace(l, $"URI=\"{newUri}\"")
                : l));
}
