<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo-darkmode.svg">
    <source media="(prefers-color-scheme: light)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg">
    <img alt="DimoxLauncher" src="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg" width="52%">
  </picture>
</p>

<p align="center">
  <strong>DimoxLauncher</strong> — современный лаунчер для Minecraft под <strong>Windows</strong> с 3D-предпросмотром скина, обновлённым интерфейсом и удобным управлением сборками и модами.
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

- **3D-предпросмотр скина и плаща** — встроенная OpenGL-панель прямо в главном окне с автоповоротом, вращением мышью, переключением элитр и возможностью свободно перетаскивать панель по краям окна, как и остальные виджеты.
- **Обновлённый интерфейс** — аккуратная тёмная и светлая графитовая тема, адаптивная вёрстка под любой размер окна и чёткая визуальная иерархия.
- **Изолированные сборки (Instances)** — отдельные папки модов, настроек, миров и версий Java для каждой сборки Minecraft.
- **Загрузчики модов в один клик** — встроенная установка **Fabric**, **Forge**, **NeoForge**, **Quilt** и **LiteLoader**.
- **Каталог Modrinth и CurseForge** — поиск, установка и обновление модов, модпаков, шейдеров и ресурспаков с автоматическим подтягиванием зависимостей.
- **Авторизация Microsoft и офлайн-профили** — поддержка официальных аккаунтов Microsoft/Xbox Live и локальных профилей.
- **Управление Java и логами** — автоподбор и загрузка Java, настройка аргументов JVM, просмотр логов в реальном времени и мгновенное завершение зависшей игры.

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

### API-ключи

Для работы входа через Microsoft и интеграции с CurseForge нужны собственные ключи:

- `Launcher_MSA_CLIENT_ID` — Client ID приложения из Microsoft Entra ID (Azure) с разрешённым Redirect URI `http://localhost`.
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
git tag v1.2.2
git push origin v1.2.2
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
