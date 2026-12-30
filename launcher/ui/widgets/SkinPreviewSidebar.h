// SPDX-License-Identifier: GPL-3.0-only
/*
 *  DimoxLauncher - Minecraft Launcher (fork of Prism Launcher)
 *  Copyright (C) 2026 DimoxLauncher Contributors
 *
 *  This program is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU General Public License as published by
 *  the Free Software Foundation, version 3.
 */

#pragma once

#include <QFrame>
#include <QHash>
#include <QImage>
#include <QPointer>

#include "minecraft/auth/MinecraftAccount.h"
#include "net/NetJob.h"

class QBoxLayout;
class QLabel;
class QToolButton;
class QVBoxLayout;
class SkinOpenGLWindow;

class SkinPreviewSidebar : public QFrame {
    Q_OBJECT

   public:
    explicit SkinPreviewSidebar(QWidget* parent = nullptr);
    ~SkinPreviewSidebar() override;

    QSize sizeHint() const override;

    void setAccount(MinecraftAccountPtr account);
    void refreshTheme();
    void retranslateUi();

   signals:
    void manageSkinsRequested();
    void manageAccountsRequested();

   protected:
    void changeEvent(QEvent* event) override;
    void resizeEvent(QResizeEvent* event) override;

   private:
    void updateResponsiveLayout();
    void updateElidedName();
    void updatePreviewFromAccount();
    void loadActiveCape(const MinecraftAccountPtr& account);
    void applySkinAndCape(const QImage& skin, bool slim, const QImage& cape);
    static QImage normalizeSkinTexture(QImage skin);
    static QImage createDefaultSteveSkin();
    static QImage renderFallbackPreview(const QImage& texture, bool slim);

    MinecraftAccountPtr m_account;
    NetJob::Ptr m_capeJob;
    QString m_fullDisplayName;

    QVBoxLayout* m_mainLayout = nullptr;
    QLabel* m_playerNameLabel = nullptr;
    QWidget* m_statusRowWidget = nullptr;
    QLabel* m_statusDotLabel = nullptr;
    QLabel* m_accountStatusLabel = nullptr;

    QFrame* m_viewportFrame = nullptr;
    SkinOpenGLWindow* m_skinWindow = nullptr;
    QWidget* m_skinContainer = nullptr;
    QLabel* m_fallbackLabel = nullptr;

    QToolButton* m_autoRotateBtn = nullptr;
    QToolButton* m_resetViewBtn = nullptr;
    QToolButton* m_elytraBtn = nullptr;

    QFrame* m_dividerLine = nullptr;
    QBoxLayout* m_actionsLayout = nullptr;
    QToolButton* m_skinsBtn = nullptr;
    QToolButton* m_accountsBtn = nullptr;

    QImage m_currentSkin;
    QImage m_currentCape;
    bool m_currentSlim = false;
};
