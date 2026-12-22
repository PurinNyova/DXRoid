# SPDX-License-Identifier: GPL-3.0-only
# Native shims replacing the game's Windows plugins. Build for Android with the NDK toolchain file:
#   cmake -S src/native -B work/build-<abi> -G Ninja -DCMAKE_TOOLCHAIN_FILE=<ndk>/build/cmake/android.toolchain.cmake
#         -DANDROID_ABI=arm64-v8a|armeabi-v7a -DANDROID_PLATFORM=26 -DCMAKE_BUILD_TYPE=Release
# CRI/amdaemon/QR sources are compiled unmodified from the vendored maimai-linux copy in third_party/ (see THIRD_PARTY_NOTICES.md).
cmake_minimum_required(VERSION 3.18)
project(maimai_port_shims C CXX)

set(UPSTREAM "${CMAKE_CURRENT_SOURCE_DIR}/third_party/maimai-linux/stubs")
if(NOT EXISTS "${UPSTREAM}/cri_ware_unity.c")
  message(FATAL_ERROR "maimai-linux stubs not found at ${UPSTREAM}")
endif()

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_VISIBILITY_PRESET default)
add_compile_options(-O2 -fPIC)
if(ANDROID)
  set(PLATFORM_LIBS log dl m)
  # Android 15+ devices may use 16 KB pages.
  add_link_options(-Wl,-z,max-page-size=16384)
else()
  set(PLATFORM_LIBS dl m pthread)
endif()

add_library(Cake SHARED shims/cake.c)
add_library(user32 SHARED shims/user32.c)
add_library(PreLoad SHARED shims/preload.c)
# Overlay menu bridge: Java (JNI) <-> PortRuntime (P/Invoke "dxroid").
add_library(dxroid SHARED shims/dxroid_bridge.c)
add_library(QR_Image SHARED ${UPSTREAM}/QR_Image.c)
add_library(cri_mana_vpx SHARED ${UPSTREAM}/cri_mana_vpx.c)
add_library(cri_ware_unity SHARED ${UPSTREAM}/cri_ware_unity.c ${UPSTREAM}/cri_audio.c ${UPSTREAM}/cri_video.c ${UPSTREAM}/clHCA.c)
target_include_directories(cri_ware_unity PRIVATE ${UPSTREAM})
if(ANDROID)
  # Upstream loads libpulse-simple (audio out) and libvpx (VP9) with dlopen and logs to /tmp: port_redirect.c
  # answers those with an AAudio sink, a MediaCodec decoder and logcat.
  target_sources(cri_ware_unity PRIVATE shims/port_redirect.c shims/pulse_aaudio.c shims/vpx_mediacodec.c)
  set_source_files_properties(${UPSTREAM}/cri_audio.c ${UPSTREAM}/cri_video.c ${UPSTREAM}/cri_ware_unity.c PROPERTIES
    COMPILE_DEFINITIONS "dlopen=port_dlopen;dlsym=port_dlsym;dlclose=port_dlclose;fopen=port_fopen")
  target_link_libraries(cri_ware_unity PRIVATE aaudio mediandk)
endif()
# Fallback only: the plan replaces amdaemon_api with the managed AMDaemon.NET fake.
add_library(amdaemon_api SHARED ${UPSTREAM}/amdaemon_api.c)

foreach(t Cake user32 PreLoad dxroid QR_Image cri_mana_vpx cri_ware_unity amdaemon_api)
  target_link_libraries(${t} PRIVATE ${PLATFORM_LIBS})
endforeach()
