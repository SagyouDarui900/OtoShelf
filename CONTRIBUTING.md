# Contributing

OtoShelf への貢献についての案内です。

## ビルドとテスト

ビルドには .NET 8 SDK が必要です。

```powershell
dotnet build .\OtoShelf.csproj
dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release
```

実素材を使うテストは、音素DB形式JSONのパスを環境変数 `ONSO_REAL_NATIVE_JSON` に設定した場合にのみ実行されます。

```powershell
dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release --filter Category=RealAudio
```

## Issue

- バグの報告は、バグ報告テンプレートを使ってください。再現手順と環境（OtoShelfのバージョン、Windowsの版数、音源の形式）を書いてください。ログ（`%LOCALAPPDATA%\OtoShelf\logs\`）があれば添付してください。
- 機能の要望は、要望テンプレートを使ってください。要望の内容と用途、検討した代替案を書いてください。
- 報告の際は、個人の音源ファイルやプロジェクトファイルそのものは添付しないでください。再現に必要な情報は、形式、長さ、操作手順などの説明で示してください。

## Pull Request

- 変更の範囲を絞り、目的と変更内容を説明してください。関係のない変更は分けてください。
- 提出前に `dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release` が合格することを確認してください。
- 挙動が変わる変更では、変更前と変更後の違いを説明してください。画面や操作に影響する場合は、その旨を書いてください。
- ドキュメントの変更もPull Requestで受け付けます。実装と食い違う記述を見つけた場合は、該当箇所を示してください。

## コーディング

- 既存のコードのスタイルに合わせてください。命名、書式、コメントの書き方は、変更するファイルの既存の書き方に従ってください。
- UIスレッドで重い処理を行わないでください。ファイル入出力や音声解析は非同期処理とし、キャンセルの扱いを既存の実装に合わせてください。
- 例外は、利用者へ表示する文面とログへの記録を分けて扱ってください。未処理例外はログに記録されます。
