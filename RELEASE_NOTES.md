# DimoxLauncher v1.2.1 (Hotfix)

Экстренное исправление (**Hotfix**) для **DimoxLauncher v1.2.0**, устраняющее проблему с кнопкой автообновления через **GitHub Releases**.

---

## Что исправлено в v1.2.1 (Hotfix)

### Исправление кнопки обновления через GitHub Releases
- **Распознавание версий с любыми тегами GitHub:** `AppUpdateService` теперь определяет номер новой версии не только из `tag_name`, но также из названия релиза (`name`) и имён прикреплённых файлов (`assets`).
- **Надёжное потоковое скачивание установщика:** загрузка обновления переведена на потоковую запись на диск через `_downloadClient` без таймаута в 100 секунд и без буферизации всего установщика в оперативной памяти.
- **Прогресс и мгновенное подтверждение:** при скачивании на кнопке в заголовке окна отображается процент загрузки, а ручной клик при обнаружении обновления сразу открывает окно подтверждения без повторного нажатия.
- **Обработка кликов в заголовке окна:** перетаскивание окна больше не перехватывает нажатия по кнопке обновления и другим кнопкам верхней панели.

### Включает все изменения v1.2.0
- Поиск и установка модов, ресурспаков и шейдеров с **Modrinth** и **CurseForge API v1** (с запоминанием выбранного источника и нижней пагинацией `1, 2, 3…`).
- Локальный кооп **«С друзьями»** (в стиле Porthole) с автоматическим **3D-лобби** на 4 слота и защитой от входа в собственный порт.
- Обновлённая вкладка **Аккаунты** с 3D-карточкой профиля, новый логотип и единый шрифт **Inter** во всём интерфейсе.

---

## Скачивание и установка

Все сборки являются автономными (`self-contained`) — устанавливать .NET Runtime отдельно не нужно (для запуска самого Minecraft требуется системная Java).

- **Windows (x64)**
  - `DimoxLauncher-1.2.1-win-x64-setup.exe` — стандартный установщик
  - `DimoxLauncher-1.2.1-win-x64-portable.zip` — распаковать и запустить `DimoxLauncher.exe`
  - `DimoxLauncher.exe` — единый portable-файл (single-file)
- **macOS**
  - `DimoxLauncher-1.2.1-osx-arm64.dmg` — для Apple Silicon (M1/M2/M3/M4)
  - `DimoxLauncher-1.2.1-osx-x64.dmg` — для Intel Mac
- **Linux (x64)**
  - `dimoxlauncher_1.2.1_amd64.deb` — Debian / Ubuntu / Mint (`sudo apt install ./dimoxlauncher_1.2.1_amd64.deb`)
  - `dimoxlauncher-1.2.1-1.x86_64.rpm` — Fedora / RHEL / openSUSE (`sudo dnf install ./dimoxlauncher-1.2.1-1.x86_64.rpm`)
  - `DimoxLauncher-1.2.1-x86_64.AppImage` — универсальный пакет (`chmod +x DimoxLauncher-1.2.1-x86_64.AppImage && ./DimoxLauncher-1.2.1-x86_64.AppImage`)

> **Важно для Windows и macOS:** релизные бинарники не подписаны платной цифровой подписью. На Windows при первом запуске может появиться предупреждение SmartScreen («Подробнее» → «Выполнить в любом случае»), а на macOS — Gatekeeper (Открыть через ПКМ → «Открыть» или `xattr -cr /Applications/DimoxLauncher.app`).

---

## Контрольные суммы (SHA-256)

| Файл | SHA-256 |
| --- | --- |
| `DimoxLauncher-1.2.1-win-x64-setup.exe` | `E6D8361F5393D1FF0276CEA794B56BB27A6DAF2D6C4851BB9AAAFF031094D0D0` |
| `DimoxLauncher-1.2.1-win-x64-portable.zip` | `AA4E2E01964CB63A87FC69E0C95D45010975C07EED5805FC00E7C37E397CC3CC` |
| `DimoxLauncher.exe` | `068D3F34E617838573DE8E2379336C3911791F4F66D5EB09806C79178D42BF12` |
| `DimoxLauncher-1.2.1-osx-arm64.dmg` | `CA4718403657F09E2EBE3455D9210006377B61126ADE17E72B687CADFE327FE8` |
| `DimoxLauncher-1.2.1-osx-x64.dmg` | `AC26B87564C1DEF4193CD491BDF1FEFA5DD59F7280C7041C3CB1E26C99200CE2` |
| `dimoxlauncher_1.2.1_amd64.deb` | `B4C1B703DC62274745D965FA23C713F106D9D6E0DD62482839C976D85FFB7C07` |
| `dimoxlauncher-1.2.1-1.x86_64.rpm` | `FA7A879DFE66DF18BFE1E1736073AFFE7BB81594FCF145FD12CB85B4B0DE6F8F` |
| `DimoxLauncher-1.2.1-x86_64.AppImage` | `EF7E6A7A4C8DFCDBD940ED4B394CE309A71458A934D626C8A0C8A6C64EF604C5` |
