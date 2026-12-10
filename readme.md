<div align="center">
  <img src="DimoxLauncher/Assets/Icons/dimox.png" alt="DimoxLauncher Logo" width="84" />
  <h1>DimoxLauncher</h1>
  <p><strong>Кроссплатформенный лаунчер Minecraft в пиксельном стиле на .NET 10 и Avalonia UI 11</strong></p>
  <p>
    <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square" alt=".NET 10" />
    <img src="https://img.shields.io/badge/Avalonia%20UI-11.3-8B44AC?style=flat-square" alt="Avalonia UI 11.3" />
    <img src="https://img.shields.io/badge/Platforms-Windows%20%7C%20macOS%20%7C%20Linux-2EA043?style=flat-square" alt="Platforms" />
    <img src="https://img.shields.io/badge/Languages-RU%20%7C%20EN%20%7C%20ZH-F4C95D?style=flat-square" alt="Languages" />
  </p>
</div>

---

## Возможности

- **Единый интерфейс, новый логотип и кастомизация**
  - Обновлённый воксельный логотип DimoxLauncher и единый шрифт **Inter** во всём интерфейсе (с полной поддержкой кириллицы и латиницы).
  - Тёмная и светлая темы оформления, 6 цветовых акцентов (`Lime`, `Diamond`, `Gold`, `Amethyst`, `Redstone`, `Emerald`) и тактильные hover-эффекты.
  - Переключение языка интерфейса на лету: **Русский**, **English**, **简体中文**.
- **Аккаунты и 3D-скины**
  - Авторизация через **Microsoft** (MSAL + Xbox Live + Minecraft Services) с проверкой владения Java Edition и поддержкой оффлайн-профилей.
  - Обновлённая вкладка **Аккаунты** с 3D-карточкой активного профиля, пиксельными аватарами голов, копированием UUID и быстрым переходом к скинам.
  - Переработанный интерактивный 3D-просмотр скинов и плащей (Classic / Slim), смена скина в профиле Microsoft и реальная подгрузка официальных плащей аккаунта.
- **Игра с друзьями по локальной сети (в стиле Porthole) и 3D-лобби**
  - Встроенный локальный проброс порта (LAN / Radmin / ZeroTier) без установки сторонних модов — работает с любой версией Minecraft.
  - Автоматическое 3D-лобби на 4 слота при открытии порта (3D-скин хоста + подгрузка 3D-скинов подключившихся игроков), коды комнаты `DIMOX-...`, защита от входа в собственный порт, локальный мост `127.0.0.1`, LAN-маяк и авто-подключение через `--quickPlayMultiplayer`.
- **Сборки и загрузчики**
  - Изолированные сборки для **Vanilla**, **Fabric**, **Quilt**, **Forge** и **NeoForge** (включая поддержку Forge 26.3+).
  - Быстрый экспорт с главного экрана и облегчённые архивы `.dimox` (ссылки на файлы Modrinth вместо дублирования всех модов в архив).
  - Управление списком серверов (`servers.dat`), выбор Java, аргументов JVM и перетаскивание (Drag & Drop) локальных `.jar` / `.zip` файлов прямо в списки модов, ресурспаков и шейдеров.
- **Modrinth, CurseForge и автообновление**
  - Поиск и установка **модов**, **ресурспаков** и **шейдеров** с **Modrinth** и **CurseForge** с запоминанием выбранного источника, пагинацией по страницам (`1, 2, 3…`), сохранением отметок между страницами и окном подтверждения списка перед установкой.
  - Импорт готовых модпаков `.mrpack` из Modrinth с фильтрами по версиям и загрузчикам.
  - Встроенная проверка обновлений лаунчера через **GitHub Releases** с кнопкой версии и установки новой сборки в правом верхнем углу окна.
- **Надёжные загрузки**
  - Докачиваемые очереди загрузок с проверкой контрольных сумм SHA-1, автоматическим извлечением нативных библиотек и отчётами о сбоях запуска.

---

## Установка

Готовые сборки доступны на странице [**Releases**](https://github.com/Dimooooxxxx/DimoxLauncher/releases/latest):

| Платформа | Файл | Примечание |
| --- | --- | --- |
| **Windows (x64)** | `DimoxLauncher-1.2.0-win-x64-setup.exe` | Установщик |
| **Windows (x64, Portable)** | `DimoxLauncher-1.2.0-win-x64-portable.zip` / `DimoxLauncher.exe` | Без установки (`self-contained`) |
| **macOS (Apple Silicon)** | `DimoxLauncher-1.2.0-osx-arm64.dmg` | Образ диска `.dmg` |
| **macOS (Intel)** | `DimoxLauncher-1.2.0-osx-x64.dmg` | Образ диска `.dmg` |
| **Linux (Debian / Ubuntu)** | `dimoxlauncher_1.2.0_amd64.deb` | `sudo apt install ./dimoxlauncher_1.2.0_amd64.deb` |
| **Linux (Fedora / RHEL)** | `dimoxlauncher-1.2.0-1.x86_64.rpm` | `sudo dnf install ./dimoxlauncher-1.2.0-1.x86_64.rpm` |
| **Linux (AppImage)** | `DimoxLauncher-1.2.0-x86_64.AppImage` | `chmod +x DimoxLauncher-1.2.0-x86_64.AppImage && ./DimoxLauncher-1.2.0-x86_64.AppImage` |

> **Примечание:** для запуска Minecraft требуется установленная в системе **Java** (Java 8 / 17 / 21+ в зависимости от версии игры).

---

## Стек технологий

- **.NET 10.0** / C#
- **Avalonia UI 11.3.23** (кроссплатформенный UI)
- **SkiaSharp** (3D-рендер скинов и плащей)
- **CommunityToolkit.Mvvm** (MVVM)
- **Microsoft.Data.Sqlite** (локальное хранилище)
- **Microsoft.Identity.Client (MSAL)** (OAuth 2.0 для Microsoft-аккаунтов)

---

## Сборка из исходников

Требуется [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Dimooooxxxx/DimoxLauncher.git
cd DimoxLauncher

# Сборка и запуск
dotnet build DimoxLauncher.slnx -c Debug
dotnet run --project DimoxLauncher\DimoxLauncher.csproj
```

### Публикация и упаковка релизов

```powershell
# Self-contained публикация под нужную платформу
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r win-x64 --self-contained true -o dist/publish/win-x64
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r linux-x64 --self-contained true -o dist/publish/linux-x64
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r osx-arm64 --self-contained true -o dist/publish/osx-arm64
dotnet publish DimoxLauncher\DimoxLauncher.csproj -c Release -r osx-x64 --self-contained true -o dist/publish/osx-x64
```

Пакеты `.deb`, `.rpm`, `.AppImage`, `.dmg` и Windows-установщик собираются через [`DotnetPackaging.Tool`](https://github.com/SuperJMN/DotnetPackaging):

```powershell
dotnet tool install --global DotnetPackaging.Tool
```

Подробнее об архитектуре проекта и переменных окружения (`DIMOX_DATA_DIR`) читайте в [DEVELOPMENT.md](DEVELOPMENT.md).

---

## Хранение данных

| Платформа | Путь по умолчанию |
| --- | --- |
| **Windows** | `%APPDATA%\DimoxLauncher` |
| **Linux** | `~/.config/DimoxLauncher` |
| **macOS** | `~/Library/Application Support/DimoxLauncher` |

Путь можно переопределить через переменную окружения `DIMOX_DATA_DIR`.
