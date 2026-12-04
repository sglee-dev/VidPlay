using System.Reflection;

namespace VidPlay.App;

/// <summary>
/// 이 프로그램의 버전 (Directory.Build.props 가 빌드할 때 정한다).
/// 개발 빌드는 "0.1.1-dev.20" (20 = 빌드 번호), 정식 빌드는 "0.1.1".
/// </summary>
internal static class AppVersion
{
    /// <summary>버전 전체 (+커밋 표시는 뺀다). 예: "0.1.1-dev.20"</summary>
    public static readonly string Full =
        (typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>버전 번호만. 예: "0.1.1"</summary>
    public static readonly string Number = Full.Split('-')[0];

    /// <summary>개발 빌드의 빌드 번호. 정식 빌드면 null.</summary>
    public static readonly int? Build =
        Full.Split("-dev.") is [_, var b] && int.TryParse(b, out var n) ? n : null;

    /// <summary>정식 릴리스 전 개발 빌드인지.</summary>
    public static bool IsDev => Full.Contains('-');

    /// <summary>화면에 보일 글. 예: "Ver 0.1.1 · Build 20" / 정식이면 "Ver 0.1.1"</summary>
    public static string Label => Build is int n ? $"Ver {Number} · Build {n}" : IsDev ? $"Ver {Full}" : $"Ver {Number}";

    /// <summary>창 제목(작업 표시줄)용. 예: "Ver 0.1.1 (Build 20)"</summary>
    public static string Short => Build is int n ? $"Ver {Number} (Build {n})" : IsDev ? $"Ver {Full}" : $"Ver {Number}";
}
