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
#include <QString>

#include "coop/LocalPortScanner.h"

class QCheckBox;
class QLabel;
class QLineEdit;
class QPushButton;
class QScrollArea;
class QSpinBox;
class QVBoxLayout;
class QWidget;

class PortPickerDialog : public QDialog {
    Q_OBJECT

   public:
    explicit PortPickerDialog(quint16 initialPort,
                              const QString& initialProcessName,
                              const QString& initialTrackedProcess,
                              QWidget* parent = nullptr);
    ~PortPickerDialog() override = default;

    quint16 selectedPort() const { return m_selectedPort; }
    QString selectedProcessName() const { return m_selectedProcessName; }
    QString trackedProcessName() const { return m_trackedProcessName; }

   private slots:
    void refreshProcesses();
    void rebuildList();
    void onManualSpinChanged(int value);
    void onResetAutoClicked();

   private:
    void buildUi();
    void updateSelectionSummary();

    QList<Coop::ProcessPortGroup> m_groups;

    quint16 m_selectedPort = 0;
    QString m_selectedProcessName;
    QString m_trackedProcessName;
    bool m_updatingSpin = false;

    QLineEdit* m_searchEdit = nullptr;
    QPushButton* m_refreshBtn = nullptr;
    QCheckBox* m_hideEphemeralCheck = nullptr;
    QCheckBox* m_showBackgroundCheck = nullptr;
    QCheckBox* m_showUdpCheck = nullptr;

    QScrollArea* m_scrollArea = nullptr;
    QWidget* m_listContainer = nullptr;
    QVBoxLayout* m_listLayout = nullptr;

    QSpinBox* m_manualPortSpin = nullptr;
    QLabel* m_selectionSummary = nullptr;
    QPushButton* m_autoBtn = nullptr;
    QPushButton* m_cancelBtn = nullptr;
    QPushButton* m_doneBtn = nullptr;
};
