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

#include "LocalPortScanner.h"

#include <QFileInfo>
#include <QHash>
#include <QSet>
#include <algorithm>
#include <vector>

#ifdef Q_OS_WIN
// clang-format off
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <iphlpapi.h>
#include <psapi.h>
#include <tlhelp32.h>
// clang-format on
#endif

namespace Coop {

namespace {

bool isMinecraftProcessName(const QString& lowerName)
{
    return lowerName == QStringLiteral("javaw.exe") || lowerName == QStringLiteral("java.exe") ||
           lowerName.contains(QStringLiteral("minecraft"));
}

bool isInternalCoopProcess(const QString& lowerName)
{
    return lowerName == QStringLiteral("easytier-core.exe") || lowerName == QStringLiteral("easytier-cli.exe");
}

bool isKnownBackgroundProcess(const QString& lowerName, const QString& lowerPath)
{
    if (isMinecraftProcessName(lowerName)) {
        return false;
    }

    static const QSet<QString> kSystemNames = {
        QStringLiteral("system"),
        QStringLiteral("idle"),
        QStringLiteral("svchost.exe"),
        QStringLiteral("services.exe"),
        QStringLiteral("lsass.exe"),
        QStringLiteral("wininit.exe"),
        QStringLiteral("spoolsv.exe"),
        QStringLiteral("dllhost.exe"),
        QStringLiteral("dashost.exe"),
        QStringLiteral("wmiprvse.exe"),
        QStringLiteral("searchhost.exe"),
        QStringLiteral("runtimebroker.exe"),
        QStringLiteral("sihost.exe"),
        QStringLiteral("taskhostw.exe"),
        QStringLiteral("msmpeng.exe"),
        QStringLiteral("nissrv.exe"),
        QStringLiteral("securityhealthservice.exe"),
        QStringLiteral("aggregatorhost.exe"),
        QStringLiteral("fontdrvhost.exe"),
        QStringLiteral("dwm.exe"),
        QStringLiteral("ctfmon.exe"),
        QStringLiteral("conhost.exe"),
        QStringLiteral("backgroundtaskhost.exe"),
        QStringLiteral("applicationframehost.exe"),
        QStringLiteral("shellexperiencehost.exe"),
        QStringLiteral("startmenuexperiencehost.exe"),
        QStringLiteral("widgets.exe"),
        QStringLiteral("widgetservice.exe"),
        QStringLiteral("lsaiso.exe"),
    };

    if (kSystemNames.contains(lowerName)) {
        return true;
    }
    if (!lowerPath.isEmpty() &&
        (lowerPath.contains(QStringLiteral("\\windows\\system32\\")) || lowerPath.contains(QStringLiteral("\\windows\\syswow64\\")) ||
         lowerPath.contains(QStringLiteral("\\windows\\systemapps\\")))) {
        return true;
    }
    return false;
}

#ifdef Q_OS_WIN
QString formatIpv4(DWORD addrNetOrder)
{
    IN_ADDR addr{};
    addr.S_un.S_addr = addrNetOrder;
    char buf[INET_ADDRSTRLEN] = {};
    if (InetNtopA(AF_INET, &addr, buf, sizeof(buf))) {
        return QString::fromLatin1(buf);
    }
    return QStringLiteral("0.0.0.0");
}

QString formatIpv6(const UCHAR rawAddr[16])
{
    IN6_ADDR addr{};
    memcpy(&addr, rawAddr, 16);
    char buf[INET6_ADDRSTRLEN] = {};
    if (InetNtopA(AF_INET6, &addr, buf, sizeof(buf))) {
        return QString::fromLatin1(buf);
    }
    return QStringLiteral("::");
}

bool isLanIpv4String(const QString& ip)
{
    if (ip == QStringLiteral("127.0.0.1") || ip == QStringLiteral("0.0.0.0") || ip == QStringLiteral("::1") ||
        ip == QStringLiteral("::")) {
        return false;
    }
    return ip.startsWith(QStringLiteral("192.168.")) || ip.startsWith(QStringLiteral("10.")) || ip.startsWith(QStringLiteral("172."));
}

QHash<quint32, QString> snapshotProcessNames()
{
    QHash<quint32, QString> map;
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) {
        return map;
    }
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (Process32FirstW(snap, &entry)) {
        do {
            map.insert(static_cast<quint32>(entry.th32ProcessID), QString::fromWCharArray(entry.szExeFile));
        } while (Process32NextW(snap, &entry));
    }
    CloseHandle(snap);
    return map;
}

void fillProcessMetadata(quint32 pid, const QHash<quint32, QString>& snapNames, ProcessPortGroup& group)
{
    group.pid = pid;
    if (pid == 0) {
        group.processName = QStringLiteral("System Idle");
        group.isBackgroundService = true;
        return;
    }
    if (pid == 4) {
        group.processName = QStringLiteral("System");
        group.isBackgroundService = true;
        return;
    }

    HANDLE hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, FALSE, pid);
    if (!hProc) {
        hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    }

    if (hProc) {
        wchar_t pathBuf[MAX_PATH * 2] = {};
        DWORD size = static_cast<DWORD>(std::size(pathBuf));
        if (QueryFullProcessImageNameW(hProc, 0, pathBuf, &size)) {
            group.executablePath = QString::fromWCharArray(pathBuf, static_cast<int>(size));
            group.processName = QFileInfo(group.executablePath).fileName();
        }

        PROCESS_MEMORY_COUNTERS pmc{};
        pmc.cb = sizeof(pmc);
        if (GetProcessMemoryInfo(hProc, &pmc, sizeof(pmc))) {
            group.memoryMb = static_cast<quint64>(pmc.WorkingSetSize / (1024ULL * 1024ULL));
        }
        CloseHandle(hProc);
    }

    if (group.processName.isEmpty()) {
        group.processName = snapNames.value(pid, QStringLiteral("PID %1").arg(pid));
    }

    const QString lowerName = group.processName.toLower();
    const QString lowerPath = group.executablePath.toLower();
    group.isMinecraftCandidate = isMinecraftProcessName(lowerName);
    group.isBackgroundService = isKnownBackgroundProcess(lowerName, lowerPath);
}

void addPortUnique(QHash<quint32, QList<ListeningPortEntry>>& pidPorts,
                   quint32 pid,
                   const QString& proto,
                   quint16 port,
                   const QString& addr)
{
    if (port == 0) {
        return;
    }
    auto& list = pidPorts[pid];
    for (const auto& existing : list) {
        if (existing.protocol == proto && existing.port == port && existing.address == addr) {
            return;
        }
    }
    ListeningPortEntry e;
    e.protocol = proto;
    e.port = port;
    e.address = addr;
    e.isLanAddress = isLanIpv4String(addr);
    e.isEphemeral = (port >= 49152);
    list.append(e);
}
#endif

}  // namespace

QList<ProcessPortGroup> LocalPortScanner::scan()
{
    QList<ProcessPortGroup> result;
#ifdef Q_OS_WIN
    const quint32 selfPid = static_cast<quint32>(GetCurrentProcessId());
    QHash<quint32, QList<ListeningPortEntry>> pidPorts;

    // 1. TCP IPv4 listeners
    {
        DWORD bufSize = 0;
        if (GetExtendedTcpTable(nullptr, &bufSize, FALSE, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) == ERROR_INSUFFICIENT_BUFFER &&
            bufSize > 0) {
            std::vector<BYTE> buf(bufSize);
            if (GetExtendedTcpTable(buf.data(), &bufSize, FALSE, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) == NO_ERROR) {
                const auto* tbl = reinterpret_cast<const MIB_TCPTABLE_OWNER_PID*>(buf.data());
                for (DWORD i = 0; i < tbl->dwNumEntries; ++i) {
                    const auto& row = tbl->table[i];
                    const quint16 port = ntohs(static_cast<u_short>(row.dwLocalPort));
                    if (row.dwOwningPid == selfPid && port == 25575) {
                        continue;
                    }
                    addPortUnique(pidPorts, row.dwOwningPid, QStringLiteral("TCP"), port, formatIpv4(row.dwLocalAddr));
                }
            }
        }
    }

    // 2. TCP IPv6 listeners
    {
        DWORD bufSize = 0;
        if (GetExtendedTcpTable(nullptr, &bufSize, FALSE, AF_INET6, TCP_TABLE_OWNER_PID_LISTENER, 0) == ERROR_INSUFFICIENT_BUFFER &&
            bufSize > 0) {
            std::vector<BYTE> buf(bufSize);
            if (GetExtendedTcpTable(buf.data(), &bufSize, FALSE, AF_INET6, TCP_TABLE_OWNER_PID_LISTENER, 0) == NO_ERROR) {
                const auto* tbl = reinterpret_cast<const MIB_TCP6TABLE_OWNER_PID*>(buf.data());
                for (DWORD i = 0; i < tbl->dwNumEntries; ++i) {
                    const auto& row = tbl->table[i];
                    const quint16 port = ntohs(static_cast<u_short>(row.dwLocalPort));
                    if (row.dwOwningPid == selfPid && port == 25575) {
                        continue;
                    }
                    addPortUnique(pidPorts, row.dwOwningPid, QStringLiteral("TCP"), port, formatIpv6(row.ucLocalAddr));
                }
            }
        }
    }

    // 3. UDP IPv4 endpoints
    {
        DWORD bufSize = 0;
        if (GetExtendedUdpTable(nullptr, &bufSize, FALSE, AF_INET, UDP_TABLE_OWNER_PID, 0) == ERROR_INSUFFICIENT_BUFFER && bufSize > 0) {
            std::vector<BYTE> buf(bufSize);
            if (GetExtendedUdpTable(buf.data(), &bufSize, FALSE, AF_INET, UDP_TABLE_OWNER_PID, 0) == NO_ERROR) {
                const auto* tbl = reinterpret_cast<const MIB_UDPTABLE_OWNER_PID*>(buf.data());
                for (DWORD i = 0; i < tbl->dwNumEntries; ++i) {
                    const auto& row = tbl->table[i];
                    const quint16 port = ntohs(static_cast<u_short>(row.dwLocalPort));
                    addPortUnique(pidPorts, row.dwOwningPid, QStringLiteral("UDP"), port, formatIpv4(row.dwLocalAddr));
                }
            }
        }
    }

    // 4. UDP IPv6 endpoints
    {
        DWORD bufSize = 0;
        if (GetExtendedUdpTable(nullptr, &bufSize, FALSE, AF_INET6, UDP_TABLE_OWNER_PID, 0) == ERROR_INSUFFICIENT_BUFFER && bufSize > 0) {
            std::vector<BYTE> buf(bufSize);
            if (GetExtendedUdpTable(buf.data(), &bufSize, FALSE, AF_INET6, UDP_TABLE_OWNER_PID, 0) == NO_ERROR) {
                const auto* tbl = reinterpret_cast<const MIB_UDP6TABLE_OWNER_PID*>(buf.data());
                for (DWORD i = 0; i < tbl->dwNumEntries; ++i) {
                    const auto& row = tbl->table[i];
                    const quint16 port = ntohs(static_cast<u_short>(row.dwLocalPort));
                    addPortUnique(pidPorts, row.dwOwningPid, QStringLiteral("UDP"), port, formatIpv6(row.ucLocalAddr));
                }
            }
        }
    }

    const QHash<quint32, QString> snapNames = snapshotProcessNames();

    for (auto it = pidPorts.constBegin(); it != pidPorts.constEnd(); ++it) {
        if (it.value().isEmpty()) {
            continue;
        }
        ProcessPortGroup group;
        fillProcessMetadata(it.key(), snapNames, group);
        if (isInternalCoopProcess(group.processName.toLower())) {
            continue;
        }
        group.ports = it.value();
        std::sort(group.ports.begin(), group.ports.end(), [](const ListeningPortEntry& a, const ListeningPortEntry& b) {
            if (a.protocol != b.protocol) {
                return a.protocol == QStringLiteral("TCP");
            }
            if (a.port != b.port) {
                return a.port < b.port;
            }
            return a.address < b.address;
        });
        result.append(std::move(group));
    }

    std::sort(result.begin(), result.end(), [](const ProcessPortGroup& a, const ProcessPortGroup& b) {
        if (a.isMinecraftCandidate != b.isMinecraftCandidate) {
            return a.isMinecraftCandidate;
        }
        if (a.isBackgroundService != b.isBackgroundService) {
            return !a.isBackgroundService;
        }
        if (a.memoryMb != b.memoryMb) {
            return a.memoryMb > b.memoryMb;
        }
        return a.processName.compare(b.processName, Qt::CaseInsensitive) < 0;
    });
#endif
    return result;
}

quint16 LocalPortScanner::findBestTcpPortForProcess(const QString& processName, quint16 excludePort)
{
    if (processName.trimmed().isEmpty()) {
        return 0;
    }
    const QList<ProcessPortGroup> groups = scan();
    quint16 fallbackPort = 0;
    for (const auto& group : groups) {
        if (group.processName.compare(processName, Qt::CaseInsensitive) != 0) {
            continue;
        }
        for (const auto& entry : group.ports) {
            if (entry.protocol != QStringLiteral("TCP") || entry.port == excludePort) {
                continue;
            }
            // Prefer Minecraft default 25565 or wildcard 0.0.0.0 / :: bindings (Minecraft LAN listens on 0.0.0.0 / ::)
            if (entry.port == 25565) {
                return entry.port;
            }
            if (entry.address == QStringLiteral("0.0.0.0") || entry.address == QStringLiteral("::") || entry.isLanAddress) {
                return entry.port;
            }
            if (fallbackPort == 0) {
                fallbackPort = entry.port;
            }
        }
    }
    return fallbackPort;
}

}  // namespace Coop
