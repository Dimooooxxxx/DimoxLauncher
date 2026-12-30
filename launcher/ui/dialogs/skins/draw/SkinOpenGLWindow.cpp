// SPDX-License-Identifier: GPL-3.0-only
/*
 *  Prism Launcher - Minecraft Launcher
 *  Copyright (c) 2024 Trial97 <alexandru.tripon97@gmail.com>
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

#include "ui/dialogs/skins/draw/SkinOpenGLWindow.h"

#include <QMouseEvent>
#include <QOpenGLBuffer>
#include <QProcessEnvironment>
#include <QVector2D>
#include <QVector3D>
#include <QtMath>
#include <functional>

#include "BuildConfig.h"
#include "minecraft/skins/SkinModel.h"
#include "rainbow.h"
#include "ui/dialogs/skins/draw/BoxGeometry.h"
#include "ui/dialogs/skins/draw/Scene.h"

SkinOpenGLWindow::SkinOpenGLWindow(SkinProvider* parent, QColor color)
    : QOpenGLWindow(), QOpenGLFunctions(), m_baseColor(color), m_parent(parent)
{
    QSurfaceFormat format = QSurfaceFormat::defaultFormat();
    format.setDepthBufferSize(24);
    setFormat(format);

    m_autoRotateTimer = new QTimer(this);
    m_autoRotateTimer->setInterval(16);
    connect(m_autoRotateTimer, &QTimer::timeout, this, [this]() {
        if (!m_isMousePressed && m_autoRotate && isExposed()) {
            m_yaw += 0.30f;
            if (m_yaw >= 360.0f) {
                m_yaw -= 360.0f;
            }
            update();
        }
    });
}

SkinOpenGLWindow::~SkinOpenGLWindow()
{
    if (!context()) {
        return;
    }
    // Make sure the context is current when deleting the texture
    // and the buffers.
    makeCurrent();
    // double check if resources were initialized because they are not
    // initialized together with the object
    if (m_scene) {
        delete m_scene;
    }
    if (m_background) {
        delete m_background;
    }
    if (m_backgroundTexture) {
        if (m_backgroundTexture->isCreated()) {
            m_backgroundTexture->destroy();
        }
        delete m_backgroundTexture;
    }
    if (m_modelProgram) {
        if (m_modelProgram->isLinked()) {
            m_modelProgram->release();
        }
        m_modelProgram->removeAllShaders();
        delete m_modelProgram;
    }
    if (m_backgroundProgram) {
        if (m_backgroundProgram->isLinked()) {
            m_backgroundProgram->release();
        }
        m_backgroundProgram->removeAllShaders();
        delete m_backgroundProgram;
    }
    doneCurrent();
}

void SkinOpenGLWindow::mousePressEvent(QMouseEvent* e)
{
    // Save mouse press position
    m_mousePosition = QVector2D(e->pos());
    m_isMousePressed = true;
}

void SkinOpenGLWindow::mouseMoveEvent(QMouseEvent* event)
{
    // Prevents mouse sticking on Wayland compositors
    if (!(event->buttons() & Qt::MouseButton::LeftButton)) {
        m_isMousePressed = false;
        return;
    }

    if (m_isMousePressed) {
        int dx = event->position().x() - m_mousePosition.x();
        int dy = event->position().y() - m_mousePosition.y();

        m_yaw += dx * 0.5f;
        m_pitch += dy * 0.5f;

        // Normalize yaw to keep it manageable
        if (m_yaw > 360.0f)
            m_yaw -= 360.0f;
        else if (m_yaw < 0.0f)
            m_yaw += 360.0f;

        m_mousePosition = QVector2D(event->pos());
        update();  // Trigger a repaint
    }
}

void SkinOpenGLWindow::mouseReleaseEvent([[maybe_unused]] QMouseEvent* e)
{
    m_isMousePressed = false;
}

void SkinOpenGLWindow::initializeGL()
{
    initializeOpenGLFunctions();

    glClearColor(0, 0, 1, 1);

    initShaders();

    generateBackgroundTexture(32, 32, 1);

    QImage skin, cape;
    bool slim = false;
    if (m_hasPendingSkin) {
        skin = m_pendingSkin;
        slim = m_pendingSlim;
    } else if (m_parent) {
        if (auto s = m_parent->getSelectedSkin()) {
            skin = s->getTexture();
            slim = s->getModel() == SkinModel::SLIM;
            cape = m_parent->capes().value(s->getCapeId(), {});
        }
    }
    if (m_hasPendingCape) {
        cape = m_pendingCape;
    }

    m_scene = new opengl::Scene(skin, slim, cape);
    if (m_pendingElytra) {
        m_scene->setElytraVisible(true);
    }
    m_background = opengl::BoxGeometry::Plane();
    glEnable(GL_TEXTURE_2D);
}

void SkinOpenGLWindow::initShaders()
{
    // Skin model shaders
    m_modelProgram = new QOpenGLShaderProgram(this);
    // Compile vertex shader
    if (!m_modelProgram->addCacheableShaderFromSourceFile(QOpenGLShader::Vertex, ":/shaders/vshader_skin_model.glsl"))
        close();

    // Compile fragment shader
    if (!m_modelProgram->addCacheableShaderFromSourceFile(QOpenGLShader::Fragment, ":/shaders/fshader.glsl"))
        close();

    // Link shader pipeline
    if (!m_modelProgram->link())
        close();

    // Bind shader pipeline for use
    if (!m_modelProgram->bind())
        close();

    // Background shaders
    m_backgroundProgram = new QOpenGLShaderProgram(this);
    // Compile vertex shader
    if (!m_backgroundProgram->addCacheableShaderFromSourceFile(QOpenGLShader::Vertex, ":/shaders/vshader_skin_background.glsl"))
        close();

    // Compile fragment shader
    if (!m_backgroundProgram->addCacheableShaderFromSourceFile(QOpenGLShader::Fragment, ":/shaders/fshader.glsl"))
        close();

    // Link shader pipeline
    if (!m_backgroundProgram->link())
        close();

    // Bind shader pipeline for use (verification)
    if (!m_backgroundProgram->bind())
        close();
}

void SkinOpenGLWindow::resizeGL(int w, int h)
{
    // Calculate aspect ratio
    qreal aspect = qreal(w) / qreal(h ? h : 1);
    m_aspect = static_cast<float>(qMax(0.2, aspect));

    const qreal dpr = devicePixelRatio();
    glViewport(0, 0, qRound(w * dpr), qRound(h * dpr));

    const qreal zNear = 15., fov = 45;

    // Reset projection
    m_projection.setToIdentity();

    // Build the reverse z perspective projection matrix
    double radians = qDegreesToRadians(fov / 2.);
    double sine = std::sin(radians);
    if (sine == 0)
        return;
    double cotan = std::cos(radians) / sine;

    m_projection(0, 0) = cotan / aspect;
    m_projection(1, 1) = cotan;
    m_projection(2, 2) = 0.;
    m_projection(3, 2) = -1.;
    m_projection(2, 3) = zNear;
    m_projection(3, 3) = 0.;
}

void SkinOpenGLWindow::paintGL()
{
    // Adjust the viewport to account for fractional scaling
    qreal dpr = devicePixelRatio();
    if (dpr != 1.f) {
        QSize scaledSize = size() * dpr;
        glViewport(0, 0, scaledSize.width(), scaledSize.height());
    }

    // Clear color and depth buffer
    glClear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);

    // Enable depth buffer
    glEnable(GL_DEPTH_TEST);
    glDepthFunc(GL_LESS);

    glEnable(GL_BLEND);
    glBlendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);

    m_backgroundProgram->bind();
    renderBackground();
    m_backgroundProgram->release();

    // Calculate model view transformation
    QMatrix4x4 matrix;
    float yawRad = qDegreesToRadians(m_yaw);
    float pitchRad = qDegreesToRadians(m_pitch);
    float effectiveDistance = m_distance;
    if (m_autoFit) {
        const float safeAspect = qMax(0.25f, m_aspect);
        const float fitDistance = qMax(48.0f, 34.0f / safeAspect);
        effectiveDistance = qMax(18.0f, fitDistance * m_zoomScale);
    }
    matrix.lookAt(QVector3D(                                              //
                      effectiveDistance * qCos(pitchRad) * qCos(yawRad),  //
                      effectiveDistance * qSin(pitchRad) - 8,             //
                      effectiveDistance * qCos(pitchRad) * qSin(yawRad)),
                  QVector3D(0, -8, 0), QVector3D(0, 1, 0));

    // Set modelview-projection matrix
    m_modelProgram->bind();
    m_modelProgram->setUniformValue("mvp_matrix", m_projection * matrix);

    m_scene->draw(m_modelProgram);
    m_modelProgram->release();

    // Redraw the first frame; this is necessary because the pixel ratio for Wayland fractional scaling is not negotiated properly on the
    // first frame
    if (m_isFirstFrame) {
        m_isFirstFrame = false;
        update();
    }
}

void SkinOpenGLWindow::updateScene(SkinModel* skin)
{
    if (!skin) {
        return;
    }
    updateSkin(skin->getTexture(), skin->getModel() == SkinModel::SLIM);
}

void SkinOpenGLWindow::updateSkin(const QImage& skin, bool slim)
{
    m_pendingSkin = skin;
    m_pendingSlim = slim;
    m_hasPendingSkin = true;

    if (m_scene && context()) {
        makeCurrent();
        m_scene->setMode(slim);
        if (!skin.isNull()) {
            m_scene->setSkin(skin);
        }
        doneCurrent();
        update();
    }
}

void SkinOpenGLWindow::updateCape(const QImage& cape)
{
    m_pendingCape = cape;
    m_hasPendingCape = true;

    if (m_scene && context()) {
        makeCurrent();
        m_scene->setCapeVisible(!cape.isNull());
        if (!cape.isNull()) {
            m_scene->setCape(cape);
        }
        doneCurrent();
        update();
    }
}

void SkinOpenGLWindow::setBackgroundColor(const QColor& color)
{
    if (m_baseColor == color) {
        return;
    }
    m_baseColor = color;
    if (m_backgroundTexture && context()) {
        makeCurrent();
        if (m_backgroundTexture->isCreated()) {
            m_backgroundTexture->destroy();
        }
        delete m_backgroundTexture;
        m_backgroundTexture = nullptr;
        generateBackgroundTexture(32, 32, 1);
        doneCurrent();
        update();
    }
}

void SkinOpenGLWindow::setUseGradientBackground(bool useGradient)
{
    if (m_useGradientBackground == useGradient) {
        return;
    }
    m_useGradientBackground = useGradient;
    if (m_backgroundTexture && context()) {
        makeCurrent();
        if (m_backgroundTexture->isCreated()) {
            m_backgroundTexture->destroy();
        }
        delete m_backgroundTexture;
        m_backgroundTexture = nullptr;
        generateBackgroundTexture(32, 32, 1);
        doneCurrent();
        update();
    }
}

void SkinOpenGLWindow::setCamera(float yaw, float pitch, float distance)
{
    m_yaw = yaw;
    m_pitch = pitch;
    m_distance = qMax(16.f, distance);
    m_zoomScale = 1.0f;
    update();
}

void SkinOpenGLWindow::setAutoFit(bool enabled)
{
    if (m_autoFit == enabled) {
        return;
    }
    m_autoFit = enabled;
    m_zoomScale = 1.0f;
    update();
}

void SkinOpenGLWindow::setAutoRotate(bool enabled)
{
    m_autoRotate = enabled;
    if (m_autoRotate) {
        m_autoRotateTimer->start();
    } else {
        m_autoRotateTimer->stop();
    }
}

QColor calculateContrastingColor(const QColor& color)
{
    auto luma = Rainbow::luma(color);
    if (luma < 0.5) {
        constexpr float contrast = 0.05f;
        return Rainbow::lighten(color, contrast);
    } else {
        constexpr float contrast = 0.2f;
        return Rainbow::darken(color, contrast);
    }
}

QImage generateChessboardImage(int width, int height, int tileSize, QColor baseColor)
{
    QImage image(width, height, QImage::Format_RGB888);
    bool isDarkBase = Rainbow::luma(baseColor) < 0.5;
    float contrast = isDarkBase ? 0.05 : 0.45;
    auto contrastFunc = std::bind(isDarkBase ? Rainbow::lighten : Rainbow::darken, std::placeholders::_1, contrast, 1.0);
    auto white = contrastFunc(baseColor);
    auto black = contrastFunc(calculateContrastingColor(baseColor));
    for (int y = 0; y < height; ++y) {
        for (int x = 0; x < width; ++x) {
            bool isWhite = ((x / tileSize) + (y / tileSize)) % 2 == 0;
            image.setPixelColor(x, y, isWhite ? white : black);
        }
    }
    return image;
}

QImage generateGradientImage(int width, int height, const QColor& baseColor)
{
    QImage image(width, height, QImage::Format_RGB888);
    const bool isDarkBase = Rainbow::luma(baseColor) < 0.5;
    auto shiftColor = [](const QColor& c, int delta) {
        return QColor(qBound(0, c.red() + delta, 255), qBound(0, c.green() + delta, 255), qBound(0, c.blue() + delta, 255));
    };
    const QColor topColor = isDarkBase ? shiftColor(baseColor, 6) : shiftColor(baseColor, -2);
    const QColor bottomColor = isDarkBase ? shiftColor(baseColor, -6) : shiftColor(baseColor, -10);
    for (int y = 0; y < height; ++y) {
        const qreal t = height > 1 ? static_cast<qreal>(y) / (height - 1) : 0.0;
        const QColor rowColor(qRound(topColor.red() + (bottomColor.red() - topColor.red()) * t),
                              qRound(topColor.green() + (bottomColor.green() - topColor.green()) * t),
                              qRound(topColor.blue() + (bottomColor.blue() - topColor.blue()) * t));
        for (int x = 0; x < width; ++x) {
            image.setPixelColor(x, y, rowColor);
        }
    }
    return image;
}

void SkinOpenGLWindow::generateBackgroundTexture(int width, int height, int tileSize)
{
    if (m_useGradientBackground) {
        m_backgroundTexture = new QOpenGLTexture(generateGradientImage(4, 64, m_baseColor));
        m_backgroundTexture->setMinificationFilter(QOpenGLTexture::Linear);
        m_backgroundTexture->setMagnificationFilter(QOpenGLTexture::Linear);
    } else {
        m_backgroundTexture = new QOpenGLTexture(generateChessboardImage(width, height, tileSize, m_baseColor));
        m_backgroundTexture->setMinificationFilter(QOpenGLTexture::Nearest);
        m_backgroundTexture->setMagnificationFilter(QOpenGLTexture::Nearest);
    }
}

void SkinOpenGLWindow::renderBackground()
{
    glDisable(GL_DEPTH_TEST);
    glDepthMask(GL_FALSE);  // Disable depth buffer writing
    m_backgroundTexture->bind();
    m_backgroundProgram->setUniformValue("texture", 0);
    m_background->draw(m_backgroundProgram);
    m_backgroundTexture->release();
    glDepthMask(GL_TRUE);  // Re-enable depth buffer writing
    glEnable(GL_DEPTH_TEST);
}

void SkinOpenGLWindow::wheelEvent(QWheelEvent* event)
{
    // Adjust distance based on scroll
    int delta = event->angleDelta().y();  // Positive for scroll up, negative for scroll down
    if (m_autoFit) {
        m_zoomScale -= delta * 0.0008f;
        m_zoomScale = qBound(0.55f, m_zoomScale, 2.0f);
    } else {
        m_distance -= delta * 0.01f;          // Adjust sensitivity factor
        m_distance = qMax(16.f, m_distance);  // Clamp distance
    }
    update();  // Trigger a repaint
}
void SkinOpenGLWindow::setElytraVisible(bool visible)
{
    m_pendingElytra = visible;
    if (m_scene) {
        m_scene->setElytraVisible(visible);
        update();
    }
}

bool SkinOpenGLWindow::hasOpenGL()
{
    if (!QProcessEnvironment::systemEnvironment()
             .value(QStringLiteral("%1_DISABLE_GLVULKAN").arg(BuildConfig.LAUNCHER_ENVNAME))
             .isEmpty()) {
        return false;
    }

    QOpenGLContext ctx;
    return ctx.create();
}
