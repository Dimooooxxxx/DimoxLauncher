// SPDX-License-Identifier: GPL-3.0-only
/*
 *  DimoxLauncher - Minecraft Launcher (fork of Prism Launcher)
 *  Copyright (C) 2026 DimoxLauncher Contributors
 *
 *  This program is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU General Public License as published by
 *  the Free Software Foundation, version 3.
 *
 *  This program is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 *  GNU General Public License for more details.
 *
 *  You should have received a copy of the GNU General Public License
 *  along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

#include "CoopManager.h"

#include <QCryptographicHash>
#include <QDir>
#include <QFileInfo>
#include <QHostAddress>
#include <QJsonArray>
#include <QJsonDocument>
#include <QJsonObject>
#include <QNetworkRequest>
#include <QRandomGenerator>
#include <QRegularExpression>
#include <QTcpServer>
#include <QUrl>
#include <QtConcurrent/QtConcurrent>

#ifdef Q_OS_WIN
#include <windows.h>
#endif

#include "Application.h"
#include "FileSystem.h"
#include "LocalPortScanner.h"
#include "archive/ArchiveReader.h"
#include "settings/SettingsObject.h"

namespace Coop {

namespace {
constexpr auto kEasyTierDownloadUrl =
    "https://github.com/EasyTier/EasyTier/releases/download/v2.7.2/easytier-windows-x86_64-v2.7.2.zip";
constexpr auto kEasyTierVersionMarker = "2.7.2";
constexpr auto kHostVirtualIp = "10.144.144.1";
constexpr auto kHostProxyMappedIp = "10.144.145.1";
constexpr qint64 kMinValidBinaryBytes = 100 * 1024;
constexpr int kPollIntervalMs = 2500;

void configureNoConsoleWindow(QProcess* process)
{
#ifdef Q_OS_WIN
    process->setCreateProcessArgumentsModifier([](QProcess::CreateProcessArguments* args) {
        args->flags |= CREATE_NO_WINDOW;
        args->flags &= ~CREATE_NEW_CONSOLE;
    });
#else
    Q_UNUSED(process);
#endif
}
}  // namespace

CoopManager::CoopManager(QObject* parent) : QObject(parent), m_proxy(this), m_pollTimer(this), m_trackTimer(this)
{
    m_pollTimer.setInterval(kPollIntervalMs);
    connect(&m_pollTimer, &QTimer::timeout, this, &CoopManager::pollPeers);
    m_trackTimer.setInterval(3000);
    connect(&m_trackTimer, &QTimer::timeout, this, &CoopManager::pollTrackedProcessPort);
    connect(&m_proxy, &LanPortProxy::activeConnectionsChanged, this, &CoopManager::activeGameConnectionsChanged);

    connect(&m_extractWatcher, &QFutureWatcher<QString>::finished, this, [this]() {
        const QString err = m_extractWatcher.result();
        if (!m_downloadTempPath.isEmpty()) {
            QFile::remove(m_downloadTempPath);
            m_downloadTempPath.clear();
        }
        if (m_stopping) {
            return;
        }
        if (!err.isEmpty()) {
            m_lastError = err;
            m_mode = Mode::Idle;
            setState(State::Error, tr("Ошибка распаковки EasyTier: %1").arg(err));
            return;
        }
        emit logLineAdded(tr("Модуль EasyTier %1 успешно установлен.").arg(QString::fromLatin1(kEasyTierVersionMarker)));
        launchPendingSession();
    });
}

CoopManager::~CoopManager()
{
    stop();
}

QString CoopManager::generateRoomCode()
{
    static const QString kAlphabet = QStringLiteral("ABCDEFGHJKLMNPQRSTUVWXYZ23456789");
    auto* rng = QRandomGenerator::global();
    QString code = QStringLiteral("DIMO-");
    for (int i = 0; i < 6; ++i) {
        code.append(kAlphabet.at(rng->bounded(kAlphabet.size())));
    }
    return code;
}

QString CoopManager::normalizeRoomCode(const QString& rawCode)
{
    QString cleaned;
    cleaned.reserve(rawCode.size());
    for (const QChar ch : rawCode.trimmed().toUpper()) {
        if (ch.isLetterOrNumber()) {
            cleaned.append(ch);
        }
    }
    return cleaned;
}

QStringList CoopManager::defaultRelayServers()
{
    return {
        QStringLiteral("tcp://225284.xyz:11010"),
        QStringLiteral("tcp://ethd.ruixuan.online:22020"),
        QStringLiteral("tcp://et1.fuis.top:11010"),
        QStringLiteral("tcp://easytier.weiai.org.cn:11010"),
    };
}

QStringList CoopManager::parseRelayList(const QString& text)
{
    QStringList out;
    const auto parts = text.split(QRegularExpression(QStringLiteral("[\\r\\n,;\\s]+")), Qt::SkipEmptyParts);
    for (const QString& part : parts) {
        const QString trimmed = part.trimmed();
        if (trimmed.contains(QStringLiteral("://")) && !out.contains(trimmed)) {
            out.append(trimmed);
        }
    }
    return out;
}

QString CoopManager::engineDirectory() const
{
    return FS::PathCombine(APPLICATION->dataRoot(), QStringLiteral("tools"), QStringLiteral("easytier"));
}

QString CoopManager::coreBinaryPath() const
{
#ifdef Q_OS_WIN
    return FS::PathCombine(engineDirectory(), QStringLiteral("easytier-core.exe"));
#else
    return FS::PathCombine(engineDirectory(), QStringLiteral("easytier-core"));
#endif
}

QString CoopManager::cliBinaryPath() const
{
#ifdef Q_OS_WIN
    return FS::PathCombine(engineDirectory(), QStringLiteral("easytier-cli.exe"));
#else
    return FS::PathCombine(engineDirectory(), QStringLiteral("easytier-cli"));
#endif
}

bool CoopManager::isEngineInstalled() const
{
    const QFileInfo coreInfo(coreBinaryPath());
    const QFileInfo cliInfo(cliBinaryPath());
#ifdef Q_OS_WIN
    const QFileInfo packetDllInfo(FS::PathCombine(engineDirectory(), QStringLiteral("Packet.dll")));
    return coreInfo.exists() && coreInfo.size() > kMinValidBinaryBytes && cliInfo.exists() && cliInfo.size() > kMinValidBinaryBytes &&
           packetDllInfo.exists() && packetDllInfo.size() > 10 * 1024;
#else
    return coreInfo.exists() && coreInfo.size() > kMinValidBinaryBytes && cliInfo.exists() && cliInfo.size() > kMinValidBinaryBytes;
#endif
}

QString CoopManager::guestConnectAddress() const
{
    return QStringLiteral("localhost:%1").arg(m_guestLocalPort);
}

QStringList CoopManager::configuredRelays() const
{
    if (!APPLICATION || !APPLICATION->settings()) {
        return defaultRelayServers();
    }
    const QString raw = APPLICATION->settings()->get(QStringLiteral("CoopRelayServers")).toString();
    const QStringList parsed = parseRelayList(raw);
    return parsed.isEmpty() ? defaultRelayServers() : parsed;
}

void CoopManager::setConfiguredRelays(const QStringList& relays)
{
    if (!APPLICATION || !APPLICATION->settings()) {
        return;
    }
    const QStringList effective = relays.isEmpty() ? defaultRelayServers() : relays;
    APPLICATION->settings()->set(QStringLiteral("CoopRelayServers"), effective.join(QStringLiteral("\n")));
}

void CoopManager::resetRelaysToDefault()
{
    setConfiguredRelays(defaultRelayServers());
}

void CoopManager::startHost(const QString& roomCode, const QString& playerName, quint16 manualLanPort)
{
    const QString normalized = normalizeRoomCode(roomCode);
    if (normalized.size() < 4) {
        m_lastError = tr("Код комнаты должен содержать минимум 4 символа.");
        setState(State::Error, m_lastError);
        return;
    }

    stop();
    m_stopping = false;
    m_roomCode = roomCode.trimmed().toUpper();
    m_manualLanPort = manualLanPort;
    m_pendingStart = PendingStart{ Mode::Host, m_roomCode, playerName, manualLanPort };
    m_mode = Mode::Host;
    m_lastError.clear();

    if (!isEngineInstalled()) {
        beginEngineDownload();
    } else {
        launchPendingSession();
    }
}

void CoopManager::startGuest(const QString& roomCode, const QString& playerName, quint16 localPort)
{
    const QString normalized = normalizeRoomCode(roomCode);
    if (normalized.size() < 4) {
        m_lastError = tr("Введите корректный код комнаты (минимум 4 символа).");
        setState(State::Error, m_lastError);
        return;
    }

    stop();
    m_stopping = false;
    m_roomCode = roomCode.trimmed().toUpper();
    m_guestLocalPort = (localPort > 0) ? localPort : kDefaultGuestLocalPort;
    m_pendingStart = PendingStart{ Mode::Guest, m_roomCode, playerName, m_guestLocalPort };
    m_mode = Mode::Guest;
    m_lastError.clear();

    if (!isEngineInstalled()) {
        beginEngineDownload();
    } else {
        launchPendingSession();
    }
}

void CoopManager::stop()
{
    m_stopping = true;
    m_pollTimer.stop();

    if (m_downloadReply) {
        m_downloadReply->abort();
        m_downloadReply->deleteLater();
        m_downloadReply.clear();
    }
    if (m_downloadFile) {
        m_downloadFile->close();
        m_downloadFile.reset();
    }
    if (!m_downloadTempPath.isEmpty()) {
        QFile::remove(m_downloadTempPath);
        m_downloadTempPath.clear();
    }

    stopProcessesOnly();
    m_proxy.stop();

    m_peers.clear();
    m_relayConnected = false;
    m_mode = Mode::Idle;
    m_rpcPort = 0;

    emit peersUpdated(m_peers, false);
    setState(State::Stopped, tr("Комната не активна"));
}

void CoopManager::stopProcessesOnly()
{
    if (m_cliProcess) {
        m_cliProcess->disconnect(this);
        if (m_cliProcess->state() != QProcess::NotRunning) {
            m_cliProcess->kill();
            m_cliProcess->waitForFinished(1000);
        }
        m_cliProcess->deleteLater();
        m_cliProcess.clear();
    }

    if (m_coreProcess) {
        m_coreProcess->disconnect(this);
        if (m_coreProcess->state() != QProcess::NotRunning) {
            m_coreProcess->terminate();
            if (!m_coreProcess->waitForFinished(1500)) {
                m_coreProcess->kill();
                m_coreProcess->waitForFinished(1500);
            }
        }
        m_coreProcess->deleteLater();
        m_coreProcess.clear();
    }
}

void CoopManager::setManualHostLanPort(quint16 port)
{
    setHostPortSelection(port, QString(), QString());
}

void CoopManager::setHostPortSelection(quint16 manualPort, const QString& processName, const QString& trackedProcessName)
{
    m_manualLanPort = manualPort;
    m_selectedProcessName = processName.trimmed();
    m_trackedProcessName = trackedProcessName.trimmed();

    if (!m_trackedProcessName.isEmpty()) {
        const quint16 livePort = LocalPortScanner::findBestTcpPortForProcess(m_trackedProcessName, kHostProxyPort);
        if (livePort > 0) {
            m_manualLanPort = livePort;
            m_selectedProcessName = m_trackedProcessName;
        }
        if (!m_trackTimer.isActive()) {
            m_trackTimer.start();
        }
    } else {
        m_trackTimer.stop();
    }

    const quint16 effectiveTarget = (m_manualLanPort > 0) ? m_manualLanPort : m_detectedLanPort;
    m_proxy.setTargetPort(effectiveTarget);
    if (effectiveTarget > 0) {
        if (!m_selectedProcessName.isEmpty()) {
            emit logLineAdded(tr("Выбран порт %1 (%2)").arg(effectiveTarget).arg(m_selectedProcessName));
        } else {
            emit logLineAdded(tr("Порт мира Minecraft установлен: %1").arg(effectiveTarget));
        }
    }
    emit hostPortSelectionChanged();
}

void CoopManager::pollTrackedProcessPort()
{
    if (m_trackedProcessName.isEmpty()) {
        m_trackTimer.stop();
        return;
    }
    const quint16 livePort = LocalPortScanner::findBestTcpPortForProcess(m_trackedProcessName, kHostProxyPort);
    if (livePort > 0 && livePort != m_manualLanPort) {
        m_manualLanPort = livePort;
        m_selectedProcessName = m_trackedProcessName;
        m_proxy.setTargetPort(livePort);
        emit logLineAdded(tr("Отслеживание %1: активный TCP-порт обновлён на %2").arg(m_trackedProcessName).arg(livePort));
        emit hostPortSelectionChanged();
    }
}

void CoopManager::inspectGameLogLine(const QString& line)
{
    if (line.isEmpty()) {
        return;
    }

    // Matches vanilla & modded Minecraft LAN messages (EN & RU) as well as integrated/local server binds
    static const QRegularExpression kLanPortRegex(
        QStringLiteral(
            "(?:Local game hosted on port|Локальная игра запущена на порту|Локальный сервер запущен на порту|Started serving on|Listening on port)\\s+(\\d{2,5})"),
        QRegularExpression::CaseInsensitiveOption);

    const auto match = kLanPortRegex.match(line);
    if (!match.hasMatch()) {
        return;
    }

    bool ok = false;
    const uint parsed = match.captured(1).toUInt(&ok);
    if (!ok || parsed == 0 || parsed > 65535) {
        return;
    }

    const auto port = static_cast<quint16>(parsed);
    if (m_detectedLanPort != port) {
        m_detectedLanPort = port;
        emit detectedLanPortChanged(port);
    }

    if (m_manualLanPort == 0) {
        m_proxy.setTargetPort(port);
    }
    emit logLineAdded(tr("Автоматически найден LAN-порт Minecraft: %1").arg(port));
}

void CoopManager::setState(State state, const QString& message)
{
    m_state = state;
    if (!message.isEmpty()) {
        m_statusMessage = message;
        emit statusMessageChanged(m_statusMessage);
    }
    emit stateChanged(m_state, m_mode);
}

void CoopManager::beginEngineDownload()
{
    FS::ensureFolderPathExists(engineDirectory());
    m_downloadTempPath = FS::PathCombine(engineDirectory(), QStringLiteral("easytier-download.zip.part"));
    QFile::remove(m_downloadTempPath);

    m_downloadFile = std::make_unique<QFile>(m_downloadTempPath);
    if (!m_downloadFile->open(QIODevice::WriteOnly | QIODevice::Truncate)) {
        m_lastError = tr("Не удалось создать файл для загрузки EasyTier: %1").arg(m_downloadFile->errorString());
        m_downloadFile.reset();
        m_mode = Mode::Idle;
        setState(State::Error, m_lastError);
        return;
    }

    setState(State::DownloadingEngine, tr("Скачивание сетевого модуля EasyTier v%1...").arg(QString::fromLatin1(kEasyTierVersionMarker)));
    emit logLineAdded(tr("Загрузка EasyTier из %1").arg(QString::fromLatin1(kEasyTierDownloadUrl)));

    QNetworkRequest req(QUrl(QString::fromLatin1(kEasyTierDownloadUrl)));
    req.setAttribute(QNetworkRequest::RedirectPolicyAttribute, QNetworkRequest::NoLessSafeRedirectPolicy);
    req.setHeader(QNetworkRequest::UserAgentHeader, APPLICATION->getUserAgent());

    m_downloadReply = APPLICATION->network()->get(req);
    connect(m_downloadReply, &QNetworkReply::readyRead, this, &CoopManager::onDownloadReadyRead);
    connect(m_downloadReply, &QNetworkReply::downloadProgress, this, &CoopManager::onDownloadProgress);
    connect(m_downloadReply, &QNetworkReply::finished, this, &CoopManager::onDownloadFinished);
}

void CoopManager::onDownloadReadyRead()
{
    if (m_downloadReply && m_downloadFile) {
        m_downloadFile->write(m_downloadReply->readAll());
    }
}

void CoopManager::onDownloadProgress(qint64 received, qint64 total)
{
    emit downloadProgress(received, total);
}

void CoopManager::onDownloadFinished()
{
    auto* reply = m_downloadReply.data();
    m_downloadReply.clear();

    if (m_downloadFile) {
        if (reply) {
            m_downloadFile->write(reply->readAll());
        }
        m_downloadFile->flush();
        m_downloadFile->close();
        m_downloadFile.reset();
    }

    if (!reply) {
        return;
    }

    const auto netErr = reply->error();
    const QString errStr = reply->errorString();
    reply->deleteLater();

    if (m_stopping || netErr == QNetworkReply::OperationCanceledError) {
        QFile::remove(m_downloadTempPath);
        m_downloadTempPath.clear();
        return;
    }

    if (netErr != QNetworkReply::NoError) {
        QFile::remove(m_downloadTempPath);
        m_downloadTempPath.clear();
        m_lastError = tr("Не удалось скачать EasyTier: %1").arg(errStr);
        m_mode = Mode::Idle;
        setState(State::Error, m_lastError);
        return;
    }

    setState(State::DownloadingEngine, tr("Распаковка сетевого модуля EasyTier..."));
    const QString zipPath = m_downloadTempPath;
    const QString targetDir = engineDirectory();

    auto future = QtConcurrent::run([zipPath, targetDir]() -> QString {
        MMCZip::ArchiveReader reader(zipPath);
        bool extractedCore = false;
        bool extractedCli = false;

        auto parseRes = reader.parse([&](MMCZip::ArchiveReader::File* file) -> Result<> {
            if (!file || !file->isFile()) {
                return {};
            }
            const QString baseName = QFileInfo(file->filename()).fileName();
            const bool isCore = baseName.compare(QStringLiteral("easytier-core.exe"), Qt::CaseInsensitive) == 0;
            const bool isCli = baseName.compare(QStringLiteral("easytier-cli.exe"), Qt::CaseInsensitive) == 0;
            const bool isDll = baseName.endsWith(QStringLiteral(".dll"), Qt::CaseInsensitive);
            if (!isCore && !isCli && !isDll) {
                return file->skip();
            }

            auto bytesRes = file->readAll();
            if (!bytesRes) {
                return std::unexpected(bytesRes.error());
            }

            const QString outPath = FS::PathCombine(targetDir, baseName);
            QFile outFile(outPath);
            if (!outFile.open(QIODevice::WriteOnly | QIODevice::Truncate)) {
                return std::unexpected(outFile.errorString());
            }
            const QByteArray& bytes = bytesRes.value();
            if (outFile.write(bytes) != bytes.size()) {
                return std::unexpected(outFile.errorString());
            }
            outFile.close();

            if (isCore) {
                extractedCore = true;
            } else if (isCli) {
                extractedCli = true;
            }
            return {};
        });

        if (!parseRes) {
            return parseRes.error();
        }
        if (!extractedCore || !extractedCli) {
            return QStringLiteral("Archive does not contain easytier-core.exe and easytier-cli.exe");
        }
        return QString();
    });

    m_extractWatcher.setFuture(future);
}

void CoopManager::launchPendingSession()
{
    if (m_stopping || m_pendingStart.mode == Mode::Idle) {
        return;
    }
    launchEasyTierCore(m_pendingStart);
}

void CoopManager::launchEasyTierCore(const PendingStart& cfg)
{
    m_mode = cfg.mode;
    m_peers.clear();
    m_relayConnected = false;

    const QString normalized = normalizeRoomCode(cfg.roomCode);
    const QString networkName = deriveNetworkName(normalized);
    const QString networkSecret = deriveNetworkSecret(normalized);
    const QString hostname = sanitizeHostname(cfg.playerName, cfg.mode);

    const QStringList relays = configuredRelays();
    if (relays.isEmpty()) {
        m_lastError = tr("Не указан ни один сервер ретрансляции (Relay).");
        m_mode = Mode::Idle;
        setState(State::Error, m_lastError);
        return;
    }

    if (cfg.mode == Mode::Host) {
        const quint16 effectiveTarget = (m_manualLanPort > 0) ? m_manualLanPort : m_detectedLanPort;
        m_proxy.setTargetPort(effectiveTarget);
        if (!m_proxy.start(kHostProxyPort)) {
            m_lastError = tr("Порт локального прокси %1 занят: %2").arg(kHostProxyPort).arg(m_proxy.lastError());
            m_mode = Mode::Idle;
            setState(State::Error, m_lastError);
            return;
        }
    }

    m_rpcPort = findFreeLocalPort(15888);
    if (m_rpcPort == 0) {
        m_proxy.stop();
        m_lastError = tr("Не удалось подобрать свободный локальный порт управления.");
        m_mode = Mode::Idle;
        setState(State::Error, m_lastError);
        return;
    }

    QStringList args;
    args << QStringLiteral("--no-tun")
         << QStringLiteral("--use-smoltcp")
         << QStringLiteral("--network-name") << networkName
         << QStringLiteral("--network-secret") << networkSecret
         << QStringLiteral("--hostname") << hostname
         << QStringLiteral("-l") << QStringLiteral("udp://0.0.0.0:0")
         << QStringLiteral("-r") << QStringLiteral("127.0.0.1:%1").arg(m_rpcPort);

    if (cfg.mode == Mode::Host) {
        args << QStringLiteral("-i") << QString::fromLatin1(kHostVirtualIp)
             << QStringLiteral("-n") << QStringLiteral("127.0.0.1/32->%1/32").arg(QString::fromLatin1(kHostProxyMappedIp));
    } else {
        args << QStringLiteral("--dhcp")
             << QStringLiteral("--port-forward")
             << QStringLiteral("tcp://127.0.0.1:%1/%2:%3")
                    .arg(m_guestLocalPort)
                    .arg(QString::fromLatin1(kHostProxyMappedIp))
                    .arg(kHostProxyPort);
    }

    for (const QString& relay : relays) {
        args << QStringLiteral("-p") << relay;
    }

    auto* proc = new QProcess(this);
    proc->setProcessChannelMode(QProcess::MergedChannels);
    proc->setWorkingDirectory(engineDirectory());
    configureNoConsoleWindow(proc);

    connect(proc, &QProcess::readyReadStandardOutput, this, &CoopManager::onCoreOutput);
    connect(proc, qOverload<int, QProcess::ExitStatus>(&QProcess::finished), this, &CoopManager::onCoreFinished);
    connect(proc, &QProcess::errorOccurred, this, &CoopManager::onCoreError);

    m_coreProcess = proc;

    setState(State::Starting,
             cfg.mode == Mode::Host ? tr("Запуск комнаты %1...").arg(m_roomCode) : tr("Подключение к комнате %1...").arg(m_roomCode));
    emit logLineAdded(tr("Запуск P2P-туннеля (%1), релеи: %2").arg(cfg.mode == Mode::Host ? tr("Хост") : tr("Гость"), relays.join(", ")));

    proc->start(coreBinaryPath(), args);
    m_pollTimer.start();
}

void CoopManager::onCoreOutput()
{
    if (!m_coreProcess) {
        return;
    }
    const QString text = QString::fromUtf8(m_coreProcess->readAllStandardOutput());
    const auto lines = text.split('\n', Qt::SkipEmptyParts);
    for (const QString& rawLine : lines) {
        const QString line = rawLine.trimmed();
        if (line.isEmpty()) {
            continue;
        }
        // Keep user log clean: skip secret/TOML dumps, forward useful errors/warnings
        if (line.contains(QStringLiteral("network_secret")) || line.startsWith(QStringLiteral("###"))) {
            continue;
        }
        if (line.contains(QStringLiteral("ERROR")) || line.contains(QStringLiteral("WARN")) ||
            line.contains(QStringLiteral("port forward added"))) {
            emit logLineAdded(line);
        }
    }
}

void CoopManager::onCoreFinished(int exitCode, QProcess::ExitStatus exitStatus)
{
    if (m_stopping) {
        return;
    }
    m_pollTimer.stop();
    m_proxy.stop();
    m_peers.clear();
    m_relayConnected = false;
    emit peersUpdated(m_peers, false);

    m_lastError = (exitStatus == QProcess::CrashExit)
                      ? tr("Процесс EasyTier аварийно завершился (код %1).").arg(exitCode)
                      : tr("Процесс EasyTier завершился (код %1).").arg(exitCode);
    m_mode = Mode::Idle;
    setState(State::Error, m_lastError);
}

void CoopManager::onCoreError(QProcess::ProcessError error)
{
    if (m_stopping) {
        return;
    }
    if (error == QProcess::FailedToStart) {
        m_pollTimer.stop();
        m_proxy.stop();
        m_lastError = tr("Не удалось запустить easytier-core.exe. Проверьте, не заблокировал ли его антивирус.");
        m_mode = Mode::Idle;
        setState(State::Error, m_lastError);
    }
}

void CoopManager::pollPeers()
{
    if (m_stopping || !m_coreProcess || m_coreProcess->state() != QProcess::Running || m_rpcPort == 0) {
        return;
    }
    if (m_cliProcess && m_cliProcess->state() != QProcess::NotRunning) {
        return;
    }

    auto* cli = new QProcess(this);
    cli->setWorkingDirectory(engineDirectory());
    configureNoConsoleWindow(cli);
    connect(cli, qOverload<int, QProcess::ExitStatus>(&QProcess::finished), this, &CoopManager::onCliFinished);
    m_cliProcess = cli;

    cli->start(cliBinaryPath(),
               { QStringLiteral("-p"), QStringLiteral("127.0.0.1:%1").arg(m_rpcPort), QStringLiteral("-o"), QStringLiteral("json"),
                 QStringLiteral("peer") });
}

void CoopManager::onCliFinished(int exitCode, QProcess::ExitStatus exitStatus)
{
    auto* cli = qobject_cast<QProcess*>(sender());
    if (cli == m_cliProcess) {
        m_cliProcess.clear();
    }
    if (!cli) {
        return;
    }
    const QByteArray raw = cli->readAllStandardOutput();
    cli->deleteLater();

    if (m_stopping || exitStatus != QProcess::NormalExit || exitCode != 0) {
        return;
    }

    QJsonParseError parseErr;
    const QJsonDocument doc = QJsonDocument::fromJson(raw, &parseErr);
    if (parseErr.error != QJsonParseError::NoError || !doc.isArray()) {
        return;
    }

    QList<PeerInfo> roomPeers;
    bool hasRelay = false;
    bool hasRemoteFriend = false;

    const QJsonArray arr = doc.array();
    for (const QJsonValue& val : arr) {
        if (!val.isObject()) {
            continue;
        }
        const QJsonObject obj = val.toObject();
        const QString ipv4 = obj.value(QStringLiteral("ipv4")).toString().trimmed();
        const QString hostname = obj.value(QStringLiteral("hostname")).toString().trimmed();
        const QString cost = obj.value(QStringLiteral("cost")).toString().trimmed();

        // EasyTier lists public relay nodes with empty ipv4 or PublicServer_ prefix
        const bool isPublicRelay = ipv4.isEmpty() || hostname.startsWith(QStringLiteral("PublicServer_"));
        if (isPublicRelay) {
            hasRelay = true;
            continue;
        }

        PeerInfo info;
        info.hostname = hostname.isEmpty() ? ipv4 : hostname;
        info.ipv4 = ipv4;
        info.cost = cost;
        info.latencyMs = obj.value(QStringLiteral("lat_ms")).toString().trimmed();
        info.lossRate = obj.value(QStringLiteral("loss_rate")).toString().trimmed();
        info.protocol = obj.value(QStringLiteral("tunnel_proto")).toString().trimmed();
        info.isLocal = (cost.compare(QStringLiteral("Local"), Qt::CaseInsensitive) == 0);
        if (!info.isLocal) {
            hasRemoteFriend = true;
        }
        roomPeers.append(info);
    }

    m_peers = roomPeers;
    m_relayConnected = hasRelay || hasRemoteFriend;

    if (m_state == State::Starting && m_relayConnected) {
        const QString connectedMsg =
            (m_mode == Mode::Host)
                ? tr("Комната %1 активна — передайте код друзьям").arg(m_roomCode)
                : tr("Подключено к комнате %1 — входите на %2").arg(m_roomCode, guestConnectAddress());
        setState(State::Connected, connectedMsg);
    }

    emit peersUpdated(m_peers, m_relayConnected);
}

quint16 CoopManager::findFreeLocalPort(quint16 preferredPort)
{
    QTcpServer probe;
    if (preferredPort > 0 && probe.listen(QHostAddress::LocalHost, preferredPort)) {
        const quint16 port = probe.serverPort();
        probe.close();
        return port;
    }
    if (probe.listen(QHostAddress::LocalHost, 0)) {
        const quint16 port = probe.serverPort();
        probe.close();
        return port;
    }
    return 0;
}

QString CoopManager::deriveNetworkName(const QString& normalizedCode)
{
    const QByteArray hash = QCryptographicHash::hash(("dimoxlauncher-net-v1:" + normalizedCode).toUtf8(), QCryptographicHash::Sha256);
    return QStringLiteral("dimox-") + QString::fromLatin1(hash.toHex().left(16));
}

QString CoopManager::deriveNetworkSecret(const QString& normalizedCode)
{
    const QByteArray hash = QCryptographicHash::hash(("dimoxlauncher-sec-v1:" + normalizedCode).toUtf8(), QCryptographicHash::Sha256);
    return QString::fromLatin1(hash.toHex().left(24));
}

QString CoopManager::sanitizeHostname(const QString& playerName, Mode mode)
{
    QString out;
    for (const QChar ch : playerName.trimmed()) {
        if (ch.isLetterOrNumber() || ch == QLatin1Char('_') || ch == QLatin1Char('-')) {
            out.append(ch);
        }
    }
    if (out.isEmpty()) {
        out = (mode == Mode::Host) ? QStringLiteral("DimoxHost") : QStringLiteral("DimoxGuest");
    }
    return out.left(28);
}

}  // namespace Coop
