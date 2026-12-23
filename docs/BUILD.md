# Збірка з вихідного коду / Building from source

[🇺🇦 Українською](#-українською) · [🇬🇧 English](#-english)

---

## 🇺🇦 Українською

### Що потрібно

- Windows 10/11 x64
- .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`
- За бажанням — Visual Studio 2026 або Rider: відкрийте `ChatScripts.sln`

### Однією командою

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1
```

Скрипт запускає модульні й інтеграційні тести → `dotnet publish` (self-contained, win-x64, ReadyToRun) → пакет Velopack
(`vpk` встановлюється сам). Результат — портативний архів `dist\ChatScripts-<версія>-Portable.zip` з автооновленням,
розпакований у `dist\ChatScripts-portable`. Інсталятор (Setup.exe) свідомо не поширюється: скрипт видаляє його з пакета
й зі списку файлів випуску. Папка `dist\ChatScripts-portable\Data` (шаблони) ніколи не видаляється. `-SkipTests` — без тестів.

### Випуск оновлення

1. Підніміть версію в `build\build.ps1` (`$version`) і `Directory.Build.props` (`<Version>`).
2. Один раз: `gh auth login` (акаунт, якому належить репозиторій).
3. `powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 -Publish`

Скрипт завантажить попередню версію з GitHub Releases, збере пакет-різницю й опублікує випуск `vX.Y.Z`. Програми перевіряють
оновлення через 30 с після запуску й кожні 4 години, завантажують їх у фоні й показують кнопку «Оновити до …»; без натискання
оновлення встановиться під час наступного запуску. Адреса репозиторію — у `UpdateService.RepoUrl` і в `build.ps1` (`$repoUrl`).

Файли експорту шаблонів (JSON) сумісні між версіями: нова версія читає файли старих, стара пропускає невідомі їй поля.
База даних під час оновлення переводиться на нову схему автоматично (міграції), перед цим робиться резервна копія.

### Вручну

```powershell
dotnet build ChatScripts.sln -c Release      # платформа рішення — x64
dotnet test  ChatScripts.sln -c Release      # інтеграційні тести тимчасово змінюють буфер обміну й повертають його
dotnet publish src\ChatScripts.App\ChatScripts.App.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o dist\publish
```

### Наскрізні тести (справжні браузери й натискання)

```powershell
tests\ChatScripts.E2E\bin\x64\Release\net10.0-windows\win-x64\ChatScripts.E2E.exe run src\ChatScripts.App\bin\x64\Release\net10.0-windows\win-x64\ChatScripts.exe
```

Близько 2 хвилин: стенд запускає ChatScripts з тимчасовою папкою даних, відкриває Chrome і Edge, натискає гарячі клавіші через
`SendInput` і читає текст поля. **Не торкайтеся клавіатури й миші під час прогону.**
`webview <exe>` — перевірка простого редактора й кнопки встановлення WebView2; `shot <exe> <префікс> [Lavender|Light|Dark]` — скриншоти.

### Параметри запуску

| Параметр | Призначення |
|---|---|
| `--minimized` | Запуск одразу в трей |
| `--autostart` | Так запускає автозавантаження Windows |
| `--data-dir <шлях>` | Окрема папка даних (тести, кілька профілів) |
| `CHATSCRIPTS_DATA_DIR` | Те саме через змінну середовища |

### Мова інтерфейсу

Тексти — у `src\ChatScripts.App\Localization\Strings.resx`. Щоб додати мову, скопіюйте файл у `Strings.<код>.resx`,
перекладіть значення й укажіть мову в налаштуванні `Language`.

---

## 🇬🇧 English

### Requirements

- Windows 10/11 x64
- .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`
- Optionally Visual Studio 2026 or Rider: open `ChatScripts.sln`

### One command

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1
```

Runs unit and integration tests → `dotnet publish` (self-contained, win-x64, ReadyToRun) → Velopack package (`vpk` is installed
automatically). Output: the portable, auto-updating `dist\ChatScripts-<version>-Portable.zip`, also extracted to
`dist\ChatScripts-portable`. No installer is distributed: the script removes Setup.exe from the package and the release
asset list. `dist\ChatScripts-portable\Data` (templates) is never deleted. `-SkipTests` skips the tests.

### Publishing an update

1. Bump the version in `build\build.ps1` (`$version`) and `Directory.Build.props` (`<Version>`).
2. Once: `gh auth login` with the account that owns the repository.
3. `powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 -Publish`

The script downloads the previous release, builds a delta package and publishes release `vX.Y.Z`. The app checks for
updates 30 s after start and every 4 hours, downloads them in the background and shows an “update” button; otherwise the
update is applied on next start. The repository URL lives in `UpdateService.RepoUrl` and `build.ps1` (`$repoUrl`).

Template export files (JSON) are compatible across versions. The database schema is migrated automatically, with a backup first.

### Manually

```powershell
dotnet build ChatScripts.sln -c Release
dotnet test  ChatScripts.sln -c Release      # integration tests temporarily use the clipboard and restore it
dotnet publish src\ChatScripts.App\ChatScripts.App.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o dist\publish
```

### End-to-end tests (real browsers and key presses)

```powershell
tests\ChatScripts.E2E\bin\x64\Release\net10.0-windows\win-x64\ChatScripts.E2E.exe run src\ChatScripts.App\bin\x64\Release\net10.0-windows\win-x64\ChatScripts.exe
```

About 2 minutes: starts ChatScripts with a temporary data folder, opens Chrome and Edge, presses hotkeys via `SendInput`
and reads the actual field text. **Don’t touch the keyboard or mouse while it runs.**

### Command-line options

| Option | Purpose |
|---|---|
| `--minimized` | Start in the tray |
| `--autostart` | Used by Windows autostart |
| `--data-dir <path>` | Separate data folder (tests, multiple profiles) |
| `CHATSCRIPTS_DATA_DIR` | Same via environment variable |
