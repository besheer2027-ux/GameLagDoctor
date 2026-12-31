#include "ui.h"

namespace {

const wchar_t* kFontFamily = L"Segoe UI";

D2D1_COLOR_F Mix(D2D1_COLOR_F a, D2D1_COLOR_F b, float amount) {
    float t = amount < 0 ? 0 : (amount > 1 ? 1 : amount);
    return D2D1::ColorF(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
}

D2D1_COLOR_F Lighten(D2D1_COLOR_F color, float amount) {
    return Mix(color, D2D1::ColorF(1, 1, 1, color.a), amount);
}

} // namespace

Theme MakeTheme(int mode) {
    Theme theme;
    switch (mode) {
    case 1: // light
        theme.dark = false;
        theme.bg = Rgb(244, 247, 252);
        theme.sideBg = Rgb(252, 253, 255);
        theme.cardBg = Rgb(255, 255, 255);
        theme.accent = Rgb(46, 116, 224);
        theme.text = Rgb(34, 46, 64);
        theme.muted = Rgb(102, 117, 139);
        theme.border = Rgb(222, 230, 240);
        theme.control = Rgb(234, 240, 248);
        theme.track = Rgb(226, 234, 244);
        theme.success = Rgb(18, 125, 94);
        break;
    case 2: // comfort
        theme.dark = true;
        theme.bg = Rgb(26, 23, 20);
        theme.sideBg = Rgb(32, 28, 23);
        theme.cardBg = Rgb(41, 36, 29);
        theme.accent = Rgb(236, 176, 104);
        theme.text = Rgb(240, 234, 223);
        theme.muted = Rgb(176, 162, 142);
        theme.border = Rgb(58, 50, 40);
        theme.control = Rgb(50, 44, 36);
        theme.track = Rgb(56, 49, 40);
        theme.success = Rgb(120, 168, 110);
        break;
    default: // dark
        theme.dark = true;
        theme.bg = Rgb(9, 13, 23);
        theme.sideBg = Rgb(12, 18, 31);
        theme.cardBg = Rgb(19, 27, 43);
        theme.accent = Rgb(86, 150, 255);
        theme.text = Rgb(245, 249, 255);
        theme.muted = Rgb(148, 165, 191);
        theme.border = Rgb(34, 47, 67);
        theme.control = Rgb(38, 52, 73);
        theme.track = Rgb(30, 42, 61);
        theme.success = Rgb(24, 150, 112);
        break;
    }
    return theme;
}

bool Ui::Create(HWND window) {
    hwnd = window;
    if (FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, &factory))) return false;
    if (FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory),
                                   reinterpret_cast<IUnknown**>(&write)))) {
        return false;
    }
    return true;
}

void Ui::Destroy() {
    ReleaseFormats();
    ReleaseBrushes();
    if (backBuffer) {
        if (memoryDC && previousBitmap) SelectObject(memoryDC, previousBitmap);
        DeleteObject(backBuffer);
        backBuffer = nullptr;
    }
    if (memoryDC) { DeleteDC(memoryDC); memoryDC = nullptr; }
    if (softwareTarget) { softwareTarget->Release(); softwareTarget = nullptr; }
    if (target) { target->Release(); target = nullptr; }
    if (write) { write->Release(); write = nullptr; }
    if (factory) { factory->Release(); factory = nullptr; }
}

void Ui::ReleaseFormats() {
    for (auto& entry : formats) {
        if (entry.format) entry.format->Release();
    }
    formats.clear();
}

void Ui::ReleaseBrushes() {
    for (auto& entry : brushes) {
        if (entry.brush) entry.brush->Release();
    }
    brushes.clear();
}

bool Ui::EnsureTarget() {
    if (target || softwareTarget) return true;
    RECT client{};
    GetClientRect(hwnd, &client);
    UINT32 width = static_cast<UINT32>(client.right > 0 ? client.right : 1);
    UINT32 height = static_cast<UINT32>(client.bottom > 0 ? client.bottom : 1);

    D2D1_RENDER_TARGET_PROPERTIES properties = D2D1::RenderTargetProperties();
    properties.dpiX = 96.0f;
    properties.dpiY = 96.0f;
    D2D1_HWND_RENDER_TARGET_PROPERTIES windowProperties =
        D2D1::HwndRenderTargetProperties(hwnd, D2D1::SizeU(width, height));
    if (SUCCEEDED(factory->CreateHwndRenderTarget(properties, windowProperties, &target))) {
        target->SetAntialiasMode(D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        target->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_CLEARTYPE);
        return true;
    }

    // No hardware device (a virtual machine, a remote session, or a driver that will not give us
    // one): draw into a software surface instead of failing to show a window at all.
    D2D1_RENDER_TARGET_PROPERTIES software = D2D1::RenderTargetProperties(
        D2D1_RENDER_TARGET_TYPE_SOFTWARE, D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_IGNORE),
        96.0f, 96.0f);
    if (FAILED(factory->CreateDCRenderTarget(&software, &softwareTarget))) return false;
    softwareTarget->SetAntialiasMode(D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    softwareTarget->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
    return true;
}

void Ui::PresentSoftwareFrame() {
    if (!softwareTarget || !memoryDC) return;
    HDC windowDC = GetDC(hwnd);
    if (windowDC) {
        BitBlt(windowDC, 0, 0, bufferWidth, bufferHeight, memoryDC, 0, 0, SRCCOPY);
        ReleaseDC(hwnd, windowDC);
    }
}

bool Ui::BeginFrame(const Theme& theme, bool rightToLeft, float scale, float width, float height) {
    current = theme;
    rtl = rightToLeft;
    dpiScale = scale > 0 ? scale : 1.0f;
    widthPx = width;
    heightPx = height;
    hits.clear();

    if (!EnsureTarget()) return false;

    if (target) {
        target->SetTransform(D2D1::Matrix3x2F::Scale(dpiScale, dpiScale));
        target->BeginDraw();
        target->Clear(current.bg);
        return true;
    }

    RECT client{};
    GetClientRect(hwnd, &client);
    int width = client.right > 0 ? client.right : 1;
    int height = client.bottom > 0 ? client.bottom : 1;
    if (!memoryDC) {
        HDC windowDC = GetDC(hwnd);
        memoryDC = CreateCompatibleDC(windowDC);
        ReleaseDC(hwnd, windowDC);
        if (!memoryDC) return false;
    }
    if (width != bufferWidth || height != bufferHeight || !backBuffer) {
        if (backBuffer) {
            SelectObject(memoryDC, previousBitmap);
            DeleteObject(backBuffer);
            backBuffer = nullptr;
        }
        HDC windowDC = GetDC(hwnd);
        backBuffer = CreateCompatibleBitmap(windowDC, width, height);
        ReleaseDC(hwnd, windowDC);
        if (!backBuffer) return false;
        previousBitmap = SelectObject(memoryDC, backBuffer);
        bufferWidth = width;
        bufferHeight = height;
    }
    RECT bounds{ 0, 0, width, height };
    if (FAILED(softwareTarget->BindDC(memoryDC, &bounds))) return false;
    softwareTarget->SetTransform(D2D1::Matrix3x2F::Scale(dpiScale, dpiScale));
    softwareTarget->BeginDraw();
    softwareTarget->Clear(current.bg);
    return true;
}

void Ui::EndFrame() {
    if (target) {
        HRESULT result = target->EndDraw();
        if (result == D2DERR_RECREATE_TARGET) {
            ReleaseBrushes();
            target->Release();
            target = nullptr;
        }
        return;
    }
    if (softwareTarget) {
        HRESULT result = softwareTarget->EndDraw();
        if (result == D2DERR_RECREATE_TARGET) {
            ReleaseBrushes();
            softwareTarget->Release();
            softwareTarget = nullptr;
            return;
        }
        PresentSoftwareFrame();
    }
}

ID2D1RenderTarget* Ui::ActiveTarget() const {
    return target ? static_cast<ID2D1RenderTarget*>(target) : static_cast<ID2D1RenderTarget*>(softwareTarget);
}

ID2D1SolidColorBrush* Ui::Brush(D2D1_COLOR_F color) {
    for (auto& entry : brushes) {
        if (entry.color.r == color.r && entry.color.g == color.g && entry.color.b == color.b &&
            entry.color.a == color.a) {
            return entry.brush;
        }
    }
    ID2D1RenderTarget* active = ActiveTarget();
    if (!active) return nullptr;
    ID2D1SolidColorBrush* brush = nullptr;
    if (FAILED(active->CreateSolidColorBrush(color, &brush))) return nullptr;
    BrushEntry entry;
    entry.color = color;
    entry.brush = brush;
    brushes.push_back(entry);
    return brush;
}

IDWriteTextFormat* Ui::Format(float size, int weight, TextAlign align, bool wrap) {
    for (auto& entry : formats) {
        if (entry.size == size && entry.weight == weight && entry.align == align && entry.wrap == wrap) {
            return entry.format;
        }
    }
    IDWriteTextFormat* format = nullptr;
    const wchar_t* locale = rtl ? L"ar-eg" : L"en-us";
    if (FAILED(write->CreateTextFormat(kFontFamily, nullptr, static_cast<DWRITE_FONT_WEIGHT>(weight),
                                       DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size, locale,
                                       &format))) {
        return nullptr;
    }
    format->SetWordWrapping(wrap ? DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING_NO_WRAP);
    format->SetTextAlignment(align == TextAlign::Center ? DWRITE_TEXT_ALIGNMENT_CENTER
                            : align == TextAlign::Trailing ? DWRITE_TEXT_ALIGNMENT_TRAILING
                                                           : DWRITE_TEXT_ALIGNMENT_LEADING);
    format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
    FormatEntry entry;
    entry.size = size;
    entry.weight = weight;
    entry.align = align;
    entry.wrap = wrap;
    entry.format = format;
    formats.push_back(entry);
    return format;
}

void Ui::FillRect(Rect r, D2D1_COLOR_F color) {
    ID2D1SolidColorBrush* brush = Brush(color);
    if (brush) ActiveTarget()->FillRectangle(ToD2D(r), brush);
}

void Ui::FillRound(Rect r, float radius, D2D1_COLOR_F color) {
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    D2D1_ROUNDED_RECT rounded = D2D1::RoundedRect(ToD2D(r), radius, radius);
    ActiveTarget()->FillRoundedRectangle(rounded, brush);
}

void Ui::StrokeRound(Rect r, float radius, D2D1_COLOR_F color, float width) {
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    D2D1_ROUNDED_RECT rounded = D2D1::RoundedRect(ToD2D(r), radius, radius);
    ActiveTarget()->DrawRoundedRectangle(rounded, brush, width);
}

void Ui::Line(float x1, float y1, float x2, float y2, D2D1_COLOR_F color, float width) {
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    ActiveTarget()->DrawLine(D2D1::Point2F(x1, y1), D2D1::Point2F(x2, y2), brush, width);
}

void Ui::DashedLine(float x1, float y1, float x2, float y2, D2D1_COLOR_F color, float width) {
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    ID2D1StrokeStyle* style = nullptr;
    D2D1_STROKE_STYLE_PROPERTIES properties = D2D1::StrokeStyleProperties();
    properties.dashStyle = D2D1_DASH_STYLE_DASH;
    if (FAILED(factory->CreateStrokeStyle(properties, nullptr, 0, &style))) return;
    ActiveTarget()->DrawLine(D2D1::Point2F(x1, y1), D2D1::Point2F(x2, y2), brush, width, style);
    style->Release();
}

void Ui::Polyline(const std::vector<D2D1_POINT_2F>& points, D2D1_COLOR_F color, float width) {
    if (points.size() < 2) return;
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    ID2D1PathGeometry* geometry = nullptr;
    if (FAILED(factory->CreatePathGeometry(&geometry))) return;
    ID2D1GeometrySink* sink = nullptr;
    if (FAILED(geometry->Open(&sink))) {
        geometry->Release();
        return;
    }
    sink->BeginFigure(points[0], D2D1_FIGURE_BEGIN_HOLLOW);
    for (size_t i = 1; i < points.size(); ++i) sink->AddLine(points[i]);
    sink->EndFigure(D2D1_FIGURE_END_OPEN);
    sink->Close();
    ActiveTarget()->DrawGeometry(geometry, brush, width);
    sink->Release();
    geometry->Release();
}

void Ui::Text(Rect r, const std::wstring& value, float size, D2D1_COLOR_F color, int weight, TextAlign align,
              bool wrap) {
    if (value.empty() || r.w <= 0) return;
    IDWriteTextFormat* format = Format(size, weight, align, wrap);
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!format || !brush) return;

    IDWriteTextLayout* layout = nullptr;
    if (FAILED(write->CreateTextLayout(value.c_str(), static_cast<UINT32>(value.size()), format, r.w, r.h, &layout))) {
        return;
    }
    if (rtl) layout->SetReadingDirection(DWRITE_READING_DIRECTION_RIGHT_TO_LEFT);
    ActiveTarget()->DrawTextLayout(D2D1::Point2F(r.x, r.y), layout, brush, D2D1_DRAW_TEXT_OPTIONS_CLIP);
    layout->Release();
}

void Ui::GradientBadge(Rect r, float radius, D2D1_COLOR_F from, D2D1_COLOR_F to) {
    D2D1_GRADIENT_STOP stops[2];
    stops[0].position = 0.0f;
    stops[0].color = from;
    stops[1].position = 1.0f;
    stops[1].color = to;
    ID2D1GradientStopCollection* collection = nullptr;
    if (FAILED(ActiveTarget()->CreateGradientStopCollection(stops, 2, &collection))) return;
    ID2D1LinearGradientBrush* brush = nullptr;
    D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES properties = D2D1::LinearGradientBrushProperties(
        D2D1::Point2F(r.x, r.y), D2D1::Point2F(r.x + r.w, r.y + r.h));
    if (SUCCEEDED(ActiveTarget()->CreateLinearGradientBrush(properties, collection, &brush))) {
        ActiveTarget()->FillRoundedRectangle(D2D1::RoundedRect(ToD2D(r), radius, radius), brush);
        brush->Release();
    }
    collection->Release();
}

void Ui::Icon(Rect r, int kind, D2D1_COLOR_F color) {
    float cx = r.x + r.w / 2;
    float cy = r.y + r.h / 2;
    float s = r.w < r.h ? r.w : r.h;
    ID2D1SolidColorBrush* brush = Brush(color);
    if (!brush) return;
    auto polygon = [&](const D2D1_POINT_2F* points, size_t count) {
        ID2D1PathGeometry* geometry = nullptr;
        if (FAILED(factory->CreatePathGeometry(&geometry))) return;
        ID2D1GeometrySink* sink = nullptr;
        if (FAILED(geometry->Open(&sink))) { geometry->Release(); return; }
        sink->BeginFigure(points[0], D2D1_FIGURE_BEGIN_FILLED);
        for (size_t i = 1; i < count; ++i) sink->AddLine(points[i]);
        sink->EndFigure(D2D1_FIGURE_END_CLOSED);
        sink->Close();
        ActiveTarget()->FillGeometry(geometry, brush);
        sink->Release();
        geometry->Release();
    };

    switch (kind) {
    case 0: { // home
        D2D1_POINT_2F roof[3] = { D2D1::Point2F(cx, cy - s * 0.34f), D2D1::Point2F(cx - s * 0.40f, cy),
                                  D2D1::Point2F(cx + s * 0.40f, cy) };
        polygon(roof, 3);
        ActiveTarget()->FillRectangle(D2D1::RectF(cx - s * 0.26f, cy, cx + s * 0.26f, cy + s * 0.30f), brush);
        break;
    }
    case 1: { // device
        ActiveTarget()->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(cx - s * 0.38f, cy - s * 0.34f, cx + s * 0.38f,
                                                                   cy + s * 0.16f), 2, 2), brush, 1.6f);
        ActiveTarget()->DrawLine(D2D1::Point2F(cx, cy + s * 0.16f), D2D1::Point2F(cx, cy + s * 0.30f), brush, 1.6f);
        ActiveTarget()->DrawLine(D2D1::Point2F(cx - s * 0.22f, cy + s * 0.32f), D2D1::Point2F(cx + s * 0.22f, cy + s * 0.32f),
                         brush, 1.6f);
        break;
    }
    case 2: { // diagnostics: magnifier
        ActiveTarget()->DrawEllipse(D2D1::Ellipse(D2D1::Point2F(cx - s * 0.06f, cy - s * 0.06f), s * 0.24f, s * 0.24f), brush,
                            1.6f);
        ActiveTarget()->DrawLine(D2D1::Point2F(cx + s * 0.12f, cy + s * 0.12f), D2D1::Point2F(cx + s * 0.34f, cy + s * 0.34f),
                         brush, 1.8f);
        break;
    }
    case 3: { // live: bars
        ActiveTarget()->FillRectangle(D2D1::RectF(cx - s * 0.30f, cy + s * 0.02f, cx - s * 0.14f, cy + s * 0.30f), brush);
        ActiveTarget()->FillRectangle(D2D1::RectF(cx - s * 0.08f, cy - s * 0.16f, cx + s * 0.08f, cy + s * 0.30f), brush);
        ActiveTarget()->FillRectangle(D2D1::RectF(cx + s * 0.14f, cy - s * 0.32f, cx + s * 0.30f, cy + s * 0.30f), brush);
        break;
    }
    case 4: { // boost: lightning
        D2D1_POINT_2F bolt[6] = { D2D1::Point2F(cx + s * 0.10f, cy - s * 0.36f), D2D1::Point2F(cx - s * 0.22f, cy + s * 0.04f),
                                  D2D1::Point2F(cx - s * 0.02f, cy + s * 0.04f), D2D1::Point2F(cx - s * 0.10f, cy + s * 0.36f),
                                  D2D1::Point2F(cx + s * 0.24f, cy - s * 0.06f), D2D1::Point2F(cx + s * 0.02f, cy - s * 0.06f) };
        polygon(bolt, 6);
        break;
    }
    case 5: { // profiles: two cards
        ActiveTarget()->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(cx - s * 0.34f, cy - s * 0.30f, cx + s * 0.14f,
                                                                   cy + s * 0.10f), 2, 2), brush, 1.6f);
        ActiveTarget()->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(cx - s * 0.10f, cy - s * 0.06f, cx + s * 0.34f,
                                                                   cy + s * 0.32f), 2, 2), brush, 1.6f);
        break;
    }
    case 6: { // network: a dot with two signal arcs, built as one open path
        ID2D1PathGeometry* geometry = nullptr;
        if (FAILED(factory->CreatePathGeometry(&geometry))) break;
        ID2D1GeometrySink* sink = nullptr;
        if (FAILED(geometry->Open(&sink))) { geometry->Release(); break; }
        sink->BeginFigure(D2D1::Point2F(cx - s * 0.20f, cy + s * 0.14f), D2D1_FIGURE_BEGIN_HOLLOW);
        sink->AddArc(D2D1::ArcSegment(D2D1::Point2F(cx + s * 0.20f, cy + s * 0.14f),
                                      D2D1::SizeF(s * 0.20f, s * 0.20f), 0.0f, D2D1_SWEEP_DIRECTION_CLOCKWISE,
                                      D2D1_ARC_SIZE_SMALL));
        sink->EndFigure(D2D1_FIGURE_END_OPEN);
        sink->BeginFigure(D2D1::Point2F(cx - s * 0.32f, cy - s * 0.06f), D2D1_FIGURE_BEGIN_HOLLOW);
        sink->AddArc(D2D1::ArcSegment(D2D1::Point2F(cx + s * 0.32f, cy - s * 0.06f),
                                      D2D1::SizeF(s * 0.32f, s * 0.32f), 0.0f, D2D1_SWEEP_DIRECTION_CLOCKWISE,
                                      D2D1_ARC_SIZE_SMALL));
        sink->EndFigure(D2D1_FIGURE_END_OPEN);
        sink->Close();
        ActiveTarget()->DrawGeometry(geometry, brush, 1.6f);
        sink->Release();
        geometry->Release();
        ActiveTarget()->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx, cy + s * 0.26f), s * 0.07f, s * 0.07f), brush);
        break;
    }
    case 7: { // assistant: sparkle
        D2D1_POINT_2F star[8] = { D2D1::Point2F(cx, cy - s * 0.36f), D2D1::Point2F(cx + s * 0.08f, cy - s * 0.08f),
                                  D2D1::Point2F(cx + s * 0.36f, cy),        D2D1::Point2F(cx + s * 0.08f, cy + s * 0.08f),
                                  D2D1::Point2F(cx, cy + s * 0.36f),        D2D1::Point2F(cx - s * 0.08f, cy + s * 0.08f),
                                  D2D1::Point2F(cx - s * 0.36f, cy),        D2D1::Point2F(cx - s * 0.08f, cy - s * 0.08f) };
        polygon(star, 8);
        break;
    }
    default: { // security: shield
        D2D1_POINT_2F shield[5] = { D2D1::Point2F(cx, cy - s * 0.34f), D2D1::Point2F(cx + s * 0.30f, cy - s * 0.20f),
                                    D2D1::Point2F(cx + s * 0.26f, cy + s * 0.14f), D2D1::Point2F(cx, cy + s * 0.36f),
                                    D2D1::Point2F(cx - s * 0.26f, cy + s * 0.14f) };
        polygon(shield, 5);
        break;
    }
    }
}

void Ui::Card(Rect r, float radius) {
    FillRound(r, radius, current.cardBg);
    StrokeRound(r, radius, current.border, 1.0f);
}

void Ui::AddHit(const std::string& id, Rect r) {
    Hit hit;
    hit.id = id;
    hit.rect = r;
    hits.push_back(hit);
}

std::string Ui::HitTest(float x, float y) const {
    for (const auto& hit : hits) {
        if (hit.rect.Contains(x, y)) return hit.id;
    }
    return std::string();
}

bool Ui::Button(const std::string& id, Rect r, const std::wstring& label, bool primary, bool enabled) {
    bool hot = hover == id;
    D2D1_COLOR_F fill = primary ? current.accent : current.control;
    if (!enabled) {
        fill = current.track;
    } else if (hot) {
        fill = primary ? Lighten(current.accent, 0.12f) : Mix(current.control, current.border, 0.5f);
    }
    FillRound(r, 10.0f, fill);
    if (!primary) StrokeRound(r, 10.0f, current.border, 1.0f);
    D2D1_COLOR_F textColor = primary ? Rgb(255, 255, 255) : current.text;
    if (!enabled) textColor = current.muted;
    Text(r, label, 14.5f, textColor, 600, TextAlign::Center);
    if (enabled) AddHit(id, r);
    return enabled && hot;
}

bool Ui::Pill(const std::string& id, Rect r, const std::wstring& label) {
    bool hot = hover == id;
    FillRound(r, r.h / 2, hot ? Mix(current.control, current.accent, 0.25f) : current.control);
    StrokeRound(r, r.h / 2, current.border, 1.0f);
    Text(r, label, 13.0f, current.text, 500, TextAlign::Center);
    AddHit(id, r);
    return hot;
}

bool Ui::NavItem(const std::string& id, Rect r, const std::wstring& label, int iconKind, bool active) {
    bool hot = hover == id;
    if (active) {
        FillRound(r, 12.0f, current.cardBg);
    } else if (hot) {
        FillRound(r, 12.0f, Mix(current.sideBg, current.cardBg, 0.6f));
    }
    D2D1_COLOR_F labelColor = active ? current.text : current.muted;
    D2D1_COLOR_F iconColor = active ? current.accent : current.muted;

    Rect iconRect;
    Rect textRect;
    if (rtl) {
        iconRect = Rect{ r.x + r.w - 34.0f, r.y + (r.h - 18.0f) / 2, 18.0f, 18.0f };
        textRect = Rect{ r.x + 12.0f, r.y, r.w - 52.0f, r.h };
    } else {
        iconRect = Rect{ r.x + 14.0f, r.y + (r.h - 18.0f) / 2, 18.0f, 18.0f };
        textRect = Rect{ r.x + 42.0f, r.y, r.w - 54.0f, r.h };
    }
    Icon(iconRect, iconKind, iconColor);
    Text(textRect, label, 14.0f, labelColor, active ? 600 : 500, TextAlign::Leading);

    if (active) {
        // A short accent bar marks the page you are on, on the side the text starts from.
        float barX = rtl ? r.x + r.w - 3.0f : r.x + 3.0f;
        FillRound(Rect{ barX, r.y + 10.0f, 3.0f, r.h - 20.0f }, 1.5f, current.accent);
    }
    AddHit(id, r);
    return hot;
}
