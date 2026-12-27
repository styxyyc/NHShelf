cmake_minimum_required(VERSION 3.22)
project(nhshelf_translate LANGUAGES C CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
if(NOT EXISTS "${LLAMA_SRC}/include/llama.h")
  message(FATAL_ERROR "Use tools/BuildNative.ps1 to unpack the pinned llama.cpp source")
endif()
foreach(opt BUILD_SHARED_LIBS LLAMA_BUILD_COMMON LLAMA_BUILD_TESTS LLAMA_BUILD_EXAMPLES
  LLAMA_BUILD_SERVER LLAMA_BUILD_TOOLS LLAMA_OPENSSL LLAMA_ALL_WARNINGS LLAMA_ALL_WARNINGS_3RD_PARTY
  GGML_ALL_WARNINGS GGML_NATIVE GGML_ACCELERATE GGML_BUILD_TESTS GGML_BUILD_EXAMPLES GGML_OPENMP
  GGML_LLAMAFILE GGML_BACKEND_DL GGML_CPU_KLEIDIAI GGML_CCACHE GGML_CPU_REPACK GGML_CPU_ALL_VARIANTS)
  set(${opt} OFF CACHE BOOL "" FORCE)
endforeach()
# This module ships a pinned source archive. Do not use the consuming repo's Git identity.
set(CMAKE_DISABLE_FIND_PACKAGE_Git ON)
set(GIT_EXECUTABLE "" CACHE FILEPATH "" FORCE)
set(GIT_EXE "" CACHE FILEPATH "" FORCE)
set(LLAMA_BUILD_NUMBER 0 CACHE STRING "")
set(LLAMA_BUILD_COMMIT b94959a6 CACHE STRING "")
add_compile_options("$<$<COMPILE_LANGUAGE:CXX>:-include>" "$<$<COMPILE_LANGUAGE:CXX>:stdlib.h>")
if(NOT WIN32)
  set(GGML_CPU_ARM_ARCH armv8-a CACHE STRING "")
  add_compile_options(-fstack-protector-strong -ffunction-sections -fdata-sections
    "-ffile-prefix-map=${LLAMA_SRC}=llama" "-ffile-prefix-map=${CMAKE_CURRENT_SOURCE_DIR}=native"
    "-ffile-prefix-map=${CMAKE_BINARY_DIR}=obj")
endif()
add_subdirectory("${LLAMA_SRC}" engine EXCLUDE_FROM_ALL)
if(WIN32)
  add_executable(translation_probe EXCLUDE_FROM_ALL probe.cpp translator.cpp)
  target_link_libraries(translation_probe PRIVATE llama)
  target_link_options(translation_probe PRIVATE -static)
else()
  # OHOS does not expose pthread_setaffinity_np. Keep ggml's portable default
  # scheduler for this translation unit only. No core pinning or priority changes.
  set_property(SOURCE "${LLAMA_SRC}/ggml/src/ggml-cpu/ggml-cpu.c" TARGET_DIRECTORY ggml-cpu APPEND PROPERTY COMPILE_OPTIONS -U__linux__)
  add_library(nhshelf SHARED EXCLUDE_FROM_ALL binding.cpp translator.cpp)
  target_link_libraries(nhshelf PRIVATE llama libace_napi.z.so)
  target_link_options(nhshelf PRIVATE -Wl,--gc-sections -Wl,--exclude-libs,ALL -Wl,-z,relro,-z,now -Wl,-z,noexecstack -Wl,-z,max-page-size=16384 -Wl,--build-id=sha1 -Wl,-s)
endif()
