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

#include "PortPickerDialog.h"

#include <QCheckBox>
#include <QFont>
#include <QFrame>
#include <QGridLayout>
#include <QHBoxLayout>
#include <QIcon>
#include <QLabel>
#include <QLineEdit>
#include <QMouseEvent>
#include <QPushButton>
#include <QScrollArea>
#include <QSpinBox>
#include <QStyle>
#include <QVBoxLayout>

#include "Application.h"

namespace {

class PortChipButton : public QFrame {
    Q_OBJECT

   public:
    PortChipButton(const Coop::ListeningPortEntry& entry, bool selected, QWidget* parent = nullptr)
        : QFrame(parent), m_entry(entry), m_selectable(entry.protocol == QStringLiteral("TCP"))
    {
        setObjectName(QStringLiteral("portChip"));
        setFrameShape(QFrame::NoFrame);
        setFixedSize(116, 48);
        setCursor(m_selectable ? Qt::PointingHandCursor : Qt::ArrowCursor);
        setProperty("selected", selected);
        setProperty("udpOnly", !m_selectable);

        auto* lay = new QVBoxLayout(this);
        lay->setContentsMargins(10, 6, 10, 6);
        lay->setSpacing(1);

        auto* topLabel = new QLabel(QStringLiteral("<b>%1</b> %2").arg(entry.protocol).arg(entry.port), this);
        topLabel->setObjectName(QStringLiteral("portChipTop"));
        topLabel->setAttribute(Qt::WA_TransparentForMouseEvents);
        lay->addWidget(topLabel);

        auto* addrLabel = new QLabel(entry.address, this);
        addrLabel->setObjectName(entry.isLanAddress ? QStringLiteral("portChipAddrLan") : QStringLiteral("portChipAddr"));
        QFont f = addrLabel->font();
        f.setPointSize(qMax(8, f.pointSize() - 1));
        addrLabel->setFont(f);
        addrLabel->setAttribute(Qt::WA_TransparentForMouseEvents);
        lay->addWidget(addrLabel);

        if (!m_selectable) {
            setToolTip(tr("UDP-порт (для справки). Minecraft использует TCP."));
        } else {
            setToolTip(tr("Выбрать TCP %1 (%2)").arg(entry.port).arg(entry.address));
        }
    }

    const Coop::ListeningPortEntry& entry() const { return m_entry; }

    void setSelected(bool sel)
    {
        setProperty("selected", sel);
        style()->unpolish(this);
        style()->polish(this);
        update();
    }

   signals:
    void clicked();
    void doubleClicked();

   protected:
    void mousePressEvent(QMouseEvent* event) override
    {
        if (m_selectable && event->button() == Qt::LeftButton) {
            emit clicked();
        }
        QFrame::mousePressEvent(event);
    }

    void mouseDoubleClickEvent(QMouseEvent* event) override
    {
        if (m_selectable && event->button() == Qt::LeftButton) {
            emit doubleClicked();
        }
        QFrame::mouseDoubleClickEvent(event);
    }

   private:
    Coop::ListeningPortEntry m_entry;
    bool m_selectable = true;
};

}  // namespace

PortPickerDialog::PortPickerDialog(quint16 initialPort,
                                   const QString& initialProcessName,
                                   const QString& initialTrackedProcess,
                                   QWidget* parent)
    : QDialog(parent),
      m_selectedPort(initialPort),
      m_selectedProcessName(initialProcessName),
      m_trackedProcessName(initialTrackedProcess)
{
    setObjectName(QStringLiteral("portPickerDialog"));
    setWindowTitle(tr("Выбор портов"));
    setWindowIcon(APPLICATION->logo());
    setMinimumSize(560, 560);
    resize(590, 640);

    buildUi();
    refreshProcesses();
}

void PortPickerDialog::buildUi()
{
    auto* root = new QVBoxLayout(this);
    root->setContentsMargins(16, 16, 16, 16);
    root->setSpacing(10);

    // Search + refresh row
    auto* topRow = new QHBoxLayout();
    topRow->setSpacing(8);

    m_searchEdit = new QLineEdit(this);
    m_searchEdit->setPlaceholderText(tr("Поиск по имени процесса или порту (например javaw, 25565)..."));
    m_searchEdit->setFixedHeight(36);
    m_searchEdit->setClearButtonEnabled(true);
    connect(m_searchEdit, &QLineEdit::textChanged, this, &PortPickerDialog::rebuildList);
    topRow->addWidget(m_searchEdit, 1);

    m_refreshBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("refresh")), tr("Обновить"), this);
    m_refreshBtn->setFixedHeight(36);
    m_refreshBtn->setAutoDefault(false);
    connect(m_refreshBtn, &QPushButton::clicked, this, &PortPickerDialog::refreshProcesses);
    topRow->addWidget(m_refreshBtn);

    root->addLayout(topRow);

    // Filter checkboxes (like Porthole)
    auto* filtersCol = new QVBoxLayout();
    filtersCol->setSpacing(6);

    auto* filterRow1 = new QHBoxLayout();
    filterRow1->setSpacing(16);

    m_hideEphemeralCheck = new QCheckBox(tr("Скрыть временные порты"), this);
    m_hideEphemeralCheck->setChecked(false);
    m_hideEphemeralCheck->setToolTip(tr("Скрывать системные порты >= 49152 у прочих программ (порты Minecraft/Java показываются всегда)."));
    connect(m_hideEphemeralCheck, &QCheckBox::toggled, this, &PortPickerDialog::rebuildList);
    filterRow1->addWidget(m_hideEphemeralCheck);

    m_showUdpCheck = new QCheckBox(tr("Показывать UDP"), this);
    m_showUdpCheck->setChecked(true);
    connect(m_showUdpCheck, &QCheckBox::toggled, this, &PortPickerDialog::rebuildList);
    filterRow1->addWidget(m_showUdpCheck);

    filterRow1->addStretch(1);
    filtersCol->addLayout(filterRow1);

    m_showBackgroundCheck = new QCheckBox(tr("Фоновые службы (0)"), this);
    m_showBackgroundCheck->setChecked(false);
    connect(m_showBackgroundCheck, &QCheckBox::toggled, this, &PortPickerDialog::rebuildList);
    filtersCol->addWidget(m_showBackgroundCheck);

    root->addLayout(filtersCol);

    // Scrollable process list
    m_scrollArea = new QScrollArea(this);
    m_scrollArea->setObjectName(QStringLiteral("portPickerScroll"));
    m_scrollArea->setFrameShape(QFrame::NoFrame);
    m_scrollArea->setWidgetResizable(true);
    m_scrollArea->setHorizontalScrollBarPolicy(Qt::ScrollBarAlwaysOff);

    m_listContainer = new QWidget(m_scrollArea);
    m_listContainer->setObjectName(QStringLiteral("portPickerList"));
    m_listLayout = new QVBoxLayout(m_listContainer);
    m_listLayout->setContentsMargins(0, 2, 6, 2);
    m_listLayout->setSpacing(10);
    m_scrollArea->setWidget(m_listContainer);

    root->addWidget(m_scrollArea, 1);

    // Bottom bar: manual port + Cancel / Done
    auto* bottomCard = new QFrame(this);
    bottomCard->setObjectName(QStringLiteral("coopSubCard"));
    bottomCard->setFrameShape(QFrame::NoFrame);
    auto* bottomCardLay = new QHBoxLayout(bottomCard);
    bottomCardLay->setContentsMargins(12, 10, 12, 10);
    bottomCardLay->setSpacing(10);

    auto* manualLbl = new QLabel(tr("Порт вручную:"), bottomCard);
    manualLbl->setObjectName(QStringLiteral("coopMutedLabel"));
    bottomCardLay->addWidget(manualLbl);

    m_manualPortSpin = new QSpinBox(bottomCard);
    m_manualPortSpin->setRange(0, 65535);
    m_manualPortSpin->setSpecialValueText(tr("Авто"));
    m_manualPortSpin->setValue(m_selectedPort);
    m_manualPortSpin->setFixedSize(98, 32);
    connect(m_manualPortSpin, qOverload<int>(&QSpinBox::valueChanged), this, &PortPickerDialog::onManualSpinChanged);
    bottomCardLay->addWidget(m_manualPortSpin);

    m_selectionSummary = new QLabel(bottomCard);
    m_selectionSummary->setObjectName(QStringLiteral("coopMutedLabel"));
    m_selectionSummary->setWordWrap(false);
    bottomCardLay->addWidget(m_selectionSummary, 1);

    m_autoBtn = new QPushButton(tr("Авто"), bottomCard);
    m_autoBtn->setFixedHeight(32);
    m_autoBtn->setAutoDefault(false);
    m_autoBtn->setToolTip(tr("Сбросить выбор и вернуться к автоопределению LAN-порта Minecraft"));
    connect(m_autoBtn, &QPushButton::clicked, this, &PortPickerDialog::onResetAutoClicked);
    bottomCardLay->addWidget(m_autoBtn);

    root->addWidget(bottomCard);

    auto* actionRow = new QHBoxLayout();
    actionRow->setSpacing(8);
    actionRow->addStretch(1);

    m_cancelBtn = new QPushButton(tr("Отмена"), this);
    m_cancelBtn->setFixedHeight(36);
    m_cancelBtn->setMinimumWidth(96);
    m_cancelBtn->setAutoDefault(false);
    connect(m_cancelBtn, &QPushButton::clicked, this, &QDialog::reject);
    actionRow->addWidget(m_cancelBtn);

    m_doneBtn = new QPushButton(tr("Готово"), this);
    m_doneBtn->setFixedHeight(36);
    m_doneBtn->setMinimumWidth(104);
    m_doneBtn->setProperty("primaryAction", true);
    connect(m_doneBtn, &QPushButton::clicked, this, &QDialog::accept);
    actionRow->addWidget(m_doneBtn);

    root->addLayout(actionRow);
    updateSelectionSummary();
}

void PortPickerDialog::refreshProcesses()
{
    m_groups = Coop::LocalPortScanner::scan();
    rebuildList();
}

void PortPickerDialog::rebuildList()
{
    while (QLayoutItem* item = m_listLayout->takeAt(0)) {
        if (QWidget* w = item->widget()) {
            w->deleteLater();
        }
        delete item;
    }

    const QString query = m_searchEdit->text().trimmed().toLower();
    const bool hideEphemeral = m_hideEphemeralCheck->isChecked();
    const bool showBackground = m_showBackgroundCheck->isChecked();
    const bool showUdp = m_showUdpCheck->isChecked();

    int backgroundCount = 0;
    int shownCount = 0;

    for (const auto& group : m_groups) {
        QList<Coop::ListeningPortEntry> visiblePorts;
        for (const auto& entry : group.ports) {
            if (!showUdp && entry.protocol != QStringLiteral("TCP")) {
                continue;
            }
            if (hideEphemeral && entry.isEphemeral && !group.isMinecraftCandidate) {
                continue;
            }
            if (!query.isEmpty()) {
                const bool nameMatch = group.processName.toLower().contains(query);
                const bool portMatch = QString::number(entry.port).contains(query);
                const bool addrMatch = entry.address.toLower().contains(query);
                if (!nameMatch && !portMatch && !addrMatch) {
                    continue;
                }
            }
            visiblePorts.append(entry);
        }

        if (visiblePorts.isEmpty()) {
            continue;
        }

        if (group.isBackgroundService) {
            ++backgroundCount;
            if (!showBackground && query.isEmpty()) {
                continue;
            }
        }

        ++shownCount;

        auto* card = new QFrame(m_listContainer);
        card->setObjectName(QStringLiteral("portProcessCard"));
        card->setFrameShape(QFrame::NoFrame);
        auto* cardLay = new QVBoxLayout(card);
        cardLay->setContentsMargins(12, 10, 12, 12);
        cardLay->setSpacing(10);

        // Header: [process pill] [Minecraft badge?] <stretch> [Отслеживать] [294 MB]
        auto* header = new QHBoxLayout();
        header->setSpacing(8);

        auto* procPill = new QLabel(group.processName, card);
        procPill->setObjectName(group.isMinecraftCandidate ? QStringLiteral("portProcPillMc") : QStringLiteral("portProcPill"));
        header->addWidget(procPill);

        if (group.isMinecraftCandidate) {
            auto* mcTag = new QLabel(tr("Minecraft"), card);
            mcTag->setObjectName(QStringLiteral("coopEngineBadge"));
            header->addWidget(mcTag);
        }

        header->addStretch(1);

        auto* trackCheck = new QCheckBox(tr("Отслеживать"), card);
        trackCheck->setObjectName(QStringLiteral("portTrackCheck"));
        const bool isTracked =
            !m_trackedProcessName.isEmpty() && m_trackedProcessName.compare(group.processName, Qt::CaseInsensitive) == 0;
        trackCheck->setChecked(isTracked);
        trackCheck->setToolTip(tr("Автоматически подхватывать новый TCP-порт этого процесса при перезапуске мира"));
        const QString procNameCopy = group.processName;
        connect(trackCheck, &QCheckBox::toggled, this, [this, procNameCopy](bool checked) {
            if (checked) {
                m_trackedProcessName = procNameCopy;
                const quint16 best = Coop::LocalPortScanner::findBestTcpPortForProcess(procNameCopy, 25575);
                if (best > 0) {
                    m_selectedPort = best;
                    m_selectedProcessName = procNameCopy;
                    m_updatingSpin = true;
                    m_manualPortSpin->setValue(best);
                    m_updatingSpin = false;
                }
            } else if (m_trackedProcessName.compare(procNameCopy, Qt::CaseInsensitive) == 0) {
                m_trackedProcessName.clear();
            }
            updateSelectionSummary();
            // Refresh checkbox states across other process cards so only one process is tracked at a time
            rebuildList();
        });
        header->addWidget(trackCheck);

        if (group.memoryMb > 0) {
            auto* memLbl = new QLabel(tr("%1 MB").arg(group.memoryMb), card);
            memLbl->setObjectName(QStringLiteral("coopMutedLabel"));
            memLbl->setMinimumWidth(58);
            memLbl->setAlignment(Qt::AlignRight | Qt::AlignVCenter);
            header->addWidget(memLbl);
        }

        cardLay->addLayout(header);

        // Port chips grid (4 columns)
        auto* grid = new QGridLayout();
        grid->setContentsMargins(0, 0, 0, 0);
        grid->setHorizontalSpacing(8);
        grid->setVerticalSpacing(8);

        constexpr int kColumns = 4;
        for (int i = 0; i < visiblePorts.size(); ++i) {
            const auto& entry = visiblePorts.at(i);
            const bool isSelected = (entry.protocol == QStringLiteral("TCP") && entry.port == m_selectedPort &&
                                     (m_selectedProcessName.isEmpty() ||
                                      m_selectedProcessName.compare(group.processName, Qt::CaseInsensitive) == 0));

            auto* chip = new PortChipButton(entry, isSelected, card);
            connect(chip, &PortChipButton::clicked, this, [this, entry, procNameCopy]() {
                m_selectedPort = entry.port;
                m_selectedProcessName = procNameCopy;
                m_updatingSpin = true;
                m_manualPortSpin->setValue(entry.port);
                m_updatingSpin = false;
                updateSelectionSummary();
                rebuildList();
            });
            connect(chip, &PortChipButton::doubleClicked, this, [this, entry, procNameCopy]() {
                m_selectedPort = entry.port;
                m_selectedProcessName = procNameCopy;
                accept();
            });
            grid->addWidget(chip, i / kColumns, i % kColumns, Qt::AlignLeft);
        }
        grid->setColumnStretch(kColumns, 1);
        cardLay->addLayout(grid);

        m_listLayout->addWidget(card);
    }

    m_showBackgroundCheck->setText(tr("Фоновые службы (%1)").arg(backgroundCount));

    if (shownCount == 0) {
        auto* emptyLbl = new QLabel(
            tr("Открытых портов по фильтру не найдено.\nОткройте мир для сети в Minecraft и нажмите «Обновить»."),
            m_listContainer);
        emptyLbl->setObjectName(QStringLiteral("coopMutedLabel"));
        emptyLbl->setAlignment(Qt::AlignCenter);
        emptyLbl->setWordWrap(true);
        emptyLbl->setContentsMargins(16, 40, 16, 40);
        m_listLayout->addWidget(emptyLbl);
    }

    m_listLayout->addStretch(1);
}

void PortPickerDialog::onManualSpinChanged(int value)
{
    if (m_updatingSpin) {
        return;
    }
    m_selectedPort = static_cast<quint16>(value);
    m_selectedProcessName.clear();
    if (value == 0) {
        m_trackedProcessName.clear();
    }
    updateSelectionSummary();
}

void PortPickerDialog::onResetAutoClicked()
{
    m_selectedPort = 0;
    m_selectedProcessName.clear();
    m_trackedProcessName.clear();
    m_updatingSpin = true;
    m_manualPortSpin->setValue(0);
    m_updatingSpin = false;
    updateSelectionSummary();
    rebuildList();
}

void PortPickerDialog::updateSelectionSummary()
{
    if (!m_trackedProcessName.isEmpty() && m_selectedPort > 0) {
        m_selectionSummary->setText(tr("TCP %1 · %2 (отслеживается)").arg(m_selectedPort).arg(m_trackedProcessName));
    } else if (!m_trackedProcessName.isEmpty()) {
        m_selectionSummary->setText(tr("Отслеживается: %1").arg(m_trackedProcessName));
    } else if (m_selectedPort > 0 && !m_selectedProcessName.isEmpty()) {
        m_selectionSummary->setText(tr("Выбран: TCP %1 (%2)").arg(m_selectedPort).arg(m_selectedProcessName));
    } else if (m_selectedPort > 0) {
        m_selectionSummary->setText(tr("Выбран: TCP %1").arg(m_selectedPort));
    } else {
        m_selectionSummary->setText(tr("Режим: автоопределение LAN"));
    }
}

#include "PortPickerDialog.moc"
