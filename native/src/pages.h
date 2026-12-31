#pragma once

#include "app.h"

// Pages draw themselves into the content rectangle and register their own clickable areas.
// Nothing here starts work; a click becomes a call back into App, which hands anything slow to
// the worker thread.
void DrawPage(Ui& ui, App& app, Rect content);

// Navigation identity for each page index, shared with the sidebar.
const char* PageId(int index);
Str PageTitle(int index);
Str PageSubtitle(int index);
