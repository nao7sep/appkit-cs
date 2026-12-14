# appkit-cs

[English](README.md)

デスクトップおよび CLI アプリケーション向けの .NET 10 / Avalonia 12 共通基盤ライブラリーです。ヘッドレスなドメインロジックや昇格ヘルパー、CLI ツールが Avalonia に依存しないよう、`AppKit.Core` と `AppKit.Avalonia` の 2 つのアセンブリーに分離しています。

> **内部共通基盤：** このリポジトリは、汎用的なサードパーティー向けフレームワークではなく、Yoshinao Inoguchi 自身のデスクトップおよび CLI アプリケーション向けに MIT ライセンスで透明性と再現可能なビルドのために公開している内部共通 .NET 10 / Avalonia 基盤です。バージョン間の後方互換性や安定性保証、外部向けロードマップはなく、利用側アプリケーションと合わせて `main` 上で直接更新します。

## アセンブリー構成

| プロジェクト | 依存関係 | 主な内容 |
| --- | --- | --- |
| `src/AppKit.Core` | 純粋な .NET 10（外部 NuGet・UI 依存なし） | 暗号論的 NanoId（`IdGenerator`）、10 言語対応 i18n（`Languages`, `ComputerLanguages`, `LanguageOption`, `Plural`, `Catalogue`, `Message`, `QuotedValue`, `Translator`, `Localizer`）、JSONL セッションログと診断（`SessionLogger`, `SessionLoggerOptions`, `IAppLogger`, `ILogSink`, `LogLevel`, `TextWriterLogSink`, `StartupLogHold`, `CredentialMask`, `ErrorDiagnostic`）、ストレージ基盤（`StorageRoot`, `AtomicFile`, `FileHeader`, `FileFormat`, `NewerFormatException`, `UnreadableStoreException`, `TimestampConventions`, `UtcMillisDateTimeOffsetConverter`）、Unicode テキスト整形・書記素単位の省略（`TextCleanup`）、クロスプラットフォームのファイルマネージャー起動（`ExternalLaunch`） |
| `src/AppKit.Avalonia` | Avalonia 12.1.6（`Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`）, SkiaSharp 4.156.0 + `AppKit.Core` | 最小限の Fluent 基準スタイルと線画アイコン（`AppKitStyles`, `ThemeResources`）、`ResultBanner`、macOS IME・絵文字ピッカー対策（`ComposingTextBox`, `MacOsTextInputMethodClient`, `BackgroundTextInput`）、動的再翻訳アタッチドプロパティー（`Localized`）、モーダルダイアログ（`DialogBase`, `ConfirmDialog`, `NoticeDialog`, `MessageDialog`, `AboutDialog`, `ShortcutsDialog`）、macOS プラットフォーム連携（`MacMenuBar`, `SessionEnd`, `MacDisplayWake`, `AppKitLanguageAlign`）、ウインドウ制御（`AppTheme`, `UiFont`, `WindowMetrics`, `WindowPlacement`, `WindowActivation`, `CloseWindowShortcut`, `SplitterKeyboard`） |

## 隣接チェックアウトからの利用

利用側リポジトリの隣に `appkit-cs`（`main`）をクローンし、`<ProjectReference>` で `AppKit.Core` および必要な場合は `AppKit.Avalonia` を参照します。

```xml
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Core\AppKit.Core.csproj" />
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Avalonia\AppKit.Avalonia.csproj" />
```

## 開発

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) が必要です。

```bash
dotnet build
dotnet test
```

変更履歴は [CHANGELOG.md](CHANGELOG.md)（英語）をご覧ください。

## License

[MIT License](LICENSE) © 2026 Yoshinao Inoguchi

## Links

- **Repository:** [nao7sep/appkit-cs](https://github.com/nao7sep/appkit-cs)
- **Developer:** Yoshinao Inoguchi
- **Email:** [yoshinao@inoguchi.com](mailto:yoshinao@inoguchi.com)
- **X:** [@nao7sep](https://x.com/nao7sep)
