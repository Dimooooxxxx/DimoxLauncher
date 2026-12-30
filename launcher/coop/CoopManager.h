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

#pragma once

#include <QFile>
#include <QFutureWatcher>
#include <QList>
#include <QNetworkReply>
#include <QObject>
#include <QPointer>
#include <QProcess>
#include <QString>
#include <QStringList>
#include <QTimer>

#include "LanPortProxy.h"

namespace Coop {

struct PeerInfo {
    QString hostname;
    QString ipv4;
    QString cost;
    QString latencyMs;
    QString lossRate;
    QString protocol;
    bool isLocal = false;
};

enum class Mode {
    Idle,
    Host,
    Guest,
};

enum class State {
    Stopped,
    DownloadingEngine,
    Starting,
    Connected,
    Error,
};

class CoopManager : public QObject {
    Q_OBJECT

   public:
    static constexpr quint16 kHostProxyPort = 25575;
    static constexpr quint16 kDefaultGuestLocalPort = 25565;

    explicit CoopManager(QObject* parent = nullptr);
    ~CoopManager() override;

    static QString generateRoomCode();
    static QString normalizeRoomCode(const QString& rawCode);
    static QStringList defaultRelayServers();
    static QStringList parseRelayList(const QString& text);

    QString engineDirectory() const;
    QString coreBinaryPath() const;
    QString cliBinaryPath() const;
    bool isEngineInstalled() const;

    Mode mode() const { return m_mode; }
    State state() const { return m_state; }
    bool isActive() const { return m_state == State::Starting || m_state == State::Connected || m_state == State::DownloadingEngine; }

    QString roomCode() const { return m_roomCode; }
    QString statusMessage() const { return m_statusMessage; }
    QString lastError() const { return m_lastError; }

    quint16 detectedLanPort() const { return m_detectedLanPort; }
    quint16 manualHostLanPort() const { return m_manualLanPort; }
    QString selectedProcessName() const { return m_selectedProcessName; }
    QString trackedProcessName() const { return m_trackedProcessName; }
    quint16 activeHostTargetPort() const { return m_proxy.targetPort(); }
    quint16 guestLocalPort() const { return m_guestLocalPort; }
    QString guestConnectAddress() const;

    const QList<PeerInfo>& peers() const { return m_peers; }
    bool isRelayConnected() const { return m_relayConnected; }
    int activeGameConnections() const { return m_proxy.activeConnections(); }

    QStringList configuredRelays() const;
    void setConfiguredRelays(const QStringList& relays);
    void resetRelaysToDefault();

    void startHost(const QString& roomCode, const QString& playerName, quint16 manualLanPort = 0);
    void startGuest(const QString& roomCode, const QString& playerName, quint16 localPort = kDefaultGuestLocalPort);
    void stop();

    void setManualHostLanPort(quint16 port);
    void setHostPortSelection(quint16 manualPort, const QString& processName, const QString& trackedProcessName);
    void inspectGameLogLine(const QString& line);

   signals:
    void stateChanged(Coop::State state, Coop::Mode mode);
    void statusMessageChanged(const QString& message);
    void downloadProgress(qint64 received, qint64 total);
    void peersUpdated(const QList<Coop::PeerInfo>& peers, bool relayConnected);
    void detectedLanPortChanged(quint16 port);
    void hostPortSelectionChanged();
    void activeGameConnectionsChanged(int count);
    void logLineAdded(const QString& line);

   private slots:
    void onCoreOutput();
    void onCoreFinished(int exitCode, QProcess::ExitStatus exitStatus);
    void onCoreError(QProcess::ProcessError error);
    void pollPeers();
    void pollTrackedProcessPort();
    void onCliFinished(int exitCode, QProcess::ExitStatus exitStatus);
    void onDownloadReadyRead();
    void onDownloadProgress(qint64 received, qint64 total);
    void onDownloadFinished();

   private:
    struct PendingStart {
        Mode mode = Mode::Idle;
        QString roomCode;
        QString playerName;
        quint16 port = 0;
    };

    void setState(State state, const QString& message = QString());
    void beginEngineDownload();
    void launchPendingSession();
    void launchEasyTierCore(const PendingStart& cfg);
    void stopProcessesOnly();
    static quint16 findFreeLocalPort(quint16 preferredPort);
    static QString deriveNetworkName(const QString& normalizedCode);
    static QString deriveNetworkSecret(const QString& normalizedCode);
    static QString sanitizeHostname(const QString& playerName, Mode mode);

    LanPortProxy m_proxy;
    QPointer<QProcess> m_coreProcess;
    QPointer<QProcess> m_cliProcess;
    QTimer m_pollTimer;

    QPointer<QNetworkReply> m_downloadReply;
    std::unique_ptr<QFile> m_downloadFile;
    QString m_downloadTempPath;
    QFutureWatcher<QString> m_extractWatcher;

    Mode m_mode = Mode::Idle;
    State m_state = State::Stopped;
    QString m_roomCode;
    QString m_statusMessage;
    QString m_lastError;

    quint16 m_rpcPort = 0;
    quint16 m_detectedLanPort = 0;
    quint16 m_manualLanPort = 0;
    QString m_selectedProcessName;
    QString m_trackedProcessName;
    quint16 m_guestLocalPort = kDefaultGuestLocalPort;
    QTimer m_trackTimer;

    QList<PeerInfo> m_peers;
    bool m_relayConnected = false;
    bool m_stopping = false;
    PendingStart m_pendingStart;
};

}  // namespace Coop
