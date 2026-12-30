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

#include <QList>
#include <QString>
#include <QtGlobal>

namespace Coop {

struct ListeningPortEntry {
    QString protocol;  // "TCP" or "UDP"
    quint16 port = 0;
    QString address;  // e.g. "127.0.0.1", "0.0.0.0", "192.168.3.8", "::"
    bool isLanAddress = false;
    bool isEphemeral = false;
};

struct ProcessPortGroup {
    quint32 pid = 0;
    QString processName;
    QString executablePath;
    quint64 memoryMb = 0;
    bool isBackgroundService = false;
    bool isMinecraftCandidate = false;
    QList<ListeningPortEntry> ports;
};

class LocalPortScanner {
   public:
    static QList<ProcessPortGroup> scan();
    static quint16 findBestTcpPortForProcess(const QString& processName, quint16 excludePort = 0);
};

}  // namespace Coop
