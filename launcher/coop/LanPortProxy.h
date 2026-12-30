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

#include <QObject>
#include <QPointer>
#include <QTcpServer>
#include <QTcpSocket>

class LanPortProxy : public QObject {
    Q_OBJECT

   public:
    explicit LanPortProxy(QObject* parent = nullptr);
    ~LanPortProxy() override;

    bool start(quint16 listenPort);
    void stop();

    bool isListening() const;
    quint16 listenPort() const;

    void setTargetPort(quint16 targetPort);
    quint16 targetPort() const { return m_targetPort; }

    int activeConnections() const { return m_activeConnections; }
    QString lastError() const { return m_lastError; }

   signals:
    void activeConnectionsChanged(int count);

   private slots:
    void onNewConnection();

   private:
    QTcpServer m_server;
    quint16 m_targetPort = 0;
    int m_activeConnections = 0;
    QString m_lastError;
};
