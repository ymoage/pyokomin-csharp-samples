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

# 組んだ物に、組んだ PC の道が残っていないかを見る（残っていれば zip を作らずに止める）。
# - .pdb（デバッグの情報）は作らない設定で組むので、1つでもあれば止める
# - どの exe・dll にも、このリポジトリの道・利用者のフォルダの道・「-private」が無いこと
# - この見本の部品（Pyokomin.*.dll）には、ドライブの文字で始まる道（X:\…）が1つも無いこと。
#   .NET の起動の部品（<アプリ>.exe）と Windows の部品（Microsoft.*・WinRT.*）は Microsoft が組んだ物で、
#   その組んだ所の道が入っているため、ドライブの文字の道は見ない（上の3つは見る）
function Assert-NoLocalPaths([string]$folder) {
    $pdb = Get-ChildItem -Path $folder -Recurse -Filter *.pdb
    if ($pdb) { throw "デバッグの情報（.pdb）が残っています: $($pdb.Name -join ', ')" }
    $words = @($root, $env:USERPROFILE, '-private') | Where-Object { $_ }
    foreach ($file in Get-ChildItem -Path $folder -Recurse -File | Where-Object { $_.Extension -in '.dll', '.exe' }) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $text = [Text.Encoding]::ASCII.GetString($bytes) + "`n" + [Text.Encoding]::Unicode.GetString($bytes)
        foreach ($word in $words) {
            if ($text.IndexOf($word, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$($file.Name) に、組んだ PC の道か名前が残っています" }
        }
        if ($file.Name -like 'Pyokomin.*.dll' -and $text -match '[A-Za-z]:\\') { throw "$($file.Name) に、ドライブの文字で始まる道が残っています" }
    }
}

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
    # デバッグの情報（.pdb）を作らない: 作ると、pdb と dll に組んだ PC の道が入る（配る zip に載せない）
    dotnet publish $project -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false -o $out
    if ($LASTEXITCODE -ne 0) { throw "$name を組めませんでした（終了コード $LASTEXITCODE）" }

    $exe = Join-Path $out "$name.exe"
    if (-not (Test-Path $exe)) { throw "$name.exe ができていません" }
    Assert-NoLocalPaths $out
    Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip -Force
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 2)
    Write-Host "できました: $name（zip $size MB）"
}

Write-Host "出力: $dist"
