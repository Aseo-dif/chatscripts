# Сборка ChatScripts: тесты → самодостаточная публикация win-x64 → портативный zip с автообновлением (Velopack).
# Запуск из любой папки:  powershell -NoProfile -ExecutionPolicy Bypass -File build\build.ps1 [-SkipTests] [-Publish]
param(
    [switch]$SkipTests,
    # Выложить версию в GitHub Releases — программы операторов обновятся сами. Перед этим поднимите $version.
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$publishDir = Join-Path $dist 'publish'
$version = '1.3.0'

function Step($text) { Write-Host "`n=== $text ===" -ForegroundColor Magenta }

Step 'Проверка .NET SDK'
$sdks = & dotnet --list-sdks
if (-not ($sdks -match '^10\.')) { throw '.NET 10 SDK не найден. Установите: winget install Microsoft.DotNet.SDK.10' }

if (-not $SkipTests) {
    Step 'Модульные и интеграционные тесты'
    & dotnet test (Join-Path $root 'ChatScripts.sln') -c Release -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Тесты не пройдены — сборка остановлена.' }
}

Step 'Публикация (self-contained, win-x64)'
$portable = Join-Path $dist 'ChatScripts-portable'
# Папку Data портативной версии (шаблоны пользователя) не трогаем никогда: удаляем всё остальное.
if (Test-Path $dist) {
    Get-ChildItem $dist -Force | Where-Object { $_.FullName -ne $portable } | Remove-Item -Recurse -Force
    if (Test-Path $portable) {
        Get-ChildItem $portable -Force | Where-Object { $_.Name -ne 'Data' } | Remove-Item -Recurse -Force
    }
}
& dotnet publish (Join-Path $root 'src\ChatScripts.App\ChatScripts.App.csproj') -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:PublishReadyToRun=true -p:DebugType=embedded -o $publishDir -nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish завершился с ошибкой.' }

Step 'Пакет автообновления (Velopack)'
# Портативный архив и пакеты обновления. С -Publish версия выкладывается в GitHub Releases,
# и программы у операторов сами её скачивают. Установщик (Setup.exe) не распространяем — только портативную версию.
$repoUrl = 'https://github.com/JustMag1c/chatscripts'   # тот же адрес — в UpdateService.RepoUrl
$releases = Join-Path $dist 'releases'
if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
    & dotnet tool install -g vpk --version 1.2.161
    $env:PATH += ";$env:USERPROFILE\.dotnet\tools"
}

$token = $null
if ($Publish) {
    $token = (& gh auth token 2>$null)
    if (-not $token) { throw 'Нет входа в GitHub. Выполните: gh auth login' }
    # Предыдущая версия нужна, чтобы собрать маленький пакет-разницу (delta) вместо полного.
    & vpk download github --repoUrl $repoUrl --token $token -o $releases
}

& vpk pack -u ChatScriptsApp -v $version -p $publishDir -e ChatScripts.exe --packTitle ChatScripts --packAuthors ChatScripts `
    -i (Join-Path $root 'src\ChatScripts.App\Assets\app.ico') -o $releases
if ($LASTEXITCODE -ne 0) { throw 'vpk pack завершился с ошибкой.' }

# Velopack всегда собирает Setup.exe — убираем его и из файлов, и из списка того, что выгружается в релиз.
Remove-Item (Join-Path $releases '*-Setup.exe') -Force -ErrorAction SilentlyContinue
$assetsFile = Join-Path $releases 'assets.win.json'
# Правим текст, а не JSON через ConvertFrom/ConvertTo-Json: в PowerShell 5.1 они портят массив; пишем без BOM.
$assetsJson = [IO.File]::ReadAllText($assetsFile)
$assetsJson = [regex]::Replace($assetsJson, '\{"RelativeFileName":"[^"]*","Type":"Installer"\},?', '')
$assetsJson = $assetsJson -replace ',\]', ']'
[IO.File]::WriteAllText($assetsFile, $assetsJson)

Step 'Портативная версия (тоже с автообновлением)'
# Архив Velopack: ChatScripts.exe + Update.exe + папка current с программой. Данные программа хранит в папке Data
# рядом (вне current), поэтому обновления их не трогают и папку целиком можно переносить на другой компьютер.
$zip = Join-Path $dist "ChatScripts-$version-Portable.zip"
Copy-Item (Join-Path $releases 'ChatScriptsApp-win-Portable.zip') $zip -Force
New-Item -ItemType Directory -Force $portable | Out-Null
Expand-Archive $zip -DestinationPath $portable -Force
Write-Host "Портативный архив: $zip (распакован в $portable, папка Data сохранена)"

if ($Publish) {
    & vpk upload github --repoUrl $repoUrl --token $token -o $releases --publish --releaseName "ChatScripts $version" --tag "v$version"
    if ($LASTEXITCODE -ne 0) { throw 'Публикация в GitHub не удалась.' }
    Write-Host "Опубликовано: $repoUrl/releases/tag/v$version"
}

# Промежуточная папка publish нужна только для сборки пакетов. Убираем её, чтобы случайно не запустить
# вторую копию программы (с данными в %LOCALAPPDATA%), которая перехватит горячие клавиши у портативной.
Remove-Item $publishDir -Recurse -Force

Step 'Готово'
Get-ChildItem $dist -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
