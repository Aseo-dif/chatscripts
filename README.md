<div align="center">

# 💬 ChatScripts

**Готові тексти для операторів чатів — за одним натисканням клавіш.**<br>
**Ready-made replies for chat operators — with a single hotkey.**

[![Завантажити / Download](https://img.shields.io/github/v/release/JustMag1c/chatscripts?label=%D0%97%D0%B0%D0%B2%D0%B0%D0%BD%D1%82%D0%B0%D0%B6%D0%B8%D1%82%D0%B8%20%2F%20Download&style=for-the-badge&color=7C5CD6)](https://github.com/JustMag1c/chatscripts/releases/latest)

![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-WPF-239120?logo=csharp&logoColor=white)
![Portable](https://img.shields.io/badge/портативна%20%2F%20portable-без%20встановлення-7C5CD6)

[🇺🇦 Українською](#-українською) · [🇬🇧 English](#-english)

<img src="docs/screenshots/main-light.png" alt="ChatScripts — головне вікно" width="820">

</div>

---

## 🇺🇦 Українською

ChatScripts — програма для Windows, яка вставляє заготовлені тексти в будь-яке поле введення: чат на сайті, CRM,
пошту, месенджер. Поставте курсор у поле, натисніть своє сполучення клавіш (наприклад, `Ctrl+Shift+1`) — і текст
з’явиться там, де стояв курсор. **Повідомлення ніколи не надсилається саме**: ви завжди можете перевірити й доповнити
його перед відправкою.

### Можливості

- ⌨️ **Глобальні гарячі клавіші** для кожного шаблону — працюють у браузері й будь-якій програмі, навіть коли
  ChatScripts згорнуто в трей. Програма одразу перевіряє, чи не зайняте сполучення Windows, браузером або іншим шаблоном.
- 🔎 **Швидкий пошук** — `Ctrl+Shift+Space`: введіть кілька літер, `Enter` — і шаблон вставлено. Праворуч — повний текст
  вибраного шаблону, `Ctrl+1…9` — вставити за номером, зірочкою ☆ найчастіші шаблони закріплюються вгорі.
- ✍️ **Редактор тексту з VS Code**: пошук і заміна, підказки змінних, підсвічування, кілька курсорів.
- **Оформлення** — жирний, курсив, підкреслений, закреслений, моноширинний. Зберігається в чатах на сайтах, CRM і пошті;
  у прості поля вставляється звичайний текст.
- 😊 **Кольорові емодзі** з вибором: нещодавні, популярні в переписці, усі групи.
- 🔀 **Варіанти тексту**: кілька формулювань в одному шаблоні (розділювач `{варіант}`) вставляються по черзі —
  відповіді не повторюються слово в слово.
- 🧷 **Шаблон у шаблоні**: `{шаблон:Підпис}` підставляє текст іншого шаблону — змінили підпис один раз, і він оновився всюди.
- 📝 **Перевірка орфографії** в редакторі: помилки підкреслюються, правий клік — варіанти виправлення. Словники Windows
  (українська, англійська, польська), нічого не завантажується.
- 🧩 **Змінні**: `{привітання}` (ранок / день / вечір за годинником), `{дата}`, `{час}`, `{?Ім’я}` — віконце для введення
  імені клієнта перед вставкою, `{курсор}` — куди стане курсор після вставлення.
- 📁 **Категорії** з перетягуванням, сортування «найчастіші вгорі», лічильник використань.
- 📋 **Буфер обміну не страждає**: після вставлення повертається те, що ви копіювали раніше (текст, картинки, файли).
  Тексти шаблонів не потрапляють в історію буфера Windows (`Win+V`).
- 🔄 **Автооновлення**: нові версії завантажуються у фоні (зазвичай сотні КБ) і встановлюються однією кнопкою.
- 💾 **Резервні копії** щодня, імпорт і експорт шаблонів у JSON, світла, темна й фіолетова теми.
- 📖 **Вбудована інструкція** — кнопка «Інструкція» в головному вікні.

### Встановлення

1. Завантажте **`ChatScriptsApp-win-Portable.zip`** зі сторінки [останнього випуску](https://github.com/JustMag1c/chatscripts/releases/latest).
2. **Розпакуйте** архів (правий клік → «Видобути все…») у будь-яку папку, наприклад `Документи\ChatScripts`.
3. Запустіть `ChatScripts.exe`. Права адміністратора не потрібні, .NET окремо встановлювати не треба.

Шаблони й налаштування зберігаються в папці `Data` поруч із програмою — усю папку можна переносити на інший комп’ютер.
Оновлення приходять самі: коли нова версія готова, вгорі вікна з’являється кнопка «Оновити до …».

> Windows SmartScreen може попередити про невідомого видавця (у програми немає платного цифрового підпису).
> Натисніть «Докладніше» → «Однаково запустити».

**Вимоги:** Windows 10 (1809+) або Windows 11, 64-біт. Для редактора з VS Code потрібен Microsoft WebView2 — він уже є
у Windows 11 і майже в усіх Windows 10; якщо його немає, програма запропонує встановити його однією кнопкою, а до того
працюватиме з простішим редактором.

### Конфіденційність

Усі шаблони зберігаються лише на вашому комп’ютері. Програма звертається до інтернету тільки для перевірки оновлень
на GitHub (і, за вашою згодою, для завантаження WebView2 від Microsoft). Технічний журнал не містить текстів шаблонів
і вмісту буфера обміну.

---

## 🇬🇧 English

ChatScripts is a Windows app that pastes ready-made texts into any input field — a website chat, CRM, e-mail or
messenger. Put the cursor into the field, press your hotkey (e.g. `Ctrl+Shift+1`), and the text appears right at the
cursor. **Nothing is ever sent automatically** — you always review the message before sending it.
The user interface is in Ukrainian.

### Features

- ⌨️ **Global hotkeys** per template — work in any browser or app, even when ChatScripts is minimized to the tray.
  Conflicts with Windows, browsers or other templates are detected before saving.
- 🔎 **Quick search** — `Ctrl+Shift+Space`, type a few letters, press `Enter`. Full-text preview on the right,
  `Ctrl+1…9` to paste by number, pin your most used templates to the top with ☆.
- ✍️ **VS Code editor** (Monaco): find & replace, variable suggestions and highlighting, multiple cursors.
- **Rich text** — bold, italic, underline, strikethrough, monospace. Kept in rich-text fields (web chats, CRMs, mail);
  plain fields receive plain text.
- 😊 **Color emoji picker**: recent, popular in support chats, all groups.
- 🔀 **Text variants**: several wordings in one template (separated by `{варіант}`) are pasted in turn, so replies
  don’t look copy-pasted.
- 🧷 **Nested templates**: `{шаблон:Підпис}` inserts another template — edit your signature once, it updates everywhere.
- 📝 **Spell checking** in the editor with suggestions on right-click, using the Windows dictionaries
  (Ukrainian, English, Polish) — nothing is downloaded.
- 🧩 **Variables**: `{привітання}` (greeting by time of day), `{дата}` (date), `{час}` (time), `{?Name}` — a prompt
  for the customer’s name before pasting, `{курсор}` — where the caret goes after pasting.
- 📁 **Categories** with drag & drop, “most used first” sorting, usage counter.
- 📋 **Clipboard is preserved**: whatever you copied before (text, images, files) is restored after pasting.
  Template texts are excluded from Windows clipboard history (`Win+V`).
- 🔄 **Auto-update** in the background (usually a few hundred KB), installed with one click.
- 💾 **Daily backups**, JSON import/export, light, dark and lavender themes, built-in user guide.

### Installation

1. Download **`ChatScriptsApp-win-Portable.zip`** from the [latest release](https://github.com/JustMag1c/chatscripts/releases/latest).
2. **Extract** the archive to any folder.
3. Run `ChatScripts.exe`. No admin rights and no separate .NET installation required.

Templates and settings live in the `Data` folder next to the app, so the whole folder is portable.

**Requirements:** Windows 10 (1809+) or Windows 11, 64-bit. The VS Code editor needs Microsoft WebView2 (preinstalled
on Windows 11 and nearly all Windows 10 PCs); if it is missing, the app offers a one-click install and falls back to
a simpler editor until then.

### Privacy

Templates are stored only on your computer. The app goes online only to check GitHub for updates (and, on your
request, to download WebView2 from Microsoft). The technical log never contains template texts or clipboard contents.

---

## 📸 Скриншоти / Screenshots

| Редактор шаблону / Template editor | Темна тема / Dark theme |
|---|---|
| <img src="docs/screenshots/editor-light.png" width="400"> | <img src="docs/screenshots/main-dark.png" width="400"> |
| **Емодзі / Emoji picker** | **Інструкція / Built-in guide** |
| <img src="docs/screenshots/emoji.png" width="400"> | <img src="docs/screenshots/guide.png" width="400"> |

---

## 🛠 Технології / Tech stack

| | |
|---|---|
| **Мова / Language** | C# 14 · .NET 10 (self-contained, win-x64) |
| **Інтерфейс / UI** | WPF + XAML, MVVM (CommunityToolkit.Mvvm), власні теми у стилі Windows 11 |
| **Редактор / Editor** | Monaco Editor (JavaScript · HTML · CSS) у Microsoft WebView2 |
| **Дані / Storage** | SQLite (Microsoft.Data.Sqlite) з міграціями схеми й резервними копіями |
| **Windows API** | RegisterHotKey, SendInput, Win32 Clipboard, Windows Spell Checking API, UI Automation |
| **Оновлення / Updates** | Velopack + GitHub Releases (дельта-пакети) |
| **Емодзі / Emoji** | Emoji.Wpf |
| **Тести / Tests** | xUnit (модульні та інтеграційні) + наскрізні тести в Chrome / Edge через UI Automation |
| **Збірка / Build** | PowerShell, `dotnet publish`, `vpk` |

Збірка з вихідного коду / Building from source: [docs/BUILD.md](docs/BUILD.md)

Сторонні компоненти / Third-party: Monaco Editor (MIT), Velopack (MIT), Emoji.Wpf (WTFPL), CommunityToolkit.Mvvm (MIT),
Microsoft WebView2 SDK, Microsoft.Data.Sqlite (MIT).
