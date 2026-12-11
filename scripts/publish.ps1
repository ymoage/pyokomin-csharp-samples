# 効果音と読み上げを、Visual Studio 無しで使える形に組む（解説 README.md の「使うだけの人」）。
# .NET の実行環境は含めない（使う人の PC に .NET 10 のデスクトップの実行環境が要る・無ければ起動のときに Windows が案内を出す）。
# 出力: dist\Pyokomin.Sounds・dist\Pyokomin.Speech（フォルダ）と、それぞれの zip。dist は git に入れない。
# 使い方: リポジトリの一番上で  .\scripts\publish.ps1
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
Write-Host "組む場所: $root"
New-Item -ItemType Directory -Force -Path $dist | Out-Null

foreach ($app in @("Sounds", "Speech")) {
    $name = "Pyokomin.$app"
    $project = Join-Path $root "src\$name\$name.csproj"
    $out = Join-Path $dist $name
    $zip = Join-Path $dist "$name.zip"

    # 前に組んだ物は消してから組む（消すのは dist の中の、このアプリのフォルダと zip だけ）
    foreach ($old in @($out, $zip)) {
        if (Test-Path $old) {
            $parent = Split-Path -Parent (Resolve-Path $old).Path
            if ($parent -ne (Resolve-Path $dist).Path) { throw "dist の外は消しません: $old" }
            Remove-Item -Recurse -Force $old
        }
    }

    Write-Host "組んでいます: $name"
    dotnet publish $project -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=false -o $out
    if ($LASTEXITCODE -ne 0) { throw "$name を組めませんでした（終了コード $LASTEXITCODE）" }

    $exe = Join-Path $out "$name.exe"
    if (-not (Test-Path $exe)) { throw "$name.exe ができていません" }
    Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip -Force
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 2)
    Write-Host "できました: $name（zip $size MB）"
}

Write-Host "出力: $dist"
