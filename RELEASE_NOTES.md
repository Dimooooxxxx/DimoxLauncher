# DimoxLauncher v1.1.0

Обновление **DimoxLauncher v1.1.0** с системой друзей по Minecraft UUID, автообновлением через GitHub, переработанным 3D-превью скина, облегчёнными архивами `.dimox` и улучшенным менеджером контента Modrinth.

---

## Что нового в v1.1.0

### Система друзей и LAN-поиск
- Вкладка **Друзья** разблокирована и работает на базе локальной SQLite-базы (`friends`) по **Minecraft UUID**.
- Добавлена обязательная проверка входа в аккаунт: без активного профиля показывается экран входа, после входа отображаются свой UUID с быстрым копированием, добавление друзей по нику/UUID, пиксельные аватары головы из Mojang и добавление сервера друга в активную сборку.
- Встроен сканер локальных и VPN-миров Minecraft по multicast (`224.0.2.60:4445`).

### Обновления лаунчера через GitHub
- В правом верхнем углу окна добавлена кнопка версии / обновления лаунчера, проверяющая последний релиз на GitHub Releases и загружающая пакет под текущую платформу.

### Скины, Forge 26.3+ и стабильность
- Переработан 3D-предпросмотр скина и плаща в `SkinPreviewControl` (корректная геометрия слоёв и анимации).
- Исправлен запуск современных версий **Forge** (включая `26.3+`): добавлена корректная обработка Maven-классификаторов (`:client` / `:universal`).

### Сборки `.dimox` и менеджер контента Modrinth
- Облегчённый формат `.dimox` (v2): вместо упаковки всех модов в архив сохраняются метаданные и ссылки Modrinth с автоматической докачкой при импорте.
- Кнопка **Экспортировать** добавлена прямо на карточку сборки на главном экране рядом с настройками.
- Перетаскивание (Drag & Drop) локальных `.jar` / `.zip` файлов прямо в списки модов, ресурспаков и шейдеров.
- В браузере Modrinth выбранные элементы не сбрасываются при новом поиске, а кнопка **Подтвердить** открывает сводный список выбранных элементов с возможностью убрать лишние перед установкой.
- Удалена интеграция CurseForge — поиск контента полностью переведён на Modrinth.

---

## Скачивание и установка

Все сборки являются автономными (`self-contained`) — устанавливать .NET Runtime отдельно не нужно (для запуска самого Minecraft требуется системная Java).

- **Windows (x64)**
  - `DimoxLauncher-1.1.0-win-x64-setup.exe` — стандартный установщик
  - `DimoxLauncher-1.1.0-win-x64-portable.zip` — распаковать и запустить `DimoxLauncher.exe`
  - `DimoxLauncher.exe` — единый portable-файл (single-file)
- **macOS**
  - `DimoxLauncher-1.1.0-osx-arm64.dmg` — для Apple Silicon (M1/M2/M3/M4)
  - `DimoxLauncher-1.1.0-osx-x64.dmg` — для Intel Mac
- **Linux (x64)**
  - `dimoxlauncher_1.1.0_amd64.deb` — Debian / Ubuntu / Mint (`sudo apt install ./dimoxlauncher_1.1.0_amd64.deb`)
  - `dimoxlauncher-1.1.0-1.x86_64.rpm` — Fedora / RHEL / openSUSE (`sudo dnf install ./dimoxlauncher-1.1.0-1.x86_64.rpm`)
  - `DimoxLauncher-1.1.0-x86_64.AppImage` — универсальный пакет (`chmod +x DimoxLauncher-1.1.0-x86_64.AppImage && ./DimoxLauncher-1.1.0-x86_64.AppImage`)

> **Важно для Windows и macOS:** релизные бинарники не подписаны платной цифровой подписью. На Windows при первом запуске может появиться предупреждение SmartScreen («Подробнее» → «Выполнить в любом случае»), а на macOS — Gatekeeper (Открыть через ПКМ → «Открыть» или `xattr -cr /Applications/DimoxLauncher.app`).

---

## Контрольные суммы (SHA-256)

| Файл | SHA-256 |
| --- | --- |
| `DimoxLauncher-1.1.0-win-x64-setup.exe` | `467D351B84B77D1DD57BDE8D91943132E33C77F2E83390E943A1BBA74ED08A45` |
| `DimoxLauncher-1.1.0-win-x64-portable.zip` | `56804A60A3274B0340FD93B5B87443435CE00CFFC753B72005B86D18689507DF` |
| `DimoxLauncher.exe` | `577F3F40426BFBFC7D6F1F5AEE4E95C3635AAA709EDCD98A78C7F04606AD46BC` |
| `DimoxLauncher-1.1.0-osx-arm64.dmg` | `11897CF591ABA330D46E4A25E4E8E951F4B16A270F04C301456BE198F0AFB84A` |
| `DimoxLauncher-1.1.0-osx-x64.dmg` | `324DC8CFB4FE7B9F1CFFEA61AB75E2FAE0596B3743A5842B8413F4011F3FD74A` |
| `dimoxlauncher_1.1.0_amd64.deb` | `DC8D363712D6333B26B7427625B1FF89568F84F4140A2E97B2B07933E5051EC` |
| `dimoxlauncher-1.1.0-1.x86_64.rpm` | `7F6A325FD2EE507222B7F9A8F4B1799A5739286C705C8923FA43B5433D1C3831` |
| `DimoxLauncher-1.1.0-x86_64.AppImage` | `1338CE20866CC1EA28F97811742476BCFD593FF64B195AB2132132E4BEFC169B` |
