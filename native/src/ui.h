#pragma once

#include "common.h"
#include "strings.h"

struct Theme {
    bool dark = true;
    D2D1_COLOR_F bg{};
    D2D1_COLOR_F sideBg{};
    D2D1_COLOR_F cardBg{};
    D2D1_COLOR_F accent{};
    D2D1_COLOR_F text{};
    D2D1_COLOR_F muted{};
    D2D1_COLOR_F border{};
    D2D1_COLOR_F control{};
    D2D1_COLOR_F track{};
    D2D1_COLOR_F success{};
};

Theme MakeTheme(int mode);

enum class TextAlign { Leading, Center, Trailing };

struct Hit {
    std::string id;
    Rect rect;
};

// A small immediate-mode drawing surface on Direct2D and DirectWrite. Pages describe what they
// look like; the surface keeps the list of clickable rectangles for this frame so a click is a
// hit test, not a message loop full of child windows. Nothing here calls Windows.
class Ui {
public:
    bool Create(HWND window);
    void Destroy();

    bool BeginFrame(const Theme& theme, bool rightToLeft, float scale, float width, float height);
    void EndFrame();

    const Theme& CurrentTheme() const { return current; }
    bool RightToLeft() const { return rtl; }

    void FillRect(Rect r, D2D1_COLOR_F color);
    void FillRound(Rect r, float radius, D2D1_COLOR_F color);
    void StrokeRound(Rect r, float radius, D2D1_COLOR_F color, float width);
    void Line(float x1, float y1, float x2, float y2, D2D1_COLOR_F color, float width);
    void DashedLine(float x1, float y1, float x2, float y2, D2D1_COLOR_F color, float width);
    void Polyline(const std::vector<D2D1_POINT_2F>& points, D2D1_COLOR_F color, float width);
    void Text(Rect r, const std::wstring& value, float size, D2D1_COLOR_F color, int weight,
              TextAlign align, bool wrap = false, bool forceLeftToRight = false);
    void Icon(Rect r, int kind, D2D1_COLOR_F color);
    void GradientBadge(Rect r, float radius, D2D1_COLOR_F from, D2D1_COLOR_F to);

    void Card(Rect r, float radius = 16.0f);
    bool Button(const std::string& id, Rect r, const std::wstring& label, bool primary, bool enabled);
    bool Pill(const std::string& id, Rect r, const std::wstring& label);
    bool NavItem(const std::string& id, Rect r, const std::wstring& label, int iconKind, bool active);

    void AddHit(const std::string& id, Rect r);
    std::string HitTest(float x, float y) const;
    void SetHover(const std::string& id) { hover = id; }
    void ResetTextFormats() { ReleaseFormats(); }
    const std::string& Hover() const { return hover; }

private:
    ID2D1RenderTarget* ActiveTarget() const;
    IDWriteTextFormat* Format(float size, int weight, TextAlign align, bool wrap);
    ID2D1SolidColorBrush* Brush(D2D1_COLOR_F color);
    void ReleaseFormats();
    void ReleaseBrushes();

    HWND hwnd = nullptr;
    ID2D1Factory* factory = nullptr;
    IDWriteFactory* write = nullptr;
    bool EnsureTarget();
    void PresentSoftwareFrame();

    ID2D1HwndRenderTarget* target = nullptr;
    ID2D1DCRenderTarget* softwareTarget = nullptr;
    HDC memoryDC = nullptr;
    HBITMAP backBuffer = nullptr;
    HGDIOBJ previousBitmap = nullptr;
    int bufferWidth = 0;
    int bufferHeight = 0;

    struct FormatEntry {
        float size = 0;
        int weight = 400;
        TextAlign align = TextAlign::Leading;
        bool wrap = false;
        IDWriteTextFormat* format = nullptr;
    };
    std::vector<FormatEntry> formats;

    struct BrushEntry {
        D2D1_COLOR_F color{};
        ID2D1SolidColorBrush* brush = nullptr;
    };
    std::vector<BrushEntry> brushes;

    Theme current;
    bool rtl = false;
    float dpiScale = 1.0f;
    float widthPx = 0;
    float heightPx = 0;
    std::vector<Hit> hits;
    std::string hover;
};
