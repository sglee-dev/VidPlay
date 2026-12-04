using Avalonia.Platform.Storage;

namespace VidPlay.App;

/// <summary>
/// URL 리스트와 플레이리스트가 함께 쓰는 '파일로 저장 · 파일에서 불러오기' 창.
/// 저장 형식(텍스트 · 엑셀 · 즐겨찾기 HTML · CSV · JSON)과 불러올 파일 종류를 한 곳에서 정한다.
/// </summary>
internal static class ListFilePicker
{
    private static readonly FilePickerFileType[] SaveTypes =
    {
        new("텍스트 (한 줄에 주소 하나)") { Patterns = new[] { "*.txt" } },
        new("엑셀") { Patterns = new[] { "*.xlsx" } },
        new("즐겨찾기 HTML (브라우저로 가져오기)") { Patterns = new[] { "*.html" } },
        new("CSV") { Patterns = new[] { "*.csv" } },
        new("JSON") { Patterns = new[] { "*.json" } },
    };

    private static readonly FilePickerFileType[] OpenTypes =
    {
        new("주소가 든 파일") { Patterns = new[] { "*.txt", "*.xlsx", "*.xls", "*.csv", "*.tsv", "*.html", "*.htm", "*.json", "*.url", "*.md", "*.docx", "*.pptx", "*.pdf" } },
        new("모든 파일") { Patterns = new[] { "*" } },
    };

    /// <summary>저장할 파일 경로를 고른다 (확장자를 안 적으면 .txt). 취소하면 null.</summary>
    public static async Task<string?> PickSaveAsync(IStorageProvider sp, string title, string baseName)
    {
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = $"{baseName} {DateTime.Now:yyyy-MM-dd}",
            DefaultExtension = "txt",
            ShowOverwritePrompt = true,
            FileTypeChoices = SaveTypes,
        });
        var path = file?.TryGetLocalPath();
        if (path != null && string.IsNullOrEmpty(Path.GetExtension(path))) path += ".txt";
        return path;
    }

    /// <summary>불러올 파일들을 고른다 (여러 개 가능). 취소하면 빈 목록.</summary>
    public static async Task<List<string>> PickOpenAsync(IStorageProvider sp, string title)
    {
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = OpenTypes,
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }
}
