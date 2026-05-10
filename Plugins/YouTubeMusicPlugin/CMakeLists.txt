cmake_minimum_required(VERSION 3.18)
project(YouTubeMusicPlugin)

set(CMAKE_CXX_STANDARD 20)

add_library(YouTubeMusicPlugin SHARED
    YouTubeMusicPlugin.cpp
)

target_include_directories(YouTubeMusicPlugin PRIVATE
    ../SDK/include
)

# Output directly into the server's plugins/ folder for convenience
set_target_properties(YouTubeMusicPlugin PROPERTIES
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../plugins"
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../plugins"
    PREFIX ""
)

if(WIN32)
    target_link_libraries(YouTubeMusicPlugin PRIVATE)
else()
    target_link_libraries(YouTubeMusicPlugin PRIVATE pthread)
endif()
