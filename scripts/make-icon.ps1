<#
  앱 아이콘 생성. 스타일 3가지 (모두 BOM2Excel 과 같은 보라→파랑 포인트 색):
    aurora : 그라데이션 둥근 사각형 + 흰 둥근 재생 삼각형 + 은은한 원 (기본, 추천)
    orbit  : 그라데이션 원형 + 흰 테두리 링 + 재생 삼각형
    neon   : 짙은 남색 둥근 사각형 + 그라데이션으로 빛나는 재생 삼각형
  결과: src\VidPlay.App\assets\app.ico (16~256px), logo.png (512px)
  사용법: .\scripts\make-icon.ps1 [-Style aurora|orbit|neon]
          .\scripts\make-icon.ps1 -PreviewOut icons.png   (세 가지를 나란히 그린 비교 그림만 만든다)
#>
param(
    [ValidateSet('aurora', 'orbit', 'neon')][string]$Style = 'aurora',
    [string]$PreviewOut = ''
)
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$outDir = Join-Path $root 'src\VidPlay.App\assets'
New-Item -ItemType Directory -Force $outDir | Out-Null

function New-IconBitmap([int]$size, [string]$style = $Style) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [double]$size
    $pad = $s * 0.04
    $rect = New-Object System.Drawing.RectangleF $pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad)
    $r = $rect.Width * 0.24
    $c1 = [System.Drawing.Color]::FromArgb(255, 181, 107, 255)
    $c2 = [System.Drawing.Color]::FromArgb(255, 91, 141, 255)
    $cx = $s / 2; $cy = $s / 2

    # 바탕 모양: orbit 은 원, 나머지는 둥근 사각형
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    if ($style -eq 'orbit') {
        $path.AddEllipse($rect)
    } else {
        $d = $r * 2
        $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
        $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
        $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
        $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
        $path.CloseFigure()
    }

    if ($style -eq 'neon') {
        # 짙은 남색 바탕 + 가장자리 그라데이션 테두리 + 빛나는 삼각형
        $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect,
            ([System.Drawing.Color]::FromArgb(255, 34, 27, 82)), ([System.Drawing.Color]::FromArgb(255, 18, 14, 43)), 90.0
        $g.FillPath($bg, $path)
        $edge = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 45.0
        $g.DrawPath((New-Object System.Drawing.Pen $edge, ($s * 0.022)), $path)
        $tw = $s * 0.27; $th = $s * 0.32; $ox = $s * 0.02
        $tri = @(
            (New-Object System.Drawing.PointF ($cx - $tw * 0.55 + $ox), ($cy - $th * 0.62)),
            (New-Object System.Drawing.PointF ($cx - $tw * 0.55 + $ox), ($cy + $th * 0.62)),
            (New-Object System.Drawing.PointF ($cx + $tw * 0.75 + $ox), $cy))
        $triBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 45.0
        # 빛 번짐: 굵은 반투명 선을 여러 겹
        foreach ($k in 5, 4, 3, 2) {
            $glow = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(22, 160, 120, 255)), ($s * 0.03 * $k)
            $glow.LineJoin = 'Round'; $g.DrawPolygon($glow, $tri)
        }
        $pen = New-Object System.Drawing.Pen $triBrush, ($s * 0.11); $pen.LineJoin = 'Round'
        $g.FillPolygon($triBrush, $tri); $g.DrawPolygon($pen, $tri)
        $g.Dispose()
        return $bmp
    }

    # 그라데이션 배경
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 45.0
    $g.FillPath($br, $path)
    if ($style -eq 'orbit') {
        $ring = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(235, 255, 255, 255)), ($s * 0.035)
        $rr = $s * 0.33
        $g.DrawEllipse($ring, ($cx - $rr), ($cy - $rr), (2 * $rr), (2 * $rr))
    }

    # 위쪽 은은한 광택
    $g.SetClip($path)
    $glossRect = New-Object System.Drawing.RectangleF $rect.X, $rect.Y, $rect.Width, ($rect.Height * 0.55)
    $gloss = New-Object System.Drawing.Drawing2D.LinearGradientBrush $glossRect,
        ([System.Drawing.Color]::FromArgb(70, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
    $g.FillRectangle($gloss, $glossRect)

    # 큰 동심원 (희미하게, aurora 만)
    if ($style -eq 'aurora') {
        $ringPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(38, 255, 255, 255)), ($s * 0.018)
        $rr = $s * 0.34
        $g.DrawEllipse($ringPen, ($cx - $rr), ($cy - $rr), (2 * $rr), (2 * $rr))
    }
    $g.ResetClip()

    # 둥근 재생 삼각형 (그림자 + 본체)
    $tw = $s * 0.26; $th = $s * 0.30
    if ($style -eq 'orbit') { $tw = $s * 0.20; $th = $s * 0.24 }
    $ox = $s * 0.015   # 시각적 중심 보정
    $pts = @(
        (New-Object System.Drawing.PointF ($cx - $tw * 0.55 + $ox), ($cy - $th * 0.62)),
        (New-Object System.Drawing.PointF ($cx - $tw * 0.55 + $ox), ($cy + $th * 0.62)),
        (New-Object System.Drawing.PointF ($cx + $tw * 0.75 + $ox), $cy)
    )
    $round = $s * 0.055
    foreach ($pass in 0, 1) {
        $dy = 0; $col = [System.Drawing.Color]::White
        if ($pass -eq 0) { $dy = $s * 0.018; $col = [System.Drawing.Color]::FromArgb(70, 40, 20, 120) }
        $p = New-Object 'System.Drawing.PointF[]' 3
        for ($i = 0; $i -lt 3; $i++) { $p[$i] = New-Object System.Drawing.PointF $pts[$i].X, ($pts[$i].Y + $dy) }
        $fb = New-Object System.Drawing.SolidBrush $col
        $pen = New-Object System.Drawing.Pen $col, ($round * 2)
        $pen.LineJoin = 'Round'
        $g.FillPolygon($fb, $p)
        $g.DrawPolygon($pen, $p)
    }
    $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

# 비교 그림만 만들기: 세 스타일을 큰 크기(256)와 작업 표시줄 크기(32)로 나란히, 밝은/어두운 바탕 위에
if ($PreviewOut) {
    $styles = 'aurora', 'orbit', 'neon'
    $sheet = New-Object System.Drawing.Bitmap (3 * 320), 560
    $sg = [System.Drawing.Graphics]::FromImage($sheet)
    $sg.SmoothingMode = 'AntiAlias'; $sg.InterpolationMode = 'HighQualityBicubic'; $sg.TextRenderingHint = 'AntiAliasGridFit'
    $sg.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(244, 246, 253))), 0, 0, 960, 380)
    $sg.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(18, 14, 43))), 0, 380, 960, 180)
    $font = New-Object System.Drawing.Font 'Malgun Gothic', 16, ([System.Drawing.FontStyle]::Bold)
    for ($i = 0; $i -lt 3; $i++) {
        $big = New-IconBitmap 1024 $styles[$i]
        $x = $i * 320 + 32
        $sg.DrawImage($big, $x, 30, 256, 256)
        $sg.DrawString(("{0}. {1}" -f ($i + 1), $styles[$i]), $font, [System.Drawing.Brushes]::Black, ($x + 70), 310)
        foreach ($k in 0, 1) {
            $sg.DrawImage($big, ($x + 70 + $k * 70), 430, 32, 32)
            $sg.DrawImage($big, ($x + 70 + $k * 70 + 40), 434, 24, 24)
        }
    }
    $sheet.Save($PreviewOut, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "비교 그림: $PreviewOut"
    return
}

# logo.png (512)
$logo = New-IconBitmap 1024
$small = New-Object System.Drawing.Bitmap 512, 512
$gg = [System.Drawing.Graphics]::FromImage($small); $gg.InterpolationMode = 'HighQualityBicubic'; $gg.DrawImage($logo, 0, 0, 512, 512); $gg.Dispose()
$small.Save((Join-Path $outDir 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)

# app.ico (PNG 압축 항목들)
$sizes = 16, 24, 32, 48, 64, 128, 256
$entries = foreach ($sz in $sizes) {
    $b = New-Object System.Drawing.Bitmap $sz, $sz, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g2 = [System.Drawing.Graphics]::FromImage($b); $g2.InterpolationMode = 'HighQualityBicubic'; $g2.SmoothingMode = 'AntiAlias'
    $g2.DrawImage($logo, 0, 0, $sz, $sz); $g2.Dispose()
    [pscustomobject]@{ Size = $sz; Bytes = (Get-PngBytes $b) }
}
$fs = [System.IO.File]::Create((Join-Path $outDir 'app.ico'))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $w = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $bw.Write([byte]$w); $bw.Write([byte]$w); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$e.Bytes.Length); $bw.Write([uint32]$offset)
    $offset += $e.Bytes.Length
}
foreach ($e in $entries) { $bw.Write($e.Bytes) }
$bw.Close(); $fs.Close()
Write-Host "아이콘 생성 완료: $outDir"
