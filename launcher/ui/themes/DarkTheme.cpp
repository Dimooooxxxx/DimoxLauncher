// SPDX-License-Identifier: GPL-3.0-only
/*
 *  DimoxLauncher - Minecraft Launcher (fork of Prism Launcher)
 *  Copyright (C) 2026 DimoxLauncher Contributors
 *  Copyright (C) 2024 Tayou <git@tayou.org>
 *  Copyright (C) 2024 TheKodeToad <TheKodeToad@proton.me>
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
#include "DarkTheme.h"

#include <QObject>

QString DarkTheme::id()
{
    return "dark";
}

QString DarkTheme::name()
{
    return QObject::tr("Dark");
}

QPalette DarkTheme::colorScheme()
{
    // Unslop Graphite Dark Ramp:
    // Deepest #0f0f10 | Page #141415 | Card #19191b | Raised #232325
    // Text: Primary #ededed | Secondary #a1a1a6 | Muted #78787f
    // Single Accent: Diamond Sky #38bdf8
    QPalette darkPalette;
    darkPalette.setColor(QPalette::Window, QColor(0x0F, 0x0F, 0x10));
    darkPalette.setColor(QPalette::WindowText, QColor(0xED, 0xED, 0xED));
    darkPalette.setColor(QPalette::Base, QColor(0x14, 0x14, 0x15));
    darkPalette.setColor(QPalette::AlternateBase, QColor(0x19, 0x19, 0x1B));
    darkPalette.setColor(QPalette::ToolTipBase, QColor(0x19, 0x19, 0x1B));
    darkPalette.setColor(QPalette::ToolTipText, QColor(0xED, 0xED, 0xED));
    darkPalette.setColor(QPalette::Text, QColor(0xED, 0xED, 0xED));
    darkPalette.setColor(QPalette::Button, QColor(0x23, 0x23, 0x25));
    darkPalette.setColor(QPalette::ButtonText, QColor(0xED, 0xED, 0xED));
    darkPalette.setColor(QPalette::BrightText, QColor(0xE5, 0x48, 0x4D));
    darkPalette.setColor(QPalette::Link, QColor(0x38, 0xBD, 0xF8));
    darkPalette.setColor(QPalette::Highlight, QColor(0x38, 0xBD, 0xF8));
    darkPalette.setColor(QPalette::HighlightedText, QColor(0x0B, 0x0F, 0x14));
    darkPalette.setColor(QPalette::PlaceholderText, QColor(0x78, 0x78, 0x7F));
    darkPalette.setColor(QPalette::Mid, QColor(0x2A, 0x2A, 0x2E));
    darkPalette.setColor(QPalette::Midlight, QColor(0x23, 0x23, 0x25));
    darkPalette.setColor(QPalette::Dark, QColor(0x0A, 0x0A, 0x0B));
    return fadeInactive(darkPalette, fadeAmount(), fadeColor());
}

double DarkTheme::fadeAmount()
{
    return 0.52;
}

QColor DarkTheme::fadeColor()
{
    return QColor(0x0F, 0x0F, 0x10);
}

bool DarkTheme::hasStyleSheet()
{
    return true;
}

QString DarkTheme::appStyleSheet()
{
    return QStringLiteral(R"QSS(
/* ========================================================================
   DimoxLauncher — Quiet Graphite Dark Theme (4px rhythm, nested radii)
   ======================================================================== */

QMainWindow, QDialog {
    background-color: #0F0F10;
    color: #EDEDED;
}

QWidget#centralWidget {
    background-color: #141415;
}

/* --- Top, Right & Bottom Toolbars --- */
QToolBar {
    background-color: #0F0F10;
    border: none;
    spacing: 4px;
    padding: 6px 8px;
}

QToolBar#mainToolBar {
    border-bottom: 1px solid rgba(237, 237, 237, 0.08);
    padding: 8px 12px;
    spacing: 4px;
}

QToolBar#instanceToolBar {
    border-left: 1px solid rgba(237, 237, 237, 0.08);
    padding: 12px 8px;
    spacing: 4px;
}

QToolBar#newsToolBar {
    border-top: 1px solid rgba(237, 237, 237, 0.08);
    padding: 4px 12px;
    spacing: 4px;
}

QToolBar::separator {
    background-color: rgba(237, 237, 237, 0.08);
    width: 1px;
    height: 1px;
    margin: 6px 6px;
}

/* --- Toolbar & Sidebar Buttons (8px control radius, 32px+ rows) --- */
QToolButton {
    background-color: transparent;
    color: #EDEDED;
    border: 1px solid transparent;
    border-radius: 8px;
    padding: 6px 10px;
    min-height: 20px;
    font-weight: 500;
}

QToolButton:hover {
    background-color: #232325;
    border-color: rgba(237, 237, 237, 0.09);
}

QToolButton:pressed {
    background-color: #2B2B2E;
    border-color: rgba(237, 237, 237, 0.14);
}

QToolButton:checked {
    background-color: #232325;
    border-color: rgba(56, 189, 248, 0.45);
    color: #EDEDED;
}

QToolButton:disabled {
    color: #626269;
    background-color: transparent;
    border-color: transparent;
}

QToolButton::menu-indicator {
    subcontrol-origin: padding;
    subcontrol-position: right center;
    right: 6px;
}

QToolButton::menu-button {
    border: none;
    border-left: 1px solid rgba(237, 237, 237, 0.08);
    border-top-right-radius: 8px;
    border-bottom-right-radius: 8px;
    width: 18px;
}

QToolButton::menu-button:hover {
    background-color: rgba(237, 237, 237, 0.06);
}

/* Right Instance Toolbar — crisp aligned rows */
QToolBar#instanceToolBar QToolButton {
    padding: 7px 12px;
    text-align: left;
}

QToolButton#changeIconButton {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 12px;
    padding: 8px;
}

QToolButton#changeIconButton:hover {
    background-color: #232325;
    border-color: rgba(237, 237, 237, 0.16);
}

/* Primary Launch Button — off-white on dark graphite (unslop primary treatment) */
QToolButton[primaryAction="true"] {
    background-color: #EDEDED;
    color: #111113;
    border: 1px solid #EDEDED;
    border-radius: 8px;
    padding: 8px 12px;
    font-weight: 600;
}

QToolButton[primaryAction="true"]:hover {
    background-color: #FFFFFF;
    border-color: #FFFFFF;
    color: #0B0B0C;
}

QToolButton[primaryAction="true"]:pressed {
    background-color: #D6D6DA;
    border-color: #D6D6DA;
}

QToolButton[primaryAction="true"]:disabled {
    background-color: #1C1C1F;
    border-color: rgba(237, 237, 237, 0.06);
    color: #5C5C63;
}

/* Destructive Actions (Kill / Delete) — quiet at rest, toned semantic red on hover */
QToolButton[destructiveAction="true"]:hover {
    background-color: rgba(229, 72, 77, 0.14);
    border-color: rgba(229, 72, 77, 0.32);
    color: #F28B8E;
}

QToolButton[destructiveAction="true"]:pressed {
    background-color: rgba(229, 72, 77, 0.22);
    border-color: rgba(229, 72, 77, 0.45);
}

/* --- Movable 3D Skin Toolbar (matches other launcher toolbars) --- */
QToolBar#skinPreviewToolBar {
    background-color: #0F0F10;
    border-left: 1px solid rgba(237, 237, 237, 0.08);
    border-right: 1px solid rgba(237, 237, 237, 0.08);
    padding: 0px;
    spacing: 0px;
}

/* --- Editable Instance Name Label (prevent vertical clipping) --- */
EditableLabel#nameLabel QTextEdit {
    background-color: transparent;
    color: #EDEDED;
    border: 1px solid transparent;
    border-radius: 6px;
    padding: 2px 4px;
}

EditableLabel#nameLabel QTextEdit:hover {
    background-color: rgba(237, 237, 237, 0.04);
    border-color: rgba(237, 237, 237, 0.08);
}

EditableLabel#nameLabel QTextEdit:focus {
    background-color: #19191B;
    border-color: #38BDF8;
}

/* --- Left 3D Skin Sidebar --- */
QFrame#skinPreviewSidebar {
    background-color: #0F0F10;
    border: none;
}

QLabel#sidebarPlayerName {
    color: #EDEDED;
    font-weight: 500;
}

QLabel#sidebarAccountStatus {
    color: #85858B;
    font-weight: 400;
}

QFrame#skinViewportFrame {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 12px;
}

QToolButton#sidebarControlButton {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 6px;
    padding: 4px 8px;
    min-height: 20px;
    color: #A1A1A6;
}

QToolButton#sidebarControlButton:hover {
    background-color: #232325;
    border-color: rgba(237, 237, 237, 0.14);
    color: #EDEDED;
}

QToolButton#sidebarControlButton:checked {
    background-color: #232325;
    border-color: rgba(56, 189, 248, 0.45);
    color: #EDEDED;
}

QToolButton#sidebarActionButton {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 8px;
    padding: 7px 12px;
    min-height: 20px;
    color: #EDEDED;
    font-weight: 500;
}

QToolButton#sidebarActionButton:hover {
    background-color: #232325;
    border-color: rgba(237, 237, 237, 0.14);
}

QToolButton#sidebarActionButton:pressed {
    background-color: #2B2B2E;
}

QToolButton#sidebarActionButton:disabled {
    background-color: #151517;
    border-color: rgba(237, 237, 237, 0.05);
    color: #5C5C63;
}

QFrame#sidebarDivider {
    background-color: rgba(237, 237, 237, 0.08);
    max-height: 1px;
    min-height: 1px;
    border: none;
}

/* --- Splitter --- */
QSplitter::handle {
    background-color: transparent;
}

QSplitter::handle:horizontal {
    width: 4px;
    border-left: 1px solid rgba(237, 237, 237, 0.08);
}

QSplitter::handle:horizontal:hover {
    border-left: 1px solid rgba(56, 189, 248, 0.55);
}

/* --- Instance Canvas --- */
InstanceView {
    background-color: #141415;
    border: none;
    outline: none;
}

/* --- Push Buttons & Inputs (consistent across dialogs too) --- */
QPushButton {
    background-color: #232325;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.09);
    border-radius: 8px;
    padding: 6px 14px;
    min-height: 20px;
    font-weight: 500;
}

QPushButton:hover {
    background-color: #2B2B2E;
    border-color: rgba(237, 237, 237, 0.16);
}

QPushButton:pressed {
    background-color: #1D1D20;
}

QPushButton:default {
    background-color: #EDEDED;
    color: #111113;
    border-color: #EDEDED;
}

QPushButton:default:hover {
    background-color: #FFFFFF;
    border-color: #FFFFFF;
}

QPushButton:disabled {
    background-color: #19191B;
    border-color: rgba(237, 237, 237, 0.05);
    color: #5C5C63;
}

QLineEdit, QTextEdit, QPlainTextEdit, QSpinBox, QDoubleSpinBox, QComboBox {
    background-color: #19191B;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.10);
    border-radius: 8px;
    padding: 5px 10px;
    selection-background-color: #38BDF8;
    selection-color: #0B0F14;
}

QLineEdit:focus, QTextEdit:focus, QPlainTextEdit:focus, QSpinBox:focus, QComboBox:focus {
    border-color: #38BDF8;
}

/* --- Menus & Tooltips --- */
QMenu {
    background-color: #19191B;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.10);
    border-radius: 10px;
    padding: 4px;
}

QMenu::item {
    padding: 6px 16px 6px 12px;
    border-radius: 6px;
}

QMenu::item:selected {
    background-color: #232325;
    color: #EDEDED;
}

QMenu::separator {
    height: 1px;
    background-color: rgba(237, 237, 237, 0.08);
    margin: 4px 8px;
}

QToolTip {
    background-color: #19191B;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.14);
    border-radius: 6px;
    padding: 4px 8px;
}

/* --- Status Bar & Menu Bar --- */
QMenuBar {
    background-color: #0F0F10;
    color: #A1A1A6;
    border-bottom: 1px solid rgba(237, 237, 237, 0.08);
    padding: 2px 6px;
}

QMenuBar::item {
    padding: 4px 10px;
    border-radius: 6px;
}

QMenuBar::item:selected {
    background-color: #232325;
    color: #EDEDED;
}

QStatusBar {
    background-color: #0F0F10;
    color: #85858B;
    border-top: 1px solid rgba(237, 237, 237, 0.08);
    padding: 4px 12px;
    min-height: 24px;
}

QStatusBar::item {
    border: none;
}

/* --- Subtle Scrollbars --- */
QScrollBar:vertical {
    background: transparent;
    width: 10px;
    margin: 2px;
}

QScrollBar::handle:vertical {
    background: rgba(237, 237, 237, 0.16);
    border-radius: 4px;
    min-height: 28px;
}

QScrollBar::handle:vertical:hover {
    background: rgba(237, 237, 237, 0.28);
}

QScrollBar::add-line:vertical, QScrollBar::sub-line:vertical,
QScrollBar::add-page:vertical, QScrollBar::sub-page:vertical {
    background: none;
    border: none;
    height: 0px;
}

QScrollBar:horizontal {
    background: transparent;
    height: 10px;
    margin: 2px;
}

QScrollBar::handle:horizontal {
    background: rgba(237, 237, 237, 0.16);
    border-radius: 4px;
    min-width: 28px;
}

QScrollBar::handle:horizontal:hover {
    background: rgba(237, 237, 237, 0.28);
}

QScrollBar::add-line:horizontal, QScrollBar::sub-line:horizontal,
QScrollBar::add-page:horizontal, QScrollBar::sub-page:horizontal {
    background: none;
    border: none;
    width: 0px;
}

/* --- Primary & Destructive PushButtons (matching MainWindow CTA) --- */
QPushButton[primaryAction="true"] {
    background-color: #EDEDED;
    color: #111113;
    border: 1px solid #EDEDED;
    border-radius: 8px;
    padding: 8px 16px;
    font-weight: 600;
}

QPushButton[primaryAction="true"]:hover {
    background-color: #FFFFFF;
    border-color: #FFFFFF;
    color: #0B0B0C;
}

QPushButton[primaryAction="true"]:pressed {
    background-color: #D6D6DA;
    border-color: #D6D6DA;
}

QPushButton[primaryAction="true"]:disabled {
    background-color: #1C1C1F;
    border-color: rgba(237, 237, 237, 0.06);
    color: #5C5C63;
}

QPushButton[destructiveAction="true"] {
    background-color: rgba(229, 72, 77, 0.14);
    color: #F28B8E;
    border: 1px solid rgba(229, 72, 77, 0.34);
    border-radius: 8px;
    padding: 8px 16px;
    font-weight: 600;
}

QPushButton[destructiveAction="true"]:hover {
    background-color: rgba(229, 72, 77, 0.22);
    border-color: rgba(229, 72, 77, 0.50);
    color: #FFD1D3;
}

QPushButton[destructiveAction="true"]:pressed {
    background-color: rgba(229, 72, 77, 0.30);
}

/* --- Tables, Headers & Progress Bars --- */
QTableWidget, QTableView {
    background-color: #19191B;
    alternate-background-color: #1D1D20;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 10px;
    gridline-color: rgba(237, 237, 237, 0.05);
    outline: none;
}

QTableWidget::item, QTableView::item {
    padding: 6px 10px;
    border-bottom: 1px solid rgba(237, 237, 237, 0.05);
}

QHeaderView::section {
    background-color: #141415;
    color: #85858B;
    border: none;
    border-bottom: 1px solid rgba(237, 237, 237, 0.08);
    padding: 7px 10px;
    font-weight: 500;
}

QProgressBar {
    background-color: #232325;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 6px;
    text-align: center;
    font-size: 11px;
}

QProgressBar::chunk {
    background-color: #38BDF8;
    border-radius: 5px;
}

QSpinBox::up-button, QSpinBox::down-button {
    background-color: transparent;
    border: none;
    width: 18px;
}

QSpinBox::up-button:hover, QSpinBox::down-button:hover {
    background-color: rgba(237, 237, 237, 0.08);
    border-radius: 4px;
}

/* --- Coop P2P Dialog (Quiet Graphite Cards & Segmented Switch) --- */
QDialog#coopDialog {
    background-color: #0F0F10;
}

QFrame#coopCard {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 12px;
}

QFrame#coopSubCard {
    background-color: #141415;
    border: 1px solid rgba(237, 237, 237, 0.07);
    border-radius: 8px;
}

QFrame#coopAccentCard {
    background-color: #141B22;
    border: 1px solid rgba(56, 189, 248, 0.35);
    border-radius: 10px;
}

QFrame#coopSegmentTrack {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 10px;
}

QPushButton#coopSegmentBtn {
    background-color: transparent;
    color: #85858B;
    border: 1px solid transparent;
    border-radius: 7px;
    padding: 7px 14px;
    font-weight: 500;
}

QPushButton#coopSegmentBtn:hover {
    color: #EDEDED;
    background-color: rgba(237, 237, 237, 0.04);
}

QPushButton#coopSegmentBtn:checked {
    background-color: #232325;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.12);
    font-weight: 600;
}

QPushButton#coopSegmentBtn:disabled {
    color: #4E4E55;
    background-color: transparent;
    border-color: transparent;
}

QLineEdit#coopCodeInput {
    background-color: #141415;
    border: 1px solid rgba(237, 237, 237, 0.12);
    border-radius: 8px;
    padding: 8px 12px;
    color: #EDEDED;
    letter-spacing: 1px;
}

QLineEdit#coopCodeInput:focus {
    border-color: #38BDF8;
}

QLabel#coopStatusTitle {
    color: #EDEDED;
    font-weight: 600;
    border: none;
}

QLabel#coopMutedLabel {
    color: #85858B;
    border: none;
}

QLabel#coopFieldLabel {
    color: #A1A1A6;
    font-weight: 500;
    border: none;
}

QLabel#coopSectionTitle {
    color: #EDEDED;
    font-weight: 600;
    border: none;
}

QLabel#coopEngineBadge {
    background-color: #232325;
    color: #A1A1A6;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 6px;
    padding: 3px 8px;
    font-size: 11px;
}

QLabel#coopAddressLabel {
    color: #38BDF8;
    border: none;
    letter-spacing: 0.5px;
}

QToolButton#coopAdvancedToggle {
    background-color: transparent;
    color: #85858B;
    border: none;
    padding: 4px 2px;
    font-weight: 500;
}

QToolButton#coopAdvancedToggle:hover {
    color: #EDEDED;
    background-color: transparent;
    border: none;
}

/* --- Port Picker Dialog (Porthole-inspired Graphite Cards & Port Chips) --- */
QDialog#portPickerDialog {
    background-color: #0F0F10;
}

QScrollArea#portPickerScroll, QWidget#portPickerList {
    background-color: transparent;
    border: none;
}

QFrame#portProcessCard {
    background-color: #19191B;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 12px;
}

QLabel#portProcPill {
    background-color: #232325;
    color: #EDEDED;
    border: 1px solid rgba(237, 237, 237, 0.12);
    border-radius: 8px;
    padding: 4px 10px;
    font-weight: 500;
}

QLabel#portProcPillMc {
    background-color: rgba(56, 189, 248, 0.14);
    color: #7DD3FC;
    border: 1px solid rgba(56, 189, 248, 0.38);
    border-radius: 8px;
    padding: 4px 10px;
    font-weight: 600;
}

QFrame#portChip {
    background-color: #232325;
    border: 1px solid rgba(237, 237, 237, 0.08);
    border-radius: 8px;
}

QFrame#portChip:hover {
    background-color: #2B2B2E;
    border-color: rgba(237, 237, 237, 0.18);
}

QFrame#portChip[selected="true"] {
    background-color: rgba(56, 189, 248, 0.15);
    border: 1px solid #38BDF8;
}

QFrame#portChip[udpOnly="true"] {
    background-color: #1D1D20;
    border: 1px solid rgba(237, 237, 237, 0.05);
}

QLabel#portChipTop {
    color: #EDEDED;
    border: none;
}

QLabel#portChipAddr {
    color: #85858B;
    border: none;
}

QLabel#portChipAddrLan {
    color: #4ADE80;
    border: none;
}

QCheckBox {
    color: #D4D4D8;
    spacing: 8px;
}

QCheckBox#portTrackCheck {
    color: #A1A1A6;
    font-size: 12px;
}

QCheckBox#portTrackCheck:checked {
    color: #38BDF8;
}
)QSS");
}

QString DarkTheme::tooltip()
{
    return QObject::tr("DimoxLauncher Graphite Dark theme");
}
