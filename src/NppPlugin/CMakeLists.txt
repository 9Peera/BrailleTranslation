cmake_minimum_required(VERSION 3.15)
cmake_policy(SET CMP0091 NEW)
project(ThaiBrailleStudioNpp CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")   # no VC++ runtime needed
add_library(ThaiBrailleStudio SHARED ThaiBrailleNpp.cpp)
target_compile_definitions(ThaiBrailleStudio PRIVATE UNICODE _UNICODE)
target_compile_options(ThaiBrailleStudio PRIVATE /utf-8 /W4)
target_link_libraries(ThaiBrailleStudio PRIVATE shell32 ole32 advapi32 user32)
