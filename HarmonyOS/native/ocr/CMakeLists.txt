cmake_minimum_required(VERSION 3.22)
project(nhshelf_ocr LANGUAGES C CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
set(NCNN_VERSION 20261020)
foreach(opt NCNN_SHARED_LIB NCNN_VULKAN NCNN_INSTALL_SDK NCNN_BUILD_BENCHMARK
  NCNN_BUILD_EXAMPLES NCNN_BUILD_TOOLS NCNN_BUILD_TESTS NCNN_OPENMP NCNN_C_API
  NCNN_INT8 NCNN_BF16 NCNN_RUNTIME_CPU NCNN_PIXEL_ROTATE NCNN_PIXEL_DRAWING NCNN_PIXEL_AFFINE
  NCNN_STDIO NCNN_PLATFORM_API NCNN_AVX NCNN_AVX2 NCNN_AVX512 NCNN_ARM82 NCNN_ARM84VFP16 NCNN_ARM82DOT
  NCNN_ARM82FP16FML NCNN_ARM84BF16 NCNN_ARM84I8MM NCNN_ARM86SVE NCNN_ARM86SVE2)
  set(${opt} OFF CACHE BOOL "" FORCE)
endforeach()
# Only layers from the two fixed PP-OCRv5 graphs and their CPU support layers.
file(STRINGS "${NCNN_SRC}/src/CMakeLists.txt" layers REGEX "^ncnn_add_layer[(]")
set(keep input binaryop concat convolution convolutiondepthwise deconvolution gemm hardsigmoid hardswish
  interp layernorm multiheadattention permute pooling reshape sigmoid softmax split squeeze swish
  relu clip matmul padding crop packing slice flatten bias scale cast eltwise innerproduct
  deconvolutiondepthwise tanh mish exp unaryop reduction expanddims memorydata)
foreach(line IN LISTS layers)
  string(REGEX REPLACE "^ncnn_add_layer[(]([a-zA-Z0-9_]+).*" "\\1" name "${line}")
  string(TOLOWER "${name}" name)
  if(NOT name IN_LIST keep)
    set(WITH_LAYER_${name} OFF CACHE BOOL "" FORCE)
  endif()
endforeach()
if(NOT WIN32)
  add_compile_options(-fstack-protector-strong -fdata-sections -ffunction-sections
   "-ffile-prefix-map=${NCNN_SRC}=ncnn" "-ffile-prefix-map=${CMAKE_CURRENT_SOURCE_DIR}=ocr"
   "-ffile-prefix-map=${CMAKE_BINARY_DIR}=obj")
endif()
add_subdirectory("${NCNN_SRC}" engine EXCLUDE_FROM_ALL)
if(WIN32)
  add_executable(ocr_probe probe.cpp recognition.cpp)
  target_link_libraries(ocr_probe PRIVATE ncnn)
  target_link_options(ocr_probe PRIVATE -static)
else()
  add_library(nhocr SHARED binding.cpp recognition.cpp)
  target_link_libraries(nhocr PRIVATE ncnn libace_napi.z.so)
  target_link_options(nhocr PRIVATE -Wl,--gc-sections -Wl,--exclude-libs,ALL -Wl,-z,relro,-z,now
    -Wl,-z,noexecstack -Wl,-z,max-page-size=16384 -Wl,--build-id=sha1 -Wl,-s)
endif()
