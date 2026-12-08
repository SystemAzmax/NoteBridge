#!/usr/bin/env bash
#
# ThirdPartyNotices.txt を、NuGet パッケージ付属のライセンスファイルなどから作成する。
# NuGet パッケージや .NET のランタイムを更新したら、下のバージョンを書き換えてから実行する
# （詳しくは docs/BuildGuide.md の「ライセンス表示の更新」を参照）。
#
# 使い方（Git Bash で、リポジトリのフォルダーから実行する）:
#   bash tools/notices/build-notices.sh [出力先] [ライセンスファイルのフォルダー]
# 出力先の既定は src/NoteBridge.App/ThirdPartyNotices.txt。
# ライセンスファイルのフォルダーの既定は tools/notices/licenses
# （パッケージにライセンスファイルが無いソフトウェアの LICENSE を置く）。
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
# アプリのプロジェクトのフォルダー（リポジトリのフォルダーからの相対パス）
APP_DIR="src/NoteBridge.App"
OUT="${1:-$SCRIPT_DIR/../../$APP_DIR/ThirdPartyNotices.txt}"
DL="${2:-$SCRIPT_DIR/licenses}"
P="$(cygpath -u "$USERPROFILE")/.nuget/packages"

# 改行を LF にそろえ、末尾に改行を付けて出力する
emit_file() {
  tr -d '\r' < "$1"
  printf '\n'
}

section() {
  printf '\n\n================================================================================\n'
  printf '%s\n' "$1"
  printf '================================================================================\n\n'
}

{
  printf '\xEF\xBB\xBF'
  cat <<'EOF'
メモブリッジ サードパーティ ソフトウェアのライセンス情報
================================================================================

メモブリッジは、次のソフトウェアを使用しています。
各ソフトウェアの著作権表示とライセンスを、原文のまま記載します。

  1. MailKit 5.0.0 - MIT License
  2. MimeKit (MimeKit.Core 5.0.0) - MIT License
  3. AngleSharp 1.11.1 - MIT License
  4. Microsoft.Data.Sqlite 10.0.15 - MIT License
  5. SQLitePCLRaw 2.1.13 - Apache License 2.0
  6. SQLite - Public Domain
  7. Serilog (Serilog 4.4.2、Serilog.Extensions.Logging 10.0.0、
     Serilog.Sinks.File 8.0.0) - Apache License 2.0
  8. H.NotifyIcon (H.NotifyIcon 2.4.1、H.NotifyIcon.WinUI 2.4.1、
     H.GeneratedIcons.System.Drawing 2.4.1) - MIT License
  9. .NET のライブラリ (Microsoft.Extensions.DependencyInjection 10.0.0、
     Microsoft.Extensions.DependencyInjection.Abstractions 10.0.15、
     Microsoft.Extensions.Logging 10.0.0、Microsoft.Extensions.Logging.Abstractions 10.0.15、
     Microsoft.Extensions.Options 10.0.0、Microsoft.Extensions.Primitives 10.0.0、
     Microsoft.Win32.SystemEvents 10.0.0、System.Drawing.Common 10.0.0、
     System.Numerics.Tensors 9.0.0) - MIT License
 10. .NET 10（.NET ランタイム 10.0.13。ストア版に同梱）- MIT License
 11. Microsoft Edge WebView2 SDK 1.0.3719.77 - BSD 3-Clause 形式のライセンス
 12. Windows App SDK 2.7.0（WinUI などの部品）- Microsoft ソフトウェア ライセンス条項
 13. Windows ML (Microsoft.Windows.AI.MachineLearning 2.5.96) - Microsoft ソフトウェア ライセンス条項
 14. Windows SDK の .NET 向けプロジェクション (Microsoft.Windows.SDK.NET.Ref 10.0.19041.57)
     - Microsoft ソフトウェア ライセンス条項

付録として、.NET のライブラリ、Microsoft Edge WebView2 SDK、Windows App SDK、
Windows ML、.NET のランタイムに含まれるサードパーティのソフトウェアの表示を、
各ソフトウェアに付属のファイルから原文のまま記載します。

  付録 A. .NET のライブラリ (dotnet/runtime) - THIRD-PARTY-NOTICES.TXT
  付録 B. .NET のライブラリ (System.Drawing.Common) - THIRD-PARTY-NOTICES.TXT
  付録 C. Microsoft Edge WebView2 SDK - NOTICE.txt
  付録 D. Windows App SDK - NOTICE.txt
  付録 E. Windows ML - ThirdPartyNotices.txt
  付録 F. .NET のランタイム - THIRD-PARTY-NOTICES.TXT
EOF

  # パッケージにライセンスファイルが無いものは、リポジトリの LICENSE を tools/notices/licenses に置いている
  section "1. MailKit 5.0.0 - MIT License"
  emit_file "$DL/mailkit-LICENSE.txt"

  section "2. MimeKit (MimeKit.Core 5.0.0) - MIT License"
  emit_file "$DL/mimekit-LICENSE.txt"

  section "3. AngleSharp 1.11.1 - MIT License"
  emit_file "$DL/anglesharp-LICENSE.txt"

  section "4. Microsoft.Data.Sqlite 10.0.15 - MIT License"
  emit_file "$DL/efcore-LICENSE.txt"

  section "5. SQLitePCLRaw 2.1.13 - Apache License 2.0"
  printf 'Copyright 2014-2024 SourceGear, LLC\n'
  emit_file "$DL/sqlitepclraw-LICENSE.TXT"

  section "6. SQLite - Public Domain"
  cat <<'EOF'
SQLite is in the Public Domain.
https://www.sqlite.org/copyright.html
EOF

  # 3 つのパッケージのライセンスは、同じ Apache License 2.0
  section "7. Serilog (Serilog 4.4.2, Serilog.Extensions.Logging 10.0.0, Serilog.Sinks.File 8.0.0) - Apache License 2.0"
  printf 'Copyright © Serilog Contributors\n\n'
  emit_file "$DL/serilog-LICENSE.txt"

  section "8. H.NotifyIcon (H.NotifyIcon 2.4.1, H.NotifyIcon.WinUI 2.4.1, H.GeneratedIcons.System.Drawing 2.4.1) - MIT License"
  emit_file "$DL/h.notifyicon-LICENSE.txt"

  # どれも .NET Foundation の MIT License（同じ文）
  section "9. .NET Libraries (Microsoft.Extensions.*, Microsoft.Win32.SystemEvents, System.Drawing.Common, System.Numerics.Tensors) - MIT License"
  emit_file "$P/system.drawing.common/10.0.0/LICENSE.TXT"

  # ストア版は .NET のランタイムを同梱する (自己完結型)。バージョンは、発行したフォルダーの NoteBridge.deps.json の
  # runtimepack.Microsoft.NETCore.App.Runtime.win-x64 で確かめる
  section "10. .NET 10 (.NET Runtime 10.0.13) - MIT License"
  emit_file "$P/microsoft.netcore.app.runtime.win-x64/10.0.13/LICENSE.TXT"

  section "11. Microsoft Edge WebView2 SDK 1.0.3719.77 - BSD 3-Clause style license"
  emit_file "$P/microsoft.web.webview2/1.0.3719.77/LICENSE.txt"

  section "12. Windows App SDK 2.7.0 - Microsoft Software License Terms"
  cat <<'EOF'
Copyright (c) Microsoft Corporation. All rights reserved.
Redistributed under the Microsoft Software License Terms for Microsoft Windows App SDK.
Third-party notices for the Windows App SDK are included in Appendix D.
EOF

  section "13. Windows ML (Microsoft.Windows.AI.MachineLearning 2.5.96) - Microsoft Software License Terms"
  cat <<'EOF'
Copyright (c) Microsoft Corporation. All rights reserved.
Redistributed under the Microsoft Software License Terms for Microsoft Windows ML Runtime.
Third-party notices for Windows ML (including ONNX Runtime) are included in Appendix E.
EOF

  # 見出しのバージョンは、src/NoteBridge.App/obj/project.assets.json の Microsoft.Windows.SDK.NET.Ref で確かめる
  section "14. Windows SDK .NET Projection (Microsoft.Windows.SDK.NET.Ref 10.0.19041.57) - Microsoft Software License Terms"
  cat <<'EOF'
Copyright (c) Microsoft Corporation. All rights reserved.
Redistributed under the Microsoft Software License Terms for the Windows SDK.
https://aka.ms/WinSDKLicenseURL
EOF

  section "付録 A. .NET Libraries (dotnet/runtime) - THIRD-PARTY-NOTICES.TXT"
  emit_file "$P/microsoft.extensions.logging/10.0.0/THIRD-PARTY-NOTICES.TXT"

  section "付録 B. .NET Libraries (System.Drawing.Common) - THIRD-PARTY-NOTICES.TXT"
  emit_file "$P/system.drawing.common/10.0.0/THIRD-PARTY-NOTICES.TXT"

  section "付録 C. Microsoft Edge WebView2 SDK - NOTICE.txt"
  emit_file "$P/microsoft.web.webview2/1.0.3719.77/NOTICE.txt"

  section "付録 D. Windows App SDK - NOTICE.txt"
  # 部品のうち Base の NOTICE.txt が SDK 全体の表示（WinUI の NOTICE.txt の内容も含む）
  emit_file "$P/microsoft.windowsappsdk.base/2.7.0/NOTICE.txt"

  section "付録 E. Windows ML - ThirdPartyNotices.txt"
  emit_file "$P/microsoft.windows.ai.machinelearning/2.5.96/ThirdPartyNotices.txt"

  section "付録 F. .NET Runtime - THIRD-PARTY-NOTICES.TXT"
  emit_file "$P/microsoft.netcore.app.runtime.win-x64/10.0.13/THIRD-PARTY-NOTICES.TXT"
} | sed 's/$/\r/' > "$OUT"  # Windows で開くファイルのため、改行を CRLF にして書き出す
