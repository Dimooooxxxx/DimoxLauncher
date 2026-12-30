<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo-darkmode.svg">
    <source media="(prefers-color-scheme: light)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg">
    <img alt="DimoxLauncher" src="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg" width="52%">
  </picture>
</p>

<p align="center">
  <strong>DimoxLauncher</strong> — современный лаунчер для Minecraft под <strong>Windows</strong> со встроенной P2P-игрой с друзьями (без Radmin VPN), 3D-предпросмотром скина и обновлённым графитовым интерфейсом.
</p>

<p align="center">
  <a href="https://github.com/Dimooooxxxx/DimoxLauncher/releases/latest">
    <img src="https://img.shields.io/github/v/release/Dimooooxxxx/DimoxLauncher?style=flat-square&label=Release&color=38BDF8" alt="Latest Release">
  </a>
  <a href="https://github.com/Dimooooxxxx/DimoxLauncher/actions/workflows/build.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/Dimooooxxxx/DimoxLauncher/build.yml?style=flat-square&label=Build" alt="Build Status">
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/Dimooooxxxx/DimoxLauncher?style=flat-square&color=64748B" alt="License">
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat-square" alt="Platform: Windows">
</p>

<p align="center">
  <sub>Независимый форк <a href="https://prismlauncher.org">Prism Launcher</a> (основанного на MultiMC). Проект не связан с Prism Launcher и не поддерживается его авторами.</sub>
</p>

---

## Поддерживаемые платформы

- **Windows 10 / 11** (`x64`, `ARM64`) — единственная официально поддерживаемая операционная система.
- **Linux и macOS не поддерживаются** — готовые сборки и официальная поддержка для этих систем отключены.

---

## Возможности

- **Встроенная игра с друзьями (P2P-комнаты по коду)** — аналог Radmin VPN прямо внутри лаунчера на базе **EasyTier (`--no-tun`)**:
  - работает **без установки Radmin/Hamachi**, без виртуальных драйверов и **без прав администратора**;
  - совместим с ванильным Minecraft и любыми сборками с модами;
  - автоопределение LAN-порта из логов Minecraft + **окно «Выбор портов»** с живым списком процессов, объёмом RAM, фильтрами (`TCP`/`UDP`, временные порты, фоновые службы) и режимом **«Отслеживать»**;
  - отображение списка участников комнаты, типа соединения (`P2P` / `Через релей`) и пинга в реальном времени;
  - поддержка собственных Relay-серверов (VPS с EasyTier).
- **3D-предпросмотр скина и плаща** — встроенная OpenGL-панель в главном окне с автоповоротом, вращением мышью, переключением элитр и перетаскиванием по краям окна, как и остальные панели.
- **Обновлённый графитовый интерфейс** — единая тёмная (`Quiet Graphite`) и светлая (`Light Paper`) темы, адаптивная вёрстка под любой размер окна и чёткая визуальная иерархия.
- **Изолированные сборки (Instances)** — отдельные папки модов, настроек, миров и версий Java для каждой сборки Minecraft.
- **Загрузчики модов в один клик** — встроенная установка **Fabric**, **Forge**, **NeoForge**, **Quilt** и **LiteLoader**.
- **Каталог Modrinth и CurseForge** — поиск, установка и обновление модов, модпаков, шейдеров и ресурспаков с автоматическим подтягиванием зависимостей.
- **Авторизация Microsoft и офлайн-профили** — единый локальный OAuth2-вход (`http://localhost`) для всех сборок лаунчера, а также поддержка офлайн-профилей.
- **Управление Java и логами** — автоподбор и загрузка Java, настройка аргументов JVM, просмотр логов в реальном времени и мгновенное завершение зависшей игры.

---

## Игра с друзьями (без Radmin VPN)

Кнопка **«Игра с друзьями»** находится в верхней панели лаунчера слева от выбора аккаунта. При первом запуске комнаты лаунчер автоматически скачает сетевой модуль **EasyTier v2.7.2** в `%APPDATA%\DimoxLauncher\tools\easytier\`.

### Для хоста (кто открывает мир)
1. Нажмите **«Игра с друзьями»** → вкладка **«Создать комнату (Хост)»** → **«Создать комнату»**.
2. Скопируйте код комнаты (например `DIMO-K7P3M2`) и отправьте друзьям.
3. Запустите Minecraft, зайдите в мир и нажмите `Esc` → **«Открыть для сети»** — LAN-порт определится автоматически.
4. При необходимости нажмите **«Выбрать порт...»**, чтобы вручную выбрать любой открытый TCP-порт из списка активных процессов (или поставить галочку **«Отслеживать»** на `javaw.exe` / `java.exe`, чтобы лаунчер сам подхватывал новый порт при переоткрытии мира или запуске сервера).

### Для гостя (кто подключается к другу)
1. Нажмите **«Игра с друзьями»** → вкладка **«Подключиться (Гость)»**.
2. Вставьте код комнаты друга и нажмите **«Подключиться к комнате»**.
3. Скопируйте локальный адрес **`localhost:25565`** и зайдите в Minecraft через **Сетевая игра → По адресу**.

> Окно «Игра с друзьями» можно закрыть — P2P-туннель продолжит работать в фоне до нажатия «Остановить комнату» / «Отключиться» или закрытия лаунчера.

---

## Скачивание и установка (Windows)

Готовые сборки публикуются на странице [**Releases**](https://github.com/Dimooooxxxx/DimoxLauncher/releases/latest):

| Пакет | Назначение |
| :--- | :--- |
| `DimoxLauncher-Windows-MSVC-Setup-*.exe` | **Рекомендуется** — стандартный установщик Windows (ярлыки, ассоциации `.mrpack`/`.zip`, автообновление, деинсталлятор) |
| `DimoxLauncher-Windows-MSVC-*.zip` | Архив без установщика (данные хранятся в `%APPDATA%\DimoxLauncher`) |
| `DimoxLauncher-Windows-MSVC-Portable-*.zip` | Портативная версия (все данные хранятся рядом с `dimoxlauncher.exe` за счёт `portable.txt`) |

### Где хранятся данные лаунчера

- Обычная версия: `%APPDATA%\DimoxLauncher`
- Портативная версия: папка, в которой лежит `dimoxlauncher.exe`

---

## Сборка из исходников (Windows)

### Требования

- **Visual Studio 2022+** (MSVC с поддержкой **C++23**)
- **CMake** 3.28+ и **Ninja**
- **Qt 6** (6.8+ `msvc2022_64` — модули `Widgets`, `Network`, `NetworkAuth`, `OpenGL`, `Xml`, `Concurrent`)
- **JDK 17** (для сборки вспомогательных Java-компонентов лаунчера)
- **Git** с инициализированными подмодулями (`cmake/vcpkg`, `libraries/libnbtplusplus`)

### Клонирование и сборка

```powershell
git clone --recursive https://github.com/Dimooooxxxx/DimoxLauncher.git
cd DimoxLauncher

cmake --preset default `
  -DLauncher_MSA_CLIENT_ID="YOUR_AZURE_CLIENT_ID" `
  -DLauncher_CURSEFORGE_API_KEY="YOUR_CURSEFORGE_API_KEY"

cmake --build --preset default --config Release
cmake --install build --config Release --prefix install
```

### API-ключи и настройка Microsoft Entra ID (Azure)

Для работы входа через Microsoft и каталога CurseForge нужны собственные ключи:

- `Launcher_MSA_CLIENT_ID` — Client ID приложения из Microsoft Entra ID (Azure):
  - платформа: **Mobile and desktop applications**;
  - **единый Redirect URI для всех сборок** (Setup, ZIP и Portable): `http://localhost`;
  - **Allow public client flows**: `Yes`.
- `Launcher_CURSEFORGE_API_KEY` — 3rd Party API Key из консоли разработчика CurseForge.

Для локальной сборки их можно сохранить в файл `secrets/api_keys.cmake` (папка `secrets/` добавлена в `.gitignore` и не попадает в Git):

```cmake
set(Launcher_MSA_CLIENT_ID "YOUR_AZURE_CLIENT_ID" CACHE STRING "")
set(Launcher_CURSEFORGE_API_KEY "YOUR_CURSEFORGE_API_KEY" CACHE STRING "")
```

---

## Автоматическая сборка через GitHub Actions

Workflow настроены под **Windows** (`MSVC x64`, `MSVC ARM64`, `MinGW-w64`):

- **`.github/workflows/build.yml`** — сборка и тесты (можно запустить вручную во вкладке **Actions → Build → Run workflow**).
- **`.github/workflows/release.yml`** — автоматическая сборка установщика `Setup.exe`, `.zip` и `Portable.zip` и создание черновика GitHub Release при отправке тега:

```bash
git tag v1.2.3
git push origin v1.2.3
```

> В настройках репозитория (**Settings → Secrets and variables → Actions**) добавьте секреты `MSA_CLIENT_ID` и `CURSEFORGE_API_KEY`.

---

## Синхронизация с upstream (Prism Launcher)

```bash
git remote add upstream https://github.com/PrismLauncher/PrismLauncher.git
git fetch upstream
```

---

## Лицензия

Код DimoxLauncher распространяется под лицензией **GPL-3.0-only**. Подробности — в файлах [`LICENSE`](LICENSE) и [`COPYING.md`](COPYING.md).
