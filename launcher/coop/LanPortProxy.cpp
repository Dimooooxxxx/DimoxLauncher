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

#include "LanPortProxy.h"

#include <QAbstractSocket>
#include <QHostAddress>

LanPortProxy::LanPortProxy(QObject* parent) : QObject(parent), m_server(this)
{
    connect(&m_server, &QTcpServer::newConnection, this, &LanPortProxy::onNewConnection);
}

LanPortProxy::~LanPortProxy()
{
    stop();
}

bool LanPortProxy::start(quint16 listenPort)
{
    stop();
    m_lastError.clear();

    if (!m_server.listen(QHostAddress::LocalHost, listenPort)) {
        m_lastError = m_server.errorString();
        return false;
    }
    return true;
}

void LanPortProxy::stop()
{
    if (m_server.isListening()) {
        m_server.close();
    }

    const auto sockets = findChildren<QTcpSocket*>();
    for (auto* sock : sockets) {
        sock->disconnect(this);
        sock->abort();
        sock->deleteLater();
    }

    if (m_activeConnections != 0) {
        m_activeConnections = 0;
        emit activeConnectionsChanged(0);
    }
}

bool LanPortProxy::isListening() const
{
    return m_server.isListening();
}

quint16 LanPortProxy::listenPort() const
{
    return m_server.serverPort();
}

void LanPortProxy::setTargetPort(quint16 targetPort)
{
    m_targetPort = targetPort;
}

void LanPortProxy::onNewConnection()
{
    while (m_server.hasPendingConnections()) {
        QTcpSocket* client = m_server.nextPendingConnection();
        if (!client) {
            continue;
        }
        client->setParent(this);

        if (m_targetPort == 0) {
            client->disconnectFromHost();
            client->deleteLater();
            continue;
        }

        client->setSocketOption(QAbstractSocket::LowDelayOption, 1);

        auto* upstream = new QTcpSocket(this);
        upstream->setSocketOption(QAbstractSocket::LowDelayOption, 1);

        QPointer<QTcpSocket> clientPtr(client);
        QPointer<QTcpSocket> upstreamPtr(upstream);

        auto tracked = std::make_shared<bool>(true);
        ++m_activeConnections;
        emit activeConnectionsChanged(m_activeConnections);

        auto cleanup = [this, clientPtr, upstreamPtr, tracked]() {
            if (*tracked) {
                *tracked = false;
                if (m_activeConnections > 0) {
                    --m_activeConnections;
                    emit activeConnectionsChanged(m_activeConnections);
                }
            }
            if (clientPtr) {
                if (clientPtr->state() != QAbstractSocket::UnconnectedState) {
                    clientPtr->disconnectFromHost();
                }
                clientPtr->deleteLater();
            }
            if (upstreamPtr) {
                if (upstreamPtr->state() != QAbstractSocket::UnconnectedState) {
                    upstreamPtr->disconnectFromHost();
                }
                upstreamPtr->deleteLater();
            }
        };

        connect(client, &QTcpSocket::readyRead, upstream, [clientPtr, upstreamPtr]() {
            if (clientPtr && upstreamPtr && upstreamPtr->state() == QAbstractSocket::ConnectedState) {
                upstreamPtr->write(clientPtr->readAll());
            }
        });

        connect(upstream, &QTcpSocket::connected, client, [clientPtr, upstreamPtr]() {
            if (clientPtr && upstreamPtr && clientPtr->bytesAvailable() > 0) {
                upstreamPtr->write(clientPtr->readAll());
            }
        });

        connect(upstream, &QTcpSocket::readyRead, client, [clientPtr, upstreamPtr]() {
            if (clientPtr && upstreamPtr && clientPtr->state() == QAbstractSocket::ConnectedState) {
                clientPtr->write(upstreamPtr->readAll());
            }
        });

        connect(client, &QTcpSocket::disconnected, this, cleanup);
        connect(upstream, &QTcpSocket::disconnected, this, cleanup);
        connect(client, &QTcpSocket::errorOccurred, this, [cleanup](QAbstractSocket::SocketError) { cleanup(); });
        connect(upstream, &QTcpSocket::errorOccurred, this, [cleanup](QAbstractSocket::SocketError) { cleanup(); });

        upstream->connectToHost(QHostAddress::LocalHost, m_targetPort);
    }
}
