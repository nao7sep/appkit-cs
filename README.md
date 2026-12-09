# appkit-cs

Shared .NET 10 and Avalonia 12 foundation for desktop and CLI applications, split into two runtime-isolated assemblies so headless domain logic, elevated helpers, and CLI tools never pull in Avalonia.

## Assemblies

| Project | Dependencies | Contents |
| --- | --- | --- |
| `src/AppKit.Core` | Pure .NET 10 (zero third-party NuGet or UI dependencies) | Cryptographic NanoId (`IdGenerator`), 10-language i18n (`Languages`, `ComputerLanguages`, `LanguageOption`, `Plural`, `Catalogue`, `Message`, `QuotedValue`, `Translator`, `Localizer`), JSONL session logging (`SessionLogger`, `IAppLogger`, `StartupLogHold`, `CredentialMask`, `ErrorDiagnostic`), storage primitives (`StorageRoot`, `AtomicFile`, `FileHeader`, `TimestampConventions`), Unicode text cleanup & grapheme truncation (`TextCleanup`), cross-platform file-manager reveal (`ExternalLaunch`) |
| `src/AppKit.Avalonia` | Avalonia 12.1.6 (`FluentTheme`, `Inter`, `SkiaSharp`, `HarfBuzzSharp`) + `AppKit.Core` | Minimal Fluent baseline styles & icons (`AppKitStyles`), `ResultBanner`, macOS IME & Emoji picker fixes (`ComposingTextBox`, `MacOsTextInputMethodClient`, `BackgroundTextInput`), live-retranslating attached properties (`Localized`), modal dialogs (`DialogBase`, `ConfirmDialog`, `NoticeDialog`, `MessageDialog`, `AboutDialog`, `ShortcutsDialog`), macOS platform interop (`ObjC`, `MacMenuBar`, `SessionEnd`, `MacDisplayWake`, `AppKitLanguageAlign`), and windowing (`AppTheme`, `UiFont`, `WindowMetrics`, `WindowPlacement`, `WindowActivation`, `SplitterKeyboard`) |

## Consuming as a sibling checkout

Clone `appkit-cs` beside a consuming repository and reference `AppKit.Core` and/or `AppKit.Avalonia` via `<ProjectReference>`:

```xml
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Core\AppKit.Core.csproj" />
<ProjectReference Include="..\..\..\appkit-cs\src\AppKit.Avalonia\AppKit.Avalonia.csproj" />
```

## Development

```bash
dotnet build
dotnet test
```

## License

[MIT](./LICENSE) © 2026 Yoshinao Inoguchi
