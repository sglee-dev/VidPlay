namespace VidPlay.Core.Online;

/// <summary>유튜브 장면 미리보기 그림(storyboard) 한 장: 주소와 그 그림이 덮는 시간(초).</summary>
public sealed record YtStoryboardImage(string Url, double Duration);

/// <summary>
/// 유튜브가 영상마다 만들어 두는 장면 미리보기(storyboard). 그림 한 장에 작은 장면이 Columns × Rows 칸으로 들어 있고
/// 한 칸이 1/Fps 초씩 차례로 덮는다 (예: sb0 = 320×180 칸, 3×3, 약 5초마다). 진행 막대 위에 미리보기로 쓴다.
/// </summary>
public sealed record YtStoryboard(int Width, int Height, int Rows, int Columns, double Fps, IReadOnlyList<YtStoryboardImage> Images)
{
    /// <summary>sec 초의 장면이 들어 있는 그림과 칸(열, 행). 그림이 없으면 null.</summary>
    public (string Url, int Col, int Row)? Locate(double sec)
    {
        if (Images.Count == 0 || Rows <= 0 || Columns <= 0 || Fps <= 0) return null;
        sec = Math.Max(0, sec);
        double start = 0;
        int i = 0;
        for (; i < Images.Count - 1; i++)
        {
            if (sec < start + Images[i].Duration) break;
            start += Images[i].Duration;
        }
        var img = Images[i];
        int perImage = Rows * Columns;
        int inThis = Math.Clamp((int)Math.Ceiling(img.Duration * Fps - 1e-6), 1, perImage);   // 마지막 그림은 칸이 덜 찰 수 있다
        int idx = Math.Clamp((int)Math.Floor((sec - start) * Fps), 0, inThis - 1);
        return (img.Url, idx % Columns, idx / Columns);
    }

    /// <summary>
    /// yt-dlp 형식 목록의 storyboard(sb0 · sb1 …) 중 가로 · 세로 모두 maxSide 이하에서 칸 넓이가 가장 큰 것.
    /// 넓이로 고르는 까닭: 세로 영상은 50×90 칸과 48×27 칸이 함께 오기도 해 가로 길이만 보면 엉뚱한 것을 고를 수 있다.
    /// </summary>
    public static YtStoryboard? PickBest(IEnumerable<YtStoryboard> boards, int maxSide = 320) =>
        boards.Where(b => b.Width <= maxSide && b.Height <= maxSide && b.Images.Count > 0).OrderByDescending(b => b.Width * b.Height).FirstOrDefault()
        ?? boards.Where(b => b.Images.Count > 0).OrderBy(b => b.Width * b.Height).FirstOrDefault();
}
