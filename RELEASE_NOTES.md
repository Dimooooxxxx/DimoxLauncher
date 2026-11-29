# DimoxLauncher v1.0.0

Первый публичный релиз кроссплатформенного Minecraft-лаунчера **DimoxLauncher** на **.NET 10** и **Avalonia UI 11** в пиксельном стиле.

---

## Что нового в v1.0.0

### Интерфейс и персонализация
- Пиксельный интерфейс с hover- и press-эффектами элементов управления.
- Светлая и тёмная темы, 6 цветовых акцентов (`Lime`, `Diamond`, `Gold`, `Amethyst`, `Redstone`, `Emerald`).
- Поддержка трёх языков без перезапуска: **Русский**, **English**, **简体中文**.
- Вкладка «Друзья» временно отключена до подключения сетевого бэкенда.

### Аккаунты, скины и плащи
- Вход через **Microsoft (MSAL)** с цепочкой Xbox Live и Minecraft Services, а также оффлайн-профили.
- Интерактивный 3D-предпросмотр скина (Classic / Slim) и загрузка пользовательских скинов в профиль Microsoft.
- Реальная загрузка официальных плащей из профиля Microsoft (`minecraft/profile`) с превью на главном экране и в редакторе скинов.

### Сборки, модлоадеры и Modrinth
- Поддержка **Vanilla**, **Fabric**, **Quilt**, **Forge** и **NeoForge**.
- Установка **модов**, **ресурспаков** и **шейдеров** из **Modrinth** через единый интерфейс поиска с фильтрами.
- Импорт готовых модпаков из **Modrinth (`.mrpack`)** с фильтрами по версиям Minecraft и загрузчикам, а также импорт/экспорт в формате **`.dimox`**.
- Проверка совместимости модов (включая обнаружение конфликтов Fabric `breaks` и выбор совместимой версии прямо в редакторе сборки).
- Управление списком серверов (`servers.dat`) и исправленная распаковка нативных библиотек (включая `lwjgl.dll`).

---

## Скачивание и установка

Все сборки являются автономными (`self-contained`) — устанавливать .NET Runtime отдельно не нужно (для запуска самого Minecraft требуется системная Java).

- **Windows (x64)**
  - `DimoxLauncher-1.0.0-win-x64-setup.exe` — стандартный установщик
  - `DimoxLauncher-1.0.0-win-x64-portable.zip` — распаковать и запустить `DimoxLauncher.exe`
  - `DimoxLauncher.exe` — единый portable-файл (single-file)
- **macOS**
  - `DimoxLauncher-1.0.0-osx-arm64.dmg` — для Apple Silicon (M1/M2/M3/M4)
  - `DimoxLauncher-1.0.0-osx-x64.dmg` — для Intel Mac
- **Linux (x64)**
  - `dimoxlauncher_1.0.0_amd64.deb` — Debian / Ubuntu / Mint (`sudo apt install ./dimoxlauncher_1.0.0_amd64.deb`)
  - `dimoxlauncher-1.0.0-1.x86_64.rpm` — Fedora / RHEL / openSUSE (`sudo dnf install ./dimoxlauncher-1.0.0-1.x86_64.rpm`)
  - `DimoxLauncher-1.0.0-x86_64.AppImage` — универсальный пакет (`chmod +x DimoxLauncher-1.0.0-x86_64.AppImage && ./DimoxLauncher-1.0.0-x86_64.AppImage`)

> **Важно для Windows и macOS:** релизные бинарники не подписаны платной цифровой подписью. На Windows при первом запуске может появиться предупреждение SmartScreen («Подробнее» → «Выполнить в любом случае»), а на macOS — Gatekeeper (Открыть через ПКМ → «Открыть» или `xattr -cr /Applications/DimoxLauncher.app`).

---

## Контрольные суммы (SHA-256)

| Файл | SHA-256 |
| --- | --- |
| `DimoxLauncher-1.0.0-win-x64-setup.exe` | `A6FB73FB42F92133E348B978D8070036439CBC4941CA1575781DAD7C73DBD528` |
| `DimoxLauncher-1.0.0-win-x64-portable.zip` | `89EF0F77F55F2B8389E490463B046C19E3A42A74ADF82B9A2E29271A9448C0DB` |
| `DimoxLauncher.exe` | `42401E599FAB39FEC3D338E1143422FF1C228E8C49A4519982279897115906D2` |
| `DimoxLauncher-1.0.0-osx-arm64.dmg` | `4071C83CD28288151BDCEF44241825A0F78E1B80D152D8C5F0A109A2128897F0` |
| `DimoxLauncher-1.0.0-osx-x64.dmg` | `B4C37D2C4B593957956FE5D206910ABE8D36089DDACB45F6B4344A658C19FC4F` |
| `dimoxlauncher_1.0.0_amd64.deb` | `ECD45E66D8FF327CBA1DC40A51FC0F419E2A4C1E499BBC1FB5B856EB56756451` |
| `dimoxlauncher-1.0.0-1.x86_64.rpm` | `450ED59D0689730D7948C8470ECD1ABDC01DA5B2E88FED4A9199C151C31446E3` |
| `DimoxLauncher-1.0.0-x86_64.AppImage` | `8243CEA863CDC06C0690F672C75F47731826B2DC19031BD9FCF42063D2FF43F8` |
