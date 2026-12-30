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

#include <QDialog>
#include <QList>

#include "coop/CoopManager.h"

class QFrame;
class QLabel;
class QLineEdit;
class QPlainTextEdit;
class QProgressBar;
class QPushButton;
class QSpinBox;
class QStackedWidget;
class QTableWidget;
class QToolButton;
class QWidget;

class CoopDialog : public QDialog {
    Q_OBJECT

   public:
    explicit CoopDialog(QWidget* parent = nullptr);
    ~CoopDialog() override = default;

   private slots:
    void onSelectHostMode();
    void onSelectGuestMode();
    void onHostToggleClicked();
    void onGuestToggleClicked();
    void onCopyRoomCodeClicked();
    void onRegenerateCodeClicked();
    void onCopyGuestAddressClicked();
    void onChoosePortClicked();
    void onSaveRelaysClicked();
    void onResetRelaysClicked();

    void onCoopStateChanged(Coop::State state, Coop::Mode mode);
    void onStatusMessageChanged(const QString& message);
    void onDownloadProgress(qint64 received, qint64 total);
    void onPeersUpdated(const QList<Coop::PeerInfo>& peers, bool relayConnected);
    void onDetectedLanPortChanged(quint16 port);
    void onLogLineAdded(const QString& line);

   private:
    void buildUi();
    void syncFromManager();
    void updateLanPortIndicator();
    void updateStatusVisuals(Coop::State state, Coop::Mode mode);
    static void setButtonRole(QPushButton* button, bool primary, bool destructive);
    QString currentPlayerName() const;

    Coop::CoopManager* m_coop = nullptr;

    // Status banner
    QLabel* m_statusDot = nullptr;
    QLabel* m_statusTitle = nullptr;
    QLabel* m_statusSubtitle = nullptr;
    QLabel* m_engineBadge = nullptr;
    QProgressBar* m_downloadBar = nullptr;

    // Segmented mode switch + stack
    QPushButton* m_hostSegmentBtn = nullptr;
    QPushButton* m_guestSegmentBtn = nullptr;
    QStackedWidget* m_modeStack = nullptr;

    // Host page widgets
    QLineEdit* m_hostCodeEdit = nullptr;
    QPushButton* m_copyCodeBtn = nullptr;
    QPushButton* m_regenCodeBtn = nullptr;
    QLabel* m_lanPortStatusLabel = nullptr;
    QPushButton* m_choosePortBtn = nullptr;
    QPushButton* m_hostActionBtn = nullptr;

    // Guest page widgets
    QLineEdit* m_guestCodeEdit = nullptr;
    QSpinBox* m_guestPortSpin = nullptr;
    QPushButton* m_guestActionBtn = nullptr;
    QFrame* m_guestAddressCard = nullptr;
    QLabel* m_guestAddressLabel = nullptr;
    QPushButton* m_copyAddressBtn = nullptr;

    // Peer table
    QLabel* m_peersHeaderLabel = nullptr;
    QLabel* m_peersEmptyLabel = nullptr;
    QTableWidget* m_peersTable = nullptr;

    // Advanced collapsible section
    QToolButton* m_advancedToggle = nullptr;
    QFrame* m_advancedContainer = nullptr;
    QPlainTextEdit* m_relaysEdit = nullptr;
    QPushButton* m_saveRelaysBtn = nullptr;
    QPushButton* m_resetRelaysBtn = nullptr;
    QPlainTextEdit* m_logView = nullptr;
};
