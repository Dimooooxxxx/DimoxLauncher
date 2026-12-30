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
#include "BrightTheme.h"

#include <QObject>

QString BrightTheme::id()
{
    return "bright";
}

QString BrightTheme::name()
{
    return QObject::tr("Bright");
}

QPalette BrightTheme::colorScheme()
{
    // Unslop Graphite Light Ramp:
    // Chrome #f4f4f5 | Page #fafafa | Card #ffffff | Raised #efeff1
    // Text: Primary #171717 | Secondary #525252 | Muted #737373
    // Single Accent: Deep Diamond Sky #0284c7
    QPalette brightPalette;
    brightPalette.setColor(QPalette::Window, QColor(0xF4, 0xF4, 0xF5));
    brightPalette.setColor(QPalette::WindowText, QColor(0x17, 0x17, 0x17));
    brightPalette.setColor(QPalette::Base, QColor(0xFA, 0xFA, 0xFA));
    brightPalette.setColor(QPalette::AlternateBase, QColor(0xF0, 0xF0, 0xF2));
    brightPalette.setColor(QPalette::ToolTipBase, QColor(0x17, 0x17, 0x17));
    brightPalette.setColor(QPalette::ToolTipText, QColor(0xFA, 0xFA, 0xFA));
    brightPalette.setColor(QPalette::Text, QColor(0x17, 0x17, 0x17));
    brightPalette.setColor(QPalette::Button, QColor(0xFF, 0xFF, 0xFF));
    brightPalette.setColor(QPalette::ButtonText, QColor(0x17, 0x17, 0x17));
    brightPalette.setColor(QPalette::BrightText, QColor(0xDC, 0x26, 0x26));
    brightPalette.setColor(QPalette::Link, QColor(0x02, 0x84, 0xC7));
    brightPalette.setColor(QPalette::Highlight, QColor(0x02, 0x84, 0xC7));
    brightPalette.setColor(QPalette::HighlightedText, QColor(0xFF, 0xFF, 0xFF));
    brightPalette.setColor(QPalette::PlaceholderText, QColor(0x73, 0x73, 0x73));
    return fadeInactive(brightPalette, fadeAmount(), fadeColor());
}

double BrightTheme::fadeAmount()
{
    return 0.5;
}

QColor BrightTheme::fadeColor()
{
    return QColor(0xF4, 0xF4, 0xF5);
}

bool BrightTheme::hasStyleSheet()
{
    return true;
}

QString BrightTheme::appStyleSheet()
{
    return QStringLiteral(R"QSS(
/* ========================================================================
   DimoxLauncher — Quiet Graphite Light Theme (4px rhythm, nested radii)
   ======================================================================== */

QMainWindow, QDialog {
    background-color: #F4F4F5;
    color: #171717;
}

QWidget#centralWidget {
    background-color: #FAFAFA;
}

QToolBar {
    background-color: #F4F4F5;
    border: none;
    spacing: 4px;
    padding: 6px 8px;
}

QToolBar#mainToolBar {
    border-bottom: 1px solid rgba(23, 23, 23, 0.08);
    padding: 8px 12px;
    spacing: 4px;
}

QToolBar#instanceToolBar {
    border-left: 1px solid rgba(23, 23, 23, 0.08);
    padding: 12px 8px;
    spacing: 4px;
}

QToolBar#newsToolBar {
    border-top: 1px solid rgba(23, 23, 23, 0.08);
    padding: 4px 12px;
    spacing: 4px;
}

QToolBar::separator {
    background-color: rgba(23, 23, 23, 0.08);
    width: 1px;
    height: 1px;
    margin: 6px 6px;
}

QToolButton {
    background-color: transparent;
    color: #171717;
    border: 1px solid transparent;
    border-radius: 8px;
    padding: 6px 10px;
    min-height: 20px;
    font-weight: 500;
}

QToolButton:hover {
    background-color: #E8E8EC;
    border-color: rgba(23, 23, 23, 0.09);
}

QToolButton:pressed {
    background-color: #DFDFE4;
    border-color: rgba(23, 23, 23, 0.14);
}

QToolButton:checked {
    background-color: #FFFFFF;
    border-color: rgba(2, 132, 199, 0.45);
    color: #171717;
}

QToolButton:disabled {
    color: #9A9AA1;
}

QToolBar#instanceToolBar QToolButton {
    padding: 7px 12px;
    text-align: left;
}

QToolButton#changeIconButton {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 12px;
    padding: 8px;
}

QToolButton#changeIconButton:hover {
    background-color: #EFEFF2;
    border-color: rgba(23, 23, 23, 0.16);
}

QToolButton[primaryAction="true"] {
    background-color: #171717;
    color: #FFFFFF;
    border: 1px solid #171717;
    border-radius: 8px;
    padding: 8px 12px;
    font-weight: 600;
}

QToolButton[primaryAction="true"]:hover {
    background-color: #2A2A2E;
    border-color: #2A2A2E;
}

QToolButton[primaryAction="true"]:pressed {
    background-color: #0B0B0C;
}

QToolButton[primaryAction="true"]:disabled {
    background-color: #E6E6EA;
    border-color: rgba(23, 23, 23, 0.06);
    color: #9A9AA1;
}

QToolButton[destructiveAction="true"]:hover {
    background-color: rgba(220, 38, 38, 0.10);
    border-color: rgba(220, 38, 38, 0.28);
    color: #B91C1C;
}

QToolBar#skinPreviewToolBar {
    background-color: #F4F4F5;
    border-left: 1px solid rgba(23, 23, 23, 0.08);
    border-right: 1px solid rgba(23, 23, 23, 0.08);
    padding: 0px;
    spacing: 0px;
}

EditableLabel#nameLabel QTextEdit {
    background-color: transparent;
    color: #171717;
    border: 1px solid transparent;
    border-radius: 6px;
    padding: 2px 4px;
}

EditableLabel#nameLabel QTextEdit:hover {
    background-color: rgba(23, 23, 23, 0.04);
    border-color: rgba(23, 23, 23, 0.08);
}

EditableLabel#nameLabel QTextEdit:focus {
    background-color: #FFFFFF;
    border-color: #0284C7;
}

QFrame#skinPreviewSidebar {
    background-color: #F4F4F5;
    border: none;
}

QLabel#sidebarPlayerName {
    color: #171717;
    font-weight: 500;
}

QLabel#sidebarAccountStatus {
    color: #6B6B72;
    font-weight: 400;
}

QFrame#skinViewportFrame {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 12px;
}

QToolButton#sidebarControlButton {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 6px;
    padding: 4px 8px;
    min-height: 20px;
    color: #525252;
}

QToolButton#sidebarControlButton:hover {
    background-color: #EFEFF2;
    border-color: rgba(23, 23, 23, 0.14);
    color: #171717;
}

QToolButton#sidebarControlButton:checked {
    background-color: #FFFFFF;
    border-color: rgba(2, 132, 199, 0.50);
    color: #171717;
}

QToolButton#sidebarActionButton {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.09);
    border-radius: 8px;
    padding: 7px 12px;
    min-height: 20px;
    color: #171717;
    font-weight: 500;
}

QToolButton#sidebarActionButton:hover {
    background-color: #EFEFF2;
    border-color: rgba(23, 23, 23, 0.16);
}

QToolButton#sidebarActionButton:disabled {
    background-color: #EFEFF2;
    border-color: rgba(23, 23, 23, 0.05);
    color: #9A9AA1;
}

QFrame#sidebarDivider {
    background-color: rgba(23, 23, 23, 0.08);
    max-height: 1px;
    min-height: 1px;
    border: none;
}

QSplitter::handle {
    background-color: transparent;
}

QSplitter::handle:horizontal {
    width: 4px;
    border-left: 1px solid rgba(23, 23, 23, 0.08);
}

QSplitter::handle:horizontal:hover {
    border-left: 1px solid rgba(2, 132, 199, 0.55);
}

InstanceView {
    background-color: #FAFAFA;
    border: none;
    outline: none;
}

QPushButton {
    background-color: #FFFFFF;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.10);
    border-radius: 8px;
    padding: 6px 14px;
    min-height: 20px;
    font-weight: 500;
}

QPushButton:hover {
    background-color: #EFEFF2;
    border-color: rgba(23, 23, 23, 0.16);
}

QPushButton:default {
    background-color: #171717;
    color: #FFFFFF;
    border-color: #171717;
}

QPushButton:default:hover {
    background-color: #2A2A2E;
}

QLineEdit, QTextEdit, QPlainTextEdit, QSpinBox, QDoubleSpinBox, QComboBox {
    background-color: #FFFFFF;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.12);
    border-radius: 8px;
    padding: 5px 10px;
    selection-background-color: #0284C7;
    selection-color: #FFFFFF;
}

QLineEdit:focus, QTextEdit:focus, QPlainTextEdit:focus, QSpinBox:focus, QComboBox:focus {
    border-color: #0284C7;
}

QMenu {
    background-color: #FFFFFF;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.10);
    border-radius: 10px;
    padding: 4px;
}

QMenu::item {
    padding: 6px 16px 6px 12px;
    border-radius: 6px;
}

QMenu::item:selected {
    background-color: #EFEFF2;
    color: #171717;
}

QMenu::separator {
    height: 1px;
    background-color: rgba(23, 23, 23, 0.08);
    margin: 4px 8px;
}

QToolTip {
    background-color: #171717;
    color: #FAFAFA;
    border: 1px solid rgba(23, 23, 23, 0.15);
    border-radius: 6px;
    padding: 4px 8px;
}

QMenuBar {
    background-color: #F4F4F5;
    color: #525252;
    border-bottom: 1px solid rgba(23, 23, 23, 0.08);
    padding: 2px 6px;
}

QStatusBar {
    background-color: #F4F4F5;
    color: #737373;
    border-top: 1px solid rgba(23, 23, 23, 0.08);
    padding: 4px 12px;
    min-height: 24px;
}

QStatusBar::item {
    border: none;
}

QScrollBar:vertical {
    background: transparent;
    width: 10px;
    margin: 2px;
}

QScrollBar::handle:vertical {
    background: rgba(23, 23, 23, 0.18);
    border-radius: 4px;
    min-height: 28px;
}

QScrollBar::handle:vertical:hover {
    background: rgba(23, 23, 23, 0.32);
}

QScrollBar::add-line:vertical, QScrollBar::sub-line:vertical,
QScrollBar::add-page:vertical, QScrollBar::sub-page:vertical {
    background: none;
    border: none;
    height: 0px;
}

/* --- Primary & Destructive PushButtons (matching MainWindow CTA) --- */
QPushButton[primaryAction="true"] {
    background-color: #171717;
    color: #FFFFFF;
    border: 1px solid #171717;
    border-radius: 8px;
    padding: 8px 16px;
    font-weight: 600;
}

QPushButton[primaryAction="true"]:hover {
    background-color: #2A2A2E;
    border-color: #2A2A2E;
}

QPushButton[primaryAction="true"]:pressed {
    background-color: #0B0B0C;
}

QPushButton[primaryAction="true"]:disabled {
    background-color: #E6E6EA;
    border-color: rgba(23, 23, 23, 0.06);
    color: #9A9AA1;
}

QPushButton[destructiveAction="true"] {
    background-color: rgba(220, 38, 38, 0.10);
    color: #B91C1C;
    border: 1px solid rgba(220, 38, 38, 0.30);
    border-radius: 8px;
    padding: 8px 16px;
    font-weight: 600;
}

QPushButton[destructiveAction="true"]:hover {
    background-color: rgba(220, 38, 38, 0.18);
    border-color: rgba(220, 38, 38, 0.48);
    color: #991B1B;
}

/* --- Tables, Headers & Progress Bars --- */
QTableWidget, QTableView {
    background-color: #FFFFFF;
    alternate-background-color: #FAFAFA;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 10px;
    gridline-color: rgba(23, 23, 23, 0.05);
    outline: none;
}

QTableWidget::item, QTableView::item {
    padding: 6px 10px;
    border-bottom: 1px solid rgba(23, 23, 23, 0.05);
}

QHeaderView::section {
    background-color: #F4F4F5;
    color: #6B6B72;
    border: none;
    border-bottom: 1px solid rgba(23, 23, 23, 0.08);
    padding: 7px 10px;
    font-weight: 500;
}

QProgressBar {
    background-color: #E8E8EC;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 6px;
    text-align: center;
    font-size: 11px;
}

QProgressBar::chunk {
    background-color: #0284C7;
    border-radius: 5px;
}

/* --- Coop P2P Dialog (Light Paper Cards & Segmented Switch) --- */
QDialog#coopDialog {
    background-color: #F4F4F5;
}

QFrame#coopCard {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 12px;
}

QFrame#coopSubCard {
    background-color: #FAFAFA;
    border: 1px solid rgba(23, 23, 23, 0.07);
    border-radius: 8px;
}

QFrame#coopAccentCard {
    background-color: #F0F9FF;
    border: 1px solid rgba(2, 132, 199, 0.35);
    border-radius: 10px;
}

QFrame#coopSegmentTrack {
    background-color: #E8E8EC;
    border: 1px solid rgba(23, 23, 23, 0.07);
    border-radius: 10px;
}

QPushButton#coopSegmentBtn {
    background-color: transparent;
    color: #6B6B72;
    border: 1px solid transparent;
    border-radius: 7px;
    padding: 7px 14px;
    font-weight: 500;
}

QPushButton#coopSegmentBtn:hover {
    color: #171717;
}

QPushButton#coopSegmentBtn:checked {
    background-color: #FFFFFF;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.09);
    font-weight: 600;
}

QPushButton#coopSegmentBtn:disabled {
    color: #A1A1A6;
}

QLineEdit#coopCodeInput {
    background-color: #FAFAFA;
    border: 1px solid rgba(23, 23, 23, 0.12);
    border-radius: 8px;
    padding: 8px 12px;
    color: #171717;
    letter-spacing: 1px;
}

QLineEdit#coopCodeInput:focus {
    border-color: #0284C7;
}

QLabel#coopStatusTitle {
    color: #171717;
    font-weight: 600;
    border: none;
}

QLabel#coopMutedLabel {
    color: #6B6B72;
    border: none;
}

QLabel#coopFieldLabel {
    color: #525252;
    font-weight: 500;
    border: none;
}

QLabel#coopSectionTitle {
    color: #171717;
    font-weight: 600;
    border: none;
}

QLabel#coopEngineBadge {
    background-color: #F4F4F5;
    color: #525252;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 6px;
    padding: 3px 8px;
    font-size: 11px;
}

QLabel#coopAddressLabel {
    color: #0284C7;
    border: none;
    letter-spacing: 0.5px;
}

QToolButton#coopAdvancedToggle {
    background-color: transparent;
    color: #6B6B72;
    border: none;
    padding: 4px 2px;
    font-weight: 500;
}

QToolButton#coopAdvancedToggle:hover {
    color: #171717;
    background-color: transparent;
    border: none;
}

/* --- Port Picker Dialog (Light Paper Cards & Port Chips) --- */
QDialog#portPickerDialog {
    background-color: #F4F4F5;
}

QScrollArea#portPickerScroll, QWidget#portPickerList {
    background-color: transparent;
    border: none;
}

QFrame#portProcessCard {
    background-color: #FFFFFF;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 12px;
}

QLabel#portProcPill {
    background-color: #F4F4F5;
    color: #171717;
    border: 1px solid rgba(23, 23, 23, 0.10);
    border-radius: 8px;
    padding: 4px 10px;
    font-weight: 500;
}

QLabel#portProcPillMc {
    background-color: rgba(2, 132, 199, 0.10);
    color: #0369A1;
    border: 1px solid rgba(2, 132, 199, 0.35);
    border-radius: 8px;
    padding: 4px 10px;
    font-weight: 600;
}

QFrame#portChip {
    background-color: #F4F4F5;
    border: 1px solid rgba(23, 23, 23, 0.08);
    border-radius: 8px;
}

QFrame#portChip:hover {
    background-color: #E8E8EC;
    border-color: rgba(23, 23, 23, 0.18);
}

QFrame#portChip[selected="true"] {
    background-color: #E0F2FE;
    border: 1px solid #0284C7;
}

QFrame#portChip[udpOnly="true"] {
    background-color: #FAFAFA;
    border: 1px solid rgba(23, 23, 23, 0.05);
}

QLabel#portChipTop {
    color: #171717;
    border: none;
}

QLabel#portChipAddr {
    color: #6B6B72;
    border: none;
}

QLabel#portChipAddrLan {
    color: #15803D;
    border: none;
}

QCheckBox {
    color: #27272A;
    spacing: 8px;
}

QCheckBox#portTrackCheck {
    color: #52525B;
    font-size: 12px;
}

QCheckBox#portTrackCheck:checked {
    color: #0284C7;
}
)QSS");
}

QString BrightTheme::tooltip()
{
    return QObject::tr("DimoxLauncher Graphite Light theme");
}
