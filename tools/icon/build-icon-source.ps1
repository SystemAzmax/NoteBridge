<#
.SYNOPSIS
    アイコンの元画像（tools\icon\icon-source.png）を描きます。

.DESCRIPTION
    白い背景の中に、トレイアイコンの「同期済み」と同じ青の円を描き、その中に白い「N」を描いた
    1024px の画像を作ります。円の中心は (512, 512)、半径は 440 です。
    この画像から ico を作る手順は docs\BuildGuide.md の「アイコンの作り直し」を参照してください。
    元画像をほかの画像に差し替える場合は、このスクリプトは使いません。

    System.Drawing を使うため、Windows PowerShell 5.1 で実行します。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\icon\build-icon-source.ps1
#>
param(
    # 出力先の画像。省略した場合は tools\icon\icon-source.png
    [string]$OutPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Windows PowerShell 5.1 では param の既定値で $PSScriptRoot を使えないため、ここで決める
if (-not $OutPath) {
    $OutPath = Join-Path $PSScriptRoot 'icon-source.png'
}
# System.Drawing は PowerShell の現在のフォルダーを基準にしないため、フルパスにする
$OutPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutPath)

$size = 1024
$center = 512.0
$radius = 440.0

$bitmap = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.Clear([System.Drawing.Color]::White)

# 円: 上から下へ、少し明るい青からトレイの「同期済み」の青 (#1B7FBF) よりやや濃い青へ
$circle = New-Object System.Drawing.RectangleF ([single]($center - $radius)), ([single]($center - $radius)), ([single](2 * $radius)), ([single](2 * $radius))
$top = [System.Drawing.Color]::FromArgb(255, 0x2B, 0x95, 0xD8)
$bottom = [System.Drawing.Color]::FromArgb(255, 0x15, 0x6C, 0xA6)
$fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush $circle, $top, $bottom, ([System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
$g.FillEllipse($fill, $circle)

# 「N」: 文字の形を作り、見た目の中心が円の中心に来るよう動かす
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$family = New-Object System.Drawing.FontFamily 'Segoe UI'
$path.AddString('N', $family, [int][System.Drawing.FontStyle]::Bold, 600, (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
$bounds = $path.GetBounds()
$matrix = New-Object System.Drawing.Drawing2D.Matrix
$matrix.Translate([single]($center - $bounds.X - $bounds.Width / 2), [single]($center - $bounds.Y - $bounds.Height / 2))
$path.Transform($matrix)
$g.FillPath([System.Drawing.Brushes]::White, $path)

$bitmap.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)

$matrix.Dispose()
$family.Dispose()
$path.Dispose()
$fill.Dispose()
$g.Dispose()
$bitmap.Dispose()
"作成しました: $OutPath"
