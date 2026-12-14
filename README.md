# appkit-cs

[日本語](README.ja.md)

Shared .NET 10 and Avalonia 12 foundation for desktop and CLI applications, split into two runtime-isolated assemblies (`AppKit.Core` and `AppKit.Avalonia`) so headless domain logic, elevated helpers, and CLI tools never pull in Avalonia.

> **Internal shared foundation:** This repository is Yoshinao Inoguchi's personal internal shared .NET 10 / Avalonia foundation for his own desktop and CLI applications, published openly under the MIT License for transparency and reproducible builds rather than as a general-purpose third-party framework. It carries no backwards-compatibility promise, stability guarantee across updates, or external feature roadmap—changes are made directly on `main` alongside the consuming applications.

## Assemblies

| Project | Dependencies | Contents |
| --- | --- | --- |
| `src/AppKit.Core` | Pure .NET 10 (zero third-party NuGet or UI dependencies) | Cryptographic NanoId (`IdGenerator`), 10-language i18n (`Languages`, `ComputerLanguages`, `LanguageOption`, `Plural`, `Catalogue`, `Message`, `QuotedValue`, `Translator`, `Localizer`), JSONL session logging & diagnostics (`SessionLogger`, `SessionLoggerOptions`, `IAppLogger`, `ILogSink`, `LogLevel`, `TextWriterLogSink`, `StartupLogHold`, `CredentialMask`, `ErrorDiagnostic`), storage primitives (`StorageRoot`, `AtomicFile`, `FileHeader`, `FileFormat`, `NewerFormatException`, `UnreadableStoreException`, `TimestampConventions`, `UtcMillisDateTimeOffsetConverter`), Unicode text cleanup & grapheme truncation (`TextCleanup`), cross-platform file-manager reveal (`ExternalLaunch`) |
| `src/AppKit.Avalonia` | Avalonia 12.1.6 (`Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`), SkiaSharp 4.156.0 + `AppKit.Core` | Minimal Fluent baseline styles & stroke-based icons (`AppKitStyles`, `ThemeResources`), `ResultBanner`, macOS IME & Emoji picker fixes (`ComposingTextBox`, `MacOsTextInputMethodClient`, `BackgroundTextInput`), live-retranslating attached properties (`Localized`), modal dialogs (`DialogBase`, `ConfirmDialog`, `NoticeDialog`, `MessageDialog`, `AboutDialog`, `ShortcutsDialog`), macOS platform interop (`MacMenuBar`, `SessionEnd`, `MacDisplayWake`, `AppKitLanguageAlign`), and windowing (`AppTheme`, `UiFont`, `WindowMetrics`, `WindowPlacement`, `WindowActivation`, `CloseWindowShortcut`, `SplitterKeyboard`) |

## Consuming as a sibling checkout

Clone `appkit-cs` beside a consuming repository tracking `main` and reference `AppKit.Core` and/or `AppKit.Avalonia` via `<ProjectReference>`:

```xml
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Core\AppKit.Core.csproj" />
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Avalonia\AppKit.Avalonia.csproj" />
```

## Development

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
dotnet build
dotnet test
```

See [CHANGELOG.md](CHANGELOG.md) for release history.

## License

[MIT License](LICENSE) © 2026 Yoshinao Inoguchi

## Links

- **Repository:** [nao7sep/appkit-cs](https://github.com/nao7sep/appkit-cs)
- **Developer:** Yoshinao Inoguchi
- **Email:** [yoshinao@inoguchi.com](mailto:yoshinao@inoguchi.com)
- **X:** [@nao7sep](https://x.com/nao7sep)
