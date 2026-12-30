<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo-darkmode.svg">
    <source media="(prefers-color-scheme: light)" srcset="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg">
    <img alt="DimoxLauncher" src="program_info/org.dimoxlauncher.DimoxLauncher.logo.svg" width="52%">
  </picture>
</p>

<p align="center">
  <strong>DimoxLauncher</strong> — современный кроссплатформенный лаунчер для Minecraft с 3D-предпросмотром скина, обновлённым интерфейсом и удобным управлением сборками и модами.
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
  <img src="https://img.shields.io/badge/Platforms-Windows%20%7C%20Linux%20%7C%20macOS-1E293B?style=flat-square" alt="Platforms">
</p>

<p align="center">
  <sub>Независимый форк <a href="https://prismlauncher.org">Prism Launcher</a> (основанного на MultiMC). Проект не связан с Prism Launcher и не поддерживается его авторами.</sub>
</p>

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

## Скачивание и установка

Готовые сборки под **Windows**, **Linux** и **macOS** публикуются на странице [**Releases**](https://github.com/Dimooooxxxx/DimoxLauncher/releases/latest):

| Платформа | Архитектура | Доступные пакеты |
| :--- | :--- | :--- |
| **Windows** | `x86_64`, `ARM64` | `Setup.exe` (установщик), `.zip`, `Portable.zip` |
| **Linux** | `x86_64`, `aarch64` | `.AppImage` (с поддержкой обновлений `.zsync`), `Portable.tar.gz` |
| **macOS** | Universal (`x86_64` + `arm64`, macOS 13+) | `.dmg`, `.zip` |

> **Портативный режим:** версии `Portable` хранят все настройки, аккаунты и сборки рядом с исполняемым файлом (за счёт файла `portable.txt`).

### Где хранятся данные лаунчера

| ОС | Путь по умолчанию |
| :--- | :--- |
| **Windows** | `%APPDATA%\DimoxLauncher` |
| **Linux** | `~/.local/share/DimoxLauncher` |
| **macOS** | `~/Library/Application Support/DimoxLauncher` |

---

## Сборка из исходников

### Требования

- **C++23**-совместимый компилятор (MSVC 2022+, GCC 13+ или Clang 17+)
- **CMake** 3.28+ и **Ninja**
- **Qt 6** (6.8+ — модули `Widgets`, `Network`, `NetworkAuth`, `OpenGL`, `Xml`, `Concurrent`)
- **JDK 17** (для сборки вспомогательных Java-компонентов лаунчера)
- **Git** с инициализированными подмодулями (`cmake/vcpkg`, `libraries/libnbtplusplus`)

### Клонирование и сборка

```bash
git clone --recursive https://github.com/Dimooooxxxx/DimoxLauncher.git
cd DimoxLauncher

cmake --preset default \
  -DLauncher_MSA_CLIENT_ID="YOUR_AZURE_CLIENT_ID" \
  -DLauncher_CURSEFORGE_API_KEY="YOUR_CURSEFORGE_API_KEY"

cmake --build --preset default --config Release
cmake --install build --config Release --prefix install
```

### API-ключи

Для работы входа через Microsoft и поиска/скачивания с CurseForge задайте:

- `Launcher_MSA_CLIENT_ID` — Client ID приложения из Microsoft Entra ID (Azure) с разрешённым Redirect URI `http://localhost`.
- `Launcher_CURSEFORGE_API_KEY` — 3rd Party API Key из консоли разработчика CurseForge.

---

## Автоматическая сборка под все ОС (GitHub Actions)

В репозитории настроены workflow для автоматической кроссплатформенной сборки:

- **`.github/workflows/build.yml`** — собирает и тестирует проект на **Linux (`x86_64`, `aarch64`)**, **Windows (`MSVC x64`, `MSVC ARM64`, `MinGW-w64`)** и **macOS (Universal)**. Можно запустить вручную во вкладке **Actions → Build → Run workflow** (по умолчанию собирается `Release`).
- **`.github/workflows/release.yml`** — автоматически собирает релизные пакеты под все 3 ОС и создаёт черновик GitHub Release при отправке тега:

```bash
git tag v2.0.0
git push origin v2.0.0
```

> В настройках репозитория (**Settings → Secrets and variables → Actions**) рекомендуется добавить секреты `MSA_CLIENT_ID` и `CURSEFORGE_API_KEY`, чтобы CI автоматически подставлял их при сборке.

---

## Синхронизация с upstream (Prism Launcher)

```bash
git remote add upstream https://github.com/PrismLauncher/PrismLauncher.git
git fetch upstream
```

---

## Лицензия

Код DimoxLauncher распространяется под лицензией **GPL-3.0-only**. Подробности — в файлах [`LICENSE`](LICENSE) и [`COPYING.md`](COPYING.md).
