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

#include "CoopDialog.h"

#include <QApplication>
#include <QClipboard>
#include <QDateTime>
#include <QFont>
#include <QFrame>
#include <QHBoxLayout>
#include <QHeaderView>
#include <QIcon>
#include <QLabel>
#include <QLineEdit>
#include <QPlainTextEdit>
#include <QProgressBar>
#include <QPushButton>
#include <QSpinBox>
#include <QStackedWidget>
#include <QStyle>
#include <QTableWidget>
#include <QTimer>
#include <QToolButton>
#include <QVBoxLayout>

#include "Application.h"
#include "minecraft/auth/AccountList.h"
#include "minecraft/auth/MinecraftAccount.h"
#include "settings/SettingsObject.h"
#include "ui/dialogs/PortPickerDialog.h"

namespace {
QString formatMb(qint64 bytes)
{
    return QString::number(static_cast<double>(bytes) / (1024.0 * 1024.0), 'f', 1);
}

QString formatConnectionType(const Coop::PeerInfo& peer)
{
    if (peer.isLocal) {
        return QObject::tr("Вы");
    }
    if (peer.cost.compare(QStringLiteral("p2p"), Qt::CaseInsensitive) == 0) {
        return peer.protocol.isEmpty() ? QObject::tr("Прямое P2P") : QObject::tr("P2P (%1)").arg(peer.protocol.toUpper());
    }
    if (peer.cost.startsWith(QStringLiteral("relay"), Qt::CaseInsensitive)) {
        return QObject::tr("Через релей");
    }
    return peer.cost.isEmpty() ? QStringLiteral("—") : peer.cost;
}

QString formatLatency(const Coop::PeerInfo& peer)
{
    if (peer.isLocal || peer.latencyMs.isEmpty() || peer.latencyMs == QStringLiteral("-")) {
        return QStringLiteral("—");
    }
    bool ok = false;
    const double val = peer.latencyMs.toDouble(&ok);
    if (!ok) {
        return peer.latencyMs;
    }
    return QObject::tr("%1 мс").arg(qRound(val));
}
}  // namespace

CoopDialog::CoopDialog(QWidget* parent) : QDialog(parent), m_coop(APPLICATION->coop())
{
    setObjectName(QStringLiteral("coopDialog"));
    setWindowTitle(tr("Игра с друзьями"));
    setWindowIcon(APPLICATION->logo());
    setMinimumSize(600, 620);
    resize(620, 640);

    buildUi();

    connect(m_coop, &Coop::CoopManager::stateChanged, this, &CoopDialog::onCoopStateChanged);
    connect(m_coop, &Coop::CoopManager::statusMessageChanged, this, &CoopDialog::onStatusMessageChanged);
    connect(m_coop, &Coop::CoopManager::downloadProgress, this, &CoopDialog::onDownloadProgress);
    connect(m_coop, &Coop::CoopManager::peersUpdated, this, &CoopDialog::onPeersUpdated);
    connect(m_coop, &Coop::CoopManager::detectedLanPortChanged, this, &CoopDialog::onDetectedLanPortChanged);
    connect(m_coop, &Coop::CoopManager::hostPortSelectionChanged, this, &CoopDialog::updateLanPortIndicator);
    connect(m_coop, &Coop::CoopManager::logLineAdded, this, &CoopDialog::onLogLineAdded);

    syncFromManager();
}

void CoopDialog::setButtonRole(QPushButton* button, bool primary, bool destructive)
{
    if (!button) {
        return;
    }
    button->setProperty("primaryAction", primary);
    button->setProperty("destructiveAction", destructive);
    button->style()->unpolish(button);
    button->style()->polish(button);
    button->update();
}

void CoopDialog::buildUi()
{
    auto* rootLayout = new QVBoxLayout(this);
    rootLayout->setContentsMargins(16, 16, 16, 16);
    rootLayout->setSpacing(12);

    QFont monoFont(QStringLiteral("Consolas"));
    monoFont.setStyleHint(QFont::Monospace);
    monoFont.setPointSize(12);
    monoFont.setBold(true);

    // 1. Status banner card
    auto* statusCard = new QFrame(this);
    statusCard->setObjectName(QStringLiteral("coopCard"));
    statusCard->setFrameShape(QFrame::NoFrame);
    statusCard->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    auto* statusOuter = new QVBoxLayout(statusCard);
    statusOuter->setContentsMargins(16, 14, 16, 14);
    statusOuter->setSpacing(10);

    auto* statusTopRow = new QHBoxLayout();
    statusTopRow->setSpacing(10);

    m_statusDot = new QLabel(statusCard);
    m_statusDot->setFixedSize(8, 8);
    statusTopRow->addWidget(m_statusDot, 0, Qt::AlignVCenter);

    auto* statusTextCol = new QVBoxLayout();
    statusTextCol->setSpacing(2);

    m_statusTitle = new QLabel(tr("Комната не активна"), statusCard);
    m_statusTitle->setObjectName(QStringLiteral("coopStatusTitle"));
    QFont titleFont = m_statusTitle->font();
    titleFont.setPointSize(titleFont.pointSize() + 1);
    m_statusTitle->setFont(titleFont);
    statusTextCol->addWidget(m_statusTitle);

    m_statusSubtitle = new QLabel(tr("P2P-комнаты по коду — без Radmin и без прав администратора."), statusCard);
    m_statusSubtitle->setObjectName(QStringLiteral("coopMutedLabel"));
    m_statusSubtitle->setWordWrap(true);
    statusTextCol->addWidget(m_statusSubtitle);

    statusTopRow->addLayout(statusTextCol, 1);

    m_engineBadge = new QLabel(statusCard);
    m_engineBadge->setObjectName(QStringLiteral("coopEngineBadge"));
    statusTopRow->addWidget(m_engineBadge, 0, Qt::AlignTop);

    statusOuter->addLayout(statusTopRow);

    m_downloadBar = new QProgressBar(statusCard);
    m_downloadBar->setRange(0, 100);
    m_downloadBar->setTextVisible(true);
    m_downloadBar->setVisible(false);
    m_downloadBar->setFixedHeight(20);
    statusOuter->addWidget(m_downloadBar);

    rootLayout->addWidget(statusCard);

    // 2. Segmented mode switch (replaces legacy QTabWidget)
    auto* segTrack = new QFrame(this);
    segTrack->setObjectName(QStringLiteral("coopSegmentTrack"));
    segTrack->setFrameShape(QFrame::NoFrame);
    segTrack->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    auto* segLayout = new QHBoxLayout(segTrack);
    segLayout->setContentsMargins(4, 4, 4, 4);
    segLayout->setSpacing(4);

    m_hostSegmentBtn = new QPushButton(tr("Создать комнату (Хост)"), segTrack);
    m_hostSegmentBtn->setObjectName(QStringLiteral("coopSegmentBtn"));
    m_hostSegmentBtn->setFixedHeight(34);
    m_hostSegmentBtn->setCheckable(true);
    m_hostSegmentBtn->setChecked(true);
    m_hostSegmentBtn->setAutoDefault(false);
    connect(m_hostSegmentBtn, &QPushButton::clicked, this, &CoopDialog::onSelectHostMode);
    segLayout->addWidget(m_hostSegmentBtn, 1);

    m_guestSegmentBtn = new QPushButton(tr("Подключиться (Гость)"), segTrack);
    m_guestSegmentBtn->setObjectName(QStringLiteral("coopSegmentBtn"));
    m_guestSegmentBtn->setFixedHeight(34);
    m_guestSegmentBtn->setCheckable(true);
    m_guestSegmentBtn->setChecked(false);
    m_guestSegmentBtn->setAutoDefault(false);
    connect(m_guestSegmentBtn, &QPushButton::clicked, this, &CoopDialog::onSelectGuestMode);
    segLayout->addWidget(m_guestSegmentBtn, 1);

    rootLayout->addWidget(segTrack);

    // 3. Mode card stack
    auto* modeCard = new QFrame(this);
    modeCard->setObjectName(QStringLiteral("coopCard"));
    modeCard->setFrameShape(QFrame::NoFrame);
    modeCard->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    auto* modeCardLayout = new QVBoxLayout(modeCard);
    modeCardLayout->setContentsMargins(16, 16, 16, 16);
    modeCardLayout->setSpacing(0);

    m_modeStack = new QStackedWidget(modeCard);
    m_modeStack->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);

    // --- Page 0: Host ---
    auto* hostPage = new QWidget(m_modeStack);
    auto* hostLayout = new QVBoxLayout(hostPage);
    hostLayout->setContentsMargins(0, 0, 0, 0);
    hostLayout->setSpacing(12);

    auto* hostCodeTitle = new QLabel(tr("Код комнаты"), hostPage);
    hostCodeTitle->setObjectName(QStringLiteral("coopFieldLabel"));
    hostLayout->addWidget(hostCodeTitle);

    auto* hostCodeRow = new QHBoxLayout();
    hostCodeRow->setSpacing(8);

    m_hostCodeEdit = new QLineEdit(Coop::CoopManager::generateRoomCode(), hostPage);
    m_hostCodeEdit->setObjectName(QStringLiteral("coopCodeInput"));
    m_hostCodeEdit->setFont(monoFont);
    m_hostCodeEdit->setFixedHeight(38);
    m_hostCodeEdit->setPlaceholderText(QStringLiteral("DIMO-XXXXXX"));
    m_hostCodeEdit->setMaxLength(32);
    hostCodeRow->addWidget(m_hostCodeEdit, 1);

    m_copyCodeBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("copy")), tr("Копировать"), hostPage);
    m_copyCodeBtn->setFixedHeight(38);
    m_copyCodeBtn->setAutoDefault(false);
    connect(m_copyCodeBtn, &QPushButton::clicked, this, &CoopDialog::onCopyRoomCodeClicked);
    hostCodeRow->addWidget(m_copyCodeBtn);

    m_regenCodeBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("refresh")), tr("Новый"), hostPage);
    m_regenCodeBtn->setFixedHeight(38);
    m_regenCodeBtn->setAutoDefault(false);
    m_regenCodeBtn->setToolTip(tr("Сгенерировать новый код комнаты"));
    connect(m_regenCodeBtn, &QPushButton::clicked, this, &CoopDialog::onRegenerateCodeClicked);
    hostCodeRow->addWidget(m_regenCodeBtn);

    hostLayout->addLayout(hostCodeRow);

    // LAN port subcard
    auto* lanBox = new QFrame(hostPage);
    lanBox->setObjectName(QStringLiteral("coopSubCard"));
    lanBox->setFrameShape(QFrame::NoFrame);
    lanBox->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    auto* lanLayout = new QVBoxLayout(lanBox);
    lanLayout->setContentsMargins(12, 10, 12, 10);
    lanLayout->setSpacing(6);

    auto* lanTopRow = new QHBoxLayout();
    lanTopRow->setSpacing(8);

    m_lanPortStatusLabel = new QLabel(lanBox);
    m_lanPortStatusLabel->setWordWrap(true);
    lanTopRow->addWidget(m_lanPortStatusLabel, 1);

    m_choosePortBtn = new QPushButton(tr("Выбрать порт..."), lanBox);
    m_choosePortBtn->setFixedHeight(32);
    m_choosePortBtn->setAutoDefault(false);
    m_choosePortBtn->setToolTip(tr("Открыть список активных процессов и портов на компьютере"));
    connect(m_choosePortBtn, &QPushButton::clicked, this, &CoopDialog::onChoosePortClicked);
    lanTopRow->addWidget(m_choosePortBtn);

    lanLayout->addLayout(lanTopRow);

    auto* lanHint = new QLabel(
        tr("В Minecraft нажмите Esc → «Открыть для сети» — порт определится автоматически."),
        lanBox);
    lanHint->setObjectName(QStringLiteral("coopMutedLabel"));
    lanHint->setWordWrap(true);
    QFont smallFont = lanHint->font();
    smallFont.setPointSize(qMax(8, smallFont.pointSize() - 1));
    lanHint->setFont(smallFont);
    lanLayout->addWidget(lanHint);

    hostLayout->addWidget(lanBox);

    m_hostActionBtn = new QPushButton(tr("Создать комнату"), hostPage);
    m_hostActionBtn->setFixedHeight(38);
    m_hostActionBtn->setAutoDefault(false);
    setButtonRole(m_hostActionBtn, true, false);
    connect(m_hostActionBtn, &QPushButton::clicked, this, &CoopDialog::onHostToggleClicked);
    hostLayout->addWidget(m_hostActionBtn);

    m_modeStack->addWidget(hostPage);

    // --- Page 1: Guest ---
    auto* guestPage = new QWidget(m_modeStack);
    auto* guestLayout = new QVBoxLayout(guestPage);
    guestLayout->setContentsMargins(0, 0, 0, 0);
    guestLayout->setSpacing(12);

    auto* guestCodeRow = new QHBoxLayout();
    guestCodeRow->setSpacing(10);

    auto* guestCodeCol = new QVBoxLayout();
    guestCodeCol->setSpacing(6);
    auto* guestCodeLbl = new QLabel(tr("Код комнаты от друга"), guestPage);
    guestCodeLbl->setObjectName(QStringLiteral("coopFieldLabel"));
    guestCodeCol->addWidget(guestCodeLbl);

    m_guestCodeEdit = new QLineEdit(guestPage);
    m_guestCodeEdit->setObjectName(QStringLiteral("coopCodeInput"));
    m_guestCodeEdit->setFont(monoFont);
    m_guestCodeEdit->setFixedHeight(38);
    m_guestCodeEdit->setPlaceholderText(QStringLiteral("DIMO-XXXXXX"));
    m_guestCodeEdit->setMaxLength(32);
    guestCodeCol->addWidget(m_guestCodeEdit);
    guestCodeRow->addLayout(guestCodeCol, 1);

    auto* guestPortCol = new QVBoxLayout();
    guestPortCol->setSpacing(6);
    auto* guestPortLbl = new QLabel(tr("Локальный порт"), guestPage);
    guestPortLbl->setObjectName(QStringLiteral("coopFieldLabel"));
    guestPortCol->addWidget(guestPortLbl);

    m_guestPortSpin = new QSpinBox(guestPage);
    m_guestPortSpin->setRange(1024, 65535);
    const int savedPort = APPLICATION->settings()->get(QStringLiteral("CoopGuestLocalPort")).toInt();
    m_guestPortSpin->setValue((savedPort >= 1024 && savedPort <= 65535) ? savedPort : Coop::CoopManager::kDefaultGuestLocalPort);
    m_guestPortSpin->setFixedSize(108, 38);
    guestPortCol->addWidget(m_guestPortSpin);
    guestCodeRow->addLayout(guestPortCol);

    guestLayout->addLayout(guestCodeRow);

    m_guestActionBtn = new QPushButton(tr("Подключиться к комнате"), guestPage);
    m_guestActionBtn->setFixedHeight(38);
    m_guestActionBtn->setAutoDefault(false);
    setButtonRole(m_guestActionBtn, true, false);
    connect(m_guestActionBtn, &QPushButton::clicked, this, &CoopDialog::onGuestToggleClicked);
    guestLayout->addWidget(m_guestActionBtn);

    // Ready-to-copy address accent card for Guest
    m_guestAddressCard = new QFrame(guestPage);
    m_guestAddressCard->setObjectName(QStringLiteral("coopAccentCard"));
    m_guestAddressCard->setFrameShape(QFrame::NoFrame);
    m_guestAddressCard->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    auto* addrLayout = new QVBoxLayout(m_guestAddressCard);
    addrLayout->setContentsMargins(14, 12, 14, 12);
    addrLayout->setSpacing(6);

    auto* addrRow = new QHBoxLayout();
    addrRow->setSpacing(10);

    auto* addrTitle = new QLabel(tr("Адрес сервера:"), m_guestAddressCard);
    addrTitle->setObjectName(QStringLiteral("coopFieldLabel"));
    addrRow->addWidget(addrTitle);

    m_guestAddressLabel = new QLabel(QStringLiteral("localhost:25565"), m_guestAddressCard);
    m_guestAddressLabel->setObjectName(QStringLiteral("coopAddressLabel"));
    m_guestAddressLabel->setFont(monoFont);
    m_guestAddressLabel->setTextInteractionFlags(Qt::TextSelectableByMouse);
    addrRow->addWidget(m_guestAddressLabel, 1);

    m_copyAddressBtn = new QPushButton(QIcon::fromTheme(QStringLiteral("copy")), tr("Скопировать"), m_guestAddressCard);
    m_copyAddressBtn->setFixedHeight(34);
    m_copyAddressBtn->setAutoDefault(false);
    connect(m_copyAddressBtn, &QPushButton::clicked, this, &CoopDialog::onCopyGuestAddressClicked);
    addrRow->addWidget(m_copyAddressBtn);
    addrLayout->addLayout(addrRow);

    auto* guestHint = new QLabel(
        tr("Откройте Minecraft → «Сетевая игра» → «По адресу» и вставьте этот адрес."),
        m_guestAddressCard);
    guestHint->setObjectName(QStringLiteral("coopMutedLabel"));
    guestHint->setFont(smallFont);
    guestHint->setWordWrap(true);
    addrLayout->addWidget(guestHint);

    m_guestAddressCard->setVisible(false);
    guestLayout->addWidget(m_guestAddressCard);
    guestLayout->addStretch(1);

    m_modeStack->addWidget(guestPage);
    modeCardLayout->addWidget(m_modeStack);
    rootLayout->addWidget(modeCard);

    // 4. Connected peers section
    auto* peersHeaderRow = new QHBoxLayout();
    m_peersHeaderLabel = new QLabel(tr("Участники комнаты"), this);
    m_peersHeaderLabel->setObjectName(QStringLiteral("coopSectionTitle"));
    peersHeaderRow->addWidget(m_peersHeaderLabel);
    peersHeaderRow->addStretch(1);

    m_peersEmptyLabel = new QLabel(tr("Пока нет подключённых участников"), this);
    m_peersEmptyLabel->setObjectName(QStringLiteral("coopMutedLabel"));
    m_peersEmptyLabel->setFont(smallFont);
    peersHeaderRow->addWidget(m_peersEmptyLabel);
    rootLayout->addLayout(peersHeaderRow);

    m_peersTable = new QTableWidget(0, 4, this);
    m_peersTable->setHorizontalHeaderLabels({ tr("Игрок"), tr("Виртуальный IP"), tr("Соединение"), tr("Пинг") });
    m_peersTable->setEditTriggers(QAbstractItemView::NoEditTriggers);
    m_peersTable->setSelectionMode(QAbstractItemView::NoSelection);
    m_peersTable->setFocusPolicy(Qt::NoFocus);
    m_peersTable->setShowGrid(false);
    m_peersTable->verticalHeader()->setVisible(false);
    m_peersTable->verticalHeader()->setDefaultSectionSize(32);
    m_peersTable->setAlternatingRowColors(true);
    m_peersTable->setMinimumHeight(132);
    m_peersTable->horizontalHeader()->setHighlightSections(false);
    m_peersTable->horizontalHeader()->setSectionResizeMode(0, QHeaderView::Stretch);
    m_peersTable->horizontalHeader()->setSectionResizeMode(1, QHeaderView::ResizeToContents);
    m_peersTable->horizontalHeader()->setSectionResizeMode(2, QHeaderView::ResizeToContents);
    m_peersTable->horizontalHeader()->setSectionResizeMode(3, QHeaderView::ResizeToContents);
    rootLayout->addWidget(m_peersTable, 1);

    // 5. Collapsible Relay & Log settings
    m_advancedToggle = new QToolButton(this);
    m_advancedToggle->setObjectName(QStringLiteral("coopAdvancedToggle"));
    m_advancedToggle->setText(tr("Серверы ретрансляции (Relay) и журнал"));
    m_advancedToggle->setCheckable(true);
    m_advancedToggle->setChecked(false);
    m_advancedToggle->setToolButtonStyle(Qt::ToolButtonTextBesideIcon);
    m_advancedToggle->setArrowType(Qt::RightArrow);
    rootLayout->addWidget(m_advancedToggle, 0, Qt::AlignLeft);

    m_advancedContainer = new QFrame(this);
    m_advancedContainer->setObjectName(QStringLiteral("coopCard"));
    m_advancedContainer->setFrameShape(QFrame::NoFrame);
    m_advancedContainer->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    m_advancedContainer->setVisible(false);
    auto* advLayout = new QVBoxLayout(m_advancedContainer);
    advLayout->setContentsMargins(14, 12, 14, 12);
    advLayout->setSpacing(8);

    auto* relayHint = new QLabel(
        tr("Узлы EasyTier для обнаружения игроков (по одному адресу в строке). Можно указать свой VPS:"),
        m_advancedContainer);
    relayHint->setObjectName(QStringLiteral("coopMutedLabel"));
    relayHint->setFont(smallFont);
    relayHint->setWordWrap(true);
    advLayout->addWidget(relayHint);

    m_relaysEdit = new QPlainTextEdit(m_advancedContainer);
    m_relaysEdit->setFixedHeight(78);
    m_relaysEdit->setPlainText(m_coop->configuredRelays().join(QStringLiteral("\n")));
    advLayout->addWidget(m_relaysEdit);

    auto* relayBtns = new QHBoxLayout();
    relayBtns->setSpacing(8);
    m_saveRelaysBtn = new QPushButton(tr("Сохранить"), m_advancedContainer);
    m_saveRelaysBtn->setFixedHeight(32);
    m_saveRelaysBtn->setAutoDefault(false);
    connect(m_saveRelaysBtn, &QPushButton::clicked, this, &CoopDialog::onSaveRelaysClicked);
    relayBtns->addWidget(m_saveRelaysBtn);

    m_resetRelaysBtn = new QPushButton(tr("Сбросить"), m_advancedContainer);
    m_resetRelaysBtn->setFixedHeight(32);
    m_resetRelaysBtn->setAutoDefault(false);
    connect(m_resetRelaysBtn, &QPushButton::clicked, this, &CoopDialog::onResetRelaysClicked);
    relayBtns->addWidget(m_resetRelaysBtn);
    relayBtns->addStretch(1);
    advLayout->addLayout(relayBtns);

    m_logView = new QPlainTextEdit(m_advancedContainer);
    m_logView->setReadOnly(true);
    m_logView->setFixedHeight(84);
    m_logView->setPlaceholderText(tr("Журнал подключений..."));
    advLayout->addWidget(m_logView);

    rootLayout->addWidget(m_advancedContainer);

    connect(m_advancedToggle, &QToolButton::toggled, this, [this](bool checked) {
        m_advancedToggle->setArrowType(checked ? Qt::DownArrow : Qt::RightArrow);
        m_advancedContainer->setVisible(checked);
        layout()->activate();
        const QSize hint = sizeHint();
        if (checked) {
            resize(qMax(width(), hint.width()), qMax(height(), hint.height()));
        } else {
            resize(width(), qMin(height(), qMax(620, hint.height())));
        }
    });
}

void CoopDialog::onSelectHostMode()
{
    m_hostSegmentBtn->setChecked(true);
    m_guestSegmentBtn->setChecked(false);
    m_modeStack->setCurrentIndex(0);
}

void CoopDialog::onSelectGuestMode()
{
    m_hostSegmentBtn->setChecked(false);
    m_guestSegmentBtn->setChecked(true);
    m_modeStack->setCurrentIndex(1);
}

void CoopDialog::syncFromManager()
{
    if (!m_coop->roomCode().isEmpty()) {
        if (m_coop->mode() == Coop::Mode::Host) {
            m_hostCodeEdit->setText(m_coop->roomCode());
            onSelectHostMode();
        } else if (m_coop->mode() == Coop::Mode::Guest) {
            m_guestCodeEdit->setText(m_coop->roomCode());
            onSelectGuestMode();
        }
    }

    onCoopStateChanged(m_coop->state(), m_coop->mode());
    if (!m_coop->statusMessage().isEmpty()) {
        onStatusMessageChanged(m_coop->statusMessage());
    }
    onPeersUpdated(m_coop->peers(), m_coop->isRelayConnected());
    updateLanPortIndicator();
}

void CoopDialog::updateLanPortIndicator()
{
    const quint16 manual = m_coop->manualHostLanPort();
    const quint16 detected = m_coop->detectedLanPort();
    const QString proc = m_coop->selectedProcessName();
    const QString tracked = m_coop->trackedProcessName();

    if (!tracked.isEmpty() && manual > 0) {
        m_lanPortStatusLabel->setText(
            tr("Порт: <b style='color:#22C55E;'>TCP %1</b> · %2 (отслеживается)").arg(manual).arg(tracked));
    } else if (!tracked.isEmpty()) {
        m_lanPortStatusLabel->setText(tr("Отслеживание процесса: <b>%1</b> (ожидание порта...)").arg(tracked));
    } else if (manual > 0 && !proc.isEmpty()) {
        m_lanPortStatusLabel->setText(tr("Выбран порт: <b style='color:#38BDF8;'>TCP %1</b> · %2").arg(manual).arg(proc));
    } else if (manual > 0) {
        m_lanPortStatusLabel->setText(tr("Порт вручную: <b style='color:#38BDF8;'>TCP %1</b>").arg(manual));
    } else if (detected > 0) {
        m_lanPortStatusLabel->setText(tr("LAN-порт найден: <b style='color:#22C55E;'>TCP %1</b> (Авто)").arg(detected));
    } else {
        m_lanPortStatusLabel->setText(tr("LAN-порт Minecraft: <b>Авто (ожидание открытия мира...)</b>"));
    }
}

void CoopDialog::updateStatusVisuals(Coop::State state, Coop::Mode mode)
{
    QString dotColor = QStringLiteral("#78787F");
    QString titleText = tr("Комната не активна");

    switch (state) {
        case Coop::State::Stopped:
            dotColor = QStringLiteral("#78787F");
            titleText = tr("Комната не активна");
            break;
        case Coop::State::DownloadingEngine:
            dotColor = QStringLiteral("#38BDF8");
            titleText = tr("Подготовка сетевого модуля...");
            break;
        case Coop::State::Starting:
            dotColor = QStringLiteral("#F59E0B");
            titleText = (mode == Coop::Mode::Host) ? tr("Запуск комнаты...") : tr("Подключение к комнате...");
            break;
        case Coop::State::Connected:
            dotColor = QStringLiteral("#22C55E");
            titleText = (mode == Coop::Mode::Host) ? tr("Комната активна (Хост)") : tr("Подключено (Гость)");
            break;
        case Coop::State::Error:
            dotColor = QStringLiteral("#E5484D");
            titleText = tr("Ошибка подключения");
            break;
    }

    m_statusDot->setStyleSheet(QStringLiteral("background-color: %1; border-radius: 4px; border: none;").arg(dotColor));
    m_statusTitle->setText(titleText);

    if (m_coop->isEngineInstalled()) {
        m_engineBadge->setText(QStringLiteral("EasyTier 2.7.2"));
    } else {
        m_engineBadge->setText(tr("Модуль скачается сам"));
    }

    const bool active = m_coop->isActive();
    const bool isHostActive = active && mode == Coop::Mode::Host;
    const bool isGuestActive = active && mode == Coop::Mode::Guest;

    m_downloadBar->setVisible(state == Coop::State::DownloadingEngine);

    m_hostCodeEdit->setReadOnly(isHostActive);
    m_regenCodeBtn->setEnabled(!isHostActive);
    m_hostActionBtn->setText(isHostActive ? tr("Остановить комнату") : tr("Создать комнату"));
    setButtonRole(m_hostActionBtn, !isHostActive, isHostActive);

    m_guestCodeEdit->setReadOnly(isGuestActive);
    m_guestPortSpin->setEnabled(!isGuestActive);
    m_guestActionBtn->setText(isGuestActive ? tr("Отключиться") : tr("Подключиться к комнате"));
    setButtonRole(m_guestActionBtn, !isGuestActive, isGuestActive);

    m_guestAddressLabel->setText(m_coop->guestConnectAddress());
    m_guestAddressCard->setVisible(isGuestActive);

    m_hostSegmentBtn->setEnabled(!isGuestActive);
    m_guestSegmentBtn->setEnabled(!isHostActive);
}

QString CoopDialog::currentPlayerName() const
{
    if (APPLICATION && APPLICATION->accounts()) {
        if (auto acc = APPLICATION->accounts()->defaultAccount()) {
            const QString profile = acc->profileName();
            if (!profile.isEmpty()) {
                return profile;
            }
        }
    }
    return QString();
}

void CoopDialog::onHostToggleClicked()
{
    if (m_coop->isActive() && m_coop->mode() == Coop::Mode::Host) {
        m_coop->stop();
        return;
    }

    QString code = m_hostCodeEdit->text().trimmed();
    if (code.isEmpty()) {
        code = Coop::CoopManager::generateRoomCode();
        m_hostCodeEdit->setText(code);
    }

    m_coop->startHost(code, currentPlayerName(), m_coop->manualHostLanPort());
}

void CoopDialog::onGuestToggleClicked()
{
    if (m_coop->isActive() && m_coop->mode() == Coop::Mode::Guest) {
        m_coop->stop();
        return;
    }

    const QString code = m_guestCodeEdit->text().trimmed();
    const quint16 localPort = static_cast<quint16>(m_guestPortSpin->value());
    APPLICATION->settings()->set(QStringLiteral("CoopGuestLocalPort"), static_cast<int>(localPort));
    m_coop->startGuest(code, currentPlayerName(), localPort);
}

void CoopDialog::onCopyRoomCodeClicked()
{
    const QString code = m_hostCodeEdit->text().trimmed();
    if (code.isEmpty()) {
        return;
    }
    QApplication::clipboard()->setText(code);
    m_copyCodeBtn->setText(tr("Скопировано"));
    QTimer::singleShot(1500, this, [this]() { m_copyCodeBtn->setText(tr("Копировать")); });
}

void CoopDialog::onRegenerateCodeClicked()
{
    m_hostCodeEdit->setText(Coop::CoopManager::generateRoomCode());
}

void CoopDialog::onCopyGuestAddressClicked()
{
    QApplication::clipboard()->setText(m_coop->guestConnectAddress());
    m_copyAddressBtn->setText(tr("Скопировано"));
    QTimer::singleShot(1500, this, [this]() { m_copyAddressBtn->setText(tr("Скопировать")); });
}

void CoopDialog::onChoosePortClicked()
{
    PortPickerDialog picker(m_coop->manualHostLanPort(), m_coop->selectedProcessName(), m_coop->trackedProcessName(), this);
    if (picker.exec() == QDialog::Accepted) {
        m_coop->setHostPortSelection(picker.selectedPort(), picker.selectedProcessName(), picker.trackedProcessName());
        updateLanPortIndicator();
    }
}

void CoopDialog::onSaveRelaysClicked()
{
    const QStringList parsed = Coop::CoopManager::parseRelayList(m_relaysEdit->toPlainText());
    m_coop->setConfiguredRelays(parsed);
    m_relaysEdit->setPlainText(m_coop->configuredRelays().join(QStringLiteral("\n")));
    onLogLineAdded(tr("Список серверов ретрансляции сохранён (%1 шт.).").arg(m_coop->configuredRelays().size()));
}

void CoopDialog::onResetRelaysClicked()
{
    m_coop->resetRelaysToDefault();
    m_relaysEdit->setPlainText(m_coop->configuredRelays().join(QStringLiteral("\n")));
    onLogLineAdded(tr("Серверы ретрансляции сброшены к значениям по умолчанию."));
}

void CoopDialog::onCoopStateChanged(Coop::State state, Coop::Mode mode)
{
    updateStatusVisuals(state, mode);
    if (state == Coop::State::Stopped) {
        m_statusSubtitle->setText(tr("P2P-комнаты по коду — без Radmin и без прав администратора."));
    }
}

void CoopDialog::onStatusMessageChanged(const QString& message)
{
    if (!message.isEmpty()) {
        m_statusSubtitle->setText(message);
    }
}

void CoopDialog::onDownloadProgress(qint64 received, qint64 total)
{
    if (total > 0) {
        m_downloadBar->setRange(0, 100);
        const int pct = static_cast<int>((received * 100) / total);
        m_downloadBar->setValue(qBound(0, pct, 100));
        m_downloadBar->setFormat(tr("Загрузка EasyTier: %1 / %2 МБ (%p%)").arg(formatMb(received), formatMb(total)));
    } else {
        m_downloadBar->setRange(0, 0);
        m_downloadBar->setFormat(tr("Загрузка EasyTier..."));
    }
}

void CoopDialog::onPeersUpdated(const QList<Coop::PeerInfo>& peers, bool relayConnected)
{
    m_peersTable->setRowCount(peers.size());
    for (int row = 0; row < peers.size(); ++row) {
        const auto& peer = peers.at(row);
        auto* nameItem = new QTableWidgetItem(peer.isLocal ? tr("%1 (Вы)").arg(peer.hostname) : peer.hostname);
        auto* ipItem = new QTableWidgetItem(peer.ipv4.isEmpty() ? QStringLiteral("—") : peer.ipv4);
        auto* typeItem = new QTableWidgetItem(formatConnectionType(peer));
        auto* latItem = new QTableWidgetItem(formatLatency(peer));

        ipItem->setTextAlignment(Qt::AlignCenter);
        typeItem->setTextAlignment(Qt::AlignCenter);
        latItem->setTextAlignment(Qt::AlignCenter);

        m_peersTable->setItem(row, 0, nameItem);
        m_peersTable->setItem(row, 1, ipItem);
        m_peersTable->setItem(row, 2, typeItem);
        m_peersTable->setItem(row, 3, latItem);
    }

    m_peersEmptyLabel->setVisible(peers.isEmpty());
    if (m_coop->isActive()) {
        m_peersHeaderLabel->setText(
            tr("Участники комнаты (%1) · %2")
                .arg(peers.size())
                .arg(relayConnected ? tr("релей подключён") : tr("подключение к релею...")));
    } else {
        m_peersHeaderLabel->setText(tr("Участники комнаты"));
    }
}

void CoopDialog::onDetectedLanPortChanged(quint16)
{
    updateLanPortIndicator();
}

void CoopDialog::onLogLineAdded(const QString& line)
{
    const QString stamp = QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss"));
    m_logView->appendPlainText(QStringLiteral("[%1] %2").arg(stamp, line));
}
