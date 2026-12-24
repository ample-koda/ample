# AMPLE VLC plugin (alpha): one source for VLC 3 (x64 and x86) and VLC 4 (x64), see plan/vlc/PLAN.md.
cmake_minimum_required(VERSION 3.16)
project(amplet_vlc C)

# the plugin loads into VLC, which does not bring the Visual C++ runtime: link it in
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")
set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)

# codec, time arithmetic and the client over a byte transport: no VLC, no operating system calls
add_library(amplet_core STATIC src/amplet_protocol.c src/amplet_time.c src/amplet_client.c)
target_include_directories(amplet_core PUBLIC src)

# the plugin follows the version of AMPLE itself (Directory.Build.props); its demux priority grows with the version, so of two installed copies
# (a system-wide one in VLC's folder and the user's own on VLC_PLUGIN_PATH) VLC tries the newest first
set(AMPLE_VERSION "" CACHE STRING "AMPLE version a.b.c (empty: read from Directory.Build.props)")
if(NOT AMPLE_VERSION)
  file(READ "${CMAKE_CURRENT_SOURCE_DIR}/../../Directory.Build.props" AMPLE_PROPS)
  string(REGEX MATCH "<Version>([0-9]+\\.[0-9]+\\.[0-9]+)</Version>" AMPLE_VERSION_TAG "${AMPLE_PROPS}")
  set(AMPLE_VERSION "${CMAKE_MATCH_1}")
endif()
if(NOT AMPLE_VERSION MATCHES "^([0-9]+)\\.([0-9]+)\\.([0-9]+)$")
  message(FATAL_ERROR "AMPLE_VERSION '${AMPLE_VERSION}' is not a.b.c")
endif()
math(EXPR AMPLE_PLUGIN_SCORE "10 + ${CMAKE_MATCH_1} * 1000000 + ${CMAKE_MATCH_2} * 1000 + ${CMAKE_MATCH_3}")
message(STATUS "amplet plugin version ${AMPLE_VERSION}, demux priority ${AMPLE_PLUGIN_SCORE}")

enable_testing()
add_executable(amplet_native_test tests/native_test.c)
target_link_libraries(amplet_native_test PRIVATE amplet_core)
if(WIN32)
  # the host link (the list of variables the host keeps) is tested too
  target_sources(amplet_native_test PRIVATE src/host_link.c)
  target_compile_definitions(amplet_native_test PRIVATE AMP_TEST_HOST_LINK UNICODE _UNICODE)
  target_link_libraries(amplet_native_test PRIVATE bcrypt)
endif()
add_test(NAME amplet_native COMMAND amplet_native_test)

# the VLC module: only when a VLC 3.x SDK is given
#   VLC_SDK_INCLUDE: the folder that holds vlc_common.h (sdk/include/vlc/plugins)
#   VLCCORE_LIBRARY: libvlccore import library (libvlccore.lib or libvlccore.dll.a)
set(VLC_SDK_INCLUDE "" CACHE PATH "VLC 3.x or 4.x SDK include folder with vlc_common.h")
set(VLCCORE_LIBRARY "" CACHE FILEPATH "libvlccore import library")
if(WIN32 AND VLC_SDK_INCLUDE AND VLCCORE_LIBRARY)
  add_library(amplet_plugin MODULE src/amplet_demux.c src/host_link.c)
  target_include_directories(amplet_plugin PRIVATE ${VLC_SDK_INCLUDE} ${VLC_SDK_INCLUDE}/..)
  if(MSVC)
    # the VLC 4 headers use C11 atomics, which MSVC still calls experimental
    target_compile_options(amplet_plugin PRIVATE /FI${CMAKE_CURRENT_SOURCE_DIR}/src/msvc_compat.h /experimental:c11atomics)
  endif()
  target_compile_definitions(amplet_plugin PRIVATE __PLUGIN__ VLC_DYNAMIC_PLUGIN MODULE_STRING="amplet" UNICODE _UNICODE
    AMP_PLUGIN_VERSION="${AMPLE_VERSION}" AMP_PLUGIN_SCORE=${AMPLE_PLUGIN_SCORE})
  target_link_libraries(amplet_plugin PRIVATE amplet_core ${VLCCORE_LIBRARY} bcrypt advapi32)
  set_target_properties(amplet_plugin PROPERTIES PREFIX "lib" OUTPUT_NAME "amplet_plugin")
  # VLC finds it in plugins/demux/ (system-wide) or under VLC_PLUGIN_PATH (<AMPLE>/vlc-plugin/plugins/<target>/); ample-vlc-host.exe and its files go
  # two folders up, in ample/ (plan/vlc/PLAN.md, "Install layout")
else()
  message(STATUS "amplet_plugin not configured: needs Windows, VLC_SDK_INCLUDE and VLCCORE_LIBRARY")
endif()
