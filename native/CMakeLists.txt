cmake_minimum_required(VERSION 3.20)
project(GameLagDoctorNative CXX RC)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release CACHE STRING "" FORCE)
endif()

set(GLD_SOURCES
  src/main.cpp
  src/app.cpp
  src/strings.cpp
  src/settings.cpp
  src/jobs.cpp
  src/frames.cpp
  src/sysinfo.cpp
  src/ui.cpp
  src/pages.cpp
)

add_executable(GameLagDoctor WIN32 ${GLD_SOURCES} resources/app.rc)

target_compile_definitions(GameLagDoctor PRIVATE
  UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX
  _WIN32_WINNT=0x0A00
)

target_link_libraries(GameLagDoctor PRIVATE
  d2d1 dwrite dwmapi user32 gdi32 ole32 advapi32 shell32 shlwapi
)

if(MSVC)
  target_compile_options(GameLagDoctor PRIVATE /W4 /permissive- /utf-8 /EHsc)
  target_link_options(GameLagDoctor PRIVATE /SUBSYSTEM:WINDOWS)
  set_property(TARGET GameLagDoctor PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
else()
  target_compile_options(GameLagDoctor PRIVATE -Wall -Wextra -municode -finput-charset=UTF-8)
  target_link_options(GameLagDoctor PRIVATE -municode -mwindows -static -static-libgcc -static-libstdc++)
endif()

# PresentMon ships beside the exe. It is copied from the repository so the build output is
# runnable without a second step.
set(GLD_PRESENTMON "${CMAKE_CURRENT_SOURCE_DIR}/../tools/presentmon/PresentMon.exe")
if(EXISTS "${GLD_PRESENTMON}")
  add_custom_command(TARGET GameLagDoctor POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different "${GLD_PRESENTMON}" "$<TARGET_FILE_DIR:GameLagDoctor>/PresentMon.exe"
    COMMENT "Copying PresentMon beside the executable")
  add_custom_command(TARGET GameLagDoctor POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
      "${CMAKE_CURRENT_SOURCE_DIR}/../tools/presentmon/LICENSE-PresentMon.txt"
      "$<TARGET_FILE_DIR:GameLagDoctor>/LICENSE-PresentMon.txt")
endif()
