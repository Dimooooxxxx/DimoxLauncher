// SPDX-License-Identifier: GPL-3.0-only
/*
 *  DimoxLauncher - Minecraft Launcher (fork of Prism Launcher)
 *  Copyright (C) 2026 DimoxLauncher Contributors
 *
 *  This program is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU General Public License as published by
 *  the Free Software Foundation, version 3.
 */

#include "SkinPreviewSidebar.h"

#include <QBoxLayout>
#include <QEvent>
#include <QFileInfo>
#include <QFontMetrics>
#include <QHBoxLayout>
#include <QIcon>
#include <QLabel>
#include <QLocale>
#include <QPainter>
#include <QPixmap>
#include <QResizeEvent>
#include <QToolButton>
#include <QVBoxLayout>

#include "Application.h"
#include "FileSystem.h"
#include "net/Request.h"
#include "settings/SettingsObject.h"
#include "ui/dialogs/skins/draw/SkinOpenGLWindow.h"

namespace {
constexpr float kDefaultYaw = 68.0f;
constexpr float kDefaultPitch = -4.0f;
constexpr float kDefaultDistance = 52.0f;

bool isRussianUi()
{
    const QString lang = APPLICATION->settings()->get("Language").toString();
    if (!lang.isEmpty()) {
        return lang.startsWith(QLatin1String("ru"), Qt::CaseInsensitive);
    }
    return QLocale::system().language() == QLocale::Russian;
}

void fillOpaqueRect(QImage& image, const QRect& region, int alpha)
{
    for (int y = region.top(); y <= region.bottom(); ++y) {
        if (y < 0 || y >= image.height())
            continue;
        auto* line = reinterpret_cast<QRgb*>(image.scanLine(y));
        for (int x = region.left(); x <= region.right(); ++x) {
            if (x < 0 || x >= image.width())
                continue;
            const QRgb pixel = line[x];
            line[x] = qRgba(qRed(pixel), qGreen(pixel), qBlue(pixel), alpha);
        }
    }
}

void fixLegacyOverlayTransparency(QImage& image)
{
    for (int y = 0; y < 32; ++y) {
        const auto* line = reinterpret_cast<const QRgb*>(image.constScanLine(y));
        for (int x = 32; x < 64; ++x) {
            if (qAlpha(line[x]) < 128) {
                return;
            }
        }
    }
    fillOpaqueRect(image, QRect(32, 0, 32, 32), 0);
}
}  // namespace

SkinPreviewSidebar::SkinPreviewSidebar(QWidget* parent) : QFrame(parent)
{
    setObjectName(QStringLiteral("skinPreviewSidebar"));
    setFrameShape(QFrame::NoFrame);
    setMinimumWidth(185);
    setMaximumWidth(400);
    setSizePolicy(QSizePolicy::Preferred, QSizePolicy::Expanding);

    m_mainLayout = new QVBoxLayout(this);
    m_mainLayout->setContentsMargins(16, 16, 16, 16);
    m_mainLayout->setSpacing(12);

    // Header: active account name + signature 6px status dot + muted role label
    auto* headerLayout = new QVBoxLayout();
    headerLayout->setContentsMargins(0, 0, 0, 0);
    headerLayout->setSpacing(4);

    m_playerNameLabel = new QLabel(this);
    m_playerNameLabel->setObjectName(QStringLiteral("sidebarPlayerName"));
    m_playerNameLabel->setAlignment(Qt::AlignCenter);
    QFont nameFont = m_playerNameLabel->font();
    nameFont.setWeight(QFont::Medium);
    nameFont.setPointSize(nameFont.pointSize() + 1);
    m_playerNameLabel->setFont(nameFont);
    m_playerNameLabel->setWordWrap(false);
    m_playerNameLabel->setSizePolicy(QSizePolicy::Ignored, QSizePolicy::Preferred);
    headerLayout->addWidget(m_playerNameLabel);

    m_statusRowWidget = new QWidget(this);
    auto* statusRowLayout = new QHBoxLayout(m_statusRowWidget);
    statusRowLayout->setContentsMargins(0, 0, 0, 0);
    statusRowLayout->setSpacing(6);
    statusRowLayout->addStretch();

    m_statusDotLabel = new QLabel(m_statusRowWidget);
    m_statusDotLabel->setFixedSize(6, 6);
    statusRowLayout->addWidget(m_statusDotLabel, 0, Qt::AlignVCenter);

    m_accountStatusLabel = new QLabel(m_statusRowWidget);
    m_accountStatusLabel->setObjectName(QStringLiteral("sidebarAccountStatus"));
    m_accountStatusLabel->setAlignment(Qt::AlignCenter);
    QFont statusFont = m_accountStatusLabel->font();
    statusFont.setWeight(QFont::Normal);
    statusFont.setPointSize(qMax(8, statusFont.pointSize() - 1));
    m_accountStatusLabel->setFont(statusFont);
    statusRowLayout->addWidget(m_accountStatusLabel, 0, Qt::AlignVCenter);

    statusRowLayout->addStretch();
    headerLayout->addWidget(m_statusRowWidget);

    m_mainLayout->addLayout(headerLayout);

    // 3D viewport card (12px outer radius, 4px inset)
    m_viewportFrame = new QFrame(this);
    m_viewportFrame->setObjectName(QStringLiteral("skinViewportFrame"));
    m_viewportFrame->setFrameShape(QFrame::NoFrame);
    m_viewportFrame->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Expanding);
    m_viewportFrame->setMinimumHeight(120);

    auto* viewportLayout = new QVBoxLayout(m_viewportFrame);
    viewportLayout->setContentsMargins(4, 4, 4, 4);
    viewportLayout->setSpacing(0);

    m_currentSkin = createDefaultSteveSkin();
    if (SkinOpenGLWindow::hasOpenGL()) {
        m_skinWindow = new SkinOpenGLWindow(nullptr, palette().color(QPalette::Normal, QPalette::AlternateBase));
        m_skinWindow->setUseGradientBackground(true);
        m_skinWindow->setAutoFit(true);
        m_skinWindow->setCamera(kDefaultYaw, kDefaultPitch, kDefaultDistance);
        m_skinWindow->updateSkin(m_currentSkin, false);
        m_skinWindow->setAutoRotate(true);

        m_skinContainer = QWidget::createWindowContainer(m_skinWindow, m_viewportFrame);
        m_skinContainer->setFocusPolicy(Qt::NoFocus);
        m_skinContainer->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Expanding);
        viewportLayout->addWidget(m_skinContainer);
    } else {
        m_fallbackLabel = new QLabel(m_viewportFrame);
        m_fallbackLabel->setAlignment(Qt::AlignCenter);
        m_fallbackLabel->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Expanding);
        viewportLayout->addWidget(m_fallbackLabel);
    }

    m_mainLayout->addWidget(m_viewportFrame, 1);

    // Subtle 3D viewport controls strip (6px radius, 4px gap)
    auto* controlsLayout = new QHBoxLayout();
    controlsLayout->setContentsMargins(0, 0, 0, 0);
    controlsLayout->setSpacing(4);
    controlsLayout->addStretch();

    m_autoRotateBtn = new QToolButton(this);
    m_autoRotateBtn->setObjectName(QStringLiteral("sidebarControlButton"));
    m_autoRotateBtn->setCheckable(true);
    m_autoRotateBtn->setChecked(true);
    m_autoRotateBtn->setAutoRaise(true);
    m_autoRotateBtn->setIcon(QIcon::fromTheme(QStringLiteral("refresh")));
    m_autoRotateBtn->setIconSize(QSize(16, 16));
    m_autoRotateBtn->setToolButtonStyle(Qt::ToolButtonIconOnly);
    m_autoRotateBtn->setVisible(m_skinWindow != nullptr);
    connect(m_autoRotateBtn, &QToolButton::toggled, this, [this](bool checked) {
        if (m_skinWindow) {
            m_skinWindow->setAutoRotate(checked);
        }
    });
    controlsLayout->addWidget(m_autoRotateBtn);

    m_resetViewBtn = new QToolButton(this);
    m_resetViewBtn->setObjectName(QStringLiteral("sidebarControlButton"));
    m_resetViewBtn->setAutoRaise(true);
    m_resetViewBtn->setIcon(QIcon::fromTheme(QStringLiteral("launcher")));
    m_resetViewBtn->setIconSize(QSize(16, 16));
    m_resetViewBtn->setToolButtonStyle(Qt::ToolButtonIconOnly);
    m_resetViewBtn->setVisible(m_skinWindow != nullptr);
    connect(m_resetViewBtn, &QToolButton::clicked, this, [this]() {
        if (m_skinWindow) {
            m_skinWindow->setCamera(kDefaultYaw, kDefaultPitch, kDefaultDistance);
        }
    });
    controlsLayout->addWidget(m_resetViewBtn);

    m_elytraBtn = new QToolButton(this);
    m_elytraBtn->setObjectName(QStringLiteral("sidebarControlButton"));
    m_elytraBtn->setCheckable(true);
    m_elytraBtn->setAutoRaise(true);
    m_elytraBtn->setToolButtonStyle(Qt::ToolButtonTextOnly);
    m_elytraBtn->setVisible(false);
    connect(m_elytraBtn, &QToolButton::toggled, this, [this](bool checked) {
        if (m_skinWindow) {
            m_skinWindow->setElytraVisible(checked);
        }
    });
    controlsLayout->addWidget(m_elytraBtn);

    controlsLayout->addStretch();
    m_mainLayout->addLayout(controlsLayout);

    // Hairline divider before action buttons
    m_dividerLine = new QFrame(this);
    m_dividerLine->setObjectName(QStringLiteral("sidebarDivider"));
    m_dividerLine->setFrameShape(QFrame::HLine);
    m_mainLayout->addWidget(m_dividerLine);

    // Action buttons (8px radius, 32-36px height, 4px gap)
    m_actionsLayout = new QBoxLayout(QBoxLayout::TopToBottom);
    m_actionsLayout->setContentsMargins(0, 0, 0, 0);
    m_actionsLayout->setSpacing(4);

    m_skinsBtn = new QToolButton(this);
    m_skinsBtn->setObjectName(QStringLiteral("sidebarActionButton"));
    m_skinsBtn->setIcon(QIcon::fromTheme(QStringLiteral("noaccount")));
    m_skinsBtn->setIconSize(QSize(16, 16));
    m_skinsBtn->setToolButtonStyle(Qt::ToolButtonTextBesideIcon);
    m_skinsBtn->setAutoRaise(true);
    m_skinsBtn->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    connect(m_skinsBtn, &QToolButton::clicked, this, &SkinPreviewSidebar::manageSkinsRequested);
    m_actionsLayout->addWidget(m_skinsBtn);

    m_accountsBtn = new QToolButton(this);
    m_accountsBtn->setObjectName(QStringLiteral("sidebarActionButton"));
    m_accountsBtn->setIcon(QIcon::fromTheme(QStringLiteral("accounts")));
    m_accountsBtn->setIconSize(QSize(16, 16));
    m_accountsBtn->setToolButtonStyle(Qt::ToolButtonTextBesideIcon);
    m_accountsBtn->setAutoRaise(true);
    m_accountsBtn->setSizePolicy(QSizePolicy::Expanding, QSizePolicy::Fixed);
    connect(m_accountsBtn, &QToolButton::clicked, this, &SkinPreviewSidebar::manageAccountsRequested);
    m_actionsLayout->addWidget(m_accountsBtn);

    m_mainLayout->addLayout(m_actionsLayout);

    retranslateUi();
    updatePreviewFromAccount();
    updateResponsiveLayout();
}

SkinPreviewSidebar::~SkinPreviewSidebar()
{
    if (m_capeJob) {
        m_capeJob->abort();
        m_capeJob.reset();
    }
    delete m_skinWindow;
}

QSize SkinPreviewSidebar::sizeHint() const
{
    return QSize(266, 480);
}

void SkinPreviewSidebar::setAccount(MinecraftAccountPtr account)
{
    m_account = std::move(account);
    updatePreviewFromAccount();
}

void SkinPreviewSidebar::refreshTheme()
{
    if (m_skinWindow) {
        m_skinWindow->setBackgroundColor(palette().color(QPalette::Normal, QPalette::AlternateBase));
    }
    if (m_skinsBtn) {
        m_skinsBtn->setIcon(QIcon::fromTheme(QStringLiteral("noaccount")));
    }
    if (m_accountsBtn) {
        m_accountsBtn->setIcon(QIcon::fromTheme(QStringLiteral("accounts")));
    }
    if (m_autoRotateBtn) {
        m_autoRotateBtn->setIcon(QIcon::fromTheme(QStringLiteral("refresh")));
    }
    if (m_resetViewBtn) {
        m_resetViewBtn->setIcon(QIcon::fromTheme(QStringLiteral("launcher")));
    }
}

void SkinPreviewSidebar::retranslateUi()
{
    const bool ru = isRussianUi();
    m_autoRotateBtn->setToolTip(ru ? QStringLiteral("Автоповорот") : tr("Toggle auto-rotation"));
    m_resetViewBtn->setToolTip(ru ? QStringLiteral("Сбросить ракурс") : tr("Reset 3D view"));
    m_elytraBtn->setText(ru ? QStringLiteral("Элитры") : tr("Elytra"));
    m_elytraBtn->setToolTip(ru ? QStringLiteral("Показать плащ как элитры") : tr("Show cape as Elytra"));
    m_skinsBtn->setText(ru ? QStringLiteral("Скины") : tr("Skins"));
    m_skinsBtn->setToolTip(ru ? QStringLiteral("Управление скинами") : tr("Manage Skins"));
    m_accountsBtn->setText(ru ? QStringLiteral("Аккаунты") : tr("Accounts"));
    m_accountsBtn->setToolTip(ru ? QStringLiteral("Управление аккаунтами") : tr("Manage Accounts"));
    updatePreviewFromAccount();
    updateResponsiveLayout();
}

void SkinPreviewSidebar::changeEvent(QEvent* event)
{
    QFrame::changeEvent(event);
    switch (event->type()) {
        case QEvent::PaletteChange:
        case QEvent::ApplicationPaletteChange:
        case QEvent::StyleChange:
            refreshTheme();
            break;
        case QEvent::LanguageChange:
            retranslateUi();
            break;
        default:
            break;
    }
}

void SkinPreviewSidebar::resizeEvent(QResizeEvent* event)
{
    QFrame::resizeEvent(event);
    updateResponsiveLayout();
    updateElidedName();

    if (m_fallbackLabel && !m_currentSkin.isNull()) {
        const QImage preview = renderFallbackPreview(m_currentSkin, m_currentSlim);
        const QSize targetSize = m_viewportFrame->size() - QSize(12, 12);
        if (targetSize.width() > 16 && targetSize.height() > 16) {
            m_fallbackLabel->setPixmap(QPixmap::fromImage(preview).scaled(targetSize, Qt::KeepAspectRatio, Qt::FastTransformation));
        }
    }
}

void SkinPreviewSidebar::updateResponsiveLayout()
{
    const int w = width();
    const int h = height();

    // Adapt padding and spacing strictly on the 4px scale
    const bool compactHeight = h < 360;
    const bool mediumHeight = h < 480;
    const int margin = compactHeight ? 8 : (mediumHeight ? 12 : 16);
    const int spacing = compactHeight ? 4 : (mediumHeight ? 8 : 12);

    m_mainLayout->setContentsMargins(margin, margin, margin, margin);
    m_mainLayout->setSpacing(spacing);

    m_statusRowWidget->setVisible(!compactHeight);
    m_dividerLine->setVisible(!compactHeight);

    // Adapt action button layout to width & height
    const bool useHorizontalButtons = (w >= 310) || (compactHeight && w >= 220);
    m_actionsLayout->setDirection(useHorizontalButtons ? QBoxLayout::LeftToRight : QBoxLayout::TopToBottom);

    const bool iconOnlyButtons = compactHeight && w < 220;
    const auto btnStyle = iconOnlyButtons ? Qt::ToolButtonIconOnly : Qt::ToolButtonTextBesideIcon;
    m_skinsBtn->setToolButtonStyle(btnStyle);
    m_accountsBtn->setToolButtonStyle(btnStyle);
}

void SkinPreviewSidebar::updateElidedName()
{
    if (!m_playerNameLabel) {
        return;
    }
    const int availWidth = qMax(60, width() - m_mainLayout->contentsMargins().left() - m_mainLayout->contentsMargins().right() - 8);
    const QFontMetrics fm(m_playerNameLabel->font());
    m_playerNameLabel->setText(fm.elidedText(m_fullDisplayName, Qt::ElideRight, availWidth));
    m_playerNameLabel->setToolTip(m_fullDisplayName);
}

void SkinPreviewSidebar::updatePreviewFromAccount()
{
    if (m_capeJob) {
        m_capeJob->abort();
        m_capeJob.reset();
    }

    const bool ru = isRussianUi();
    if (!m_account || m_account->profileName().isEmpty()) {
        m_fullDisplayName = ru ? QStringLiteral("Нет аккаунта") : tr("No Account");
        updateElidedName();
        m_accountStatusLabel->setText(ru ? QStringLiteral("Войдите для просмотра скина") : tr("Sign in to view skin"));
        m_statusDotLabel->setStyleSheet(QStringLiteral("background-color: #78787F; border-radius: 3px;"));
        m_skinsBtn->setEnabled(false);
        m_elytraBtn->setVisible(false);
        applySkinAndCape(createDefaultSteveSkin(), false, {});
        return;
    }

    m_fullDisplayName = m_account->displayName();
    updateElidedName();
    const bool isMsa = m_account->accountType() == AccountType::MSA;
    if (isMsa) {
        m_accountStatusLabel->setText(QStringLiteral("Microsoft"));
        m_statusDotLabel->setStyleSheet(QStringLiteral("background-color: #4CC38A; border-radius: 3px;"));
    } else {
        m_accountStatusLabel->setText(ru ? QStringLiteral("Офлайн") : tr("Offline"));
        m_statusDotLabel->setStyleSheet(QStringLiteral("background-color: #78787F; border-radius: 3px;"));
    }
    m_skinsBtn->setEnabled(isMsa && !m_account->isActive());

    const auto& accountData = *m_account->accountData();
    QImage skinImg;
    if (!accountData.minecraftProfile.skin.data.isEmpty()) {
        skinImg.loadFromData(accountData.minecraftProfile.skin.data, "PNG");
    }
    if (skinImg.isNull()) {
        skinImg = createDefaultSteveSkin();
    } else {
        skinImg = normalizeSkinTexture(skinImg);
    }

    const bool isSlim = accountData.minecraftProfile.skin.variant.compare(QStringLiteral("SLIM"), Qt::CaseInsensitive) == 0;
    applySkinAndCape(skinImg, isSlim, {});
    loadActiveCape(m_account);
}

void SkinPreviewSidebar::loadActiveCape(const MinecraftAccountPtr& account)
{
    if (!account) {
        return;
    }
    const auto& accountData = *account->accountData();
    const QString capeId = accountData.minecraftProfile.currentCape;
    if (capeId.isEmpty() || !accountData.minecraftProfile.capes.contains(capeId)) {
        m_elytraBtn->setVisible(false);
        return;
    }

    const auto& cape = accountData.minecraftProfile.capes.value(capeId);
    QImage capeImg;
    if (!cape.data.isEmpty() && capeImg.loadFromData(cape.data, "PNG")) {
        applySkinAndCape(m_currentSkin, m_currentSlim, capeImg);
        return;
    }

    const QString capesDir = FS::PathCombine(APPLICATION->settings()->get("SkinsDir").toString(), QStringLiteral("capes"));
    const QString capePath = FS::PathCombine(capesDir, cape.id + QStringLiteral(".png"));
    if (QFileInfo::exists(capePath) && capeImg.load(capePath)) {
        applySkinAndCape(m_currentSkin, m_currentSlim, capeImg);
        return;
    }

    if (cape.url.isEmpty()) {
        return;
    }

    FS::ensureFolderPathExists(capesDir);
    auto job = makeShared<NetJob>(QStringLiteral("Download active cape"), APPLICATION->network());
    job->addNetAction(Net::Request::makeFile(cape.url, capePath));
    job->setAskRetry(false);
    QPointer<SkinPreviewSidebar> self(this);
    connect(job.get(), &NetJob::succeeded, this, [self, capePath, expectedCapeId = capeId]() {
        if (!self || !self->m_account) {
            return;
        }
        if (self->m_account->accountData()->minecraftProfile.currentCape != expectedCapeId) {
            return;
        }
        QImage downloaded;
        if (downloaded.load(capePath)) {
            self->applySkinAndCape(self->m_currentSkin, self->m_currentSlim, downloaded);
        }
    });
    m_capeJob = job;
    job->start();
}

void SkinPreviewSidebar::applySkinAndCape(const QImage& skin, bool slim, const QImage& cape)
{
    m_currentSkin = skin;
    m_currentSlim = slim;
    m_currentCape = cape;

    const bool hasCape = !cape.isNull();
    m_elytraBtn->setVisible(m_skinWindow != nullptr && hasCape);
    if (!hasCape && m_elytraBtn->isChecked()) {
        m_elytraBtn->setChecked(false);
    }

    if (m_skinWindow) {
        m_skinWindow->updateSkin(skin, slim);
        m_skinWindow->updateCape(cape);
        m_skinWindow->setElytraVisible(hasCape && m_elytraBtn->isChecked());
    } else if (m_fallbackLabel) {
        const QImage preview = renderFallbackPreview(skin, slim);
        const QSize targetSize = m_viewportFrame->size().expandedTo(QSize(140, 200)) - QSize(12, 12);
        m_fallbackLabel->setPixmap(QPixmap::fromImage(preview).scaled(targetSize, Qt::KeepAspectRatio, Qt::FastTransformation));
    }
}

QImage SkinPreviewSidebar::normalizeSkinTexture(QImage skin)
{
    const int width = skin.width();
    const int height = skin.height();
    if (width != 64 || (height != 32 && height != 64)) {
        return skin;
    }

    if (skin.format() <= QImage::Format_Indexed8 || !skin.hasAlphaChannel()) {
        skin = skin.convertToFormat(QImage::Format_ARGB32);
    }

    if (height == 32) {
        QImage newSkin(QSize(64, 64), skin.format());
        newSkin.fill(Qt::transparent);
        QPainter p(&newSkin);
        p.drawImage(0, 0, skin);

        auto copyRect = [&p, &newSkin](int startX, int startY, int offsetX, int offsetY, int sizeX, int sizeY) {
#if QT_VERSION >= QT_VERSION_CHECK(6, 9, 0)
            QImage region = newSkin.copy(startX, startY, sizeX, sizeY).flipped(Qt::Horizontal);
#else
            QImage region = newSkin.copy(startX, startY, sizeX, sizeY).mirrored(true, false);
#endif
            p.drawImage(startX + offsetX, startY + offsetY, region);
        };
        static const struct {
            int x, y, offsetX, offsetY, w, h;
        } faces[] = {
            { 4, 16, 16, 32, 4, 4 },  { 8, 16, 16, 32, 4, 4 },   { 0, 20, 24, 32, 4, 12 },   { 4, 20, 16, 32, 4, 12 },
            { 8, 20, 8, 32, 4, 12 },  { 12, 20, 16, 32, 4, 12 }, { 44, 16, -8, 32, 4, 4 },   { 48, 16, -8, 32, 4, 4 },
            { 40, 20, 0, 32, 4, 12 }, { 44, 20, -8, 32, 4, 12 }, { 48, 20, -16, 32, 4, 12 }, { 52, 20, -8, 32, 4, 12 },
        };
        for (const auto& f : faces) {
            copyRect(f.x, f.y, f.offsetX, f.offsetY, f.w, f.h);
        }
        p.end();
        fixLegacyOverlayTransparency(newSkin);
        skin = newSkin;
    }

    static const QRect opaqueParts[] = {
        { 0, 0, 32, 16 },
        { 0, 16, 64, 16 },
        { 16, 48, 32, 16 },
    };
    for (const auto& part : opaqueParts) {
        fillOpaqueRect(skin, part, 255);
    }
    return skin;
}

QImage SkinPreviewSidebar::createDefaultSteveSkin()
{
    QImage img(64, 64, QImage::Format_ARGB32);
    img.fill(Qt::transparent);
    QPainter p(&img);

    const QColor skinBase(0xC6, 0x96, 0x74);
    const QColor skinShade(0xB3, 0x82, 0x61);
    const QColor hairColor(0x3B, 0x26, 0x18);
    const QColor shirtColor(0x00, 0x9E, 0xB8);
    const QColor shirtShade(0x00, 0x84, 0x9B);
    const QColor pantsColor(0x3B, 0x3D, 0x8F);
    const QColor shoesColor(0x4A, 0x4A, 0x52);

    p.fillRect(0, 0, 32, 16, skinBase);
    p.fillRect(8, 0, 8, 8, hairColor);
    p.fillRect(0, 8, 8, 3, hairColor);
    p.fillRect(16, 8, 8, 3, hairColor);
    p.fillRect(24, 8, 8, 8, hairColor);
    p.fillRect(8, 8, 8, 2, hairColor);
    p.fillRect(8, 10, 1, 1, hairColor);
    p.fillRect(15, 10, 1, 1, hairColor);
    p.fillRect(9, 12, 1, 1, QColor(0xFF, 0xFF, 0xFF));
    p.fillRect(10, 12, 1, 1, QColor(0x3F, 0x4F, 0xA8));
    p.fillRect(13, 12, 1, 1, QColor(0x3F, 0x4F, 0xA8));
    p.fillRect(14, 12, 1, 1, QColor(0xFF, 0xFF, 0xFF));
    p.fillRect(11, 13, 2, 1, skinShade);
    p.fillRect(10, 14, 4, 1, QColor(0x7B, 0x4B, 0x32));

    p.fillRect(16, 16, 24, 16, shirtColor);
    p.fillRect(20, 20, 8, 1, shirtShade);
    p.fillRect(22, 20, 4, 2, skinBase);

    p.fillRect(40, 16, 16, 16, skinBase);
    p.fillRect(40, 16, 16, 8, shirtColor);
    p.fillRect(32, 48, 16, 16, skinBase);
    p.fillRect(32, 48, 16, 8, shirtColor);

    p.fillRect(0, 16, 16, 16, pantsColor);
    p.fillRect(0, 29, 16, 3, shoesColor);
    p.fillRect(16, 48, 16, 16, pantsColor);
    p.fillRect(16, 61, 16, 3, shoesColor);

    p.end();
    return img;
}

QImage SkinPreviewSidebar::renderFallbackPreview(const QImage& texture, bool slim)
{
    QImage preview(16, 32, QImage::Format_ARGB32);
    preview.fill(Qt::transparent);
    QPainter paint(&preview);

    paint.drawImage(4, 0, texture.copy(8, 8, 8, 8));
    paint.drawImage(4, 0, texture.copy(40, 8, 8, 8));
    paint.drawImage(4, 8, texture.copy(20, 20, 8, 12));
    paint.drawImage(4, 8, texture.copy(20, 36, 8, 12));
    paint.drawImage(4, 20, texture.copy(4, 20, 4, 12));
    paint.drawImage(4, 20, texture.copy(4, 36, 4, 12));
    paint.drawImage(8, 20, texture.copy(20, 52, 4, 12));
    paint.drawImage(8, 20, texture.copy(4, 52, 4, 12));

    const int armWidth = slim ? 3 : 4;
    const int rightArmX = slim ? 1 : 0;
    paint.drawImage(rightArmX, 8, texture.copy(44, 20, armWidth, 12));
    paint.drawImage(rightArmX, 8, texture.copy(44, 36, armWidth, 12));
    paint.drawImage(12, 8, texture.copy(36, 52, armWidth, 12));
    paint.drawImage(12, 8, texture.copy(52, 52, armWidth, 12));
    paint.end();
    return preview;
}
